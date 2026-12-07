using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FolderMarker.WinUI3.Services
{
    // Versioned transport inside the existing desktop.ini. Paths and file names
    // are never taken from payload metadata; the icon token is its SHA-256.
    internal static class EmbeddedIcon
    {
        internal const string SectionName = "FolderMarkerEmbeddedIcon";
        internal const string Header = "[" + SectionName + "]";
        internal const int ChunkSize = 1000;
        private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ.-:+=^!/*?&<>()[]{}@%$#";
        private const int MaxEncodedLength = (CustomIconImage.MaxBytes + 3) / 4 * 5;
        private const int MaxParts = (MaxEncodedLength + ChunkSize - 1) / ChunkSize;

        internal static bool IsPresent(List<string> lines)
            => lines.Exists(line => line.Trim().Equals(Header, StringComparison.OrdinalIgnoreCase));

        internal static List<string> Remove(List<string> lines)
        {
            var result = new List<string>();
            bool inside = false;
            foreach (string line in lines)
            {
                string text = line.Trim();
                if (text.StartsWith("[") && text.EndsWith("]"))
                    inside = text.Equals(Header, StringComparison.OrdinalIgnoreCase);
                if (!inside) result.Add(line);
            }
            return result;
        }

        internal static List<string> Create(byte[] icon)
        {
            CustomIconImage.ValidateIcon(icon);
            using var compressed = new MemoryStream();
            using (var encoder = new BrotliStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) encoder.Write(icon);
            bool brotli = compressed.Length < icon.Length;
            byte[] packed = brotli ? compressed.ToArray() : icon;
            string encoded = Encode(packed);
            int parts = (encoded.Length + ChunkSize - 1) / ChunkSize;
            var result = new List<string> {
                Header, "Version=1", "Encoding=Z85", "Compression=" + (brotli ? "Brotli" : "None"),
                "Bytes=" + icon.Length.ToString(CultureInfo.InvariantCulture),
                "PackedBytes=" + packed.Length.ToString(CultureInfo.InvariantCulture),
                "SHA256=" + CustomIconImage.Token(icon).Substring(1),
                "Parts=" + parts.ToString(CultureInfo.InvariantCulture)
            };
            for (int i = 0; i < parts; i++)
                result.Add("Data" + i.ToString("D4", CultureInfo.InvariantCulture) + "="
                    + encoded.Substring(i * ChunkSize, Math.Min(ChunkSize, encoded.Length - i * ChunkSize)));
            return result;
        }

        internal static List<string> Attach(List<string> lines, List<string> payload)
        {
            var result = Remove(lines);
            while (result.Count > 0 && string.IsNullOrWhiteSpace(result[result.Count - 1])) result.RemoveAt(result.Count - 1);
            if (result.Count > 0) result.Add("");
            result.AddRange(payload);
            return result;
        }

        internal static byte[] Read(List<string> lines, string expectedToken)
        {
            Require(CustomIconImage.IsToken(expectedToken), "图标标识无效。");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool inside = false, found = false;
            int characters = 0;
            foreach (string line in lines)
            {
                string text = line.Trim();
                if (text.StartsWith("[") && text.EndsWith("]"))
                {
                    inside = text.Equals(Header, StringComparison.OrdinalIgnoreCase);
                    if (inside) { Require(!found, "图标数据节重复。"); found = true; }
                    continue;
                }
                if (!inside || text.Length == 0) continue;
                characters += text.Length;
                Require(text.Length <= ChunkSize + 16 && characters <= MaxEncodedLength + MaxParts * 16 + 512,
                    "嵌入图标数据过大。");
                int split = text.IndexOf('=');
                Require(split > 0 && values.Count < MaxParts + 7
                    && values.TryAdd(text.Substring(0, split), text.Substring(split + 1)), "图标数据键重复或无效。");
            }
            Require(found && values.GetValueOrDefault("Version") == "1" && values.GetValueOrDefault("Encoding") == "Z85",
                "嵌入图标格式或版本不受支持。");
            string compression = values.GetValueOrDefault("Compression");
            Require(compression == "None" || compression == "Brotli", "图标压缩格式不受支持。");
            int rawLength = ReadSize(values, "Bytes", 22), packedLength = ReadSize(values, "PackedBytes", 1);
            Require(compression == "Brotli" ? packedLength < rawLength : packedLength == rawLength, "图标数据长度不一致。");
            Require(values.GetValueOrDefault("SHA256") == expectedToken.Substring(1), "嵌入图标与当前标记不匹配。");
            int encodedLength = (packedLength + 3) / 4 * 5;
            int parts = (encodedLength + ChunkSize - 1) / ChunkSize;
            Require(values.GetValueOrDefault("Parts") == parts.ToString(CultureInfo.InvariantCulture)
                && values.Count == parts + 7, "图标分块数量不一致。");
            var encoded = new StringBuilder(encodedLength);
            for (int i = 0; i < parts; i++)
            {
                Require(values.TryGetValue("Data" + i.ToString("D4", CultureInfo.InvariantCulture), out string part)
                    && part.Length == Math.Min(ChunkSize, encodedLength - i * ChunkSize), "图标分块缺失或长度错误。");
                encoded.Append(part);
            }
            byte[] packed = Decode(encoded.ToString(), packedLength);
            byte[] icon = packed;
            if (compression == "Brotli")
            {
                icon = new byte[rawLength];
                using var decoder = new BrotliDecoder();
                var status = decoder.Decompress(packed, icon, out int consumed, out int written);
                Require(status == OperationStatus.Done && consumed == packed.Length && written == rawLength,
                    "图标压缩数据损坏或解压长度不一致。");
            }
            Require(CustomIconImage.Token(icon) == expectedToken, "嵌入图标校验失败。");
            CustomIconImage.ValidateIcon(icon);
            return icon;
        }

        private static int ReadSize(Dictionary<string, string> values, string key, int minimum)
        {
            Require(int.TryParse(values.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out int length)
                && length >= minimum && length <= CustomIconImage.MaxBytes, "嵌入图标长度超出限制。");
            return length;
        }

        internal static string Encode(byte[] bytes)
        {
            var result = new char[checked((bytes.Length + 3) / 4 * 5)];
            for (int i = 0, j = 0; i < bytes.Length; i += 4, j += 5)
            {
                uint value = 0;
                for (int k = 0; k < 4; k++) value = value << 8 | (i + k < bytes.Length ? bytes[i + k] : 0u);
                for (int k = 4; k >= 0; k--) { result[j + k] = Alphabet[(int)(value % 85)]; value /= 85; }
            }
            return new string(result);
        }

        internal static byte[] Decode(string text, int length)
        {
            Require(length >= 0 && length <= CustomIconImage.MaxBytes && text.Length == (length + 3) / 4 * 5,
                "Z85 数据长度错误。");
            byte[] result = new byte[(length + 3) / 4 * 4];
            for (int i = 0, j = 0; i < text.Length; i += 5, j += 4)
            {
                ulong value = 0;
                for (int k = 0; k < 5; k++)
                {
                    int digit = Alphabet.IndexOf(text[i + k]);
                    Require(digit >= 0, "Z85 字符无效。");
                    value = value * 85 + (uint)digit;
                }
                Require(value <= uint.MaxValue, "Z85 数值溢出。");
                for (int k = 3; k >= 0; k--) { result[j + k] = (byte)value; value >>= 8; }
            }
            for (int i = length; i < result.Length; i++) Require(result[i] == 0, "Z85 填充无效。");
            Array.Resize(ref result, length);
            return result;
        }

        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidDataException(message); }
    }
}

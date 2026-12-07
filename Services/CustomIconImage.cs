using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>Bounded, file-independent decoding. Never modifies a folder or the source image.</summary>
    internal static class CustomIconImage
    {
        internal const int MaxBytes = 2 * 1024 * 1024;
        internal const int MaxDimension = 1024;
        internal static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        internal static bool IsToken(string token)
        {
            if (token == null || token.Length != 65 || token[0] != 'i') return false;
            for (int i = 1; i < token.Length; i++)
                if (!(token[i] >= '0' && token[i] <= '9') && !(token[i] >= 'a' && token[i] <= 'f')) return false;
            return true;
        }

        internal static string Token(byte[] icon) => "i" + Convert.ToHexString(SHA256.HashData(icon)).ToLowerInvariant();

        internal static byte[] Load(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length == 0 || stream.Length > MaxBytes) throw Invalid("文件大小须在 2 MB 以内。");
            byte[] data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            return ConvertImage(data, Path.GetExtension(path));
        }

        internal static byte[] ConvertImage(byte[] data, string extension)
        {
            if (data == null || data.Length == 0 || data.Length > MaxBytes) throw Invalid("文件大小须在 2 MB 以内。");
            extension = extension?.ToLowerInvariant();
            try
            {
                if (extension == ".ico") { ValidateIcon(data); return (byte[])data.Clone(); }
                if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                    throw Invalid("请选择 ICO、PNG 或 JPG/JPEG 文件。");
                var dimensions = extension == ".png" ? PngDimensions(data, 0, data.Length) : JpegDimensions(data);
                CheckDimensions(dimensions.Width, dimensions.Height);
                using var input = new MemoryStream(data, writable: false);
                using var image = Image.FromStream(input, useEmbeddedColorManagement: true, validateImageData: true);
                CheckDimensions(image.Width, image.Height);
                if (image.Width != dimensions.Width || image.Height != dimensions.Height) throw Invalid("图片尺寸信息不一致。");
                if (image.PropertyIdList is int[] properties && Array.IndexOf(properties, 0x112) >= 0)
                {
                    byte[] orientationData = image.GetPropertyItem(0x112)?.Value;
                    int orientation = orientationData != null && orientationData.Length > 0 ? orientationData[0] : 1;
                    var rotations = new[] { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone,
                        RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                        RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX,
                        RotateFlipType.Rotate270FlipNone };
                    if (orientation >= 1 && orientation <= 8) image.RotateFlip(rotations[orientation]);
                }
                var frames = new List<byte[]>();
                foreach (int size in Sizes)
                {
                    using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (var graphics = Graphics.FromImage(bitmap))
                    using (var attributes = new ImageAttributes())
                    {
                        graphics.Clear(Color.Transparent);
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        attributes.SetWrapMode(WrapMode.TileFlipXY);
                        double ratio = Math.Min((double)size / image.Width, (double)size / image.Height);
                        int width = Math.Max(1, (int)Math.Round(image.Width * ratio));
                        int height = Math.Max(1, (int)Math.Round(image.Height * ratio));
                        graphics.DrawImage(image, new Rectangle((size - width) / 2, (size - height) / 2, width, height),
                            0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
                    }
                    using var png = new MemoryStream();
                    bitmap.Save(png, ImageFormat.Png);
                    frames.Add(png.ToArray());
                }
                return Pack(frames, Sizes);
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is ArgumentException || ex is ExternalException || ex is OverflowException || ex is IndexOutOfRangeException)
            { throw new InvalidDataException("图像已损坏或格式不受支持，未修改文件夹。", ex); }
        }

        internal static void ValidateIcon(byte[] data)
        {
            if (data == null || data.Length < 22 || data.Length > MaxBytes || U16(data, 0) != 0 || U16(data, 2) != 1)
                throw Invalid("ICO 文件头无效。");
            int count = U16(data, 4);
            if (count < 1 || count > 256 || 6 + count * 16 > data.Length) throw Invalid("ICO 图层数量无效。");
            for (int i = 0; i < count; i++)
            {
                int entry = 6 + i * 16;
                int width = data[entry] == 0 ? 256 : data[entry], height = data[entry + 1] == 0 ? 256 : data[entry + 1];
                long length = U32(data, entry + 8), offset = U32(data, entry + 12);
                if (width != height || length < 16 || offset < 6 + count * 16 || offset + length > data.Length)
                    throw Invalid("ICO 图层无效，须包含不超过 256 × 256 的正方形图层。");
                int start = (int)offset;
                if (data[start] == 137)
                {
                    var dim = PngDimensions(data, start, (int)length);
                    if (dim.Width != width || dim.Height != height) throw Invalid("ICO 图层尺寸与目录不一致。");
                }
                else if (U32(data, start) < 40 || U32(data, start + 4) != width || U32(data, start + 8) != height * 2)
                    throw Invalid("ICO 位图尺寸无效。");
                // Decode each frame independently before preserving the original bytes.
                byte[] frame = new byte[(int)length + 22];
                frame[2] = 1; frame[4] = 1;
                Buffer.BlockCopy(data, entry, frame, 6, 16);
                BitConverter.GetBytes(22).CopyTo(frame, 18);
                Buffer.BlockCopy(data, start, frame, 22, (int)length);
                using var stream = new MemoryStream(frame);
                using var icon = new Icon(stream);
                using var decoded = icon.ToBitmap();
                if (decoded.Width != width || decoded.Height != height) throw Invalid("ICO 图层无法解码。");
            }
        }

        private static byte[] Pack(List<byte[]> frames, int[] sizes)
        {
            using var output = new MemoryStream();
            using var writer = new BinaryWriter(output);
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)frames.Count);
            int offset = 6 + frames.Count * 16;
            for (int i = 0; i < frames.Count; i++)
            {
                writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write(frames[i].Length); writer.Write(offset); offset += frames[i].Length;
            }
            foreach (var frame in frames) writer.Write(frame);
            return output.ToArray();
        }

        private static (int Width, int Height) PngDimensions(byte[] data, int offset, int length)
        {
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            if (length < 33) throw Invalid("PNG 文件不完整。");
            for (int i = 0; i < 8; i++) if (data[offset + i] != signature[i]) throw Invalid("PNG 文件头无效。");
            if (BE32(data, offset + 8) != 13 || BE32(data, offset + 12) != 0x49484452) throw Invalid("PNG 尺寸信息无效。");
            return (checked((int)BE32(data, offset + 16)), checked((int)BE32(data, offset + 20)));
        }

        private static (int Width, int Height) JpegDimensions(byte[] data)
        {
            if (data.Length < 4 || data[0] != 0xff || data[1] != 0xd8) throw Invalid("JPEG 文件头无效。");
            int cursor = 2;
            while (cursor + 3 < data.Length)
            {
                if (data[cursor++] != 0xff) break;
                while (cursor < data.Length && data[cursor] == 0xff) cursor++;
                if (cursor + 2 >= data.Length) break;
                int marker = data[cursor++];
                if (marker == 0xda || marker == 0xd9) break;
                if (marker == 0x01 || marker >= 0xd0 && marker <= 0xd7) continue;
                int length = data[cursor] * 256 + data[cursor + 1];
                if (length < 2 || cursor + length > data.Length) break;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc)
                {
                    if (length < 8) break;
                    return (data[cursor + 5] * 256 + data[cursor + 6], data[cursor + 3] * 256 + data[cursor + 4]);
                }
                cursor += length;
            }
            throw Invalid("JPEG 尺寸信息无效。");
        }

        private static void CheckDimensions(int width, int height)
        {
            if (width < 1 || height < 1 || width > MaxDimension || height > MaxDimension)
                throw Invalid("图片宽、高均不能超过 1024 像素。");
        }
        private static int U16(byte[] data, int at) => data[at] | data[at + 1] << 8;
        private static uint U32(byte[] data, int at) => BitConverter.ToUInt32(data, at);
        private static uint BE32(byte[] data, int at) => (uint)data[at] << 24 | (uint)data[at + 1] << 16 | (uint)data[at + 2] << 8 | data[at + 3];
        private static InvalidDataException Invalid(string message) => new InvalidDataException(message);
    }
}

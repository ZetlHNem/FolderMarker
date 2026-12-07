using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FolderMarker.WinUI3.Services
{
    internal static class IconSelectionFile
    {
        internal const int MaxTargets = 4096;

        // Native ExplorerCommand serializes its entire selection once. Only consume
        // this narrowly named temporary request, never an arbitrary caller's file.
        internal static string[] Consume(string path)
        {
            string full = Path.GetFullPath(path);
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\', '/');
            string name = Path.GetFileName(full);
            if (!string.Equals(Path.GetDirectoryName(full)?.TrimEnd('\\', '/'), temp, StringComparison.OrdinalIgnoreCase)
                || name.Length < 8 || name.Length > 11 || !name.StartsWith("fmi", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("无效的文件夹选择请求。");
            for (int i = 3; i < name.Length - 4; i++) if (!Uri.IsHexDigit(name[i])) throw new InvalidDataException("无效的选择文件名。");
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("不接受链接形式的选择请求。");
            try
            {
                using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.None);
                if (stream.Length < 2 || stream.Length > 2 * 1024 * 1024 || stream.ReadByte() != 255 || stream.ReadByte() != 254)
                    throw new InvalidDataException("文件夹选择请求过大或编码无效。");
                using var reader = new StreamReader(stream, new UnicodeEncoding(false, true, true), detectEncodingFromByteOrderMarks: false);
                var result = new List<string>();
                var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    if (line.Length > 32767 || line.IndexOf('\0') >= 0 || !Path.IsPathFullyQualified(line))
                        throw new InvalidDataException("选择中含有无效路径。");
                    if (unique.Add(line)) result.Add(line);
                    if (result.Count > MaxTargets) throw new InvalidDataException("一次最多选择 4096 个文件夹。");
                }
                if (result.Count == 0) throw new InvalidDataException("没有选中文件夹。");
                return result.ToArray();
            }
            finally { File.Delete(full); }
        }
    }
}

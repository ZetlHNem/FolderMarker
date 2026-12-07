using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FolderMarker.WinUI3.Services
{
    internal static class LogFiles
    {
        internal static string Resolve(string file, string runtimeDirectory, string legacyDirectory)
        {
            string primary = Path.Combine(runtimeDirectory, file);
            if (File.Exists(primary)) return primary;
            string legacy = Path.Combine(legacyDirectory, file);
            return File.Exists(legacy) ? legacy : primary;
        }

        internal static string ReadTail(string path, int maxLines)
        {
            try
            {
                if (!File.Exists(path)) return "（暂无日志）";
                if (maxLines <= 0) return "";
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var tail = new Queue<string>();
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (tail.Count == maxLines) tail.Dequeue();
                    tail.Enqueue(line);
                }
                var text = new StringBuilder();
                foreach (string entry in tail) text.AppendLine(entry);
                return text.ToString();
            }
            catch (Exception ex) { return "读取失败：" + ex.Message; }
        }
    }
}

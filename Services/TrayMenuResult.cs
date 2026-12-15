using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FolderMarker.WinUI3.Services
{
    // The tray can outlive the launcher and its TEMP directory. Keep command
    // exchange in the application's persistent data tree, not inherited TEMP.
    internal static class TrayMenuResult
    {
        internal static string CreatePath(string dataDirectory)
        {
            string directory = Path.Combine(dataDirectory, "runtime", "tray-menu");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "result-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N") + ".txt");
        }

        // 菜单命令只带下标。必须与父进程使用同一个有序快照，不能再读变化中的清单。
        internal static void WriteFolders(string path, List<string> folders) =>
            File.WriteAllLines(path + ".folders", folders, new UTF8Encoding(false));

        internal static List<string> ReadFolders(string path) =>
            new List<string>(File.ReadAllLines(path + ".folders", new UTF8Encoding(false, true)));

        internal static void Cleanup(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            finally { File.Delete(path + ".folders"); }
        }

        internal static void Write(string path, int command)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, command.ToString(CultureInfo.InvariantCulture), new UTF8Encoding(false));
        }

        internal static int Read(string path)
        {
            string text = File.ReadAllText(path).Trim();
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int command) || command < 0)
                throw new InvalidDataException("托盘菜单未返回有效命令，请检查 ui_error.log：" + text);
            return command;
        }
    }
}

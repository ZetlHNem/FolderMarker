using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    internal static class UninstallEntry
    {
        internal const string FileName = "Uninstall.exe";

        internal static void WriteCommands(RegistryKey key, string directory)
        {
            string exe = Path.Combine(directory, FileName);
            if (!File.Exists(exe)) throw new FileNotFoundException("安装包缺少独立卸载程序。", exe);
            key.SetValue("UninstallString", "\"" + exe + "\"", RegistryValueKind.String);
            key.SetValue("QuietUninstallString", "\"" + exe + "\" --quiet", RegistryValueKind.String);
        }

        // unins*.* also matches Uninstall.exe. Only obsolete Inno files qualify.
        internal static void RemoveLegacyFiles(string directory)
        {
            foreach (string file in Directory.GetFiles(directory))
            {
                if (!Regex.IsMatch(Path.GetFileName(file), @"\Aunins[0-9]+\.(exe|dat|msg)\z", RegexOptions.IgnoreCase)) continue;
                try { File.Delete(file); } catch { }
            }
        }
    }
}

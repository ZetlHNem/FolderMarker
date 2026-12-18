using System;
using System.IO;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    // 共享目录的 desktop.ini 一直指向这个固定位置，每台电脑独立选择样式。
    private static string FolderStyleIconPath(string color) => Path.Combine(DataDirPath(), "icons", color + ".ico");

    private static bool EnsureFolderStyleIcon(string color)
    {
        if (Array.IndexOf(ValidColors, color) < 0) return false;
        string dir = Path.Combine(DataDirPath(), "icons");
        string active = Path.Combine(dir, ".folder-style-active");
        try
        {
            // 常规巡检仅检查本机标志文件，生成和切换时才获取跨进程锁。
            bool Ready(int style) => IsUsableFolderIcon(FolderStyleIconPath(color))
                && File.Exists(Io(active)) && File.ReadAllText(Io(active)).Trim() == FolderIconStylePolicy.CacheStamp(style);
            if (Ready(FolderIconStyle)) return true;
            using (PathLock(active))
            {
                int style = FolderIconStyle;
                if (Ready(style)) return true;
                Directory.CreateDirectory(Io(dir));
                string sourceDir = style == FolderIconStylePolicy.Default ? BundledIconDir()
                    : Path.Combine(dir, "folder-styles", FolderIconStylePolicy.AssetDirectoryName(style));
                // 先准备全部源文件，任一生成失败都不替换当前样式。
                foreach (string name in ValidColors)
                {
                    string source = Path.Combine(sourceDir, name + ".ico");
                    if (IsUsableFolderIcon(source)) continue;
                    if (style == FolderIconStylePolicy.Default) return false;
                    Directory.CreateDirectory(Io(sourceDir));
                    string temp = source + ".new";
                    try
                    {
                        if (!BuildFolderStyleIcon(style, name, temp) || !IsUsableFolderIcon(temp)) return false;
                        File.Move(Io(temp), Io(source), true);
                    }
                    finally { if (File.Exists(Io(temp))) File.Delete(Io(temp)); }
                }
                // 中途中断时不保留过期的完成标志，下次会重试。避免 Explorer 读到半个 ICO。
                File.Delete(Io(active));
                foreach (string name in ValidColors)
                {
                    string target = Io(FolderStyleIconPath(name));
                    string temp = Io(target + ".new");
                    try
                    {
                        File.Copy(Io(Path.Combine(sourceDir, name + ".ico")), temp, true);
                        // 与合成图标一样，允许 Explorer 继续持有旧版本的映射。
                        if (File.Exists(target)) File.Replace(temp, target, null);
                        else File.Move(temp, target);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                File.WriteAllText(Io(active), FolderIconStylePolicy.CacheStamp(style));
                return true;
            }
        }
        catch (Exception ex) { TryLog(ex); return false; }
    }
}

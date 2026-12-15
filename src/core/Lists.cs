using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// 清单层：marked.txt（标记清单）与 roots.txt（共享盘根）的读写维护。
// 从 FolderMarker.cs 拆出来 —— 只处理「哪些文件夹被标记/被配置」这份持久状态。

internal static partial class Program
{

    /// <summary>标记清单：%LOCALAPPDATA%\FolderMarker\marked.txt，一行一个文件夹</summary>
    private static string MarkedListPath()
    {
        return Path.Combine(DataDir(), "marked.txt");
    }

    /// <summary>
    /// 配置过的共享盘根目录。另一台电脑 import 一次就记下来，
    /// 守护进程定期扫它，A 电脑上新标的文件夹同步过来后 B 会自动跟上。
    /// </summary>
    private static string RootsListPath()
    {
        return Path.Combine(DataDir(), "roots.txt");
    }

    // 文件不存在才是空清单。权限、占用和解码失败都必须中止写回及孤儿回收。
    private static List<string> ReadPaths(string file)
    {
        var list = new List<string>();
        try
        {
            foreach (string line in File.ReadAllLines(Io(file), new UTF8Encoding(false, true)))
                if (!string.IsNullOrWhiteSpace(line)) list.Add(line.Trim());
        }
        catch (FileNotFoundException) { }
        return list;
    }

    internal static List<string> ReadMarked() => ReadPaths(MarkedListPath());
    internal static List<string> ReadRoots() => ReadPaths(RootsListPath());

    // 同目录临时文件替换；读改写由同一把跨进程锁保护，失败时旧清单保持完整。
    private static bool ChangePath(string file, string folder, bool add)
    {
        using (PathLock(file))
        {
            var paths = ReadPaths(file);
            if (add)
            {
                if (paths.Exists(p => SamePath(p, folder))) return false;
                paths.Add(folder);
            }
            else if (paths.RemoveAll(p => SamePath(p, folder)) == 0) return false;

            if (paths.Count == 0) File.Delete(Io(file));
            else
            {
                string temp = Io(file + "." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllLines(temp, paths, new UTF8Encoding(false));
                    File.Move(temp, Io(file), overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            return true;
        }
    }

    private static bool AddMarked(string folder) => ChangePath(MarkedListPath(), folder, true);
    private static bool RemoveMarked(string folder) => ChangePath(MarkedListPath(), folder, false);
    internal static void AddRoot(string root) => ChangePath(RootsListPath(), root, true);
    internal static void RemoveRoot(string root) => ChangePath(RootsListPath(), root, false);

    private static bool SamePath(string a, string b)
    {
        try
        {
            string x = Path.GetFullPath(Plain(a)).TrimEnd('\\');
            string y = Path.GetFullPath(Plain(b)).TrimEnd('\\');
            return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

}

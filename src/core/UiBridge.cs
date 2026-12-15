// 3.0 的 UI 层（WinUI 3）不直接引用核心引擎的私有方法，但又需要几个「按路径清缓存」的能力。
// 这里用 partial Program 开一层 internal 门面，只暴露必要动作，避免把整片私有实现改成 public。
internal static partial class Program
{
    // 探测失败和目录不存在必须区分；AccessDenied、掉盘等保留清单及缓存。
    internal static bool UiConfirmedMissing(string folder)
    {
        if (!System.IO.Path.IsPathFullyQualified(folder)) return false;
        try { System.IO.File.GetAttributes(Io(folder)); return false; }
        catch (System.IO.FileNotFoundException) { }
        catch (System.IO.DirectoryNotFoundException) { }
        catch { return false; }
        return System.IO.Directory.Exists(System.IO.Path.GetPathRoot(folder));
    }

    internal static bool UiRemoveDeadEntry(string folder)
    {
        // 清单确认框等待期间，目录可能已恢复或被重新标记。与 set/clear 同锁再检查。
        using (PathLock(System.IO.Path.Combine(Io(folder), "desktop.ini")))
        {
            if (!UiConfirmedMissing(folder) || !RemoveMarked(folder)) return false;
            DeleteCacheIcons(folder);
            return true;
        }
    }

    /// <summary>把 \\?\ 前缀去掉，给资源管理器/界面显示用。</summary>
    internal static string UiPlain(string path)
    {
        return Plain(path);
    }
}

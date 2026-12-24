#if FM_WINUI3
using System;
using System.Runtime.InteropServices;
using System.Threading;

internal enum LaunchMode { Open, Boot, Tray, Watch, Page }

/// <summary>单实例属于整个常驻应用，而不是可随时关闭、重建的管理窗口。</summary>
internal static class ManagerInstance
{
    private const string MutexName = @"Local\FolderMarkerResidentV3";
    internal const string HostClass = "FolderMarkerResidentHost3";
    internal static readonly int ActivateMessage = RegisterWindowMessageW("FolderMarker.Resident.Activate.v3");
    private static readonly string[] Pages = { "general", "marks", "notes", "daemon", "roots", "log", "appearance", "settings", "about" };
    internal static int PageId(string tag) => 1 + Array.FindIndex(Pages, x => x.Equals(tag, StringComparison.OrdinalIgnoreCase));
    internal static string PageName(int id) => id > 0 && id <= Pages.Length ? Pages[id - 1] : null;

    // 只传枚举和整数，不传指针、文件名或任意引擎命令。首实例还在加载 XAML 时等待宿主就绪。
    internal static int Run(LaunchMode mode, int value, Func<int> launch)
    {
        using var mutex = new Mutex(false, MutexName);
        long deadline = Environment.TickCount64 + 8000;
        do
        {
            bool owner;
            try { owner = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owner = true; }
            if (owner)
            {
                try { return launch(); }
                finally { mutex.ReleaseMutex(); }
            }

            IntPtr host = FindWindowW(HostClass, HostClass);
            if (host != IntPtr.Zero && ActivateMessage != 0)
            {
                GetWindowThreadProcessId(host, out uint pid);
                if (pid != 0) AllowSetForegroundWindow(pid);
                if (PostMessageW(host, ActivateMessage, (IntPtr)mode, (IntPtr)value)) return 0;
            }
            Thread.Sleep(30);
        } while (Environment.TickCount64 < deadline);
        throw new TimeoutException("常驻应用未能接收启动请求。");
    }

    internal static void Restore(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
        SetForegroundWindow(window);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindowW(string className, string title);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PostMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int cmd);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
}
#endif

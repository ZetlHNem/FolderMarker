#if FM_WINUI3
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

/// <summary>
/// 管理台单实例控制。
///
/// 之前托盘每点一次「打开管理」就 Process.Start 一个自身 exe，而管理台没有任何
/// 互斥体，于是能开出任意多个主窗口（每个都是独立进程、各自读写同一份配置）。
/// 这里用会话级命名互斥体保证只有一个管理台：
///   · 第一个实例拿到互斥体，正常开窗；
///   · 后来的实例拿不到，就把已有窗口叫到前台（还原最小化 + 置顶），然后直接退出。
/// 注意只覆盖「管理台」：安装/卸载/取色/托盘/守护 各有各的入口，不受影响。
/// </summary>
internal static class ManagerInstance
{
    private const string MutexName = @"Local\FolderMarkerManagerV3";
    private static Mutex _mutex;
    internal static readonly uint ShowGeneralMessage = RegisterWindowMessageW("FolderMarker.Manager.ShowGeneral.v3");

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// 管理台是否已经在运行。只探测不占用：互斥体是进程级的，
    /// 进程退出就消失，所以「能打开」= 有实例持有。
    /// </summary>
    public static bool IsRunning()
    {
        try
        {
            using (Mutex existing = Mutex.OpenExisting(MutexName)) { return true; }
        }
        catch { return false; }
    }

    public static bool TryAcquire()
    {
        try
        {
            bool created;
            _mutex = new Mutex(true, MutexName, out created);
            if (created) { return true; }
            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        catch
        {
            // 互斥体本身出问题（权限/句柄）时不阻塞用户开窗
            return true;
        }
    }

    /// <summary>把已经存在的管理台窗口叫到前台。找不到就什么也不做。</summary>
    public static void ActivateExisting(bool showGeneral = false)
    {
        try
        {
            List<IntPtr> found = new List<IntPtr>();
            EnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (!IsWindowVisible(h)) { return true; }
                int len = GetWindowTextLengthW(h);
                if (len <= 0) { return true; }
                char[] buf = new char[len + 1];
                GetWindowTextW(h, buf, buf.Length);
                string title = new string(buf).TrimEnd('\0');
                // 主窗口标题固定是「文件夹标记」；托盘宿主/安装窗用的是别的标题
                if (title != "文件夹标记") { return true; }
                char[] cls = new char[128];
                GetClassNameW(h, cls, cls.Length);
                string clsName = new string(cls).TrimEnd('\0');
                if (clsName == "WinUIDesktopWin32WindowClass") { found.Add(h); }
                return true;
            }, IntPtr.Zero);

            IntPtr target = found.Count > 0 ? found[found.Count - 1] : IntPtr.Zero;
            if (target == IntPtr.Zero) { return; }

            if (IsIconic(target)) { ShowWindow(target, SW_RESTORE); }
            ShowWindow(target, SW_SHOW);
            if (showGeneral && ShowGeneralMessage != 0)
                PostMessageW(target, ShowGeneralMessage, IntPtr.Zero, IntPtr.Zero);

            // 新进程默认没有前台权限，AttachThreadInput 借一下当前前台线程
            IntPtr fg = GetForegroundWindow();
            uint fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero);
            uint myThread = GetCurrentThreadId();
            bool attached = false;
            if (fgThread != 0 && fgThread != myThread)
            {
                attached = AttachThreadInput(myThread, fgThread, true);
            }
            BringWindowToTop(target);
            SetForegroundWindow(target);
            SetActiveWindow(target);
            if (attached) { AttachThreadInput(myThread, fgThread, false); }
        }
        catch { }
    }

    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, char[] text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, char[] cls, int maxCount);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
}
#endif

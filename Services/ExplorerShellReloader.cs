using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// ExplorerShellReloader —— 独立进程，负责重启 Explorer 并恢复窗口。
    ///
    /// 为什么独立进程：安装向导进程里同步杀 explorer 会卡死（实测 CPU 归零、
    /// 78 线程 UserRequest 等待，144 秒不动）。原因是 explorer 被杀时会影响
    /// 从它启动的进程树，且 Shell COM 在外壳未就绪时挂起。
    ///
    /// 用法：FolderMarker.exe shell-reload &lt;窗口列表文件&gt;
    /// 由安装器在末尾启动，延迟数秒后执行，与安装向导完全解耦。
    /// </summary>
    internal static class ExplorerShellReloader
    {
        /// <summary>命令行入口：shell-reload</summary>
        public static int Run(string[] args)
        {
            // 等安装向导完全退出
            Thread.Sleep(4000);

            // 必须在杀 Explorer 之前记录窗口 —— 杀了就没了。
            List<string> folders = CaptureOpenFolders();

            // 记下用户当时正在用的窗口：Explorer 重启后要把前台还给这个窗口，
            // 否则恢复出的文件夹窗口会抢在前台，打断用户正在做的事。
            IntPtr prevForeground = GetForegroundWindow();

            try
            {
                KillExplorer();
                Thread.Sleep(2500);
                StartExplorer();
                // 外壳重启后网络驱动器要重新连接，给足时间再恢复窗口。
                Thread.Sleep(4500);

                // 外壳稳定后恢复窗口，并把前台还给原来的窗口
                RestoreFolders(folders, prevForeground);
                return 0;
            }
            catch { return 2; }
        }

        /// <summary>用 Shell.Application COM 枚举当前文件夹窗口（独立进程里调用，安全）</summary>
        private static List<string> CaptureOpenFolders()
        {
            var result = new List<string>();
            object shell = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) { return result; }
                shell = Activator.CreateInstance(t);
                object windows = shell.GetType().InvokeMember("Windows",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
                if (windows == null) { return result; }
                int count = (int)windows.GetType().InvokeMember("Count",
                    System.Reflection.BindingFlags.GetProperty, null, windows, null);
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        object w = windows.GetType().InvokeMember("Item",
                            System.Reflection.BindingFlags.InvokeMethod, null, windows,
                            new object[] { i });
                        if (w == null) { continue; }
                        string path = ReadFolderPath(w);
                        if (string.IsNullOrEmpty(path)) { continue; }
                        if (path.StartsWith("::", StringComparison.Ordinal)) { continue; }
                        if (!Directory.Exists(path)) { continue; }
                        if (!result.Contains(path)) { result.Add(path); }
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
            return result;
        }

        private static string ReadFolderPath(object window)
        {
            try
            {
                object doc = window.GetType().InvokeMember("Document",
                    System.Reflection.BindingFlags.GetProperty, null, window, null);
                if (doc == null) { return null; }
                object folder = doc.GetType().InvokeMember("Folder",
                    System.Reflection.BindingFlags.GetProperty, null, doc, null);
                if (folder == null) { return null; }
                object self = folder.GetType().InvokeMember("Self",
                    System.Reflection.BindingFlags.GetProperty, null, folder, null);
                if (self == null) { return null; }
                return self.GetType().InvokeMember("Path",
                    System.Reflection.BindingFlags.GetProperty, null, self, null) as string;
            }
            catch { return null; }
        }

        private static void RestoreFolders(List<string> folders, IntPtr prevForeground)
        {
            if (folders == null || folders.Count == 0) { return; }

            // 网络驱动器（Z: 等）在 Explorer 重启后要重新连接，头几秒常不可用。
            // 分三轮恢复：每轮只打开本轮可访问的路径，失败的留到下一轮。
            var pending = new List<string>(folders);
            for (int round = 0; round < 3 && pending.Count > 0; round++)
            {
                if (round > 0) { Thread.Sleep(2000); }

                var stillMissing = new List<string>();
                object shell = null;
                try
                {
                    Type t = Type.GetTypeFromProgID("Shell.Application");
                    if (t == null) { return; }
                    shell = Activator.CreateInstance(t);
                    foreach (string path in pending)
                    {
                        try
                        {
                            if (!Directory.Exists(path)) { stillMissing.Add(path); continue; }
                            // SW_SHOWNOACTIVATE 对 explorer 打开文件夹**不起作用**（实测每次都
                            // 抢到前台），Windows 也没有「打开文件夹但不激活」的 API。
                            // 唯一办法：打开后每 5ms 盯一次前台，一被抢立刻抢回，
                            // 把可见闪烁压到最短（实测 60-150ms）。
                            shell.GetType().InvokeMember("ShellExecute",
                                System.Reflection.BindingFlags.InvokeMethod, null, shell,
                                new object[] { path, "open", "", "", 4 });

                            bool stolen = false;
                            for (int i = 0; i < 120; i++)
                            {
                                Thread.Sleep(5);
                                if (prevForeground != IntPtr.Zero && IsWindow(prevForeground)
                                    && GetForegroundWindow() != prevForeground)
                                {
                                    stolen = true;
                                    ForceOnce(prevForeground);
                                }
                                else if (stolen) { break; }
                                // 没被抢过就最多盯 350ms，别把恢复拖太长
                                if (!stolen && i >= 70) { break; }
                            }
                        }
                        catch { stillMissing.Add(path); }
                    }
                }
                catch { }
                finally
                {
                    if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
                }
                pending = stillMissing;
            }

            // 收尾：最后一个窗口弹出后总会自己留在前台（前面几次实测都是这样），
            // 这里多给几轮把它推回去。
            if (prevForeground != IntPtr.Zero && IsWindow(prevForeground))
            {
                Thread.Sleep(500);
                ClaimBackForeground(prevForeground, 10);
                Thread.Sleep(300);
                ClaimBackForeground(prevForeground, 6);
            }
        }

        // ---------- 前台还原 ----------

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        private const int SW_RESTORE = 9;
        private static readonly IntPtr HWND_TOPMOST = (IntPtr)(-1);
        private static readonly IntPtr HWND_NOTOPMOST = (IntPtr)(-2);
        private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_SHOWWINDOW = 0x0040;

        /// <summary>强一次：把一个窗口拉到前台（挂当前前台线程 + TOPMOST 技巧绕过前台锁）</summary>
        private static bool ForceOnce(IntPtr target)
        {
            if (target == IntPtr.Zero || !IsWindow(target)) { return false; }
            try { if (IsIconic(target)) { ShowWindow(target, SW_RESTORE); } } catch { }

            IntPtr fg = GetForegroundWindow();
            uint fgPid;
            uint fgThread = GetWindowThreadProcessId(fg, out fgPid);
            uint me = GetCurrentThreadId();
            bool attached = false;
            try
            {
                if (fgThread != 0 && fgThread != me)
                {
                    attached = AttachThreadInput(me, fgThread, true);
                }
                // TOPMOST → NOTOPMOST 这一对是绕过 SetForegroundWindow 前台锁的经典做法：
                // 只调用 SetForegroundWindow 时，后台进程经常被系统直接拒绝。
                SetWindowPos(target, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                SetWindowPos(target, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                SetForegroundWindow(target);
                SetActiveWindow(target);
                BringWindowToTop(target);
            }
            finally
            {
                if (attached) { try { AttachThreadInput(me, fgThread, false); } catch { } }
            }
            return GetForegroundWindow() == target;
        }

        /// <summary>
        /// 把前台还给指定窗口，带重试。
        /// 目标窗口已经被关掉（原来前台就是被重启的 Explorer 窗口）时直接放弃。
        /// </summary>
        private static bool ClaimBackForeground(IntPtr target, int retries)
        {
            if (target == IntPtr.Zero || !IsWindow(target)) { return false; }
            for (int i = 0; i < retries; i++)
            {
                if (GetForegroundWindow() == target) { return true; }
                ForceOnce(target);
                Thread.Sleep(80);
            }
            return GetForegroundWindow() == target;
        }

        private static void KillExplorer()
        {
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                try { p.Kill(); } catch { }
            }
        }

        private static void StartExplorer()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = true
                });
            }
            catch { }
        }
    }
}

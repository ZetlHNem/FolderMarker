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

            try
            {
                KillExplorer();
                Thread.Sleep(2500);
                StartExplorer();
                // 外壳重启后网络驱动器要重新连接，给足时间再恢复窗口。
                Thread.Sleep(4500);

                // 外壳稳定后恢复窗口（show=4 不抢焦点）
                RestoreFolders(folders);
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

        private static void RestoreFolders(List<string> folders)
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
                            shell.GetType().InvokeMember("ShellExecute",
                                System.Reflection.BindingFlags.InvokeMethod, null, shell,
                                new object[] { path, "open", "", "", 4 });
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

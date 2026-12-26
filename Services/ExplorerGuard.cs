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
    /// 安装时 FolderMarker.Shell.dll 会被 explorer.exe 加载（COM 扩展），
    /// 复制新文件前必须让 Explorer 释放它。
    ///
    /// 顺序：
    ///   1. 先注销菜单扩展包（Remove-AppxPackage），Explorer 会主动卸载 DLL；
    ///   2. 还被占用就记录用户打开的文件夹窗口 → 重启 Explorer → 恢复窗口。
    ///
    /// 第 2 步会短暂打断桌面（任务栏消失几秒），所以只在第 1 步无效时用。
    /// </summary>
    internal static class ExplorerGuard
    {
        private const string PackageName = "FolderMarkerShell";

        // 本次安装是否注销过菜单扩展包。注销过的必须在注册回来后重启 Explorer，
        // 否则新版 COM 扩展不会加载；全新安装没注销过则不必打断桌面。
        private static bool _unregisteredThisRun;

        // 如果旧 DLL 在注销包后仍被 COM 代理进程占用，安装会先让独立 helper
        // 记录窗口并停掉 Explorer，然后在文件复制和重新注册期间保持 Explorer 退出。
        // 安装结束时再通知 helper 启动 Explorer，一次重启同时完成释放和加载新版。
        private static string _installHandoffDir;

        internal static bool UnregisteredThisRun => _unregisteredThisRun;

        /// <summary>
        /// 安装末尾调用：完成 Explorer 释放交接，或者在普通情况下重启一次 Explorer。
        /// 重启前记录窗口，重启后静默恢复（不抢焦点、不膨胀进程）。
        /// </summary>
        public static void ReloadExplorerIfNeeded()
        {
            string handoff = _installHandoffDir;
            if (!string.IsNullOrEmpty(handoff))
            {
                _installHandoffDir = null;
                _unregisteredThisRun = false;
                try
                {
                    File.WriteAllText(Path.Combine(handoff, "continue.flag"), "1");
                }
                catch { }
                return;
            }

            if (!_unregisteredThisRun) { return; }
            _unregisteredThisRun = false;

            // 不在安装进程里同步重启 Explorer —— 实测会卡死（explorer 被杀时
            // 影响从它启动的进程树，Shell COM 在外壳未就绪时挂起）。
            // 改为：启动独立 helper 进程，由它在 Explorer 稳定后自己枚举窗口并恢复。
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("shell-reload");
                Process.Start(psi);
            }
            catch { }
        }

        /// <summary>
        /// 确保 FolderMarker.Shell.dll 可以被覆盖。
        /// 返回 true 表示已放行（不需要或已处理）；false 表示用户取消。
        /// </summary>
        public static bool ReleaseShellExtension(
            string targetDll,
            IProgress<InstallProgress> progress,
            Action<string, string, double> report)
        {
            _unregisteredThisRun = false;
            // ---- 第 1 步：注销菜单扩展包 ----
            report("正在释放菜单扩展…", "注销菜单扩展包", 2);
            bool unregistered = TryUnregisterPackage();
            if (unregistered && CanWrite(targetDll))
            {
                report("正在释放菜单扩展…", "已释放", 3);
                return true;
            }
            if (unregistered)
            {
                // 包已注销但 DLL 仍被占用：Explorer 可能还没卸载完，等一下再试。
                for (int i = 0; i < 10; i++)
                {
                    Thread.Sleep(300);
                    if (CanWrite(targetDll))
                    {
                        report("正在释放菜单扩展…", "已释放", 3);
                        return true;
                    }
                }
            }

            // ---- 第 2 步 ----
            // 注销包后仍被占用时，不能直接进入复制阶段：旧实现会在这里
            // 放行，随后 PayloadCopy 在复制 Shell DLL 时失败并回滚。
            // 让独立 helper 先停掉 Explorer，并在安装完成前保持外壳退出，
            // 这样既能释放 DLL，也只需要一次 Explorer 重启。
            if (!CanWrite(targetDll))
            {
                report("正在释放菜单扩展…", "重启资源管理器以释放占用", 3);
                StartInstallHandoff(targetDll);
                report("正在释放菜单扩展…", "已释放", 3);
            }
            else
            {
                report("正在释放菜单扩展…", unregistered ? "等待文件释放" : "未能注销，将尝试复制", 3);
            }
            return true;
        }

        /// <summary>
        /// 让独立 shell-reload helper 记录并关闭 Explorer，直到安装末尾再恢复。
        /// 这样不会在安装进程中直接杀 Explorer，也不会让文件复制和 Shell 重启并行。
        /// </summary>
        private static void StartInstallHandoff(string targetDll)
        {
            string dir = Path.Combine(Path.GetTempPath(), "FM-ShellHandoff-" + Guid.NewGuid().ToString("N"));
            string released = Path.Combine(dir, "released.flag");
            string releaseFailed = Path.Combine(dir, "release-failed.flag");
            Directory.CreateDirectory(dir);

            try
            {
                string exe = Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    throw new IOException("找不到安装程序，无法释放资源管理器扩展。");

                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("shell-reload");
                psi.ArgumentList.Add("--install-handoff");
                psi.ArgumentList.Add(dir);
                psi.ArgumentList.Add(targetDll);
                using var helper = Process.Start(psi);
                if (helper == null)
                    throw new IOException("无法启动资源管理器释放程序。");

                DateTime deadline = DateTime.UtcNow.AddSeconds(30);
                while (DateTime.UtcNow < deadline)
                {
                    if (File.Exists(released))
                    {
                        // released.flag 由 helper 在确认 DLL 可独占写入后才创建。
                        for (int i = 0; i < 30; i++)
                        {
                            if (CanWrite(targetDll))
                            {
                                _installHandoffDir = dir;
                                return;
                            }
                            Thread.Sleep(100);
                        }
                    }
                    if (File.Exists(releaseFailed) || helper.HasExited) break;
                    Thread.Sleep(100);
                }

                try { File.WriteAllText(Path.Combine(dir, "continue.flag"), "1"); } catch { }
                throw new IOException("菜单扩展仍被其他程序占用，无法覆盖安装。请关闭正在读取文件夹信息的程序后重试。");
            }
            catch
            {
                try { File.WriteAllText(Path.Combine(dir, "continue.flag"), "1"); } catch { }
                // helper 自己在恢复 Explorer 后清理交接目录；这里不能抢先删除，
                // 否则它可能看不到 continue.flag 而等待到超时。
                throw;
            }
        }

        /// <summary>注销菜单扩展包，让 Explorer 主动卸载 COM DLL</summary>
        private static bool TryUnregisterPackage()
        {
            try
            {
                string ps = Path.Combine(Environment.SystemDirectory,
                    "WindowsPowerShell", "v1.0", "powershell.exe");
                if (!File.Exists(ps)) { ps = "powershell.exe"; }

                // 包不存在时也算成功：没有扩展就没有占用。
                // 输出 UNREGISTERED 标记，只有真的注销了包才置位；
                // 包本来就不存在（全新安装）不重启 Explorer。
                string script =
                    "$p = Get-AppxPackage -Name '" + PackageName + "' -ErrorAction SilentlyContinue; " +
                    "if ($p) { $p | Remove-AppxPackage -ErrorAction Stop; Write-Output 'UNREGISTERED' }";

                var psi = new ProcessStartInfo(ps,
                    "-NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) { return false; }
                    // 先异步读再 WaitForExit，避免输出缓冲写满导致死锁。
                    System.Threading.Tasks.Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(60000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    string output = null;
                    try { output = outTask.Result; } catch { }
                    if (p.ExitCode == 0 && output != null &&
                        output.IndexOf("UNREGISTERED", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _unregisteredThisRun = true;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>探测文件是否可写（能以独占写方式打开即未被占用）</summary>
        private static bool CanWrite(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { return true; }
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 记录当前打开的文件夹窗口路径，重启 Explorer 后用来恢复。
        /// 通过 Shell.Application COM 枚举，只取文件系统文件夹。
        /// </summary>
        private static List<string> CaptureOpenFolders()
        {
            var result = new List<string>();
            object shell = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) { return result; }
                shell = Activator.CreateInstance(t);

                // Windows 是方法，不是属性：按属性取会抛 DISP_E_MEMBERNOTFOUND。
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

                        // 真实文件夹路径要读 Document.Folder.Self.Path。
                        // FullName 给的是宿主进程路径（explorer.exe），照它恢复会
                        // 把所有窗口都还原成 C:\Windows。
                        string path = ReadFolderPath(w);
                        if (string.IsNullOrEmpty(path)) { continue; }
                        // 特殊路径（::{GUID}，控制面板等）不是文件系统目录，跳过。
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
                if (shell != null)
                {
                    try { Marshal.FinalReleaseComObject(shell); } catch { }
                }
            }
            return result;
        }

        /// <summary>读窗口的 Document.Folder.Self.Path，任一层取不到都返回 null</summary>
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

        /// <summary>结束并重新拉起 explorer.exe</summary>
        private static bool RestartExplorer()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    try
                    {
                        // 只结束桌面外壳（父进程为空的那个）；带窗口的普通资源管理器
                        // 会被 Shell 一起拉回来，不需单独处理。
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch { }
                }
                Thread.Sleep(1500);

                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = true
                });

                // 等桌面和任务栏回来
                for (int i = 0; i < 30; i++)
                {
                    Thread.Sleep(400);
                    if (Process.GetProcessesByName("explorer").Length > 0) { break; }
                }
                Thread.Sleep(1200);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// 后台静默一次性恢复文件夹窗口。
        /// 复用同一个 Shell.Application COM 实例调 ShellExecute，
        /// 所有窗口由 Explorer 外壳统一接管 —— 不新起 explorer.exe 进程，
        /// 不逐个 Process.Start，无错峰延迟，全程无额外界面。
        /// </summary>
        private static void RestoreFolders(List<string> folders)
        {
            if (folders == null || folders.Count == 0) { return; }
            object shell = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) { return; }
                shell = Activator.CreateInstance(t);

                foreach (string path in folders)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) { continue; }
                        // ShellExecute(bstrFile, verb, params, dir, show)
                        // show=4 (SW_SHOWNOACTIVATE)：显示窗口但不激活、不抢焦点，
                        // 恢复过程全程在后台完成，用户当前操作不被打断。
                        // 用 SW_SHOWNORMAL(1) 会让每个恢复的窗口跳到前台抢焦点。
                        shell.GetType().InvokeMember("ShellExecute",
                            System.Reflection.BindingFlags.InvokeMethod, null, shell,
                            new object[] { path, "open", "", "", 4 });
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                if (shell != null)
                {
                    try { Marshal.FinalReleaseComObject(shell); } catch { }
                }
            }
        }
    }
}

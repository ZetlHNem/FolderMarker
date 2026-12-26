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
    /// 在安装或卸载菜单扩展后，独立重启 Explorer 并静默恢复已经打开的文件夹窗口。
    /// 恢复过程不把 Explorer 设为前台；若 Windows 误激活 Explorer，
    /// 只在当前前台仍属于 Explorer 时恢复原来的前台窗口。
    /// </summary>
    internal static class ExplorerShellReloader
    {
        private const int ShellReadyTimeoutMs = 15000;
        private const int FolderReadyTimeoutMs = 8000;
        private const int RestoreRounds = 3;

        /// <summary>命令行入口：shell-reload</summary>
        public static int Run(string[] args)
        {
            if (args != null && args.Length >= 3 &&
                args[1].Equals("--install-handoff", StringComparison.OrdinalIgnoreCase))
            {
                string targetDll = args.Length >= 4 ? args[3] : null;
                return RunInstallHandoff(args[2], targetDll);
            }

            // 安装窗口需要先退出，避免它和 Explorer 的 COM 外壳交接同时进行。
            Thread.Sleep(4000);
            List<FolderWindowSnapshot> folders = CaptureOpenFolders(includeHidden: false);
            IntPtr originalForeground = GetTopLevelWindow(GetForegroundWindow());

            bool stopped = false;
            try
            {
                stopped = StopExplorer(requireNoExplorer: true);
                if (!stopped) { return 2; }
                if (!StartExplorerHidden()) { return 2; }
                RestoreForegroundIfExplorer(originalForeground);
                WaitForExplorerShellReady();
                RestoreForegroundIfExplorer(originalForeground);
                RestoreFolders(folders, originalForeground);
                return 0;
            }
            catch
            {
                // 即使恢复失败，也不能把用户留在没有桌面的状态。
                if (stopped && Process.GetProcessesByName("explorer").Length == 0)
                {
                    try { StartExplorerHidden(); RestoreForegroundIfExplorer(originalForeground); } catch { }
                }
                return 2;
            }
        }

        /// <summary>
        /// 安装专用的两阶段交接：先保存窗口并停掉 Explorer，确认目标 DLL 已经真的
        /// 可以独占写入后再通知安装器复制。安装结束后由 continue.flag 放行恢复。
        /// </summary>
        private static int RunInstallHandoff(string handoffDir, string targetDll)
        {
            if (string.IsNullOrWhiteSpace(handoffDir)) { return 2; }

            string released = Path.Combine(handoffDir, "released.flag");
            string releaseFailed = Path.Combine(handoffDir, "release-failed.flag");
            string continueFlag = Path.Combine(handoffDir, "continue.flag");
            List<FolderWindowSnapshot> folders = new List<FolderWindowSnapshot>();
            IntPtr originalForeground = IntPtr.Zero;
            bool explorerStopped = false;
            bool explorerStarted = false;

            try
            {
                Directory.CreateDirectory(handoffDir);

                // 给安装窗口一点时间完成启动，避免交接时正好卡在启动阶段。
                Thread.Sleep(700);
                folders = CaptureOpenFolders(includeHidden: false);
                originalForeground = GetTopLevelWindow(GetForegroundWindow());

                explorerStopped = StopExplorer(requireNoExplorer: true);
                if (!explorerStopped)
                {
                    File.WriteAllText(releaseFailed, "Explorer 未能完全退出");
                    return 2;
                }

                // 释放标记必须代表“DLL 可写”，不能只代表 Explorer 进程已经退出。
                bool available = WaitForFileAvailable(targetDll, 12000);
                File.WriteAllText(available ? released : releaseFailed,
                    available ? "1" : "目标 DLL 仍被其他进程占用");

                DateTime deadline = DateTime.UtcNow.AddMinutes(3);
                while (!File.Exists(continueFlag) && DateTime.UtcNow < deadline)
                    Thread.Sleep(100);

                explorerStarted = StartExplorerHidden();
                RestoreForegroundIfExplorer(originalForeground);
                WaitForExplorerShellReady();
                RestoreForegroundIfExplorer(originalForeground);
                if (explorerStarted) { RestoreFolders(folders, originalForeground); }
                return available && explorerStarted ? 0 : 2;
            }
            catch
            {
                try { File.WriteAllText(releaseFailed, "交接助手异常退出"); } catch { }
                return 2;
            }
            finally
            {
                // 安装器异常退出、被取消或超时时，仍然恢复桌面和原窗口。
                if (explorerStopped && !explorerStarted && Process.GetProcessesByName("explorer").Length == 0)
                {
                    try
                    {
                        explorerStarted = StartExplorerHidden();
                        WaitForExplorerShellReady();
                        if (explorerStarted) { RestoreFolders(folders, originalForeground); }
                    }
                    catch { }
                }
                try { Directory.Delete(handoffDir, true); } catch { }
            }
        }

        private static bool WaitForFileAvailable(string path, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { return true; }
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (CanWrite(path)) { return true; }
                Thread.Sleep(100);
            }
            return CanWrite(path);
        }

        private static bool CanWrite(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { return true; }
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// 用 Shell.Application 枚举当前文件夹窗口，并保存 HWND、正常矩形和窗口状态。
        /// includeHidden 只用于等待刚刚以后台方式创建的窗口。
        /// </summary>
        private static List<FolderWindowSnapshot> CaptureOpenFolders(bool includeHidden)
        {
            var result = new List<FolderWindowSnapshot>();
            object shell = null;
            object windows = null;
            try
            {
                Type type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) { return result; }
                shell = Activator.CreateInstance(type);
                windows = shell.GetType().InvokeMember("Windows",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
                if (windows == null) { return result; }

                int count = Convert.ToInt32(windows.GetType().InvokeMember("Count",
                    System.Reflection.BindingFlags.GetProperty, null, windows, null));
                for (int i = 0; i < count; i++)
                {
                    object window = null;
                    try
                    {
                        window = windows.GetType().InvokeMember("Item",
                            System.Reflection.BindingFlags.InvokeMethod, null, windows,
                            new object[] { i });
                        if (window == null) { continue; }

                        string path = ReadFolderPath(window);
                        IntPtr hwnd = ReadWindowHandle(window);
                        if (string.IsNullOrWhiteSpace(path) || hwnd == IntPtr.Zero) { continue; }
                        if (path.StartsWith("::", StringComparison.Ordinal)) { continue; }
                        if (!Directory.Exists(path) || !IsWindow(hwnd)) { continue; }
                        if (!includeHidden && !IsWindowVisible(hwnd)) { continue; }

                        result.Add(CaptureWindowSnapshot(hwnd, path));
                    }
                    catch { }
                    finally { ReleaseCom(window); }
                }
            }
            catch { }
            finally
            {
                ReleaseCom(windows);
                ReleaseCom(shell);
            }
            return result;
        }

        private static FolderWindowSnapshot CaptureWindowSnapshot(IntPtr hwnd, string path)
        {
            var placement = new WINDOWPLACEMENT
            {
                length = Marshal.SizeOf<WINDOWPLACEMENT>()
            };
            bool gotPlacement = GetWindowPlacement(hwnd, ref placement);

            RECT bounds = default;
            if (!GetWindowRect(hwnd, out bounds))
                bounds = new RECT { Left = 0, Top = 0, Right = 900, Bottom = 700 };

            if (!gotPlacement)
            {
                placement.length = Marshal.SizeOf<WINDOWPLACEMENT>();
                placement.flags = 0;
                placement.showCmd = SW_SHOWNORMAL;
                placement.rcNormalPosition = bounds;
            }
            else if (IsEmpty(placement.rcNormalPosition))
            {
                placement.rcNormalPosition = bounds;
            }

            return new FolderWindowSnapshot(path, hwnd, ReadWindowDpi(hwnd), placement);
        }

        private static string ReadFolderPath(object window)
        {
            object document = null;
            object folder = null;
            object self = null;
            try
            {
                document = window.GetType().InvokeMember("Document",
                    System.Reflection.BindingFlags.GetProperty, null, window, null);
                if (document == null) { return null; }
                folder = document.GetType().InvokeMember("Folder",
                    System.Reflection.BindingFlags.GetProperty, null, document, null);
                if (folder == null) { return null; }
                self = folder.GetType().InvokeMember("Self",
                    System.Reflection.BindingFlags.GetProperty, null, folder, null);
                if (self == null) { return null; }
                return self.GetType().InvokeMember("Path",
                    System.Reflection.BindingFlags.GetProperty, null, self, null) as string;
            }
            catch { return null; }
            finally
            {
                ReleaseCom(self);
                ReleaseCom(folder);
                ReleaseCom(document);
            }
        }

        private static IntPtr ReadWindowHandle(object window)
        {
            try
            {
                object raw = window.GetType().InvokeMember("HWND",
                    System.Reflection.BindingFlags.GetProperty, null, window, null);
                return new IntPtr(Convert.ToInt64(raw));
            }
            catch { return IntPtr.Zero; }
        }

        private static uint ReadWindowDpi(IntPtr hwnd)
        {
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                return dpi == 0 ? 96u : dpi;
            }
            catch { return 96u; }
        }

        private static void ReleaseCom(object value)
        {
            if (value == null) { return; }
            try
            {
                if (Marshal.IsComObject(value)) { Marshal.FinalReleaseComObject(value); }
            }
            catch { }
        }

        /// <summary>
        /// 先复用 Explorer 自动恢复出来的窗口，再批量后台创建缺失窗口。
        /// 所有窗口找到后统一恢复布局，避免逐窗口 ShellExecute 导致焦点跳动。
        /// </summary>
        private static void RestoreFolders(List<FolderWindowSnapshot> folders, IntPtr originalForeground)
        {
            if (folders == null || folders.Count == 0)
            {
                StabilizeForeground(originalForeground);
                return;
            }

            var pending = new List<FolderWindowSnapshot>(folders);
            var usedHandles = new HashSet<IntPtr>();
            for (int round = 0; round < RestoreRounds && pending.Count > 0; round++)
            {
                if (round > 0) { Thread.Sleep(1200); }

                var waiting = new List<FolderWindowSnapshot>();
                foreach (FolderWindowSnapshot folder in pending)
                {
                    try
                    {
                        if (!Directory.Exists(folder.Path))
                        {
                            waiting.Add(folder);
                            continue;
                        }

                        IntPtr existing = FindFolderWindow(folder.Path, usedHandles);
                        if (existing != IntPtr.Zero)
                        {
                            if (ApplyWindowPlacement(existing, folder))
                                usedHandles.Add(existing);
                            else
                                waiting.Add(folder);
                            continue;
                        }

                        if (StartFolderWithoutActivation(folder.Path))
                            waiting.Add(folder);
                    }
                    catch { waiting.Add(folder); }
                }

                RestoreForegroundIfExplorer(originalForeground);
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(FolderReadyTimeoutMs);
                while (waiting.Count > 0 && DateTime.UtcNow < deadline)
                {
                    List<FolderWindowSnapshot> open = CaptureOpenFolders(includeHidden: true);
                    var stillWaiting = new List<FolderWindowSnapshot>();
                    foreach (FolderWindowSnapshot folder in waiting)
                    {
                        FolderWindowSnapshot match = null;
                        foreach (FolderWindowSnapshot candidate in open)
                        {
                            if (usedHandles.Contains(candidate.OriginalHandle)) { continue; }
                            if (SamePath(candidate.Path, folder.Path))
                            {
                                match = candidate;
                                break;
                            }
                        }

                        if (match == null || !ApplyWindowPlacement(match.OriginalHandle, folder))
                        {
                            stillWaiting.Add(folder);
                        }
                        else
                        {
                            usedHandles.Add(match.OriginalHandle);
                        }
                    }

                    waiting = stillWaiting;
                    RestoreForegroundIfExplorer(originalForeground);
                    if (waiting.Count > 0) { Thread.Sleep(80); }
                }
                pending = waiting;
                RestoreForegroundIfExplorer(originalForeground);
            }

            StabilizeForeground(originalForeground);
        }

        private static void StabilizeForeground(IntPtr originalForeground)
        {
            // Explorer 有时在窗口创建完成后的消息循环里再次激活自己，
            // 所以最后再观察几百毫秒；只有 Explorer 仍是前台时才处理。
            for (int i = 0; i < 6; i++)
            {
                RestoreForegroundIfExplorer(originalForeground);
                Thread.Sleep(80);
            }
        }

        private static IntPtr FindFolderWindow(string path, HashSet<IntPtr> usedHandles)
        {
            foreach (FolderWindowSnapshot item in CaptureOpenFolders(includeHidden: true))
            {
                if (!usedHandles.Contains(item.OriginalHandle) && SamePath(item.Path, path))
                    return item.OriginalHandle;
            }
            return IntPtr.Zero;
        }

        // Explorer 在极少数情况下仍会在创建外壳窗口后主动激活自己。
        // 只有当前前台确实属于 Explorer 时才恢复原窗口；如果用户在恢复期间
        // 主动切换到了其他程序，则不触碰用户当前的焦点。
        private static void RestoreForegroundIfExplorer(IntPtr originalForeground)
        {
            if (originalForeground == IntPtr.Zero || !IsWindow(originalForeground)) { return; }

            IntPtr current = GetTopLevelWindow(GetForegroundWindow());
            if (current == originalForeground || !IsExplorerWindow(current)) { return; }

            uint foregroundThread = GetWindowThreadProcessId(current, out _);
            uint helperThread = GetCurrentThreadId();
            bool attached = false;
            try
            {
                // helper 通常不是前台线程，Windows 会拒绝它直接切回原窗口。
                // 仅在 Explorer 已经抢到前台时，把 helper 临时接到当前前台线程；
                // 切回原窗口后立即断开，不改变后续用户操作。
                if (foregroundThread != 0 && helperThread != foregroundThread)
                    attached = AttachThreadInput(helperThread, foregroundThread, true);
                SetForegroundWindow(originalForeground);
            }
            catch { }
            finally
            {
                if (attached)
                {
                    try { AttachThreadInput(helperThread, foregroundThread, false); }
                    catch { }
                }
            }
        }

        private static bool IsExplorerWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) { return false; }
            try
            {
                uint processId = 0;
                GetWindowThreadProcessId(hwnd, out processId);
                if (processId == 0) { return false; }
                using (Process process = Process.GetProcessById((int)processId))
                    return process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static IntPtr GetTopLevelWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) { return IntPtr.Zero; }
            IntPtr root = GetAncestor(hwnd, GA_ROOT);
            return root == IntPtr.Zero ? hwnd : root;
        }

        private static bool SamePath(string first, string second)
        {
            if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) { return true; }
            try
            {
                string a = Path.GetFullPath(first).TrimEnd('\\', '/');
                string b = Path.GetFullPath(second).TrimEnd('\\', '/');
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>
        /// 通过 ShellExecuteEx 的 SEE_MASK_NOACTIVATE 打开文件夹。
        /// explorer.exe 自己会处理 /n 参数；CreateProcess 的 SW_SHOWNOACTIVATE
        /// 只约束初始进程窗口，不能阻止 Explorer 后续创建窗口时激活它。
        /// </summary>
        private static bool StartFolderWithoutActivation(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { return false; }
            string explorer = GetExplorerPath();
            if (!File.Exists(explorer)) { return false; }

            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
                fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC |
                        SEE_MASK_NOACTIVATE | SEE_MASK_FLAG_NO_UI,
                hwnd = IntPtr.Zero,
                lpVerb = "open",
                lpFile = explorer,
                lpParameters = "/n," + QuoteCommandLineArgument(path),
                lpDirectory = Path.GetDirectoryName(explorer),
                // 先完全隐藏，等窗口导航完成并写回原位置后再用 NOACTIVATE 显示。
                nShow = SW_HIDE
            };

            try
            {
                bool started = ShellExecuteExW(ref info);
                if (info.hProcess != IntPtr.Zero) { CloseHandle(info.hProcess); }
                return started;
            }
            catch
            {
                if (info.hProcess != IntPtr.Zero) { CloseHandle(info.hProcess); }
                return false;
            }
        }

        private static bool StartExplorerHidden()
        {
            string explorer = GetExplorerPath();
            if (!File.Exists(explorer)) { return false; }

            // ShellExecuteEx 的 NOACTIVATE 能约束 Explorer 自己创建的外壳窗口，
            // 比只设置 CreateProcess 的 SW_HIDE 更可靠。
            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
                fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC |
                        SEE_MASK_NOACTIVATE | SEE_MASK_FLAG_NO_UI,
                hwnd = IntPtr.Zero,
                lpVerb = "open",
                lpFile = explorer,
                lpDirectory = Path.GetDirectoryName(explorer),
                nShow = SW_HIDE
            };

            try
            {
                bool started = ShellExecuteExW(ref info);
                if (info.hProcess != IntPtr.Zero) { CloseHandle(info.hProcess); }
                if (started) { return true; }
            }
            catch
            {
                if (info.hProcess != IntPtr.Zero) { CloseHandle(info.hProcess); }
            }

            return CreateHiddenProcess(explorer, QuoteCommandLineArgument(explorer), SW_HIDE);
        }

        private static bool CreateHiddenProcess(string application, string command, short showWindow)
        {
            var startup = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                dwFlags = STARTF_USESHOWWINDOW,
                wShowWindow = showWindow
            };
            var process = new PROCESS_INFORMATION();
            try
            {
                return CreateProcessW(application, new StringBuilder(command),
                    IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW,
                    IntPtr.Zero, null, ref startup, ref process);
            }
            finally
            {
                if (process.hThread != IntPtr.Zero) { CloseHandle(process.hThread); }
                if (process.hProcess != IntPtr.Zero) { CloseHandle(process.hProcess); }
            }
        }

        private static string GetExplorerPath() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        private static string QuoteCommandLineArgument(string value)
        {
            if (string.IsNullOrEmpty(value)) { return "\"\""; }
            if (value.IndexOfAny(new[] { ' ', '\t', '\"' }) < 0) { return value; }

            // CommandLineToArgvW 规则：只对引号前的反斜杠以及结尾反斜杠
            // 加倍，不能把路径中的普通反斜杠全部加倍。
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('\"');
            int slashes = 0;
            foreach (char ch in value)
            {
                if (ch == '\\')
                {
                    slashes++;
                    continue;
                }

                if (ch == '\"')
                {
                    builder.Append('\\', slashes * 2 + 1);
                    builder.Append('\"');
                }
                else
                {
                    builder.Append('\\', slashes);
                    builder.Append(ch);
                }
                slashes = 0;
            }

            builder.Append('\\', slashes * 2);
            builder.Append('\"');
            return builder.ToString();
        }

        private static bool StopExplorer(bool requireNoExplorer)
        {
            Process[] original = Process.GetProcessesByName("explorer");
            foreach (Process process in original)
            {
                try { process.Kill(); } catch { }
                try { process.WaitForExit(5000); } catch { }
                process.Dispose();
            }

            // Windows 可能在外壳退出后自动拉起新的 explorer.exe。普通重启只需
            // 确认原来的窗口进程已退出；安装交接则要继续清掉自动拉起的外壳，
            // 让 DLL 在复制阶段保持释放。
            DateTime deadline = DateTime.UtcNow.AddSeconds(requireNoExplorer ? 8 : 2);
            while (DateTime.UtcNow < deadline)
            {
                Process[] current = Process.GetProcessesByName("explorer");
                if (current.Length == 0)
                {
                    return true;
                }

                if (!requireNoExplorer)
                {
                    bool originalExited = true;
                    foreach (Process process in original)
                    {
                        try { originalExited &= process.HasExited; } catch { }
                    }
                    foreach (Process process in current) { process.Dispose(); }
                    return originalExited;
                }

                foreach (Process process in current)
                {
                    try { process.Kill(); } catch { }
                    try { process.WaitForExit(1000); } catch { }
                    process.Dispose();
                }
                Thread.Sleep(100);
            }
            return !requireNoExplorer;
        }

        private static void WaitForExplorerShellReady()
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(ShellReadyTimeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (Process.GetProcessesByName("explorer").Length > 0 &&
                    (GetShellWindow() != IntPtr.Zero || FindWindowW("Shell_TrayWnd", null) != IntPtr.Zero))
                    return;
                Thread.Sleep(100);
            }
        }

        private static bool ApplyWindowPlacement(IntPtr hwnd, FolderWindowSnapshot snapshot)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) { return false; }
            RECT normalRect = snapshot.Placement.rcNormalPosition;
            if (IsEmpty(normalRect)) { return false; }

            int width = normalRect.Right - normalRect.Left;
            int height = normalRect.Bottom - normalRect.Top;
            if (width <= 0 || height <= 0) { return false; }

            // 保持隐藏，先把正常矩形和显示状态写回去，避免默认位置闪现。
            // 所有显示调用都带 NOACTIVATE；这里不调用 SetForegroundWindow、
            // BringWindowToTop 或任何会主动切换前台的 API。
            ShowWindowAsync(hwnd, SW_HIDE);
            SetWindowPos(hwnd, IntPtr.Zero, normalRect.Left, normalRect.Top, width, height,
                SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);

            WINDOWPLACEMENT placement = snapshot.Placement;
            placement.length = Marshal.SizeOf<WINDOWPLACEMENT>();
            placement.showCmd = NormalizePlacementShowCommand(snapshot.Placement.showCmd);
            if (!SetWindowPlacement(hwnd, ref placement)) { return false; }

            uint flags = SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_SHOWWINDOW;
            if (placement.showCmd == SW_SHOWMAXIMIZED || placement.showCmd == SW_SHOWMINIMIZED)
            {
                // SetWindowPlacement 已经保存了正常矩形和状态；这里只负责无激活显示。
                flags |= SWP_NOMOVE | SWP_NOSIZE;
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, flags);
            }
            else
            {
                SetWindowPos(hwnd, IntPtr.Zero, normalRect.Left, normalRect.Top, width, height, flags);
            }

            return IsWindow(hwnd);
        }

        private static int NormalizePlacementShowCommand(int showCmd)
        {
            if (showCmd == SW_MAXIMIZE || showCmd == SW_SHOWMAXIMIZED) { return SW_SHOWMAXIMIZED; }
            if (showCmd == SW_SHOWMINIMIZED || showCmd == SW_SHOWMINNOACTIVE || showCmd == SW_MINIMIZE)
                return SW_SHOWMINIMIZED;
            return SW_SHOWNORMAL;
        }

        private static bool IsEmpty(RECT rect) =>
            rect.Right <= rect.Left || rect.Bottom <= rect.Top;

        private sealed class FolderWindowSnapshot
        {
            internal FolderWindowSnapshot(string path, IntPtr originalHandle, uint dpi, WINDOWPLACEMENT placement)
            {
                Path = path;
                OriginalHandle = originalHandle;
                Dpi = dpi;
                Placement = placement;
            }

            internal string Path { get; }
            internal uint Dpi { get; }
            internal WINDOWPLACEMENT Placement { get; }
            internal IntPtr OriginalHandle { get; set; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            internal int X;
            internal int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPLACEMENT
        {
            internal int length;
            internal int flags;
            internal int showCmd;
            internal POINT ptMinPosition;
            internal POINT ptMaxPosition;
            internal RECT rcNormalPosition;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            internal int cb;
            internal string lpReserved;
            internal string lpDesktop;
            internal string lpTitle;
            internal int dwX;
            internal int dwY;
            internal int dwXSize;
            internal int dwYSize;
            internal int dwXCountChars;
            internal int dwYCountChars;
            internal int dwFillAttribute;
            internal int dwFlags;
            internal short wShowWindow;
            internal short cbReserved2;
            internal IntPtr lpReserved2;
            internal IntPtr hStdInput;
            internal IntPtr hStdOutput;
            internal IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            internal IntPtr hProcess;
            internal IntPtr hThread;
            internal int dwProcessId;
            internal int dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHELLEXECUTEINFO
        {
            internal int cbSize;
            internal uint fMask;
            internal IntPtr hwnd;
            internal string lpVerb;
            internal string lpFile;
            internal string lpParameters;
            internal string lpDirectory;
            internal int nShow;
            internal IntPtr hInstApp;
            internal IntPtr lpIDList;
            internal string lpClass;
            internal IntPtr hkeyClass;
            internal uint dwHotKey;
            internal IntPtr hIconOrMonitor;
            internal IntPtr hProcess;
        }

        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowW(string className, string windowName);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string applicationName, StringBuilder commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, int creationFlags,
            IntPtr environment, string currentDirectory, ref STARTUPINFO startupInfo,
            ref PROCESS_INFORMATION processInformation);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO lpExecInfo);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);

        private const uint GA_ROOT = 2;

        private const int STARTF_USESHOWWINDOW = 0x00000001;
        private const int CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const int CREATE_NO_WINDOW = unchecked((int)0x08000000);
        private const uint SEE_MASK_NOCLOSEPROCESS = 0x00000040;
        private const uint SEE_MASK_NOASYNC = 0x00000100;
        private const uint SEE_MASK_FLAG_NO_UI = 0x00000400;
        private const uint SEE_MASK_NOACTIVATE = 0x00008000;
        private const int SW_HIDE = 0;
        private const int SW_SHOWNORMAL = 1;
        private const int SW_SHOWMINIMIZED = 2;
        private const int SW_MAXIMIZE = 3;
        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_MINIMIZE = 6;
        private const int SW_SHOWMINNOACTIVE = 7;
        private const int SW_SHOWMAXIMIZED = 3;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOOWNERZORDER = 0x0200;
    }
}

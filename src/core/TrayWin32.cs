#if FM_WINUI3
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3.Services;

// 3.0 托盘：纯 Win32（Shell_NotifyIcon + 原生 TrackPopupMenuEx），不依赖 WinForms。
// 2.x 的托盘是 WinForms NotifyIcon；3.0 没有引用 WinForms，这里用同一套 Win32 API 重写，
// 行为对齐：左键双击开管理台、右键弹系统原生菜单、菜单里能暂停巡检/退出守护/清理副本标记。
internal static partial class Program
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_TIMER = 0x0113;
    private const int WM_DESTROY = 0x0002;
    private const int WM_SETTINGCHANGE = 0x001A;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private const int NIN_BALLOONUSERCLICK = 0x0405;
    private const uint NIIF_INFO = 0x00000001;

    private const int TrayCmdOpen = 1;
    private const int TrayCmdScan = 2;
    private const int TrayCmdDemark = 3;
    private const int TrayCmdPause = 4;
    private const int TrayCmdDataDir = 5;
    private const int TrayCmdStopWatch = 6;
    private const int TrayCmdQuit = 7;
    private const int TrayCmdUpdate = 8;      // 「发现新版本 X」→ 打开管理台的关于页
    private const int TrayCmdMarkBase = 1000;

    // 右键菜单防重入：快速连点时 Windows 会把多个 WM_RBUTTONUP 排进队列，
    // 上一个菜单还没关就处理下一个，会叠出多个菜单（甚至触发原生菜单回退）。
    private static volatile bool _trayMenuBusy;
    private static long _trayMenuIgnoreUntilMs;

    // 菜单子进程异步等待用状态。
    // 以前在 WM_RBUTTONUP 里同步 WaitForExit，托盘 UI 线程被堵住，
    // 鼠标光标会转圈直到菜单窗口就绪（约 1-2 秒）。改成 Exited 事件回调 +
    // 自定义消息回主线程执行命令，消息循环全程不被阻塞。
    private const int WM_TRAYMENU_DONE = WM_APP + 2;
    private static List<string> _trayMenuMarked;
    private static string _trayMenuResultPath;
    // 必须持有进程引用：只靠局部变量 + 闭包时，GC 可能在菜单还开着时回收
    // Process 对象，Exited 事件就不再触发，菜单点完没反应。
    private static Process _trayMenuProc;

    private const uint MF_STRING = 0x0000;
    private const uint MF_SEPARATOR = 0x0800;
    private const uint MF_POPUP = 0x0010;
    private const uint MF_CHECKED = 0x0008;
    private const uint MF_GRAYED = 0x0001;
    private const uint MF_DEFAULT = 0x1000;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const uint BIF_RETURNONLYFSDIRS = 0x0001;
    private const uint BIF_NEWDIALOGSTYLE = 0x0040;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public uint uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public int message;
        public IntPtr wParam;
        public IntPtr lParam;
        public int time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>Shell_NotifyIconGetRect 用：按 hWnd + uID 找托盘图标的屏幕矩形。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONIDENTIFIER
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BROWSEINFOW
    {
        public IntPtr hwndOwner;
        public IntPtr pidlRoot;
        public IntPtr pszDisplayName;
        public string lpszTitle;
        public uint ulFlags;
        public IntPtr lpfn;
        public IntPtr lParam;
        public int iImage;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    private static WndProcDelegate _trayWndProc;   // 必须存字段，委托被 GC 后窗口过程会崩

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int dwExStyle, string lpClassName, string lpWindowName,
        int dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, int wMsgFilterMin, int wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string lpModuleName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    /// <summary>取托盘图标在屏幕上的实际矩形；任务栏换位置/自动隐藏后依然准确。</summary>
    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT rect);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex,
        out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hinst, string name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHBrowseForFolderW(ref BROWSEINFOW lpbi);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder pszPath);

    [DllImport("shell32.dll")]
    private static extern void CoTaskMemFree(IntPtr p);

    private static string MenuText(string s)
    {
        return string.IsNullOrEmpty(s) ? s : s.Replace("&", "&&");
    }

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010;
    private const int SM_CXSMICON = 49;
    private const int SM_CYSMICON = 50;

    /// <summary>
    /// 托盘图标：加载已解析的彩色/白色/黑色；系统模式按任务栏主题解析。
    /// 只影响通知区域；任务栏/开始菜单仍是 exe 里的圆角底应用图标，右键菜单父项仍是 MSIX unplated 资源。
    /// 某一样式的 ico 缺失时回退到彩色版，再不行返回 0（调用方回退 exe 图标）。
    /// </summary>
    private static IntPtr LoadTrayFolderIcon(int style)
    {
        try
        {
            string exeDir = Path.GetDirectoryName(SelfExePath());
            if (string.IsNullOrEmpty(exeDir)) { return IntPtr.Zero; }
            string name = style == 1 ? "menu-white.ico" : style == 2 ? "menu-black.ico" : "menu.ico";
            string ico = Path.Combine(exeDir, "icons", name);
            if (!File.Exists(ico)) { ico = Path.Combine(exeDir, "icons", "menu.ico"); }
            if (!File.Exists(ico)) { return IntPtr.Zero; }

            int cx = GetSystemMetrics(SM_CXSMICON);
            int cy = GetSystemMetrics(SM_CYSMICON);
            if (cx <= 0) { cx = 16; }
            if (cy <= 0) { cy = 16; }
            return LoadImageW(IntPtr.Zero, ico, IMAGE_ICON, cx, cy, LR_LOADFROMFILE);
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>设置页改了托盘样式后，2 秒定时器检测到就热替换图标，不用重启托盘。</summary>
    private static void ApplyTrayIconStyle(IntPtr hwnd, int style)
    {
        IntPtr next = IntPtr.Zero;
        try { next = LoadTrayFolderIcon(style); } catch { }
        if (next == IntPtr.Zero) { return; }   // 加载失败就保持当前图标

        var data = new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
            hWnd = hwnd,
            uID = 1,
            uFlags = NIF_ICON,
            hIcon = next
        };
        if (!Shell_NotifyIconW(NIM_MODIFY, ref data))
        {
            try { DestroyIcon(next); } catch { }
            return;
        }

        IntPtr old = _trayIcon;
        bool owned = _trayIconOwns;
        _trayIcon = next;
        _trayIconOwns = true;
        _trayIconStyle = style;
        if (owned && old != IntPtr.Zero) { try { DestroyIcon(old); } catch { } }
    }

    private static string SelfExePath()
    {
        try
        {
            return Process.GetCurrentProcess().MainModule.FileName;
        }
        catch { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
    }

    /// <summary>
    /// 托盘入口：单实例 → 建隐藏窗口 → 加托盘图标 → 跑消息循环。
    /// 由 EngineMain 的 "tray" 分支调用（登录自启注册的就是这一条）。
    /// </summary>
    private static int RunTrayWin32()
    {
        bool created;
        using (var mutex = new Mutex(true, "FolderMarkerTraySingleton", out created))
        {
            if (!created) { return 0; }
            try
            {
                _trayWndProc = TrayWndProc;

                var wc = new WNDCLASSEXW
                {
                    cbSize = Marshal.SizeOf(typeof(WNDCLASSEXW)),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_trayWndProc),
                    hInstance = GetModuleHandleW(null),
                    lpszClassName = "FolderMarkerTrayHost3"
                };
                RegisterClassExW(ref wc);

                // WS_EX_TOOLWINDOW：不出现在任务栏 / Alt+Tab
                IntPtr hwnd = CreateWindowExW(0x00000080, wc.lpszClassName, "FolderMarkerTrayHost3",
                    0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) { return 1; }

                IntPtr hIcon = IntPtr.Zero;
                bool ownsIcon = true;
                _trayIconStyle = IconStylePolicy.Tray(GetSettingInt("TrayIconStyle", 0));
                try { hIcon = LoadTrayFolderIcon(_trayIconStyle); } catch { }
                if (hIcon == IntPtr.Zero)
                {
                    try
                    {
                        uint n = ExtractIconExW(SelfExePath(), 0, out IntPtr large, out IntPtr small, 1);
                        hIcon = n > 0 ? (small != IntPtr.Zero ? small : large) : IntPtr.Zero;
                        if (large != IntPtr.Zero && large != hIcon) { DestroyIcon(large); }
                        if (small != IntPtr.Zero && small != hIcon && small != large) { DestroyIcon(small); }
                    }
                    catch { }
                }
                if (hIcon == IntPtr.Zero) { hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512); ownsIcon = false; }

                var data = new NOTIFYICONDATAW
                {
                    cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
                    hWnd = hwnd,
                    uID = 1,
                    uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                    uCallbackMessage = WM_TRAYICON,
                    hIcon = hIcon,
                    szTip = "文件夹标记"
                };
                if (!Shell_NotifyIconW(NIM_ADD, ref data))
                {
                    if (ownsIcon && hIcon != IntPtr.Zero) { DestroyIcon(hIcon); }
                    DestroyWindow(hwnd);
                    return 1;
                }

                // 打开管理台时顺手拉起托盘（2.x 的 EnsureTrayRunning 行为），
                // 而不是反过来：托盘进程只负责菜单，不掺和 UI 生命周期。
                _trayHwnd = hwnd;
                _trayIcon = hIcon;
                _trayIconOwns = ownsIcon;
                SetTimer(hwnd, (IntPtr)1, 30000, IntPtr.Zero);   // 启动 30 秒后查一次更新
                // 2 秒太密：每次都要读 settings.txt 判断图标样式，任务管理器里表现为
                // 托盘进程持续读磁盘。图标样式开关晚 30 秒生效用户完全无感。
                SetTimer(hwnd, (IntPtr)2, 30000, IntPtr.Zero);   // 盯「托盘常驻」+ 图标样式开关

                // 按用户选择初始化经典菜单；仅系统模式随主题换色。
                ApplySubmenuIconTheme(force: true);

                MSG msg;
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }

                data.uFlags = 0;
                Shell_NotifyIconW(NIM_DELETE, ref data);
                // 图标可能已被设置页热切换过，销毁的必须是当前这一个
                if (_trayIconOwns && _trayIcon != IntPtr.Zero) { DestroyIcon(_trayIcon); }
                DestroyWindow(hwnd);
                return 0;
            }
            catch (Exception ex)
            {
                TryLog(ex);
                return 1;
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }
    }

    private static IntPtr _trayHwnd;
    private static IntPtr _trayIcon;
    private static bool _trayIconOwns = true;
    private static int _trayIconStyle;
    private static int _trayUpdateTicks;
    private static DateTime _trayLastUpdateCheck = DateTime.MinValue;

    // Track the saved choice AND background: color palettes also follow the theme.
    private static int _menuIconStyle = -1;
    private static bool _menuIconDark;

    /// <summary>统一更新经典菜单父项及子项，不再以旧 bright/dark 覆盖手动选择。</summary>
    private static void ApplySubmenuIconTheme(bool force)
    {
        try
        {
            int style = IconStylePolicy.Validate(GetSettingInt("MenuIconStyle", 0));
            bool dark = IconStylePolicy.ReadDark(taskbar: false);
            if (!force && style == _menuIconStyle && dark == _menuIconDark) return;
            MenuIconRegistry.Apply(Path.Combine(Path.GetDirectoryName(SelfExePath()), "icons"), style);
            _menuIconStyle = style;
            _menuIconDark = dark;
        }
        catch (Exception ex) { TryLog(ex); }
    }

    private static IntPtr TrayWndProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        // Explorer 重启后托盘区会被清空，收到 TaskbarCreated 要重新加图标
        if (msg == _taskbarCreatedMsg && _taskbarCreatedMsg != 0)
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
                hWnd = hWnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAYICON,
                hIcon = _trayIcon,
                szTip = "文件夹标记"
            };
            Shell_NotifyIconW(NIM_ADD, ref data);
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case WM_TRAYICON:
                int evt = (int)(lParam.ToInt64() & 0xFFFF);
                if (evt == WM_RBUTTONUP)
                {
                    // 菜单显示期间（以及刚关闭的 400ms 内）丢掉重复右键，
                    // 避免连点叠菜单；400ms 是给触摸板误触/双击留的缓冲。
                    if (_trayMenuBusy || Environment.TickCount64 < _trayMenuIgnoreUntilMs)
                    {
                        return IntPtr.Zero;
                    }
                    _trayMenuBusy = true;
                    // 异步：启动菜单进程后立刻返回，消息循环继续跑，
                    // 鼠标光标不会因为等子进程而转圈。结果由 WM_TRAYMENU_DONE 送回来。
                    try { ShowTrayMenuAsync(hWnd); }
                    catch (Exception ex)
                    {
                        TryLog(ex);
                        CleanupTrayMenuResult();
                        _trayMenuBusy = false;
                        _trayMenuIgnoreUntilMs = Environment.TickCount64 + 400;
                    }
                }
                else if (evt == WM_LBUTTONDBLCLK)
                {
                    OpenManager("show");
                }
                else if (evt == NIN_BALLOONUSERCLICK)
                {
                    OpenManager("--page=general");
                }
                return IntPtr.Zero;

            case WM_TIMER:
                if (wParam.ToInt64() == 1)
                {
                    // 首次 30 秒后检查，之后每 4 小时一次（和 2.x 托盘一致）
                    _trayUpdateTicks++;
                    if (_trayUpdateTicks == 1) { SetTimer(hWnd, (IntPtr)1, 4 * 60 * 60 * 1000, IntPtr.Zero); }
                    if (GetSettingInt("AutoUpdate", 1) == 0) { return IntPtr.Zero; }
                    if ((DateTime.Now - _trayLastUpdateCheck).TotalHours < 3.9) { return IntPtr.Zero; }
                    _trayLastUpdateCheck = DateTime.Now;
                    ThreadPool.QueueUserWorkItem(_ => CheckTrayUpdate());
                    return IntPtr.Zero;
                }
                if (wParam.ToInt64() == 2)
                {
                    // 「托盘常驻」在设置页关掉后，托盘进程自己退场 ——
                    // 商业软件里关掉「显示托盘图标」应当立刻生效，而不是等下次登录。
                    if (GetSettingInt("TrayResident", 1) == 0) { PostQuitMessage(0); }
                    else
                    {
                        int want = IconStylePolicy.Tray(GetSettingInt("TrayIconStyle", 0));
                        if (want != _trayIconStyle) { ApplyTrayIconStyle(hWnd, want); }
                        ApplySubmenuIconTheme(force: false);
                    }
                    return IntPtr.Zero;
                }
                return IntPtr.Zero;

            case WM_TRAYMENU_DONE:
                // 菜单子进程已退出（用户选了某项或菜单被关掉）。
                // wParam = 命令 id，0 表示没选任何项。
                try
                {
                    int doneCmd = (int)wParam.ToInt64();
                    var doneMarked = _trayMenuMarked;
                    CleanupTrayMenuResult();
                    _trayMenuBusy = false;
                    _trayMenuIgnoreUntilMs = Environment.TickCount64 + 400;
                    if (doneCmd != 0 && doneMarked != null)
                    {
                        RunTrayCommand(doneCmd, doneMarked);
                    }
                }
                catch (Exception ex) { TryLog(ex); }
                return IntPtr.Zero;

            case WM_SETTINGCHANGE:
                // 分别读取任务栏/菜单主题；手动样式不受主题广播影响。
                int nextStyle = IconStylePolicy.Tray(GetSettingInt("TrayIconStyle", 0));
                if (nextStyle != _trayIconStyle) ApplyTrayIconStyle(hWnd, nextStyle);
                ApplySubmenuIconTheme(force: false);
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static readonly int _taskbarCreatedMsg = unchecked((int)RegisterWindowMessageW("TaskbarCreated"));

    /// <summary>托盘常驻时的更新提示：气泡点一下跳到「常规」页，不擅自下载安装。</summary>
    private static void CheckTrayUpdate()
    {
        try
        {
            UpdateInfo info = CheckLatestVersion();
            // 托盘菜单是独立子进程构建的，读不到内存里的检查结果——
            // 把「有新版本」落盘，菜单据此在「打开管理」上方显示更新提示项。
            // 没新版本/检查失败就清空，避免菜单一直挂着过期提示。
            try
            {
                string vf = Path.Combine(DataDirPath(), "update_available.txt");
                if (info.Ok && IsNewerVersion(info.Version, AppVersion))
                { File.WriteAllText(vf, info.Version, Encoding.UTF8); }
                else if (File.Exists(vf)) { File.WriteAllText(vf, "", Encoding.UTF8); }
            }
            catch { }
            if (!info.Ok || !IsNewerVersion(info.Version, AppVersion)) { return; }

            var data = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW)),
                hWnd = _trayHwnd,
                uID = 1,
                uFlags = NIF_INFO,
                szInfo = "发现新版本 " + info.Version + "，点击这里打开管理台",
                szInfoTitle = "文件夹标记",
                dwInfoFlags = NIIF_INFO,
                uVersion = 8000
            };
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
        catch { }
    }

    private static void OpenManager(string args = null)
    {
        try
        {
            var psi = new ProcessStartInfo(SelfExePath(), args ?? "")
            {
                UseShellExecute = false,
                WorkingDirectory = DataDirPath()
            };
            Process.Start(psi);
        }
        catch { }
    }

    private static bool WatcherRunning()
    {
        try
        {
            string pp = Path.Combine(DataDirPath(), "watch.pid");
            if (!File.Exists(Io(pp))) { return false; }
            if (!int.TryParse(File.ReadAllText(Io(pp)).Trim(), out int pid) || pid <= 0) { return false; }
            using (var p = Process.GetProcessById(pid))
            {
                // watch.pid 是持久文件，PID 被系统回收后不能把别人的进程当守护进程
                return !p.HasExited &&
                    AppIdentity.IsProcessName(p.ProcessName);
            }
        }
        catch { return false; }
    }

    /// <summary>
    /// 取托盘图标的屏幕矩形左上角作为菜单锚点。Shell_NotifyIconGetRect 在任务栏
    /// 换边、自动隐藏、Explorer 重启后都返回真实位置，比记录鼠标坐标可靠。
    /// </summary>
    private static bool TryGetTrayIconAnchor(out POINT pt)
    {
        pt = default;
        try
        {
            var id = new NOTIFYICONIDENTIFIER
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)),
                hWnd = _trayHwnd,
                uID = 1,
                guidItem = Guid.Empty
            };
            RECT r;
            // S_OK = 0；找不到图标会返回 HRESULT 错误码
            if (Shell_NotifyIconGetRect(ref id, out r) == 0
                && r.Right > r.Left && r.Bottom > r.Top)
            {
                pt.X = r.Left;
                pt.Y = r.Top;
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// 托盘右键菜单：只用 WinUI 3 的 MenuFlyout（圆角、亚克力、深浅色、键盘导航）。
    /// 以前 WinUI 起不来会回退到原生 TrackPopupMenuEx，但那会弹出旧样式菜单，
    /// 用户明确不要；现在失败就静默不弹，不再掉回旧菜单。
    /// </summary>
    private static void ShowTrayMenuAsync(IntPtr owner)
    {
        var marked = new List<string>();
        try
        {
            foreach (string p in ReadMarked())
            {
                string t = Plain(p.Trim());
                if (t.Length > 0) { marked.Add(t); }
            }
        }
        catch { }

        // WinUI 的 flyout 需要 owner 在前台才会在点别处时正常消失
        SetForegroundWindow(owner);

        // 锚到托盘图标本身，而不是鼠标点：任务栏位置/图标布局变了也能跟着走。
        // 取不到图标矩形时退回当前鼠标位置，保证菜单还能弹出来。
        if (!TryGetTrayIconAnchor(out POINT clickPt))
        {
            GetCursorPos(out clickPt);
        }

        StartWinUiMenuAsync(owner, clickPt, marked);
    }

    /// <summary>
    /// 启动菜单子进程后立即返回，不阻塞消息循环。
    /// 子进程退出时在回调线程读结果，再 PostMessage 回主线程执行命令 ——
    /// 这样鼠标光标不会因为等子进程而转圈（旧实现同步 WaitForExit 会转 1-2 秒）。
    /// </summary>
    private static void StartWinUiMenuAsync(IntPtr owner, POINT clickPt, List<string> marked)
    {
        _trayMenuMarked = marked;
        string result = _trayMenuResultPath = TrayMenuResult.CreatePath(DataDirPath());
        TrayMenuResult.WriteFolders(result, marked);

        var psi = new ProcessStartInfo(SelfExePath(),
            "traymenu \"" + _trayMenuResultPath + "\" " + clickPt.X + " " + clickPt.Y)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };

        Process proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _trayMenuProc = proc;
        proc.Exited += (s, e) =>
        {
            int cmd = 0;
            try { cmd = TrayMenuResult.Read(result); }
            catch (Exception ex) { TryLog(ex); }
            try { PostMessageW(owner, WM_TRAYMENU_DONE, (IntPtr)cmd, IntPtr.Zero); }
            catch { }
            _trayMenuProc = null;
            try { proc.Dispose(); } catch { }
        };

        try
        {
            if (!proc.Start())
            {
                _trayMenuProc = null;
                _trayMenuBusy = false;
                _trayMenuIgnoreUntilMs = Environment.TickCount64 + 400;
                CleanupTrayMenuResult();
                return;
            }
        }
        catch (Exception ex)
        {
            TryLog(ex);
            _trayMenuProc = null;
            _trayMenuBusy = false;
            _trayMenuIgnoreUntilMs = Environment.TickCount64 + 400;
            CleanupTrayMenuResult();
        }
    }

    /// <summary>清掉本次菜单的结果文件与暂存状态</summary>
    private static void CleanupTrayMenuResult()
    {
        _trayMenuMarked = null;
        string path = _trayMenuResultPath;
        _trayMenuResultPath = null;
        try { TrayMenuResult.Cleanup(path); }
        catch (Exception ex) { TryLog(ex); }
    }

    /// <summary>
    /// 托盘菜单的唯一一份定义：WinUI MenuFlyout 和原生菜单都从它生成，
    /// 保证两条路径的顺序、命令 id、禁用状态完全一致。
    /// </summary>
    private static List<TrayMenuItem> BuildTrayMenuItems(List<string> marked, bool paused)
    {
        var items = new List<TrayMenuItem>();

        var sub = new List<TrayMenuItem>();
        var displays = new List<string>();
        var nameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in marked)
        {
            string disp = Path.GetFileName(path);
            if (string.IsNullOrEmpty(disp)) { disp = path; }
            displays.Add(disp);
            nameCount.TryGetValue(disp, out int c);
            nameCount[disp] = c + 1;
        }
        for (int i = 0; i < marked.Count; i++)
        {
            string disp = displays[i];
            if (nameCount[disp] > 1)
            {
                string dir = Path.GetDirectoryName(marked[i]);
                string parent = string.IsNullOrEmpty(dir) ? null : Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(parent)) { disp = parent + "\\" + disp; }
            }
            sub.Add(TrayMenuItem.Item(disp, TrayCmdMarkBase + i, null));
        }
        if (sub.Count == 0)
        {
            sub.Add(new TrayMenuItem { Text = "（还没有标记任何文件夹）", Enabled = false });
        }
        items.Add(new TrayMenuItem { Text = "已标记的文件夹", Glyph = "\uE8B7", Children = sub });

        items.Add(TrayMenuItem.Sep());
        items.Add(TrayMenuItem.Item("立即巡检一次", TrayCmdScan, "\uE72C"));
        items.Add(TrayMenuItem.Item("清理复制标记", TrayCmdDemark, "\uE74D"));
        items.Add(TrayMenuItem.Item(paused ? "恢复巡检" : "暂停巡检", TrayCmdPause,
            paused ? "\uE768" : "\uE769"));

        items.Add(TrayMenuItem.Sep());
        items.Add(TrayMenuItem.Item("打开数据目录", TrayCmdDataDir, "\uE838"));
        TrayMenuItem stopWatch = TrayMenuItem.Item("退出守护进程", TrayCmdStopWatch, "\uE71A");
        stopWatch.Enabled = WatcherRunning();
        items.Add(stopWatch);

        // 顺序按用户 2026-11-24 指定的分组：
        //   已标记的文件夹 ─┬─ 立即巡检 / 清理复制 / 暂停巡检 ─┬─ 打开数据目录 / 退出守护
        //                   └ 打开管理（单独一组）             └ 退出（单独一组）
        items.Add(TrayMenuItem.Sep());
        // 有新版本时在「打开管理」上方插一条更新提示（下载箭头 + 发现新版本 X），
        // 点击行为和气泡一致：打开管理台（到「常规」页检查/安装），不擅自下载。
        try
        {
            string vf = Path.Combine(DataDirPath(), "update_available.txt");
            if (File.Exists(vf))
            {
                string latest = File.ReadAllText(vf, Encoding.UTF8).Trim();
                if (latest.Length > 0)
                {
                    items.Add(TrayMenuItem.Item("发现新版本 " + latest, TrayCmdUpdate, "\uE896"));
                }
            }
        }
        catch { }
        items.Add(TrayMenuItem.Item("打开管理", TrayCmdOpen, "\uE713"));

        items.Add(TrayMenuItem.Sep());
        items.Add(TrayMenuItem.Item("退出", TrayCmdQuit, "\uE7E8"));
        return items;
    }

    /// <summary>
    /// 用临时 WinUI 进程弹菜单。WinUI 3 必须在进程主线程初始化 —— 在副线程调用
    /// Application.Start 会直接 fail-fast（0xC000027B），而托盘主线程跑的是纯 Win32
    /// 消息循环，没有 XAML。所以这里拉起自身 exe 的 traymenu 模式：它用主线程开一个
    /// 1x1 的锚点窗口、在鼠标位置弹出 MenuFlyout，选完把命令 id 写进临时文件再退出。
    /// 代价是几百毫秒的启动时间，换来与主控制台完全一致的菜单观感。
    /// </summary>

    internal static List<TrayMenuItem> BuildTrayMenuItemsForTray(string resultPath)
    {
        var marked = new List<string>();
        try
        {
            // 独立启动的菜单探针没有父进程；正常托盘请求丢失快照时不再提供下标命令。
            if (!string.IsNullOrEmpty(resultPath) && Path.GetFileName(resultPath).StartsWith("result-", StringComparison.Ordinal))
                marked = TrayMenuResult.ReadFolders(resultPath);
            else
                foreach (string p in ReadMarked()) marked.Add(Plain(p));
        }
        catch (Exception ex) { TryLog(ex); }
        return BuildTrayMenuItems(marked, GetSettingInt("Paused", 0) == 1);
    }

    /// <summary>回退路径：原生菜单，只保证能用，不做视觉定制。</summary>
    private static int ShowNativeTrayMenu(IntPtr owner, List<TrayMenuItem> items)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) { return 0; }
        try
        {
            foreach (TrayMenuItem it in items)
            {
                if (it.IsSeparator)
                {
                    AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
                    continue;
                }
                if (it.Children != null)
                {
                    IntPtr sub = CreatePopupMenu();
                    if (sub == IntPtr.Zero) { continue; }
                    foreach (TrayMenuItem c in it.Children)
                    {
                        uint sf = MF_STRING | (c.Enabled ? 0 : MF_GRAYED);
                        AppendMenuW(sub, sf, (IntPtr)c.CommandId, MenuText(c.Text));
                    }
                    AppendMenuW(menu, MF_POPUP, sub, MenuText(it.Text));
                    continue;
                }
                uint f = MF_STRING | (it.Enabled ? 0 : MF_GRAYED);
                if (it.CommandId == TrayCmdOpen) { f |= MF_DEFAULT; }
                AppendMenuW(menu, f, (IntPtr)it.CommandId, MenuText(it.Text));
            }

            GetCursorPos(out POINT pt);
            SetForegroundWindow(owner);
            int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, owner, IntPtr.Zero);
            PostMessageW(owner, 0x0000, IntPtr.Zero, IntPtr.Zero);   // WM_NULL
            return cmd;
        }
        finally
        {
            // DestroyMenu 会连挂上去的子菜单一起回收，不要单独 Destroy 子菜单
            DestroyMenu(menu);
        }
    }

    private static void RunTrayCommand(int cmd, List<string> marked)
    {
        try
        {
            switch (cmd)
            {
                case TrayCmdOpen:
                    OpenManager("show");
                    break;

                case TrayCmdUpdate:
                    OpenManager("--page=general");
                    break;

                case TrayCmdScan:
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { RefreshAll(null, false); } catch { }
                    });
                    break;

                case TrayCmdDemark:
                    TrayDemarkDialog();
                    break;

                case TrayCmdPause:
                    SetSetting("Paused", GetSettingInt("Paused", 0) == 1 ? "0" : "1");
                    break;

                case TrayCmdDataDir:
                    Process.Start("explorer.exe", DataDirPath());
                    break;

                case TrayCmdStopWatch:
                    try
                    {
                        string pp = Path.Combine(DataDirPath(), "watch.pid");
                        if (File.Exists(Io(pp)))
                        {
                            string pid = File.ReadAllText(Io(pp)).Trim();
                            if (pid.Length > 0)
                            {
                                try
                                {
                                    using var wp = Process.GetProcessById(int.Parse(pid));
                                    if (!wp.HasExited && AppIdentity.IsProcessName(wp.ProcessName))
                                    {
                                        wp.Kill();
                                    }
                                }
                                catch { }
                            }
                            try { File.Delete(Io(pp)); } catch { }
                        }
                    }
                    catch { }
                    break;

                case TrayCmdQuit:
                    PostQuitMessage(0);
                    break;

                default:
                    if (cmd >= TrayCmdMarkBase && marked != null)
                    {
                        int idx = cmd - TrayCmdMarkBase;
                        if (idx >= 0 && idx < marked.Count)
                        {
                            Process.Start("explorer.exe", marked[idx]);
                        }
                    }
                    break;
            }
        }
        catch { }
    }

    /// <summary>「清理复制来的标记…」：选目录 → 递归还原副本 → 弹结果</summary>
    private static void TrayDemarkDialog()
    {
        IntPtr pidl = IntPtr.Zero;
        IntPtr display = IntPtr.Zero;
        try
        {
            display = Marshal.AllocHGlobal(260 * 2);
            var bi = new BROWSEINFOW
            {
                hwndOwner = _trayHwnd,
                pszDisplayName = display,
                lpszTitle = "选择要扫描的目录：里面「从别处复制/移动过来」的标记会被还原成普通文件夹",
                ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE
            };
            pidl = SHBrowseForFolderW(ref bi);
            if (pidl == IntPtr.Zero) { return; }

            var sb = new StringBuilder(260);
            if (!SHGetPathFromIDListW(pidl, sb)) { return; }

            string folder = sb.ToString();
            var result = DemarkAndReadResult(folder, id =>
                EngineMain(new[] { "demark", folder, "quiet", id }) == 0);
            MessageBoxW(_trayHwnd, result.Message, "文件夹标记", result.Ok ? 0x40u : 0x30u);
        }
        catch (Exception ex) { TryLog(ex); MessageBoxW(_trayHwnd, "清理失败，请检查日志。", "文件夹标记", 0x30); }
        finally
        {
            if (pidl != IntPtr.Zero) { CoTaskMemFree(pidl); }
            if (display != IntPtr.Zero) { Marshal.FreeHGlobal(display); }
        }
    }
}
#endif

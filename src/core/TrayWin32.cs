#if FM_WINUI3
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3;
using FolderMarker.WinUI3.Services;

// WinUI 主线程驱动原生通知区窗口，无需第二个消息循环。关掉托盘图标时仍保留单实例入口。
internal static partial class Program
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 1;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_TIMER = 0x0113;
    private const int WM_CLOSE = 0x0010;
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
    private static extern bool KillTimer(IntPtr hWnd, IntPtr id);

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

    internal static void CreateResidentHost()
    {
        _trayWndProc = TrayWndProc;
        var wc = new WNDCLASSEXW
        {
            cbSize = Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_trayWndProc),
            hInstance = GetModuleHandleW(null),
            lpszClassName = ManagerInstance.HostClass
        };
        if (RegisterClassExW(ref wc) == 0) throw new System.ComponentModel.Win32Exception();
        _trayHwnd = CreateWindowExW(0x80, wc.lpszClassName, wc.lpszClassName,
            0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (_trayHwnd == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
    }

    internal static bool TrayVisible => _trayIcon != IntPtr.Zero;

    internal static void ShowTrayIcon()
    {
        if (TrayVisible) return;
        IntPtr hwnd = _trayHwnd;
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
            return;
        }

        _trayIcon = hIcon;
        _trayIconOwns = ownsIcon;
        _trayUpdateTicks = 0;
        SetTimer(hwnd, (IntPtr)1, 30000, IntPtr.Zero);
        SetTimer(hwnd, (IntPtr)2, 30000, IntPtr.Zero);
        ApplySubmenuIconTheme(force: true);
    }

    internal static void HideTrayIcon()
    {
        if (!TrayVisible) return;
        KillTimer(_trayHwnd, (IntPtr)1);
        KillTimer(_trayHwnd, (IntPtr)2);
        var data = new NOTIFYICONDATAW { cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _trayHwnd, uID = 1 };
        Shell_NotifyIconW(NIM_DELETE, ref data);
        if (_trayIconOwns) DestroyIcon(_trayIcon);
        _trayIcon = IntPtr.Zero;
    }

    internal static void DestroyResidentHost()
    {
        if (_trayHwnd == IntPtr.Zero) return;
        HideTrayIcon();
        DestroyWindow(_trayHwnd);
        _trayHwnd = IntPtr.Zero;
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
        if (msg == ManagerInstance.ActivateMessage && msg != 0)
        {
            LaunchMode mode = (LaunchMode)unchecked((int)wParam.ToInt64());
            int value = unchecked((int)lParam.ToInt64());
            if (Enum.IsDefined(mode)) App.Post(() => App.HandleLaunch(mode, value));
            return IntPtr.Zero;
        }
        if (msg == WM_CLOSE)
        {
            App.Post(App.ShutdownResident);
            return IntPtr.Zero;
        }
        if (!TrayVisible) return DefWindowProcW(hWnd, msg, wParam, lParam);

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
                    // 坐标在点击瞬间固定，等 WndProc 返回再调用 XAML，避免消息嵌套。
                    if (!TryGetTrayIconAnchor(out POINT pt)) GetCursorPos(out pt);
                    App.Post(() => App.ShowTrayMenu(pt.X, pt.Y));
                }
                else if (evt == WM_LBUTTONDBLCLK) App.Post(() => App.ShowManager());
                else if (evt == NIN_BALLOONUSERCLICK) App.Post(() => App.ShowManager("general"));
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
                    if (GetSettingInt("TrayResident", 1) == 0) App.Post(() => App.SetTrayVisible(false));
                    else
                    {
                        int want = IconStylePolicy.Tray(GetSettingInt("TrayIconStyle", 0));
                        if (want != _trayIconStyle) { ApplyTrayIconStyle(hWnd, want); }
                        ApplySubmenuIconTheme(force: false);
                    }
                    return IntPtr.Zero;
                }
                return IntPtr.Zero;

            case WM_SETTINGCHANGE:
                // 分别读取任务栏/菜单主题；手动样式不受主题广播影响。
                int nextStyle = IconStylePolicy.Tray(GetSettingInt("TrayIconStyle", 0));
                if (nextStyle != _trayIconStyle) ApplyTrayIconStyle(hWnd, nextStyle);
                ApplySubmenuIconTheme(force: false);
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
            // 保存更新提示供本次以及下次启动时的菜单读取。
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
            App.Post(() => { if (TrayVisible) Shell_NotifyIconW(NIM_MODIFY, ref data); });
        }
        catch { }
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

    // 列表仅在本次显示中使用，命令下标始终对应同一份快照，无需跨进程写文件。
    internal static List<string> ReadTrayFolders()
    {
        var marked = new List<string>();
        try { foreach (string path in ReadMarked()) marked.Add(Plain(path)); }
        catch (Exception ex) { TryLog(ex); }
        return marked;
    }

    internal static string TrayUpdateVersion()
    {
        try
        {
            string path = Path.Combine(DataDirPath(), "update_available.txt");
            if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8).Trim();
        }
        catch (Exception ex) { TryLog(ex); }
        return "";
    }

    internal static List<TrayMenuItem> BuildTrayMenuItems(List<string> marked, bool paused, bool watching, string latest)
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
        stopWatch.Enabled = watching;
        items.Add(stopWatch);

        // 顺序按用户 2026-11-24 指定的分组：
        //   已标记的文件夹 ─┬─ 立即巡检 / 清理复制 / 暂停巡检 ─┬─ 打开数据目录 / 退出守护
        //                   └ 打开管理（单独一组）             └ 退出（单独一组）
        items.Add(TrayMenuItem.Sep());
        // 有新版本时在「打开管理」上方插一条更新提示（下载箭头 + 发现新版本 X），
        // 点击行为和气泡一致：打开管理台（到「常规」页检查/安装），不擅自下载。
        if (!string.IsNullOrEmpty(latest))
            items.Add(TrayMenuItem.Item("发现新版本 " + latest, TrayCmdUpdate, "\uE896"));
        items.Add(TrayMenuItem.Item("打开管理", TrayCmdOpen, "\uE713"));

        items.Add(TrayMenuItem.Sep());
        items.Add(TrayMenuItem.Item("退出", TrayCmdQuit, "\uE7E8"));
        return items;
    }

    internal static void RunTrayCommand(int cmd, List<string> marked)
    {
        try
        {
            switch (cmd)
            {
                case TrayCmdOpen:
                    App.ShowManager();
                    break;

                case TrayCmdUpdate:
                    App.ShowManager("general");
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
                    Engine.Paused = !Engine.Paused;
                    App.CurrentMain?.RefreshBackgroundStatus();
                    break;

                case TrayCmdDataDir:
                    Process.Start("explorer.exe", DataDirPath());
                    break;

                case TrayCmdStopWatch:
                    Engine.StopWatcher();
                    break;

                case TrayCmdQuit:
                    // 保留原语义：只退出托盘，已打开的管理台和守护继续运行。
                    App.SetTrayVisible(false);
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
        catch (Exception ex) { TryLog(ex); }
    }

    /// <summary>「清理复制来的标记…」：选目录 → 递归还原副本 → 弹结果</summary>
    private static async void TrayDemarkDialog()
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
            var result = await System.Threading.Tasks.Task.Run(() => DemarkAndReadResult(folder, id =>
                CmdDemark(new[] { "demark", folder, "quiet", id }) == 0));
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;              // MicaBackdrop / DesktopAcrylicBackdrop
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using FolderMarker.WinUI3.Pages;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    public sealed partial class MainWindow : Window
    {
        private Windows.UI.ViewManagement.UISettings _systemThemeSettings;
        private NotificationStack _notifications;
        private bool _managerVisible = true;
        internal bool ManagerVisible => _managerVisible;
        public MainWindow(string wanted = null)
        {
            this.InitializeComponent();
            RootGrid.Loaded += (s, e) =>
            {
                _notifications = FindDescendantByTypeName(RootGrid, nameof(NotificationStack)) as NotificationStack;
                _notifications?.SetShadowReceiver(ContentFrame);
            };
            UpdateUiState.Changed += SyncUpdateBanner;
            Closed += (s, e) =>
            {
                UpdateUiState.Changed -= SyncUpdateBanner;
                _notifications?.Deactivate();
            };
            SyncUpdateBanner();

            // 所有窗口的标题栏与任务切换图标共用应用图标。
            WindowIcon.Apply(this, AppIconImage);

            // 侧边栏用微软 Fluent Emoji 3D 资源（Windows 11 同风格），颜色/光影都在 PNG 里
            SetSidebarIcon(IconGeneral, "general.png");
            SetSidebarIcon(IconMarks, "marks.png");
            SetSidebarIcon(IconNotes, "log.png");
            SetSidebarIcon(IconDaemon, "daemon.png");
            SetSidebarIcon(IconRoots, "roots.png");
            SetSidebarIcon(IconLog, "log.png");
            SetSidebarIcon(IconAppearance, "appearance.png");
            SetSidebarIcon(IconSettings, "settings.png");
            SetSidebarIcon(IconAbout, "about.png");

            // 诊断钩子：FM_UITEST=1 时跑一次「await Task.Run 之后再碰 XAML」的自检，
            // 用来确认 UI 线程的 SynchronizationContext 是否把续体拉回了 UI 线程。
            if (Environment.GetEnvironmentVariable("FM_UITEST") == "1")
            {
                _ = UiContinuationSelfTest();
            }

            // 主题：0 跟随系统 / 1 浅色 / 2 深色（写入 settings.txt，和引擎共享）
            int theme = 0;
            try { theme = Engine.GetSetting("Theme", 0); } catch { }
            Engine.ApplyMenuIcon(Engine.MenuIconStyle);

            // 系统切换深/浅色时，如果设置是「跟随系统」就跟着刷（否则要重启才变）
            try
            {
                _systemThemeSettings = new Windows.UI.ViewManagement.UISettings();
                _systemThemeSettings.ColorValuesChanged += OnSystemColorsChanged;
            }
            catch { }

            // 窗口材质：云母 / 云母 Alt / 轻薄亚克力 / 标准亚克力 / 纯色，设置页可即时切换
            // 启动时直接到位，不做过渡动画（否则开窗先闪一层底色）
            ApplyMaterial(Engine.GetSetting("Material", 0));

            // 窗口失活时材质会自动变淡，告诉控制器当前是否活动，行为才和系统窗口一致；
            // 「非活动变淡」关掉时恒按活动算，材质不再随激活状态变化
            try
            {
                Activated += (s, e) => _backdrop?.SetInputActive(
                    Engine.GetSetting("InactiveFade", 1) == 0 || e.WindowActivationState != WindowActivationState.Deactivated);
            }
            catch { }

            // 自绘标题栏：内容延伸到非客户区，标题栏底色就是 Mica，
            // 不然系统会在顶部画一条白/黑条，和下面的材质断开（DeskBox 那种观感就是这一步）
            try
            {
                WindowTitleBar.Apply(this, AppTitleBar);
                // 启动时也走同一个 ApplyTheme，和设置页里切换的行为完全一致
                ApplyTheme(theme);
            }
            catch { }

            // 窗口最小尺寸 600×400。1.6 没有 OverlappedPresenter.PreferredMinimumWidth（1.7 才有）。
            // 走 Win32 的 WM_GETMINMAXINFO：系统拖拽时自己就知道拖不动，和拖拽零冲突。
            // （不能在 SizeChanged 里 Resize 弹回——拖拽中每帧都和系统拖拽打架，
            //   就会出现「一直闪尺寸、闪白」的抖动。）
            // 侧边栏收缩不用管：NavigationView 的 PaneDisplayMode="Auto" 自带
            // ≥1008 完整 / 640~1007 只留图标 / <640 只留汉堡 的分级行为。
            try { InstallMinSizeLimit(600, 400); } catch { }

            // 拖拽调大小闪白/闪黑：WinUI 3 平台 bug，把窗口类背景刷设成主题底色，
            // 让合成器先露出的那一帧是页面色而非白/黑（详见 ApplyResizeBackground）。
            try
            {
                _eraseDark = CurrentElementTheme() == ElementTheme.Dark;
                ApplyResizeBackground();
            }
            catch { }

            // 侧边栏浮层底色：展开前 PaneOpening 就换好底色（不闪），收起/换挡后还原。
            // Loaded 后模板里才有 SplitView，所以加载完再补一次
            try
            {
                UpdatePaneOverlayBackdrop();
                Nav.Loaded += (s, e) => UpdatePaneOverlayBackdrop();
                Nav.PaneOpening += (s, e) => UpdatePaneOverlayBackdrop();
                Nav.PaneClosed += (s, e) => UpdatePaneOverlayBackdrop();
                Nav.DisplayModeChanged += (s, e) => UpdatePaneOverlayBackdrop();
            }
            catch { }

            // 窗口尺寸：记住上次大小（默认 1180×760），居中打开，下限就是最小尺寸
            int w = Math.Max(600, Engine.GetSetting("WindowWidth", 1180));
            int h = Math.Max(400, Engine.GetSetting("WindowHeight", 760));
            try
            {
                var aw = this.AppWindow;
                aw.Resize(new Windows.Graphics.SizeInt32(w, h));
                var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                    aw.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
                if (area != null)
                {
                    var r = area.WorkArea;
                    aw.Move(new Windows.Graphics.PointInt32(
                        r.X + Math.Max(0, (r.Width - w) / 2), r.Y + Math.Max(0, (r.Height - h) / 2)));
                }
            }
            catch { }

            // 关窗时保存尺寸（最大化时 AppWindow.Size 仍是还原尺寸，可直接存）
            try
            {
                this.Closed += (s, e) =>
                {
                    if (_systemThemeSettings != null)
                    {
                        _systemThemeSettings.ColorValuesChanged -= OnSystemColorsChanged;
                        _systemThemeSettings = null;
                    }
                    SaveWindowSize();
                };
            }
            catch { }

            // 每次从常驻进程新建窗口时仅使用本次请求的页面，而非进程启动时的命令行。
            NavigationViewItem target = null;
            if (!string.IsNullOrEmpty(wanted))
            {
                foreach (var obj in Nav.MenuItems)
                {
                    var nvi = obj as NavigationViewItem;
                    if (nvi != null && string.Equals(nvi.Tag as string, wanted, StringComparison.OrdinalIgnoreCase)) { target = nvi; break; }
                }
                if (target == null)
                    foreach (var obj in Nav.FooterMenuItems)
                    {
                        var nvi = obj as NavigationViewItem;
                        if (nvi != null && string.Equals(nvi.Tag as string, wanted, StringComparison.OrdinalIgnoreCase)) { target = nvi; break; }
                    }
            }
            Nav.SelectedItem = target ?? (NavigationViewItem)Nav.MenuItems[0];

            // 启动检查可在「常规」关闭。发现新版后在标题栏下方提示，不打断当前操作。
            if (Engine.GetSetting("AutoUpdate", 1) == 1) _ = CheckUpdateOnStartup();
        }

        private async Task CheckUpdateOnStartup()
        {
            await Task.Delay(1800);
            if (App.CurrentMain == this && _managerVisible && Engine.GetSetting("AutoUpdate", 1) == 1)
                await CheckUpdateAsync(startup: true);
        }

        internal async Task CheckUpdateAsync(bool startup = false, bool acceptUpdate = false)
        {
            if (!_managerVisible) return;
            async Task<bool> Confirm(string latest)
            {
                if (App.CurrentMain != this || !_managerVisible || RootGrid.XamlRoot == null) return false;
                // 启动检查只负责提示；点击横条是明确的更新操作，不再弹第二层确认框。
                if (startup) return false;
                if (acceptUpdate) return true;
                var dlg = new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    Title = "发现新版本",
                    Content = "最新版本 " + latest + "，是否现在从 GitHub 下载并安装？",
                    PrimaryButtonText = "下载并安装",
                    CloseButtonText = "稍后",
                    DefaultButton = ContentDialogButton.Primary
                };
                return await Dialogs.ShowAsync(dlg) == ContentDialogResult.Primary;
            }

            var (result, detail) = await UpdateUiState.RunAsync(
                () => global::Program.CheckForUpdate(writeLog: true),
                () => Engine.RunEngine("update install", true),
                () => Engine.ReadLogTail("update.log", 12), Confirm);
            if ((App.CurrentMain != this || !_managerVisible) && result != UpdateResult.Started) return;
            string title, message;
            switch (result)
            {
                case UpdateResult.Started:
                    await Task.Delay(600); // 让常规页渲染安装状态，再释放文件锁
                    App.ShutdownResident();
                    return;
                case UpdateResult.InstallFailed:
                    title = "更新失败";
                    message = "未能启动安装程序。可稍后重试，或到 GitHub Releases 手动下载安装。\r\n\r\n" + detail;
                    break;
                case UpdateResult.CheckFailed when !startup:
                    title = "检查失败";
                    message = "无法获取版本信息，请稍后重试。\r\n\r\n" + detail;
                    break;
                case UpdateResult.Current when !startup:
                    title = "已是最新";
                    message = "没有可用更新。";
                    break;
                default: return;
            }
            await Dialogs.ShowAsync(new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = title, Content = message, CloseButtonText = "知道了"
            });
        }

        private void SyncUpdateBanner()
        {
            string version = UpdateUiState.AvailableVersion;
            bool available = !string.IsNullOrWhiteSpace(version);
            UpdateBannerMessage.Text = available
                ? $"检测到新版本 {version}，建议更新" : "";
            UpdateBanner.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void UpdateBanner_Click(object sender, RoutedEventArgs e)
        {
            await CheckUpdateAsync(acceptUpdate: true);
        }

        private void DismissUpdateBanner_Click(object sender, RoutedEventArgs e)
        {
            UpdateUiState.DismissAvailableVersion();
        }

        private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            var item = args.SelectedItem as NavigationViewItem;
            if (item == null) return;
            Type page = typeof(MarksPage);
            switch ((string)item.Tag)
            {
                case "general": page = typeof(GeneralPage); break;
                case "notes": page = typeof(NotesPage); break;
                case "daemon": page = typeof(DaemonPage); break;
                case "roots": page = typeof(RootsPage); break;
                case "log": page = typeof(LogPage); break;
                case "appearance": page = typeof(AppearancePage); break;
                case "settings": page = typeof(SettingsPage); break;
                case "about": page = typeof(AboutPage); break;
            }
            if (ContentFrame.CurrentSourcePageType != page)
                ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        }

        private long _lastPaneToggleTicks;

        /// <summary>
        /// 标题栏汉堡按钮：切换侧边栏展开/收起。
        /// （NavView 自带的汉堡在 Minimal 模式会浮在内容区左上角压住页面标题，
        ///   已用 IsPaneToggleButtonVisible=False 关掉，改用标题栏这颗。）
        /// 250ms 防抖：双击会连发两次 Click，不防抖的话面板刚开又关。
        /// </summary>
        private void PaneToggle_Click(object sender, RoutedEventArgs e)
        {
            long now = Environment.TickCount64;
            if (now - _lastPaneToggleTicks < 250) { return; }
            _lastPaneToggleTicks = now;
            try { Nav.IsPaneOpen = !Nav.IsPaneOpen; } catch { }
        }

        // ---------------- 自绘标题栏 ----------------

        /// <summary>常驻的材质宿主：SystemBackdrop 只赋它一次，切材质在内部换控制器，不闪。</summary>
        private BackdropHost _backdrop;

        /// <summary>当前材质编号，切主题时要按它重算内容层底色。</summary>
        private int _material;

        // ---------------- 最小尺寸（WM_GETMINMAXINFO） ----------------
        // 拖拽下限交给系统：在 WM_GETMINMAXINFO 里填 ptMinTrackSize，
        // 系统拖拽时自己就知道拖不动，不会和应用打架（SizeChanged 里弹回会闪）。

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private WndProcDelegate _minSizeWndProc;   // 持有引用防 GC，被回收会崩
        private IntPtr _minSizeOldWndProc;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        private const int GWLP_WNDPROC = -4;
        private const int WM_CLOSE = 0x0010;
        private const int WM_GETMINMAXINFO = 0x0024;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;   // 双击非客户区（标题栏）→ 默认最大化

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(uint color);   // COLORREF = 0x00BBGGRR

        private const int GCLP_HBRBACKGROUND = -10;

        [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
        private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        // WinUI 3 拖拽调大小闪白/闪黑是平台级已知 bug（microsoft-ui-xaml#5148，
        // 多年未修）：窗口通过 DirectComposition 渲染，拖拽时合成器会先露出一块
        // 比 XAML 内容更大/更小的帧，露出的是「窗口类背景」，系统默认白色——
        // 深浅色都白就是这个原因。之前试图拦 WM_ERASEBKGND / 子类化内容桥子窗口
        // 都是错的：那块根本不走主窗口的 GDI 擦除路径。
        // 社区与微软官方都确认的唯一有效缓解：把窗口类背景刷设成主题底色，
        // 露出的帧就是页面颜色而非刺眼的白/黑。画刷由窗口类持有，必须常驻不删。
        private static IntPtr _darkBrush, _lightBrush; // 按窗口类复用，关闭重开管理台不会累积 GDI 句柄
        private bool _eraseDark;                       // 当前深浅色（ctor/ApplyTheme 维护）

        /// <summary>
        /// 把窗口类背景刷设成当前主题底色（浅 F3F3F3 / 深 202020），
        /// 拖拽 resize 露出的帧就是页面色。深浅色各保留一把画刷供窗口类复用。
        /// </summary>
        private void ApplyResizeBackground()
        {
            try
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                if (hwnd == IntPtr.Zero) { return; }
                // COLORREF = 0x00BBGGRR；F3F3F3 灰度 R=G=B，字节序无关
                ref IntPtr brush = ref (_eraseDark ? ref _darkBrush : ref _lightBrush);
                if (brush == IntPtr.Zero) brush = CreateSolidBrush(_eraseDark ? 0x00202020u : 0x00F3F3F3u);
                SetClassLongPtr(hwnd, GCLP_HBRBACKGROUND, brush);
            }
            catch { }
        }

        /// <summary>
        /// 给主窗口装上窗口过程钩子：
        /// 1) WM_CLOSE —— 有后台角色时隐藏管理台而不是销毁，之后复用同一窗口；
        /// 2) WM_GETMINMAXINFO —— 拖拽最小尺寸 600×400（逻辑像素，自动按 DPI 换算）；
        /// 3) 吞掉「双击汉堡按钮」的 WM_NCLBUTTONDBLCLK —— 标题栏是 SetTitleBar 注册的
        ///    caption 区，双击会被系统当标题栏双击去最大化；但汉堡按钮是交互控件，
        ///    双击它不该动窗口。标题栏其余区域保留双击最大化的系统行为。
        /// </summary>
        private void InstallMinSizeLimit(int minW, int minH)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) { return; }

            _minSizeWndProc = (hWnd, msg, wParam, lParam) =>
            {
                // 托盘/守护模式下关闭管理台只隐藏窗口，保留这棵 XAML 树供下次复用，
                // 避免反复创建/销毁 WinUI 窗口时原生资源与 GDI 句柄持续累积。
                if (msg == WM_CLOSE && App.TryHideManager(this)) return IntPtr.Zero;

                if (msg == WM_NCLBUTTONDBLCLK)
                {
                    try
                    {
                        long packed = lParam.ToInt64();
                        int sx = (short)(packed & 0xFFFF);          // lParam = 屏幕坐标
                        int sy = (short)((packed >> 16) & 0xFFFF);
                        if (IsOverPaneToggle(sx, sy)) { return IntPtr.Zero; }   // 汉堡上：吞掉，不最大化
                    }
                    catch { }
                }
                else if (msg == WM_GETMINMAXINFO && lParam != IntPtr.Zero)
                {
                    // 先让原窗口过程填好默认值（最大化等约束），再只覆盖拖拽下限
                    var ret = CallWindowProc(_minSizeOldWndProc, hWnd, msg, wParam, lParam);
                    try
                    {
                        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                        double scale = 1.0;
                        uint dpi = GetDpiForWindow(hWnd);
                        if (dpi >= 96) { scale = dpi / 96.0; }
                        mmi.ptMinTrackSize.X = (int)Math.Round(minW * scale);
                        mmi.ptMinTrackSize.Y = (int)Math.Round(minH * scale);
                        Marshal.StructureToPtr(mmi, lParam, true);
                    }
                    catch { }
                    return ret;
                }
                return CallWindowProc(_minSizeOldWndProc, hWnd, msg, wParam, lParam);
            };

            _minSizeOldWndProc = SetWindowLongPtr(hwnd, GWLP_WNDPROC,
                Marshal.GetFunctionPointerForDelegate(_minSizeWndProc));
        }

        /// <summary>屏幕坐标是否落在标题栏汉堡按钮上（含按钮内边距）。</summary>
        private bool IsOverPaneToggle(int screenX, int screenY)
        {
            try
            {
                var btn = PaneToggleBtn;
                if (btn == null || btn.ActualWidth <= 0) { return false; }
                double scale = 1.0;
                try { scale = RootGrid.XamlRoot.RasterizationScale; } catch { }
                // 按钮在 XAML 树里的客户区偏移（DIP）→ 物理像素
                var origin = btn.TransformToVisual(RootGrid)
                    .TransformPoint(new Windows.Foundation.Point(0, 0));
                // 屏幕坐标 → 客户区物理坐标
                var pt = new POINT { X = screenX, Y = screenY };
                if (!ScreenToClient(WinRT.Interop.WindowNative.GetWindowHandle(this), ref pt)) { return false; }
                double x0 = origin.X * scale, y0 = origin.Y * scale;
                double x1 = x0 + btn.ActualWidth * scale, y1 = y0 + btn.ActualHeight * scale;
                return pt.X >= x0 && pt.X <= x1 && pt.Y >= y0 && pt.Y <= y1;
            }
            catch { return false; }
        }

        /// <summary>
        /// 标题栏按钮（最小化/最大化/关闭）跟着 Mica 走：背景全透明，前景按主题反色。
        /// 不设的话深色主题下会是一块跟背景拧着的白底。
        /// Tall 把标题栏高度提到 48，和 AppTitleBar 那行对齐，按钮才会垂直居中。
        /// </summary>
        private void ApplyTitleBarColors(bool dark)
        {
            try
            {
                WindowTitleBar.UpdateColors(this, dark);
            }
            catch { }
        }

        /// <summary>
        /// 应用主题（0 跟随系统 / 1 浅色 / 2 深色）。设置页下拉一改就调这里，立即生效，
        /// 不需要重启窗口。
        ///
        /// Mica 材质只跟随**系统**主题，不跟 XAML 的 RequestedTheme；所以应用内主题和系统
        /// 不一致时（比如系统浅色、这里选深色）必须换掉 Mica，否则标题栏那圈会是浅色、
        /// 内容和它拼出一道割裂的边。这里用纯色底兜住。
        /// </summary>
        private static void SetSidebarIcon(BitmapIcon icon, string fileName)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "icons", "sidebar-fluent", fileName);
                if (File.Exists(path)) icon.UriSource = new Uri(path);
            }
            catch { }
        }

        /// <summary>
        /// 应用窗口材质：0 云母 / 1 云母 Alt / 2 轻薄亚克力 / 3 标准亚克力 / 4 纯色。
        /// 设置页下拉一改就调这里，硬切（不做渐变过渡）。
        ///
        /// ★ Window.SystemBackdrop 只在第一次赋一次，之后切材质都交给 BackdropHost 原地换控制器，
        ///   否则每次赋值都会先摘掉旧控制器，那一帧窗口没材质，肉眼就是"闪一下"。
        /// </summary>
        public void ApplyMaterial(int material)
        {
            try
            {
                _backdrop ??= new BackdropHost(material, CurrentElementTheme());

                if (!ReferenceEquals(SystemBackdrop, _backdrop))
                {
                    SystemBackdrop = _backdrop;
                }

                // 顺序有讲究，不然会闪一帧白/黑：
                // - 进「纯色」：先把内容层底色铺好，再摘掉材质控制器；
                // - 出「纯色」/换别的：先挂上新材质，再把底色清掉。
                if (material == 4)
                {
                    _material = 4;
                    ApplyContentBackdropTint();
                    _backdrop.SetMaterial(4);
                }
                else
                {
                    _backdrop.SetMaterial(material);
                    _material = material;
                    ApplyContentBackdropTint();
                }
            }
            catch
            {
                // 材质不可用（远程桌面 / 关透明效果）时退回云母
                try
                {
                    if (_backdrop != null) { _backdrop.SetMaterial(0); }
                    _material = 0;
                    ApplyContentBackdropTint();
                }
                catch { }
            }
        }

        /// <summary>外观页改了 tint 相关设置后刷新内容层底色（供页面调用）。</summary>
        public void RefreshBackdropTint()
        {
            ApplyContentBackdropTint();
        }

        /// <summary>
        /// 侧边栏面板底色跟着展开状态切换：
        /// - 极简/紧凑模式下点汉堡展开时是「浮层」，必须自带不透明底色（Win11 卡片色），
        ///   否则面板透明、导航文字直接压在页面内容上（观感就是没做完的 bug）；
        /// - Expanded 模式（≥1008 完整侧边栏，面板与内容并排停靠）保持透明，Mica 从导航区透出来。
        /// WinUI 3 的 NavigationView 没有 PaneBackground 属性（1.6 确认无此 API），
        /// 底色在模板里直挂内层 SplitView.PaneBackground，这里下到模板里给它赋本地值覆盖。
        /// </summary>
        private void UpdatePaneOverlayBackdrop()
        {
            try
            {
                // WinUI 3 枚举成员：Minimal（汉堡）/ Compact（窄条）/ Expanded（停靠展开）
                bool overlay = Nav.IsPaneOpen
                    && Nav.DisplayMode != Microsoft.UI.Xaml.Controls.NavigationViewDisplayMode.Expanded;
                // 浮层用不透明主题底色：97% 的卡片色仍会把底下标题大字透出来；
                // 资源查不到时索引器返回 null（不抛异常），所以用 as + 判空兜底
                Microsoft.UI.Xaml.Media.Brush brush;
                if (overlay)
                {
                    brush = Microsoft.UI.Xaml.Application.Current.Resources["SolidBackgroundFillColorBaseBrush"]
                        as Microsoft.UI.Xaml.Media.Brush;
                    if (brush == null)
                    {
                        // Win11 SolidBackgroundFillColorBase 的实测色值（浅 F3 / 深 20）
                        bool dark = CurrentElementTheme() == ElementTheme.Dark;
                        brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(dark
                            ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20)
                            : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
                    }
                }
                else
                {
                    brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
                }

                var splitView = FindDescendantByTypeName(Nav, "SplitView") as Microsoft.UI.Xaml.Controls.SplitView;
                if (splitView != null) { splitView.PaneBackground = brush; }
            }
            catch { }
        }

        /// <summary>按类型名在可视化树里找后代（拿 NavigationView 模板内层的 SplitView）。</summary>
        private static DependencyObject FindDescendantByTypeName(DependencyObject root, string typeName)
        {
            int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                if (child.GetType().Name == typeName) { return child; }
                var hit = FindDescendantByTypeName(child, typeName);
                if (hit != null) { return hit; }
            }
            return null;
        }

        /// <summary>
        /// 内容层底色（画在材质之上、控件之下，半透明所以不挡模糊）：
        /// - 纯色模式：铺主题底色，不透明度由 SolidOpacity 设置控制（0% 全透明）；
        /// - 深色 + 轻薄亚克力：轻薄亚克力极透明，透出亮壁纸会把深色界面冲成一片亮灰、白字看不清，
        ///   这里垫暗色 scrim 压回去（可由 DarkScrim 设置关闭）；
        /// - 材质浓度：再叠一层深/浅色 wash（MaterialDensity 0~100，0=跟系统默认）；
        /// - 其它组合：清空，让材质原样透上来。
        /// 控制器的 TintColor 走不通——传不透明黑/白会把材质整体压成"最强底色"，
        /// TintOpacity 压不住（实测深色云母黑到 RGB(2,2,2)，滑条怎么调都一样），
        /// 所以浓度也走这层内容底色，跟 scrim 用同一条已验证的路径。
        /// </summary>
        private void ApplyContentBackdropTint()
        {
            try
            {
                bool dark = CurrentElementTheme() == ElementTheme.Dark;

                Windows.UI.Color? fill = null;
                if (_material == 4)
                {
                    // 纯色不透明度：0~100%，0% 时窗口完全透明（露出窗口底）
                    int pct = Engine.GetSetting("SolidOpacity", 100);
                    if (pct < 0) { pct = 0; } else if (pct > 100) { pct = 100; }
                    byte a = (byte)(255 * pct / 100);
                    fill = dark ? Windows.UI.Color.FromArgb(a, 0x20, 0x20, 0x20)
                                : Windows.UI.Color.FromArgb(a, 0xF3, 0xF3, 0xF3);
                }
                else if (_material == 2 && dark && Engine.GetSetting("DarkScrim", 1) == 1)
                {
                    fill = Windows.UI.Color.FromArgb(0x73, 0x00, 0x00, 0x00);
                }

                // 材质浓度：深色叠暗、浅色叠亮，越调越"实"；0% 不叠，保持系统默认观感
                int density = Engine.GetSetting("MaterialDensity", 0);
                if (density > 0)
                {
                    int a = Math.Min(220, density * 220 / 100);
                    var wash = dark ? Windows.UI.Color.FromArgb((byte)a, 0x00, 0x00, 0x00)
                                    : Windows.UI.Color.FromArgb((byte)a, 0xFF, 0xFF, 0xFF);
                    fill = fill.HasValue ? CompositeWash(wash, fill.Value) : wash;
                }

                RootGrid.Background = fill.HasValue ? new SolidColorBrush(fill.Value) : null;
            }
            catch { }
        }

        /// <summary>把 wash 叠在底色上（标准 alpha 合成），结果仍是一层 SolidColorBrush。</summary>
        private static Windows.UI.Color CompositeWash(Windows.UI.Color over, Windows.UI.Color under)
        {
            double ao = over.A / 255.0, au = under.A / 255.0;
            double a = ao + au * (1 - ao);
            if (a <= 0) { return Windows.UI.Color.FromArgb(0, 0, 0, 0); }
            byte r = (byte)Math.Round((over.R * ao + under.R * au * (1 - ao)) / a);
            byte g = (byte)Math.Round((over.G * ao + under.G * au * (1 - ao)) / a);
            byte b = (byte)Math.Round((over.B * ao + under.B * au * (1 - ao)) / a);
            return Windows.UI.Color.FromArgb((byte)Math.Round(a * 255), r, g, b);
        }

        /// <summary>当前实际生效的明暗（应用内主题设置 + 系统深浅色换算）。</summary>
        private ElementTheme CurrentElementTheme()
        {
            int theme = CurrentThemeSetting();
            if (theme == 1) return ElementTheme.Light;
            if (theme == 2) return ElementTheme.Dark;
            return IsSystemDarkTheme() ? ElementTheme.Dark : ElementTheme.Light;
        }

        private void OnSystemColorsChanged(Windows.UI.ViewManagement.UISettings sender, object args)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (CurrentThemeSetting() == 0) ApplyTheme(0);
                if (Engine.MenuIconStyle == 0 || Engine.MenuIconStyle == IconStylePolicy.FollowSystem)
                    Engine.ApplyMenuIcon(Engine.MenuIconStyle);
            });
        }

        public void ApplyTheme(int theme)
        {
            bool systemDark = IsSystemDarkTheme();
            bool dark = theme == 2 || (theme == 0 && systemDark);
            try
            {
                RootGrid.RequestedTheme = theme == 1 ? ElementTheme.Light
                    : theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
            }
            catch { }

            // ContentDialog / MenuFlyout / ToolTip 是独立弹层，不继承 RootGrid 的主题，
            // 必须再设应用级主题，否则深色窗口里弹出白色对话框。
            try { AppTheme.ApplyAppLevel(dark); } catch { }

            // 材质控制器默认只跟系统主题，应用内切深浅色时同步过去（云母/亚克力都要）
            try { _backdrop?.SetTheme(CurrentElementTheme()); } catch { }

            // 纯色底色 / 深色亚克力 scrim / 材质浓度 wash 都要跟着深浅色重算
            try { ApplyContentBackdropTint(); } catch { }

            // 侧边栏浮层底色是主题卡片色，深浅色切换后要重取
            try { UpdatePaneOverlayBackdrop(); } catch { }

            // resize 露出的那一帧颜色要跟着深浅色换（窗口类背景刷）
            try { _eraseDark = dark; ApplyResizeBackground(); } catch { }

            // 材质会跟着窗口深色标志自动切；用户选「纯色」时没有控制器，
            // 这里不能无条件补 Mica，否则纯色选项会失效。
            ApplyTitleBarColors(dark);
        }

        private static int CurrentThemeSetting()
        {
            try { return Engine.GetSetting("Theme", 0); }
            catch { return 0; }
        }

        /// <summary>供取色器窗口复用：它是独立进程，靠轮询设置 + 这个判断跟随主题。</summary>
        internal static bool IsSystemDarkTheme()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                object v = k?.GetValue("AppsUseLightTheme");
                return v is int i && i == 0;
            }
            catch { return false; }
        }

        // ---------------- 全局快捷键 ----------------

        private void Refresh_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            (ContentFrame.Content as IRefreshable)?.Refresh();
            args.Handled = true;
        }

        private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            NavigateTo("marks");
            (ContentFrame.Content as MarksPage)?.FocusSearch();
            args.Handled = true;
        }

        internal void HideForBackground()
        {
            if (!_managerVisible) return;
            SaveWindowSize();
            _managerVisible = false;
            (ContentFrame.Content as MarksPage)?.SetManagerVisible(false);
            _notifications?.Deactivate();
            _backdrop?.Suspend();
            try { AppWindow.Hide(); } catch { }
        }

        internal void ShowFromBackground()
        {
            if (!_managerVisible)
            {
                _managerVisible = true;
                try { AppWindow.Show(); } catch { }
                _backdrop?.Resume();
                _notifications?.Activate();
                (ContentFrame.Content as MarksPage)?.SetManagerVisible(true);
            }
            RefreshBackgroundStatus();
        }

        private void SaveWindowSize()
        {
            try
            {
                var size = AppWindow.Size;
                if (size.Width >= 600 && size.Height >= 400)
                {
                    Engine.SetSetting("WindowWidth", size.Width);
                    Engine.SetSetting("WindowHeight", size.Height);
                }
            }
            catch { }
        }

        internal void RefreshBackgroundStatus()
        {
            if (!_managerVisible) return;
            if (ContentFrame.Content is DaemonPage daemon) daemon.Refresh();
            if (ContentFrame.Content is GeneralPage general) general.RefreshBackgroundStatus();
        }

        internal void NavigateTo(string tag)
        {
            foreach (var obj in Nav.MenuItems)
            {
                var nvi = obj as NavigationViewItem;
                if (nvi != null && string.Equals(nvi.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                {
                    Nav.SelectedItem = nvi;
                    return;
                }
            }
            foreach (var obj in Nav.FooterMenuItems)
            {
                var nvi = obj as NavigationViewItem;
                if (nvi != null && string.Equals(nvi.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                {
                    Nav.SelectedItem = nvi;
                    return;
                }
            }
        }

        // ---------------- 拖文件夹进窗口 → 用当前颜色标色 ----------------

        private void Root_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "用当前颜色标记";
                e.DragUIOverride.IsCaptionVisible = true;
            }
            else
            {
                e.AcceptedOperation = DataPackageOperation.None;
            }
        }

        private async void Root_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.Handled = true;

            List<string> dirs = new List<string>();
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var it in items)
                {
                    if (it is StorageFolder folder && !string.IsNullOrEmpty(folder.Path))
                        dirs.Add(folder.Path);
                }
            }
            catch { }

            if (dirs.Count == 0)
            {
                await ShowInfo("只能标记文件夹", "拖进来的是文件。标记功能作用于文件夹。");
                return;
            }

            string color = MarksPage.DropColorToken;
            if (string.IsNullOrEmpty(color)) color = "red";

            int ok = 0;
            await System.Threading.Tasks.Task.Run(() =>
            {
                foreach (string d in dirs)
                {
                    if (d.IndexOf('"') >= 0) continue;
                    if (Engine.RunEngine($"set {color} \"{d}\" quiet", true)) ok++;
                }
            });

            NavigateTo("marks");
            (ContentFrame.Content as IRefreshable)?.Refresh();

            await ShowInfo(ok > 0 ? "已标记" : "标记失败",
                ok > 0
                    ? $"已用「{Engine.ColorTitleOf(color)}」标记 {ok} 个文件夹。"
                    : "引擎没有返回成功，可以到「日志」页查看记录。");
        }

        private async System.Threading.Tasks.Task ShowInfo(string title, string content)
        {
            try
            {
                var dlg = new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    Title = title,
                    Content = content,
                    CloseButtonText = "知道了"
                };
                await dlg.ShowAsync();
            }
            catch { }
        }

        /// <summary>
        /// 自检：模拟「await Task.Run 之后回调里碰 XAML」这条会崩的路径。
        /// 续体若落在线程池线程，new TextBlock().Text=... 会抛 RPC_E_WRONG_THREAD；
        /// 装了 DispatcherQueueSynchronizationContext 之后续体应回到 UI 线程。
        /// </summary>
        private async System.Threading.Tasks.Task UiContinuationSelfTest()
        {
            int uiThread = Environment.CurrentManagedThreadId;
            try
            {
                await System.Threading.Tasks.Task.Delay(600);
                await System.Threading.Tasks.Task.Run(() => System.Threading.Thread.Sleep(250));
                int afterThread = Environment.CurrentManagedThreadId;

                var probe = new TextBlock();          // 非 UI 线程会在这里抛 0x8001010E
                probe.Text = "probe";

                App.LogLine("UITEST PASS  uiThread=" + uiThread + " afterAwait=" + afterThread);
            }
            catch (Exception ex)
            {
                App.LogCrash("UITEST FAIL", ex);
            }
        }
    }

    /// <summary>页面刷新约定：F5 与拖放完成后的刷新都走这里。</summary>
    public interface IRefreshable
    {
        void Refresh();
    }
}


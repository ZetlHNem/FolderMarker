using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading;
using FolderMarker.WinUI3.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Windows.Foundation;
using Windows.Graphics;

namespace FolderMarker.WinUI3
{
    /// <summary>整个常驻期共用一个隐藏的 XAML 锚点。只有兼容探针才写结果文件并退出。</summary>
    internal sealed class TrayMenuWindow
    {
        // 鼠标触发的 NarrowPadding 会把行高压到 32 DIP。保持原菜单的 40 DIP，仍允许大字号撑高。
        private const double MenuItemMinHeight = 40;
        private readonly Window _anchor;
        private readonly Button _root;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
        private MenuFlyout _flyout;
        private List<string> _cachedFolders;
        private (ElementTheme Theme, bool Paused, bool Watching, string Update) _cachedState;
        private Action<int> _completed;
        private int _result;
        private FlyoutPlacementMode _placement = FlyoutPlacementMode.BottomEdgeAlignedLeft;
        private long _ignoreUntil;
        private Mutex _probeMutex;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")]
        private static extern int GetWindowLongW(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLongW(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const uint LWA_ALPHA = 0x00000002;
        private const int WS_CAPTION = 0x00C00000;
        private const int WS_THICKFRAME = 0x00040000;
        private const int WS_SYSMENU = 0x00080000;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_FRAMECHANGED = 0x0020;

        /// <summary>1x1 的锚点窗口不需要标题栏/边框，否则鼠标扫过时会露出最小化按钮和提示。</summary>
        private static void MakeBorderless(Window w)
        {
            try
            {
                IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(w);
                // 工具窗口样式：不占任务栏按钮，也不会在 Alt+Tab 里露出来
                int exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
                SetWindowLongW(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_LAYERED);
                int style = GetWindowLongW(hwnd, GWL_STYLE);
                SetWindowLongW(hwnd, GWL_STYLE, style & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU));
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
                // 1x1 锚点窗口要彻底不可见：只靠 Button.Opacity=0，窗口本身那一个像素
                // 仍会画成白色，贴在菜单左下角就是个白点。整窗 alpha=0 才干净；
                // MenuFlyout 是独立弹出窗口，不受这个 alpha 影响。
                SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
            }
            catch { }
        }

        internal TrayMenuWindow(Window anchor = null)
        {
            _anchor = anchor ?? new Window();
            WindowIcon.Apply(_anchor);
            _root = new Button
            {
                Width = 1, Height = 1, Opacity = 0,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0), Padding = new Thickness(0)
            };
            _anchor.Content = _root;
            _anchor.ExtendsContentIntoTitleBar = true;
            _anchor.AppWindow.IsShownInSwitchers = false;
            MakeBorderless(_anchor);
            _anchor.AppWindow.Closing += (_, e) =>
            {
                e.Cancel = true;
                Cancel();
            };
            _timer.Tick += (_, _) => Cancel();
        }

        internal void Show(int x, int y)
        {
            if (_completed != null || Environment.TickCount64 < _ignoreUntil) return;
            var marked = global::Program.ReadTrayFolders();
            Open(marked, x, y, command =>
            {
                if (command > 0) App.Post(() => global::Program.RunTrayCommand(command, marked));
            });
        }

        internal void ShowAndExit(string path, int x, int y)
        {
            void ExitWith(int cmd)
            {
                try { TrayMenuResult.Write(path, cmd); }
                catch (Exception ex) { App.LogCrash("TrayMenu result", ex); }
                Application.Current.Exit();
            }
            _probeMutex = new Mutex(true, @"Local\FolderMarkerTrayMenuSingleton", out bool created);
            if (!created) { ExitWith(0); return; }
            try
            {
                var folders = Path.GetFileName(path).StartsWith("result-", StringComparison.Ordinal)
                    ? TrayMenuResult.ReadFolders(path) : global::Program.ReadTrayFolders();
                Open(folders, x, y, ExitWith);
            }
            catch (Exception ex) { App.LogCrash("TrayMenu probe", ex); ExitWith(-1); }
        }

        internal void Open(List<string> marked, int x, int y, Action<int> completed)
        {
            if (_completed != null) return;
            _completed = completed;
            _result = 0;
            try
            {
                _timer.Start();
                if (x == int.MinValue || y == int.MinValue)
                {
                    GetCursorPos(out POINT pt);
                    x = pt.X; y = pt.Y;
                }
                _anchor.AppWindow.MoveAndResize(new RectInt32(x, y, 1, 1));
                _placement = PreferredPlacementAt(x, y);
                var state = (Theme: AppTheme.Current, Paused: Engine.Paused, Watching: Engine.IsWatcherRunning(),
                    Update: global::Program.TrayUpdateVersion());
                // 按内容和顺序比较，不用时间戳猜测清单是否变化；仅保留最近一份控件树。
                if (_flyout == null || _cachedState != state || !_cachedFolders.SequenceEqual(marked))
                {
                    AppTheme.ApplyToWindow(_anchor, state.Theme);
                    var menu = new MenuFlyout();
                    if (DesktopAcrylicController.IsSupported() &&
                        Application.Current.Resources.TryGetValue("DefaultMenuFlyoutPresenterStyle", out var resource) &&
                        resource is Style defaultStyle)
                    {
                        var style = new Style(typeof(MenuFlyoutPresenter)) { BasedOn = defaultStyle };
                        style.Setters.Add(new Setter(MenuFlyoutPresenter.SystemBackdropProperty, new TrayMenuBackdrop()));
                        menu.MenuFlyoutPresenterStyle = style;
                    }
                    foreach (var item in global::Program.BuildTrayMenuItems(marked, state.Paused, state.Watching, state.Update))
                        menu.Items.Add(Convert(item));
                    _flyout = menu;
                    _cachedState = state;
                    _cachedFolders = marked;
                }
                _flyout.Closed += OnClosed;
                _anchor.Activate();
                // 首次显示必须等 XamlRoot 就绪。再次显示时 Loaded 可能不会重新触发。
                if (_root.IsLoaded) ShowFlyout();
                else _root.Loaded += OnLoaded;
            }
            catch (Exception ex) { App.LogCrash("TrayMenu.Open", ex); Finish(-1); }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _root.Loaded -= OnLoaded;
            if (_completed != null) ShowFlyout();
        }

        private static FlyoutPlacementMode PreferredPlacementAt(int x, int y)
        {
            try
            {
                // Fix the side before the entrance animation starts. Letting WinUI first
                // try below a bottom-docked tray icon and then flip above can reverse the
                // animation direction when the same MenuFlyout is opened again.
                var area = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest);
                if (area != null)
                {
                    var work = area.WorkArea;
                    long spaceAbove = (long)y - work.Y;
                    long spaceBelow = (long)work.Y + work.Height - y;
                    return spaceAbove >= spaceBelow
                        ? FlyoutPlacementMode.TopEdgeAlignedLeft
                        : FlyoutPlacementMode.BottomEdgeAlignedLeft;
                }
            }
            catch { }

            return FlyoutPlacementMode.BottomEdgeAlignedLeft;
        }

        private void ShowFlyout()
        {
            try
            {
                // 右键来自 Explorer；每次重用隐藏锚点都要重新请求前台，保证键盘和点外关闭正常。
                ManagerInstance.Restore(WinRT.Interop.WindowNative.GetWindowHandle(_anchor));
                _flyout.Placement = _placement;
                _root.Focus(FocusState.Programmatic);
                _flyout.ShowAt(_root, new FlyoutShowOptions
                {
                    Position = new Point(0, 0), Placement = _placement
                });
            }
            catch (Exception ex) { App.LogCrash("TrayMenu.ShowFlyout", ex); Finish(-1); }
        }

        private void OnClosed(object sender, object args)
        {
            if (ReferenceEquals(sender, _flyout)) Finish(_result);
        }

        internal void Cancel()
        {
            if (_completed == null) return;
            _result = 0;
            try { _flyout?.Hide(); } catch { }
            Finish(0);
        }

        private void Finish(int result)
        {
            var done = _completed;
            if (done == null) return;
            _completed = null;
            _ignoreUntil = Environment.TickCount64 + 400;
            _timer.Stop();
            _root.Loaded -= OnLoaded;
            if (_flyout != null) _flyout.Closed -= OnClosed;
            if (result < 0) ReleaseMenu();
            try { _anchor.AppWindow.Hide(); } catch { }
            done(result);
        }

        internal void ReleaseMenu()
        {
            Cancel();
            _flyout = null;
            _cachedFolders = null;
        }

        // 只在托盘弹层连接期间视为活动，避免隐藏锚点短暂失焦时亚克力变为纯色。
        // 深浅色、高对比度、系统关闭透明效果时的回退和连接释放仍由 WinUI 管理。
        private sealed class TrayMenuBackdrop : DesktopAcrylicBackdrop
        {
            protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
            {
                base.OnTargetConnected(target, root);
                KeepMenuActive(target, root);
            }

            protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
            {
                base.OnDefaultSystemBackdropConfigurationChanged(target, root);
                KeepMenuActive(target, root);
            }

            private void KeepMenuActive(ICompositionSupportsSystemBackdrop target, XamlRoot root)
            {
                var config = GetDefaultSystemBackdropConfiguration(target, root);
                if (config is { IsInputActive: false }) config.IsInputActive = true;
            }
        }

        private MenuFlyoutItemBase Convert(TrayMenuItem it)
        {
            if (it.IsSeparator) { return new MenuFlyoutSeparator(); }

            if (it.Children != null)
            {
                MenuFlyoutSubItem sub = new MenuFlyoutSubItem { Text = it.Text, MinHeight = MenuItemMinHeight };
                sub.FocusVisualPrimaryThickness = new Thickness(0);
                sub.FocusVisualSecondaryThickness = new Thickness(0);
                if (!string.IsNullOrEmpty(it.Glyph)) { sub.Icon = Glyph(it.Glyph); }
                foreach (TrayMenuItem c in it.Children) { sub.Items.Add(Convert(c)); }
                return sub;
            }

            MenuFlyoutItem mi = new MenuFlyoutItem
            {
                Text = it.Text,
                IsEnabled = it.Enabled,
                MinHeight = MenuItemMinHeight,
                // 菜单一弹出，焦点会落在第一项上；WinUI 默认画一圈 2px 黑框，
                // 和参考样式不一致（Windows 自己的菜单也不画）。这里关掉焦点框，
                // 悬停高亮仍然保留，键盘导航照常。
                FocusVisualPrimaryThickness = new Thickness(0),
                FocusVisualSecondaryThickness = new Thickness(0),
            };
            if (!string.IsNullOrEmpty(it.Glyph)) { mi.Icon = Glyph(it.Glyph); }

            mi.Tag = it.CommandId;
            mi.Click += OnClicked;
            return mi;
        }

        private void OnClicked(object sender, RoutedEventArgs args)
        {
            if (sender is not MenuFlyoutItem { Tag: int cmd } || _completed == null) return;
            _result = cmd;
            try { _flyout.Hide(); } catch { Finish(cmd); }
        }

        private static IconElement Glyph(string glyph)
        {
            return new FontIcon
            {
                Glyph = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons"),
            };
        }
    }
}

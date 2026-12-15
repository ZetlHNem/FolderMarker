using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using FolderMarker.WinUI3.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 托盘右键菜单（WinUI 3 MenuFlyout）。
    ///
    /// 由托盘进程以 `FolderMarker.exe traymenu "<结果文件>"` 临时拉起：WinUI 3 只能在
    /// 进程主线程初始化，托盘主线程是纯 Win32 消息循环，所以必须走独立进程。这里用主线程
    /// 开一个 1x1 的隐形锚点窗口，把 MenuFlyout 锚到鼠标位置；菜单关闭时把选中的命令 id
    /// 写进结果文件并退出，托盘进程读到后执行对应动作。
    /// </summary>
    internal static class TrayMenuWindow
    {
        private static int _result;
        private static string _resultPath;

        // 只允许一个菜单进程活着；另外 60s 无人操作自动关掉，免得托盘被 WaitForExit 永久堵住。
        private static Mutex _menuMutex;
        private static DispatcherTimer _closeTimer;
        private static MenuFlyout _flyout;
        private static bool _finished;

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

        public static void ShowAndExit(string resultPath)
            => ShowAndExit(resultPath, int.MinValue, int.MinValue);

        public static void ShowAndExit(string resultPath, int x, int y)
        {
            _resultPath = resultPath;
            _result = 0;
            _finished = false;

            // 重复拉起时直接退出：写 0 表示「没有选中命令」，托盘不会因此回退到旧的原生菜单。
            try
            {
                _menuMutex = new Mutex(true, @"Local\FolderMarkerTrayMenuSingleton", out bool createdNew);
                if (!createdNew)
                {
                    try { TrayMenuResult.Write(_resultPath, 0); }
                    catch (Exception ex) { App.LogCrash("TrayMenu duplicate result", ex); }
                    try { Application.Current.Exit(); } catch { }
                    return;
                }
            }
            catch { }

            _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _closeTimer.Tick += (s, e) =>
            {
                if (_flyout != null)
                {
                    try { _flyout.Hide(); return; } catch { }
                }
                Finish(false);
            };
            _closeTimer.Start();

            try
            {
                Window w = new Window();
                WindowIcon.Apply(w);
                // 锚点必须是可聚焦控件，否则弹出后键盘焦点不会落到 MenuFlyout 上
                // （表现为方向键/回车全部无效）。1x1 完全透明，看不见。
                Button root = new Button
                {
                    Width = 1,
                    Height = 1,
                    Opacity = 0,
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                };
                w.Content = root;
                w.ExtendsContentIntoTitleBar = true;
                w.AppWindow.IsShownInSwitchers = false;
                MakeBorderless(w);

                // 用托盘传过来的「右键那一刻」坐标；没有传时才退化为当前鼠标位置
                int ax = x, ay = y;
                if (ax == int.MinValue || ay == int.MinValue)
                {
                    GetCursorPos(out POINT pt);
                    ax = pt.X; ay = pt.Y;
                }
                w.AppWindow.MoveAndResize(new RectInt32(ax, ay, 1, 1));
                w.Activate();

                // 必须等内容挂上 XamlRoot 再 ShowAt，否则报 "This element does not have a XamlRoot"。
                root.Loaded += (s, e) => ShowFlyout(root);
            }
            catch (Exception ex)
            {
                App.LogCrash("TrayMenuWindow", ex);
                Finish(true);
            }
        }

        private static void ShowFlyout(Button root)
        {
            try
            {
                root.Focus(FocusState.Programmatic);
                MenuFlyout flyout = Build();
                _flyout = flyout;
                flyout.Closed += (s, e) => Finish(false);
                flyout.ShowAt(root, new FlyoutShowOptions
                {
                    Position = new Point(0, 0),
                    Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                });
            }
            catch (Exception ex)
            {
                App.LogCrash("TrayMenuWindow.ShowFlyout", ex);
                Finish(true);
            }
        }

        private static void Finish(bool failed)
        {
            if (_finished) return;
            _finished = true;
            try { _closeTimer?.Stop(); } catch { }
            try
            {
                if (!string.IsNullOrEmpty(_resultPath))
                {
                    TrayMenuResult.Write(_resultPath, failed ? -1 : _result);
                }
            }
            catch (Exception ex) { App.LogCrash("TrayMenu result", ex); }
            try { Application.Current.Exit(); } catch { }
        }

        private static MenuFlyout Build()
        {
            MenuFlyout flyout = new MenuFlyout();
            // MenuFlyout 不是 FrameworkElement，没有 RequestedTheme；
            // 托盘是独立进程，设应用级主题后整个弹层（含子菜单）都会跟。
            try { AppTheme.ApplyAppLevel(AppTheme.IsDark(AppTheme.Current)); } catch { }
            foreach (TrayMenuItem it in global::Program.BuildTrayMenuItemsForTray(_resultPath))
            {
                flyout.Items.Add(Convert(it, flyout));
            }
            return flyout;
        }

        private static MenuFlyoutItemBase Convert(TrayMenuItem it, MenuFlyout owner)
        {
            if (it.IsSeparator) { return new MenuFlyoutSeparator(); }

            if (it.Children != null)
            {
                MenuFlyoutSubItem sub = new MenuFlyoutSubItem { Text = it.Text };
                sub.FocusVisualPrimaryThickness = new Thickness(0);
                sub.FocusVisualSecondaryThickness = new Thickness(0);
                if (!string.IsNullOrEmpty(it.Glyph)) { sub.Icon = Glyph(it.Glyph); }
                foreach (TrayMenuItem c in it.Children) { sub.Items.Add(Convert(c, owner)); }
                return sub;
            }

            MenuFlyoutItem mi = new MenuFlyoutItem
            {
                Text = it.Text,
                IsEnabled = it.Enabled,
                // 菜单一弹出，焦点会落在第一项上；WinUI 默认画一圈 2px 黑框，
                // 和参考样式不一致（Windows 自己的菜单也不画）。这里关掉焦点框，
                // 悬停高亮仍然保留，键盘导航照常。
                FocusVisualPrimaryThickness = new Thickness(0),
                FocusVisualSecondaryThickness = new Thickness(0),
            };
            if (!string.IsNullOrEmpty(it.Glyph)) { mi.Icon = Glyph(it.Glyph); }

            int cmd = it.CommandId;
            mi.Click += (s, e) =>
            {
                _result = cmd;
                try { owner.Hide(); } catch { }
            };
            return mi;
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

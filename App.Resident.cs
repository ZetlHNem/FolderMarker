using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    public partial class App
    {
        private static LaunchMode _initialMode;
        private static int _initialValue;
        private static DispatcherQueue _queue;
        private static TrayMenuWindow _menu;
        private static Window _lifetimeAnchor;
        private static volatile bool _shuttingDown;
        private static bool _startupFailed;
        private static readonly WatchService Watch = new(global::Program.RunResidentWatch, Post, WatchChanged);

        internal static int StartResident(LaunchMode mode, int value = 0)
        {
            try
            {
                return ManagerInstance.Run(mode, value, () =>
                {
                    _initialMode = mode;
                    _initialValue = value;
                    try { Application.Start(_ => new App()); }
                    finally
                    {
                        _shuttingDown = true;
                        Watch.Stop();
                        global::Program.DestroyResidentHost();
                    }
                    return _startupFailed ? 1 : 0;
                });
            }
            catch (Exception ex)
            {
                LogCrash("StartResident", ex);
                return 1;
            }
        }

        private void LaunchResident()
        {
            _queue = DispatcherQueue.GetForCurrentThread();
            try
            {

                // 只保留空的 WinUI 顶层窗口维持 Application.Start 消息循环，不预建菜单控件树。
                _lifetimeAnchor ??= new Window { Content = new Microsoft.UI.Xaml.Controls.Grid() };
                _ = WinRT.Interop.WindowNative.GetWindowHandle(_lifetimeAnchor);

                global::Program.CreateResidentHost();
                HandleLaunch(_initialMode, _initialValue, initial: true);
            }
            catch (Exception ex)
            {
                _startupFailed = true;
                LogCrash("LaunchResident", ex);
                ShutdownResident();
            }
        }

        // Win32 窗口过程、后台线程只投递；所有窗口和生命周期状态都在同一个 STA 上修改。
        internal static void Post(Action action)
        {
            if (_shuttingDown) return;
            _queue.TryEnqueue(() =>
            {
                if (_shuttingDown) return;
                try { action(); }
                catch (Exception ex) { LogCrash("Resident callback", ex); }
            });
        }

        internal static void HandleLaunch(LaunchMode mode, int value, bool initial = false)
        {
            if (mode is LaunchMode.Open or LaunchMode.Boot) Engine.MigrateLegacyRunKeys();
            if (mode == LaunchMode.Tray)
            {
                SetTrayVisible(true);
                return;
            }
            if (Engine.TrayResident) global::Program.ShowTrayIcon();
            if (mode == LaunchMode.Watch)
            {
                Watch.Start(Math.Clamp(value, 10, 3600));
                return;
            }
            // 再次唤起常驻管理台不应把用户刚刚手动停止的守护拉起来。
            if (mode == LaunchMode.Boot || (initial && mode == LaunchMode.Open))
                Watch.Start();
            if (mode == LaunchMode.Boot && Engine.SilentStart && global::Program.TrayVisible) return;
            ShowManager(mode == LaunchMode.Page ? ManagerInstance.PageName(value) : null);
        }

        internal static void ShowManager(string page = null)
        {
            _menu?.Cancel();
            if (CurrentMain == null)
            {
                var main = new MainWindow(page);
                MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(main);
                CurrentMain = main;
                main.Activate();
                main.Closed += (_, _) =>
                {
                    CurrentMain = null;
                    MainWindowHandle = IntPtr.Zero;
                    Post(ExitIfIdle);
                };
            }
            else
            {
                // 先恢复隐藏窗口再导航，避免隐藏时刚加载的页面启动轮询或动画。
                CurrentMain.ShowFromBackground();
                if (page != null) CurrentMain.NavigateTo(page);
            }
            CurrentMain.RefreshBackgroundStatus();
            ManagerInstance.Restore(MainWindowHandle);
        }

        internal static bool TryHideManager(MainWindow window)
        {
            if (!ReferenceEquals(CurrentMain, window) ||
                !ManagerWindowPolicy.ShouldHideOnClose(global::Program.TrayVisible, Watch.Busy, _shuttingDown))
                return false;

            window.HideForBackground();
            ExitIfIdle();
            return true;
        }

        internal static void ShowTrayMenu(int x, int y)
        {
            if (!global::Program.TrayVisible) return;
            _menu ??= new TrayMenuWindow(_lifetimeAnchor);
            _menu.Show(x, y);
        }

        internal static void SetTrayVisible(bool visible)
        {
            if (visible) global::Program.ShowTrayIcon();
            else
            {
                _menu?.ReleaseMenu();
                global::Program.HideTrayIcon();
            }
            ExitIfIdle();
        }

        internal static bool WatchRunning => Watch.Running;
        internal static bool WatchStopping => Watch.Busy && !Watch.Running;
        internal static void StartWatch() => Watch.Start();
        internal static void StopWatch() => Watch.Stop();
        internal static void ReloadWatchInterval() => Watch.ReloadInterval();

        private static void WatchChanged()
        {
            if (_shuttingDown) return;
            CurrentMain?.RefreshBackgroundStatus();
            ExitIfIdle();
        }

        private static void ExitIfIdle()
        {
            if (ManagerWindowPolicy.ShouldShutdown(
                CurrentMain?.ManagerVisible ?? false, global::Program.TrayVisible, Watch.Busy, _shuttingDown))
                ShutdownResident();
        }

        internal static async void ShutdownResident()
        {
            if (_shuttingDown) return;
            _shuttingDown = true;
            Watch.Stop();
            _menu?.Cancel();
            global::Program.DestroyResidentHost();
            // 更新或 WM_CLOSE 请求整个应用退出时，给当前文件事务留出收尾时间。
            // 长时间失联的网络盘不能无限期占用安装文件。
            await Watch.WaitForStopAsync(TimeSpan.FromSeconds(2));
            Current.Exit();
        }
    }
}

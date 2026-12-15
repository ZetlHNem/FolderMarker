using System;
using System.IO;
using System.Text;
using Microsoft.UI.Xaml;

namespace FolderMarker.WinUI3
{
    public partial class App : Application
    {
        private Window _window;

        /// <summary>非空时表示本次进程是「自定义颜色」取色器，而不是管理台。</summary>
        private static string _pickerFolder;

        /// <summary>非空表示本次进程是安装程序 / 卸载程序，不是管理台。</summary>
        private static string _mode;
        private static string[] _customIconFolders;

        internal static void StartCustomIcon(string[] folders)
        {
            _customIconFolders = folders;
            Application.Start(p => new App());
        }

        /// <summary>安装窗口显示出来之后要写的标记文件，Inno 的启动卡靠它决定什么时候退场。</summary>
        private static string _setupReadyFlag;

        /// <summary>主窗口 HWND：文件夹选择器等 WinRT 交互需要它。</summary>
        public static IntPtr MainWindowHandle { get; private set; }

        /// <summary>当前管理台窗口实例：设置页改主题要直接调它的 ApplyTheme 立即生效。</summary>
        internal static MainWindow CurrentMain { get; private set; }

        public App()
        {
            // 兜底：进程级未处理异常也落盘。async void 里抛出的异常不走 XAML 的
            // UnhandledException，之前点了「立即巡检」等按钮直接崩、却一条日志都没有。
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception);
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
            };

            this.InitializeComponent();
            this.UnhandledException += (s, e) =>
            {
                LogCrash("UnhandledException", e.Exception);
                // 单次异常不再带走整个窗口：异常已经落到这里，说明是 UI 线程上的，
                // 标记已处理后进程继续跑，用户的操作和已加载的界面都还在。
                // 细节全量写进 ui_error.log，不影响定位问题。
                e.Handled = true;
            };
        }

        /// <summary>
        /// 给 UI 线程装 SynchronizationContext。
        ///
        /// WinUI 3（不同于 WPF/UWP）默认**不装** SynchronizationContext，于是
        /// `await Task.Run(...)` 的续体会落在线程池线程上；续体里只要碰一下 XAML
        /// （set_Text / set_IsEnabled / new ContentDialog()）就抛 RPC_E_WRONG_THREAD
        /// (0x8001010E)，而 async void 里没人接这个异常 → 整个进程被杀。
        /// 管理台里几乎每个按钮都是 `await Task.Run(...)` 然后写 UI，所以「点一个崩一个」。
        ///
        /// 装上之后所有 await 自动回到 UI 线程，不用逐个 handler 手工 DispatcherQueue。
        /// </summary>
        private static void EnsureUiSynchronizationContext()
        {
            try
            {
                if (System.Threading.SynchronizationContext.Current != null) { return; }
                var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                if (queue == null) { return; }
                System.Threading.SynchronizationContext.SetSynchronizationContext(
                    new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(queue));
                LogLine("SyncContext 已安装: " + System.Threading.SynchronizationContext.Current.GetType().Name);
            }
            catch (Exception ex)
            {
                LogCrash("EnsureUiSynchronizationContext", ex);
            }
        }

        /// <summary>界面层异常落盘：WinUI 启动失败时进程直接退出，没有控制台可看。</summary>
        internal static void LogCrash(string where, Exception ex)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderMarker");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "ui_error.log"),
                    "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where + " ===\r\n"
                    + (ex == null ? "(null)" : ex.ToString()) + "\r\n\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>安装流程分步打点：原生层崩溃时进程不会留下任何托管异常，只能靠这个定位停在哪一步。</summary>
        internal static void LogLine(string msg)
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "fm_setup_trace.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>非空表示本次进程是「托盘右键菜单」，值为结果文件路径。</summary>
        private static string _trayMenuResult;
        private static int _trayMenuX = int.MinValue, _trayMenuY = int.MinValue;

        /// <summary>托盘右键菜单：临时进程，弹出 WinUI MenuFlyout，选完写结果文件退出。</summary>
        public static void StartTrayMenu(string resultPath, int x = int.MinValue, int y = int.MinValue)
        {
            _pickerFolder = null;
            _mode = null;
            _trayMenuResult = resultPath;
            _trayMenuX = x;
            _trayMenuY = y;
            Application.Start((p) => new App());
        }

        /// <summary>由 ProgramEntry.Main 在无参数时调用，启动 WinUI 3 管理台。</summary>
        public static void StartGui()
        {
            _pickerFolder = null;
            _mode = null;

            // 单实例：已有管理台就把它的窗口叫到前台，本进程直接退出，
            // 避免任务栏里堆出好几个「文件夹标记」。
            if (!ManagerInstance.TryAcquire())
            {
                ManagerInstance.ActivateExisting(Array.Exists(Environment.GetCommandLineArgs(),
                    arg => arg.Equals("--page=general", StringComparison.OrdinalIgnoreCase)));
                return;
            }

            Application.Start((p) => new App());
        }

        /// <summary>安装包解压到临时目录后，用它拉起安装界面。</summary>
        public static void StartSetup(string readyFlag)
        {
            _pickerFolder = null;
            _mode = "setup";
            _setupReadyFlag = readyFlag;
            Application.Start((p) => new App());
        }

        /// <summary>「设置 → 应用」里的卸载项拉起卸载界面。</summary>
        public static void StartUninstall()
        {
            _pickerFolder = null;
            _mode = "uninstall";
            Application.Start((p) => new App());
        }

        /// <summary>右键菜单「自定义颜色」：只开一个取色窗口，选完即退出。</summary>
        public static void StartPicker(string folder)
        {
            _pickerFolder = folder;
            Application.Start((p) => new App());
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            EnsureUiSynchronizationContext();

            if (_customIconFolders != null)
            {
                var custom = new CustomIconWindow(_customIconFolders);
                _window = custom;
                MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(custom);
                custom.Closed += (s, e) => Exit();
                custom.Activate();
                return;
            }

            if (!string.IsNullOrEmpty(_trayMenuResult))
            {
                TrayMenuWindow.ShowAndExit(_trayMenuResult, _trayMenuX, _trayMenuY);
                return;
            }

            if (_mode == "setup")
            {
                try
                {
                    var w = new SetupWindow(_setupReadyFlag);
                    _window = w;
                    try { MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(w); } catch { }
                    w.Activate();
                }
                catch (Exception ex)
                {
                    LogCrash("SetupWindow", ex);
                    throw;
                }
                return;
            }

            if (_mode == "uninstall")
            {
                try
                {
                    var w = new UninstallWindow();
                    _window = w;
                    try { MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(w); } catch { }
                    w.Activate();
                }
                catch (Exception ex)
                {
                    LogCrash("UninstallWindow", ex);
                    throw;
                }
                return;
            }

            if (!string.IsNullOrEmpty(_pickerFolder))
            {
                var picker = new ColorPickerWindow(_pickerFolder);
                picker.Closed += (s, e) =>
                {
                    try { Application.Current.Exit(); } catch { }
                };
                _window = picker;
                try { MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(picker); } catch { }
                picker.Activate();
                return;
            }

            try
            {
                var main = new MainWindow();
                _window = main;
                CurrentMain = main;
                try { MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window); } catch { }
                _window.Activate();
            }
            catch (Exception ex)
            {
                LogCrash("MainWindow", ex);
                throw;
            }
        }
    }
}

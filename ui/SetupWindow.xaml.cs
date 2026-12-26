using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// WinUI 3 安装程序窗口。
    /// 由安装包解压出的临时目录里的 FolderMarker.exe 以 setup 参数拉起，
    /// 真正落地的事在 Services/Installer.cs 里做。
    /// </summary>
    public sealed partial class SetupWindow : Window
    {
        private const int W = 620;
        private const int H = 556;

        private readonly string _payload;
        private readonly string _readyFlag;
        private readonly Action _launchInstalled;
        private readonly Microsoft.UI.Dispatching.DispatcherQueue _q;

        private bool _working;
        private bool _done;
        private bool _installed;
        private bool _readySignaled;

        public SetupWindow(string readyFlag) : this(readyFlag, LaunchInstalledApp) { }

        internal SetupWindow(string readyFlag, Action launchInstalled)
        {
            _launchInstalled = launchInstalled ?? throw new ArgumentNullException(nameof(launchInstalled));
            App.LogLine("SetupWindow ctor: flag=" + (readyFlag ?? "(null)"));
            this.InitializeComponent();
            // 安装/卸载是独立进程，主题不会从管理台继承
            try { AppTheme.ApplyToWindow(this, AppTheme.Current); } catch { }
            // 任务列表（Alt+Tab / Win+Tab）里的图标
            WindowIcon.Apply(this, BarIcon);
            _q = this.DispatcherQueue;
            _payload = AppContext.BaseDirectory;
            _readyFlag = readyFlag;

            InitChrome();
            LoadIcons();

            PathText.Text = Installer.InstallDir;
            VersionText.Text = "版本 " + Installer.VersionString();

            // 启动卡（Inno 那张 460x180 的小卡片）靠这个标记决定什么时候退场：
            // 等窗口真的被激活、并且渲染队列排空了再写，避免它退得太早露出桌面。
            this.Activated += (s, e) =>
            {
                App.LogLine("Activated: " + e.WindowActivationState + " signaled=" + _readySignaled);
                if (_readySignaled || e.WindowActivationState == WindowActivationState.Deactivated)
                    return;
                _readySignaled = true;
                _q.TryEnqueue(() =>
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(_readyFlag))
                            File.WriteAllText(_readyFlag, "1");
                    }
                    catch { }
                });
            };

            this.Closed += (s, e) =>
            {
                App.LogLine("Window Closed");
                ScheduleSetupCleanup();
                try { Application.Current.Exit(); } catch { }
            };
        }

        // ---------------- 收尾 ----------------

        /// <summary>
        /// 删掉安装包解压出来的暂存目录。
        /// 安装包会把程序文件先铺到 %LOCALAPPDATA%\FolderMarker\_setup 再跑本进程，
        /// Inno 那边不等我们退出（等了会看到启动卡一直挂着），所以这 200 多兆得自己收。
        /// 用 cmd 反复重试删除：自己退出后文件锁才释放，一次多半删不干净。
        /// 只有确认自己在 _setup 或旧的 is-*.tmp\FolderMarkerSetup-x 下面才动手，
        /// 正常安装到 Programs\FolderMarker 时绝不能删。
        /// </summary>
        private static void ScheduleSetupCleanup()
        {
            try
            {
                string dir = AppContext.BaseDirectory.TrimEnd('\\', '/');
                string leaf = Path.GetFileName(dir);
                string target = null;

                if (string.Equals(leaf, "_setup", StringComparison.OrdinalIgnoreCase))
                {
                    // 新布局：%LOCALAPPDATA%\FolderMarker\_setup（父目录是数据目录，只删 _setup）
                    target = dir;
                }
                else if (leaf.StartsWith("FolderMarkerSetup", StringComparison.OrdinalIgnoreCase))
                {
                    // 老布局：%TEMP%\is-XXXX.tmp\FolderMarkerSetup-x.y.z
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent) &&
                        Path.GetFileName(parent).StartsWith("is-", StringComparison.OrdinalIgnoreCase))
                        target = parent;
                }

                if (string.IsNullOrEmpty(target)) return;
                App.LogLine("cleanup: " + target);

                // 30 轮，每轮约 2 秒：先删文件再删空目录树，删干净就退出。
                // 单独用 rd 会卡在"目录还在"上反复失败（里面有子目录、有正在卸载的 dll），
                // 先 del /f /s /q 把文件清空，rd 才删得掉最后一层。
                string cmd = "for /l %i in (1,1,30) do @("
                           + "del /f /s /q \"" + target + "\\*\" >nul 2>&1 & "
                           + "rd /s /q \"" + target + "\" >nul 2>&1 & "
                           + "if not exist \"" + target + "\" exit /b 0 & "
                           + "ping -n 3 127.0.0.1 >nul)";

                var psi = new ProcessStartInfo("cmd.exe")
                {
                    // 不能用 ArgumentList：它会自动给带空格的参数套引号，
                    // cmd 的 /c 收到一个整体带引号的命令串就当成程序名去找，直接报错退出。
                    Arguments = "/c " + cmd,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    // 关键：不能让它以 _setup 为工作目录，删自己的 CWD 一定失败。
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                };
                Process.Start(psi);
            }
            catch { }
        }

        // ---------------- 窗口外观 ----------------

        private void InitChrome()
        {
            try
            {
                var aw = this.AppWindow;
                aw.Resize(new Windows.Graphics.SizeInt32(W, H));
                var area = DisplayArea.GetFromWindowId(aw.Id, DisplayAreaFallback.Nearest);
                if (area != null)
                {
                    var r = area.WorkArea;
                    aw.Move(new Windows.Graphics.PointInt32(
                        r.X + (r.Width - W) / 2, r.Y + (r.Height - H) / 2));
                }

                if (aw.Presenter is OverlappedPresenter p)
                {
                    p.IsResizable = false;
                    p.IsMaximizable = false;
                }
            }
            catch { }

            try { this.SystemBackdrop = new MicaBackdrop(); } catch { }

            try
            {
                WindowTitleBar.Apply(this, AppTitleBar);
            }
            catch { }
        }

        private static bool IsSystemDark()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k?.GetValue("AppsUseLightTheme");
                    if (v is int i) return i == 0;
                }
            }
            catch { }
            return false;
        }

        private void LoadIcons()
        {
            try
            {
                // 安装窗用圆角矩形底的主图标；logo.png 是给新版右键菜单的去底白文件夹，
                // 两者不能共用 —— 菜单的透明底会让安装窗透出容器色。
                string p = Path.Combine(_payload, "Assets", "app-hero.png");
                if (!File.Exists(p)) p = Path.Combine(_payload, "Assets", "logo.png");
                if (!File.Exists(p)) p = Path.Combine(_payload, "icons", "app-256.png");
                if (!File.Exists(p)) return;

                var bmp = new BitmapImage(new Uri(p));
                HeroIcon.Source = bmp;
            }
            catch { }
        }

        // ---------------- 页面切换 ----------------

        private void ShowProgress(string title, string step, string detail, double pct)
        {
            WelcomePanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;

            ProgressTitle.Text = title;
            ProgressStep.Text = step;
            ProgressDetail.Text = detail;
            Bar.Value = pct;

            Footer.Visibility = Visibility.Collapsed;
        }

        private void ShowDone()
        {
            _done = true;
            _installed = true;
            _working = false;
            LaunchAfterInstallCheck.IsChecked = true;
            LaunchAfterInstallCheck.Visibility = Visibility.Visible;
            // Stop the animation before hiding its visual tree.
            try { Ring.IsActive = false; } catch { }
            ProgressPanel.Visibility = Visibility.Collapsed;
            WelcomePanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;
            DoneIcon.Glyph = "\uE73E";
            RetryMenuBtn.Visibility = Visibility.Collapsed;
            DoneTitle.Text = "安装完成";
            DoneText.Text = "文件夹标记已安装完成。\n"
                + "右键文件夹，选择“文件夹标记”即可使用。\n"
                + "点击“完成”退出安装程序。";
            Footer.Visibility = Visibility.Visible;
            CancelBtn.Visibility = Visibility.Collapsed;
            PrimaryBtn.Visibility = Visibility.Visible;
            PrimaryBtn.Content = "完成";
            PrimaryBtn.IsEnabled = true;
            FooterHint.Text = "已安装到 " + Installer.InstallDir;
        }

        private void ShowMenuIssue(string message)
        {
            App.LogLine("Menu registration failed: " + message);
            DoneIcon.Glyph = "\uE7BA";
            DoneTitle.Text = "程序已安装，新版右键菜单未注册";
            DoneText.Text = message + "\n可点击“重试注册”，或在“显示更多选项”中使用经典菜单。";
            RetryMenuBtn.Visibility = Visibility.Visible;
            FooterHint.Text = "";
        }

        private async void RetryMenu_Click(object sender, RoutedEventArgs e)
        {
            if (_working) return;
            _working = true;
            PrimaryBtn.IsEnabled = RetryMenuBtn.IsEnabled = false;
            DoneText.Text = "正在注册新版右键菜单…";
            string error = await Task.Run(() => Installer.RegisterMenu(Installer.InstallDir, null));
            _working = false;
            PrimaryBtn.IsEnabled = RetryMenuBtn.IsEnabled = true;
            if (error != null) { ShowMenuIssue(error); return; }
            bool? launch = LaunchAfterInstallCheck.IsChecked;
            ShowDone();
            LaunchAfterInstallCheck.IsChecked = launch;
        }

        private void ShowError(string message)
        {
            _done = true;
            _installed = false;
            _working = false;
            LaunchAfterInstallCheck.Visibility = Visibility.Collapsed;
            try { Ring.IsActive = false; } catch { }
            ProgressPanel.Visibility = Visibility.Collapsed;
            WelcomePanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;

            DoneIcon.Glyph = "\uE7BA";
            RetryMenuBtn.Visibility = Visibility.Collapsed;
            DoneTitle.Text = "安装没有完成";
            DoneText.Text = message;

            Footer.Visibility = Visibility.Visible;
            CancelBtn.Visibility = Visibility.Collapsed;
            PrimaryBtn.Visibility = Visibility.Visible;
            PrimaryBtn.Content = "关闭";
            PrimaryBtn.IsEnabled = true;
            FooterHint.Text = "";
        }

        // ---------------- 交互 ----------------

        private static void LaunchInstalledApp()
        {
            using var process = Process.Start(new ProcessStartInfo(Installer.ExePath, "show")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Installer.InstallDir,
            });
            if (process == null) throw new InvalidOperationException("无法启动文件夹标记。");
        }

        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            App.LogLine("Primary_Click: done=" + _done + " working=" + _working);
            if (_done)
            {
                if (!PrimaryBtn.IsEnabled) return;
                PrimaryBtn.IsEnabled = false;
                if (_installed && LaunchAfterInstallCheck.IsChecked == true)
                {
                    try { _launchInstalled(); }
                    catch (Exception ex)
                    {
                        App.LogLine("Launch after install failed: " + ex);
                        DoneText.Text = "安装已经完成，但程序未能启动：\n" + ex.Message
                            + "\n可以稍后从开始菜单打开文件夹标记，或重新勾选后重试。";
                        LaunchAfterInstallCheck.IsChecked = false;
                        PrimaryBtn.IsEnabled = true;
                        return;
                    }
                }
                Close();
                return;
            }

            if (_working) return;
            _working = true;
            App.LogLine("Primary_Click: begin install");

            PrimaryBtn.IsEnabled = false;
            CancelBtn.IsEnabled = false;

            bool desktopIcon = DesktopIconCheck.IsChecked == true;
            string target = Installer.InstallDir;
            string payload = _payload;

            ShowProgress("正在安装…", "正在准备工作…", "", 0);

            var progress = new UiProgress(this);

            Task.Run(() =>
            {
                try
                {
                    string menuError = Installer.Install(payload, target, desktopIcon, progress, CancellationToken.None);
                    App.LogLine("Install returned");
                    _q.TryEnqueue(() =>
                    {
                        App.LogLine("ShowDone: enter");
                        ShowDone();
                        if (menuError != null) ShowMenuIssue(menuError);
                        App.LogLine("ShowDone: exit");
                    });
                }
                catch (Exception ex)
                {
                    App.LogLine("Install threw: " + ex);
                    // 如果安装已经让 helper 停掉 Explorer，失败回滚后也要先
                    // 通知 helper 恢复桌面，不能把用户留在无外壳状态。
                    try { ExplorerGuard.ReloadExplorerIfNeeded(); } catch { }
                    string msg = ex.Message;
                    _q.TryEnqueue(() => ShowError(msg));
                }
            });
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            App.LogLine("Cancel_Click");
            if (_working) return;
            Close();
        }

        /// <summary>
        /// Progress&lt;T&gt; 在 WinUI 3 里靠不住：UI 线程没有 SynchronizationContext，
        /// Report 的续体会落到线程池上，碰 XAML 直接 RPC_E_WRONG_THREAD 把进程带走。
        /// 所以进度一律显式 TryEnqueue 回 UI 线程。
        /// </summary>
        private sealed class UiProgress : IProgress<InstallProgress>
        {
            private readonly SetupWindow _w;
            private string _lastStep;
            public UiProgress(SetupWindow w) { _w = w; }

            public void Report(InstallProgress v)
            {
                if (v == null) return;
                try
                {
                    if (!string.Equals(v.Step, _lastStep, StringComparison.Ordinal))
                    {
                        _lastStep = v.Step;
                        App.LogLine("step: " + v.Step + " " + v.Percent + "%");
                    }
                }
                catch { }
                _w._q.TryEnqueue(() =>
                {
                    if (_w._working)
                        _w.ShowProgress("正在安装…", v.Step, v.Detail, v.Percent);
                });
            }
        }
    }
}

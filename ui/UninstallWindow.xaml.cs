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
    /// WinUI 3 卸载程序窗口。由「设置 → 应用」里的卸载项
    /// 通过独立 Uninstall.exe 入口拉起，兼容主程序 uninstall 命令。
    /// </summary>
    public sealed partial class UninstallWindow : Window
    {
        private const int W = 560;
        private const int H = 412;

        private readonly Microsoft.UI.Dispatching.DispatcherQueue _q;

        private enum Phase { Confirm, Busy, Done, Error }

        private Phase _phase = Phase.Confirm;
        private bool _uninstalled;

        public UninstallWindow()
        {
            this.InitializeComponent();
            // 安装/卸载是独立进程，主题不会从管理台继承
            try { AppTheme.ApplyToWindow(this, AppTheme.Current); } catch { }
            // 任务列表（Alt+Tab / Win+Tab）里的图标
            WindowIcon.Apply(this, BarIcon);
            _q = this.DispatcherQueue;

            InitChrome();
            LoadIcon();

            VersionText.Text = "版本 " + Installer.VersionString();

            this.Closed += (s, e) =>
            {
                // 卸载成功后才真正清程序目录：本进程就活在里面，必须等它退出
                if (_uninstalled) Installer.RemoveProgramDirDeferred();
                try { Application.Current.Exit(); } catch { }
            };
        }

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

        private void LoadIcon()
        {
            try
            {
                string p = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");
                if (!File.Exists(p)) return;
                var bmp = new BitmapImage(new Uri(p));
                HeroIcon.Source = bmp;
            }
            catch { }
        }

        private void ShowProgress(string step, string detail, double pct)
        {
            ConfirmPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;

            ProgressStep.Text = step;
            ProgressDetail.Text = detail;
            Bar.Value = pct;

            CancelBtn.Visibility = Visibility.Collapsed;
            PrimaryBtn.Visibility = Visibility.Collapsed;
            FooterHint.Text = "";
        }

        private void ShowDone()
        {
            _phase = Phase.Done;
            _uninstalled = true;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ConfirmPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;

            DoneText.Text = "文件夹标记 已经从这台电脑移除。\n"
                + "标记过的文件夹都恢复成了原来的样子，里面的文件一个没动。";

            CancelBtn.Visibility = Visibility.Collapsed;
            PrimaryBtn.Visibility = Visibility.Visible;
            PrimaryBtn.Content = "完成";
            PrimaryBtn.IsEnabled = true;
            FooterHint.Text = "";
        }

        private void ShowError(string message)
        {
            _phase = Phase.Error;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ConfirmPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;

            DoneBadge.Background = new SolidColorBrush(Color.FromArgb(255, 196, 43, 28));
            DoneGlyph.Glyph = "\uEA39";
            DoneTitle.Text = "卸载没有完成";
            DoneText.Text = message;

            CancelBtn.Visibility = Visibility.Collapsed;
            PrimaryBtn.Visibility = Visibility.Visible;
            PrimaryBtn.Content = "关闭";
            PrimaryBtn.IsEnabled = true;
        }

        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            if (_phase == Phase.Done || _phase == Phase.Error)
            {
                Close();
                return;
            }

            if (_phase == Phase.Busy) return;
            _phase = Phase.Busy;

            PrimaryBtn.IsEnabled = false;
            CancelBtn.IsEnabled = false;

            ShowProgress("正在准备…", "", 0);
            var progress = new UiProgress(this);

            Task.Run(() =>
            {
                try
                {
                    Installer.Uninstall(progress, CancellationToken.None);
                    _q.TryEnqueue(ShowDone);
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    _q.TryEnqueue(() => ShowError(msg));
                }
            });
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (_phase == Phase.Busy) return;
            Close();
        }

        private sealed class UiProgress : IProgress<InstallProgress>
        {
            private readonly UninstallWindow _w;
            public UiProgress(UninstallWindow w) { _w = w; }

            public void Report(InstallProgress v)
            {
                if (v == null) return;
                _w._q.TryEnqueue(() =>
                {
                    if (_w._phase == Phase.Busy)
                        _w.ShowProgress(v.Step, v.Detail, v.Percent);
                });
            }
        }
    }
}

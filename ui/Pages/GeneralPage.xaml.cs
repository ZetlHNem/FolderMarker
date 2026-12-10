using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    /// <summary>
    /// 常规：只放全局高频偏好（启动与后台 / 主题 / 更新 / 数据）和只读状态。
    /// 参数、规则、危险操作在「设置」页；快捷操作在清单页与守护页，不堆到这里。
    /// 所有开关写同一个 settings.txt，和「外观」「设置」页共享单一数据源。
    /// </summary>
    public sealed partial class GeneralPage : Page
    {
        private static readonly int[] ThemeValues = { 0, 1, 2 };
        private static readonly string[] ThemeTitles = { "跟随系统", "浅色", "深色" };

        private bool _loading = true;

        public GeneralPage()
        {
            this.InitializeComponent();

            for (int i = 0; i < ThemeTitles.Length; i++) ThemeBox.Items.Add(ThemeTitles[i]);

            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            AppPath.Text = appDir;
            DataPath.Text = Engine.AppDir;
            ToolTipService.SetToolTip(AppPath, appDir);
            ToolTipService.SetToolTip(DataPath, Engine.AppDir);

            SyncFromSettings();
            _loading = false;
        }

        private Microsoft.UI.Xaml.DispatcherTimer _updateSyncTimer;

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // 页面会被 NavigationView 缓存：再从设置里读一遍，和「外观」页改过的值保持一致
            bool wasLoading = _loading;
            _loading = true;
            SyncFromSettings();
            _loading = wasLoading;

            // 更新可能由启动时弹窗发起（MainWindow），到这里把控件同步到真实进度
            SyncUpdateUiState();
            StartUpdateSyncTimer();
        }

        /// <summary>本页停留在前台时持续同步更新状态（下载由别的路径发起时也要动）</summary>
        private void StartUpdateSyncTimer()
        {
            if (_updateSyncTimer != null) { return; }
            _updateSyncTimer = new Microsoft.UI.Xaml.DispatcherTimer();
            _updateSyncTimer.Interval = TimeSpan.FromMilliseconds(300);
            _updateSyncTimer.Tick += (s, e) =>
            {
                if (Services.UpdateUiState.IsBusy) { SyncUpdateUiState(); }
            };
            _updateSyncTimer.Start();
        }

        /// <summary>把两条更新路径共用的状态反映到本页控件上</summary>
        private void SyncUpdateUiState()
        {
            int stage = Services.UpdateUiState.Stage;
            int pct = Services.UpdateUiState.Progress;

            if (stage == 0)
            {
                UpdateBtn.IsEnabled = true;
                UpdateBtnText.Text = "立即检查";
                UpdateProgressPanel.Visibility = Visibility.Collapsed;
                return;
            }

            UpdateBtn.IsEnabled = false;
            UpdateProgressPanel.Visibility = Visibility.Visible;
            UpdateProgressBar.Value = pct;
            if (stage == 1)
            {
                UpdateBtnText.Text = "检查中…";
                UpdateProgressText.Text = "检查中…";
            }
            else if (stage == 2)
            {
                UpdateBtnText.Text = "下载中…";
                UpdateProgressText.Text = "正在下载 " + pct + "%";
            }
            else
            {
                UpdateBtnText.Text = "正在安装…";
                UpdateProgressText.Text = "已启动安装程序，正在退出…";
            }
        }

        private void SyncFromSettings()
        {
            try
            {
                AutoStartSwitch.IsOn = Engine.AutoStartEnabled;
                SilentStartSwitch.IsOn = Engine.SilentStart;
                TraySwitch.IsOn = Engine.TrayResident;
                PauseSwitch.IsOn = Engine.Paused;
                AutoUpdateSwitch.IsOn = Engine.GetSetting("AutoUpdate", 1) == 1;
                UpdateSilentAvailability();

                int theme = Engine.GetSetting("Theme", 0);
                int ti = Array.IndexOf(ThemeValues, theme);
                ThemeBox.SelectedIndex = ti >= 0 ? ti : 0;

                RefreshStats();
            }
            catch { }
        }

        /// <summary>
        /// 静默启动只修饰「开机自启」：要有开机项才有"开机时不露窗口"这回事，
        /// 还要有托盘可停。任一条件不满足就置灰（值保留，条件恢复后照旧生效）。
        /// </summary>
        private void UpdateSilentAvailability()
        {
            bool can = AutoStartSwitch.IsOn && TraySwitch.IsOn;
            SilentStartSwitch.IsEnabled = can;
            SilentHint.Opacity = can ? 1 : 0.7;
            SilentHint.Text = can
                ? "开机启动时不显示管理窗口，直接停在托盘里；双击图标仍会打开管理台"
                : !AutoStartSwitch.IsOn
                    ? "随「开机自动启动」一起生效，需先开启上一项"
                    : "需要开启「托盘常驻」，否则开机后没有托盘可停";
        }

        /// <summary>Opt-in feedback using the manager's shared notification host.</summary>
        private void Flash(string message) => AppNotifications.Show(message);

        // ---------------- 状态（只读） ----------------

        private void RefreshStats()
        {
            try
            {
                MarkedCount.Text = Engine.ReadMarked().Count.ToString();
                RootsCount.Text = Engine.ReadRoots().Count.ToString();

                int cacheFiles = 0;
                long cacheBytes = 0;
                try
                {
                    if (Directory.Exists(Engine.CacheDir))
                    {
                        foreach (var f in Directory.GetFiles(Engine.CacheDir, "*", SearchOption.AllDirectories))
                        {
                            cacheFiles++;
                            try { cacheBytes += new FileInfo(f).Length; } catch { }
                        }
                    }
                }
                catch { }
                CacheValue.Text = (cacheBytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
                CacheLabel.Text = "图标缓存 · " + cacheFiles + " 个文件";

                WatcherState.Text = Engine.Paused ? "已暂停"
                    : Engine.IsWatcherRunning() ? "运行中" : "已停止";
            }
            catch { }
        }

        // ---------------- 启动与后台 ----------------
        // 两个维度，互不干扰：
        //   开机自动启动 = Run\FolderMarker="exe" boot（登录时起不起）
        //   静默启动     = settings.SilentStart（只修饰上面那一项：开机时停在托盘还是露窗口）
        //   托盘常驻     = settings.TrayResident（托盘图标在不在，关掉会立即退场）
        //   暂停巡检     = settings.Paused（守护每轮都读）
        // 手动入口（双击 exe / 开始菜单 / 托盘「打开管理」）永远开管理窗口，不受静默启动影响。

        private void AutoStart_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.AutoStartEnabled = AutoStartSwitch.IsOn;
            UpdateSilentAvailability();
            RefreshStats();
            Flash(AutoStartSwitch.IsOn
                ? (SilentStartSwitch.IsOn
                    ? "已开启：登录后停在托盘，不弹管理窗口"
                    : "已开启：登录后自动运行并显示管理窗口")
                : "已关闭：登录后不再自动运行（本次仍可正常使用）");
        }

        private void SilentStart_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.SilentStart = SilentStartSwitch.IsOn;
            Flash(SilentStartSwitch.IsOn
                ? "已开启：登录后直接停在托盘"
                : "已关闭：登录后显示管理窗口");
        }

        private void Tray_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.TrayResident = TraySwitch.IsOn;
            if (TraySwitch.IsOn) { Engine.EnsureTrayRunning(); }

            UpdateSilentAvailability();
            RefreshStats();
            Flash(TraySwitch.IsOn
                ? "已开启：托盘常驻"
                : "已关闭：托盘图标已退出");
        }

        private void Pause_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.Paused = PauseSwitch.IsOn;
            RefreshStats();
            Flash(PauseSwitch.IsOn ? "已暂停后台巡检" : "已恢复后台巡检");
        }

        // ---------------- 外观 ----------------

        private void Theme_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || ThemeBox.SelectedIndex < 0) return;
            int v = ThemeValues[ThemeBox.SelectedIndex];
            Engine.SetSetting("Theme", v);
            // 立即生效：不走重启，直接把主题套到当前窗口
            try { App.CurrentMain?.ApplyTheme(v); } catch { }
            Flash("主题已切换：" + ThemeTitles[ThemeBox.SelectedIndex]);
        }

        // ---------------- 更新 ----------------

        private void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.SetSetting("AutoUpdate", AutoUpdateSwitch.IsOn ? 1 : 0);
            Flash(AutoUpdateSwitch.IsOn ? "已开启启动时检查更新" : "已关闭启动时检查更新");
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            Services.UpdateUiState.Set(1);
            UpdateBtn.IsEnabled = false;
            UpdateBtnText.Text = "检查中…";

            bool ok = await Task.Run(() => Engine.RunEngine("update", true));
            string log = Engine.ReadLogTail("update.log", 6);

            Services.UpdateUiState.Set(0);
            UpdateBtn.IsEnabled = true;
            UpdateBtnText.Text = "立即检查";

            if (!ok)
            {
                await ShowDialog("检查失败", "连不上 GitHub，或者被网络拦住了。\r\n\r\n" + log);
                return;
            }
            if (log.IndexOf("（有更新）", StringComparison.Ordinal) < 0)
            {
                await ShowDialog("已是最新", "没有可用更新。");
                return;
            }

            string latest = "";
            foreach (var line in log.Split('\n'))
            {
                int i = line.IndexOf("最新版本:", StringComparison.Ordinal);
                if (i >= 0) { latest = line.Substring(i + 5).Trim(); break; }
            }

            var ask = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "发现新版本",
                Content = string.IsNullOrEmpty(latest)
                    ? "GitHub 上有新版本，是否现在下载并安装？"
                    : "最新版本 " + latest + "，是否现在下载并安装？更新包从 GitHub 下载，装完会自动重启程序。",
                PrimaryButtonText = "下载并安装",
                CloseButtonText = "稍后",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await Dialogs.ShowAsync(ask) != ContentDialogResult.Primary) return;

            Services.UpdateUiState.Set(2, 0);
            UpdateBtn.IsEnabled = false;
            UpdateBtnText.Text = "下载中…";
            UpdateProgressPanel.Visibility = Visibility.Visible;
            UpdateProgressBar.Value = 0;
            UpdateProgressText.Text = "准备下载…";
            // 告诉下载子进程别杀掉本窗口：留着渲染进度，收尾时自己退出
            try { Environment.SetEnvironmentVariable("FM_UPDATE_UI_PID", Environment.ProcessId.ToString()); } catch { }

            // 安装器是独立进程，进度靠轮询 update.log 里的「进度: N%」行回传。
            using (var cts = new System.Threading.CancellationTokenSource())
            {
                var poll = Task.Run(async () =>
                {
                    while (!cts.IsCancellationRequested)
                    {
                        try
                        {
                            int pct = ReadUpdateProgress();
                            if (pct >= 0)
                            {
                                Services.UpdateUiState.Set(2, pct);
                                UpdateProgressBar.Value = pct;
                                UpdateProgressText.Text = "正在下载 " + pct + "%";
                            }
                        }
                        catch { }
                        try { await Task.Delay(300, cts.Token); } catch { }
                    }
                }, cts.Token);

                bool started = await Task.Run(() => Engine.RunEngine("update install", true));
                cts.Cancel();
                try { await poll; } catch { }

                Services.UpdateUiState.Set(0);
                try { Environment.SetEnvironmentVariable("FM_UPDATE_UI_PID", null); } catch { }
                UpdateBtn.IsEnabled = true;
                UpdateBtnText.Text = "立即检查";
                UpdateProgressPanel.Visibility = Visibility.Collapsed;

                if (!started)
                {
                    await ShowDialog("更新失败", "下载或启动安装包失败。可以到 GitHub Releases 手动下载安装。\r\n\r\n" + Engine.ReadLogTail("update.log", 8));
                    return;
                }

                // 安装器已在跑。先把状态同步回控件（否则会停在「下载中…」），
                // 让界面渲染出来，再退出本进程释放文件锁给安装器覆盖。
                Services.UpdateUiState.Set(3, 100);
                try { Environment.SetEnvironmentVariable("FM_UPDATE_UI_PID", null); } catch { }
                UpdateProgressPanel.Visibility = Visibility.Visible;
                UpdateProgressBar.Value = 100;
                UpdateProgressText.Text = "已启动安装程序，正在退出…";
                UpdateBtn.IsEnabled = false;
                UpdateBtnText.Text = "正在安装…";
                await Task.Delay(600);
            }
            try { Application.Current.Exit(); } catch { }
        }

        /// <summary>从 update.log 尾部读最新进度百分比，读不到返回 -1</summary>
        private static int ReadUpdateProgress()
        {
            string log = Engine.ReadLogTail("update.log", 12);
            if (string.IsNullOrEmpty(log)) { return -1; }
            int pct = -1;
            foreach (var line in log.Split('\n'))
            {
                int i = line.IndexOf("进度:", StringComparison.Ordinal);
                if (i < 0) { continue; }
                int j = i + 3;
                while (j < line.Length && (line[j] == ' ' || line[j] == '\t')) { j++; }
                int k = j;
                while (k < line.Length && char.IsDigit(line[k])) { k++; }
                if (k > j && int.TryParse(line.Substring(j, k - j), out int v)) { pct = v; }
            }
            return pct;
        }

        // ---------------- 数据 ----------------

        private void OpenData_Click(object sender, RoutedEventArgs e) => OpenPath(Engine.AppDir);

        private void OpenAppDir_Click(object sender, RoutedEventArgs e)
            => OpenPath(AppContext.BaseDirectory.TrimEnd('\\'));

        private static void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); }
            catch { }
        }

        private async Task ShowDialog(string title, string content)
        {
            var dlg = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = title,
                Content = content,
                CloseButtonText = "知道了"
            };
            await Dialogs.ShowAsync(dlg);
        }
    }
}

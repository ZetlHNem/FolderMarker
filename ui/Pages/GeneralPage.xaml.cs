using System;
using System.Diagnostics;
using System.IO;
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
            Unloaded += (s, e) => UpdateUiState.Changed -= SyncUpdateUiState;

            for (int i = 0; i < ThemeTitles.Length; i++) ThemeBox.Items.Add(ThemeTitles[i]);

            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            AppPath.Text = appDir;
            DataPath.Text = Engine.AppDir;
            ToolTipService.SetToolTip(AppPath, appDir);
            ToolTipService.SetToolTip(DataPath, Engine.AppDir);

            SyncFromSettings();
            _loading = false;
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // 页面会被 NavigationView 缓存：再从设置里读一遍，和「外观」页改过的值保持一致
            bool wasLoading = _loading;
            _loading = true;
            SyncFromSettings();
            _loading = wasLoading;

            // 更新可能由启动时弹窗发起（MainWindow），到这里把控件同步到真实进度
            UpdateUiState.Changed -= SyncUpdateUiState;
            UpdateUiState.Changed += SyncUpdateUiState;
            SyncUpdateUiState();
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

        internal void RefreshBackgroundStatus()
        {
            bool previous = _loading;
            _loading = true;
            try
            {
                PauseSwitch.IsOn = Engine.Paused;
                WatcherState.Text = App.WatchStopping ? "停止中" : !Engine.IsWatcherRunning() ? "已停止"
                    : PauseSwitch.IsOn ? "已暂停" : "运行中";
            }
            finally { _loading = previous; }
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
                MarkedCount.Text = Engine.TryReadMarked(out var marks) ? marks.Count.ToString() : "读取失败";
                RootsCount.Text = Engine.TryReadRoots(out var roots) ? roots.Count.ToString() : "读取失败";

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

                RefreshBackgroundStatus();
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
            App.SetTrayVisible(TraySwitch.IsOn);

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
            if (App.CurrentMain != null) await App.CurrentMain.CheckUpdateAsync();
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

    }
}

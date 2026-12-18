using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    public sealed partial class DaemonPage : Page, IRefreshable
    {
        private bool _loading = true;

        public DaemonPage()
        {
            this.InitializeComponent();
            PauseSwitch.IsOn = Engine.Paused;
            _loading = false;
            RefreshStatus();
        }

        private void AutoCleanCopies_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_loading) Engine.AutoCleanCopies = AutoCleanCopiesSwitch.IsOn;
        }

        public void Refresh() => RefreshStatus();

        private void RefreshStatus()
        {
            // XAML 控件只能在 UI 线程碰。DispatcherQueue.TryEnqueue(async ...) 的 await 续体
            // 会落在后台线程池上（WinUI 3 的 DispatcherQueue 不装 SynchronizationContext），
            // 再写 TextBlock 就是 RPC_E_WRONG_THREAD —— 异常在 async void 里没人接，直接崩进程。
            // 所有入口统一在这里兜住：不是 UI 线程就整块丢回 UI 线程跑。
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => RefreshStatus());
                return;
            }

            bool running = Engine.IsWatcherRunning();
            int pid = Engine.WatcherPid;
            bool paused = Engine.Paused;

            StatusText.Text = running
                ? (paused ? "守护进程正在运行（巡检已暂停）" : "守护进程正在运行")
                : App.WatchStopping ? "正在停止守护…" : "守护进程未运行";
            StatusDot.Fill = new SolidColorBrush(running ? (paused ? Colors.Orange : Colors.SeaGreen) : Colors.Gray);

            int configured = Engine.GetSetting("RootScanMinutes", 2);
            int actual = running ? global::Program.EffectiveRootMinutes(pid, configured) : configured;
            DetailText.Text = running
                ? $"PID {pid} · 巡检间隔 {Engine.GetSetting("WatchInterval", 60)} 秒 · 共享盘基础间隔 {actual} 分钟"
                    + (actual > configured ? $"（慢盘保护，设置为 {configured} 分钟）" : "（含随机错峰）")
                : "守护与管理窗口共用主进程；登录自启在「常规」页控制。";

            bool prev = _loading;
            _loading = true;
            PauseSwitch.IsOn = paused;
            AutoCleanCopiesSwitch.IsOn = Engine.AutoCleanCopies;
            _loading = prev;
        }

        private void Start_Click(object sender, RoutedEventArgs e)
        {
            // 辅助功能/自动化工具触发的 Click 可能不在 UI 线程，先把整件事丢回 UI 线程
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => Start_Click(sender, e));
                return;
            }

            Engine.StartWatcher();
        }

        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            Engine.StopWatcher();
        }

        private void Pause_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.Paused = PauseSwitch.IsOn;
            RefreshStatus();
        }

        /// <summary>立即跑一轮缓存巡检（补缺失 / 重画内容变化），不常驻。</summary>
        private async void Patrol_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn != null) { btn.IsEnabled = false; btn.Content = "巡检中…"; }

            bool ok = await Task.Run(() => Engine.RunEngine("refresh", true));

            if (btn != null) { btn.IsEnabled = true; btn.Content = "立即巡检"; }

            await ShowDialog(ok ? "巡检完成" : "巡检失败",
                ok ? "缺失或内容变化的图标已补齐。" : "有标记未能刷新。请检查共享盘连接和文件占用，稍后重试。详情见「日志」页的 refresh.log。");
            RefreshStatus();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshStatus();

        // ---------------- 副本标记清理 ----------------

        private async void DemarkAll_Click(object sender, RoutedEventArgs e)
        {
            var confirm = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "全盘扫描并还原",
                Content = "会把所有固定盘扫一遍，还原「从别处复制/移动过来」的副本标记。稳定状态下几秒钟，磁盘内容多时可能久一点。",
                PrimaryButtonText = "开始扫描",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(confirm) != ContentDialogResult.Primary) return;

            DemarkHint.Text = "正在扫描…";
            bool ok = await Task.Run(() => Engine.RunEngine("autodemark", true));
            DemarkHint.Text = ok
                ? "扫描完成。详细记录见「日志」页的 refresh.log。"
                : "扫描或部分副本还原失败，可以到「日志」页查看 refresh.log。";
        }

        private async void DemarkFolder_Click(object sender, RoutedEventArgs e)
        {
            string folder = null;
            try
            {
                var picker = new FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
                var picked = await picker.PickSingleFolderAsync();
                folder = picked?.Path;
            }
            catch { }

            if (string.IsNullOrEmpty(folder)) return;

            var confirm = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "清理这个目录",
                Content = folder + "\n\n里面「从别处复制/移动过来」的标记会被还原成普通文件夹。",
                PrimaryButtonText = "开始",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(confirm) != ContentDialogResult.Primary) return;

            DemarkHint.Text = "正在扫描…";
            var result = await Task.Run(() => global::Program.DemarkAndReadResult(folder,
                id => Engine.RunEngine($"demark \"{folder}\" quiet {id}", true)));
            DemarkHint.Text = result.Message;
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

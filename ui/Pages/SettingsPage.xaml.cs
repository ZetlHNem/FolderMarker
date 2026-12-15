using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    public sealed partial class SettingsPage : Page
    {
        private bool _loading = true;
        /// <summary>Opt-in feedback using the manager's shared notification host.</summary>
        private void Flash(string message) => AppNotifications.Show(message);

        // 巡检间隔（秒）与共享盘扫描间隔（分钟）的取值，和 2.x 的选项保持一致
        private static readonly int[] WatchValues = { 30, 60, 120, 300, 600 };
        private static readonly string[] WatchTitles = { "30 秒", "1 分钟", "2 分钟", "5 分钟", "10 分钟" };
        // 主题 / 材质相关已归纳到「外观」页（AppearancePage）

        public SettingsPage()
        {
            this.InitializeComponent();

            for (int i = 0; i < WatchTitles.Length; i++) WatchIntervalBox.Items.Add(WatchTitles[i]);

            IntervalBox.Value = Engine.GetSetting("RootScanMinutes", 2);

            int watch = Engine.GetSetting("WatchInterval", 60);
            int wi = Array.IndexOf(WatchValues, watch);
            WatchIntervalBox.SelectedIndex = wi >= 0 ? wi : 1;

            RulesBox.Text = Engine.ReadRulesText();

            _loading = false;
        }

        private void Interval_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_loading) return;
            // 清空输入框时 NewValue 是 NaN：直接夹成 1 会把用户设置改掉
            if (double.IsNaN(args.NewValue)) return;
            int v = (int)Math.Round(args.NewValue);
            if (v < 1) v = 1;
            if (Engine.GetSetting("RootScanMinutes", 2) == v) return;
            Engine.SetSetting("RootScanMinutes", v);
            Flash("共享盘扫描间隔已设为 " + v + " 分钟");
        }

        private void WatchInterval_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || WatchIntervalBox.SelectedIndex < 0) return;
            int sec = WatchValues[WatchIntervalBox.SelectedIndex];
            if (Engine.GetSetting("WatchInterval", 60) == sec) return;
            Engine.SetSetting("WatchInterval", sec);
            // 唤醒等待中的巡检线程，不重新全量扫描。
            Engine.ReloadWatchInterval();
            Flash("巡检间隔已设为 " + WatchTitles[WatchIntervalBox.SelectedIndex]);
        }

        // ---------------- 自动规则 ----------------

        private async void SaveRules_Click(object sender, RoutedEventArgs e)
        {
            if (!Engine.WriteRulesText(RulesBox.Text))
            {
                await ShowDialog("规则没保存成功", "rules.txt 写不进去，检查一下数据目录是否被占用。");
                return;
            }
            bool ok = await System.Threading.Tasks.Task.Run(() => Engine.RunEngine("rule", true));
            await ShowDialog("规则已应用", ok
                ? "已按 rules.txt 更新标记清单。守护进程之后也会每分钟自动套用。"
                : "规则已保存，但这次套用没有成功；可以稍后在「日志」页看看记录。");
        }

        private async void SaveRulesOnly_Click(object sender, RoutedEventArgs e)
        {
            bool ok = Engine.WriteRulesText(RulesBox.Text);
            await ShowDialog(ok ? "已保存" : "保存失败",
                ok ? "规则已写入 rules.txt，下次守护巡检时生效。" : "rules.txt 写不进去。");
        }

        private void ReloadRules_Click(object sender, RoutedEventArgs e)
        {
            RulesBox.Text = Engine.ReadRulesText();
        }

        // ---------------- 危险操作 ----------------

        private async void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            if (!Engine.TryReadMarked(out var marks))
            {
                await ShowDialog("读取失败", "标记清单暂时无法读取，未清除任何标记。");
                return;
            }
            int total = marks.Count;
            if (total == 0)
            {
                await ShowDialog("没有标记", "当前没有任何已标记的文件夹。");
                return;
            }

            var confirm = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "清除全部标记",
                Content = $"将把 {total} 个文件夹恢复成原来的图标。这个操作不能撤销，确定继续？",
                PrimaryButtonText = "全部清除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(confirm) != ContentDialogResult.Primary) return;

            var btn = sender as Button;
            if (btn != null) { btn.IsEnabled = false; btn.Content = "清除中…"; }
            bool ok = false;
            try { ok = await System.Threading.Tasks.Task.Run(() => Engine.ClearAllMarks(marks)); }
            finally { if (btn != null) { btn.IsEnabled = true; btn.Content = "清除全部标记"; } }

            await ShowDialog(ok ? "已清除" : "部分清除失败", ok
                ? $"已把 {total} 个文件夹恢复成原来的图标。"
                : "部分文件夹未能还原，失败项的清单和缓存已保留。请检查共享盘连接及写入权限后重试。");
        }

        private async System.Threading.Tasks.Task ShowDialog(string title, string content)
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

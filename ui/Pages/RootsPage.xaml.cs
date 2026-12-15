using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    /// <summary>共享盘根的一行：路径 + 下面已有多少标记 + 当前能不能访问。</summary>
    public class RootItem
    {
        public string Path { get; set; }
        public string MarkText { get; set; }
        public string Status { get; set; }
        public SolidColorBrush StatusBrush { get; set; }
    }

    public sealed partial class RootsPage : Page, IRefreshable
    {
        public RootsPage()
        {
            this.InitializeComponent();
            Reload();
        }

        public void Refresh() => Reload();

        private int _reloadVersion;
        private async void Reload(string result = null)
        {
            int version = ++_reloadVersion;
            if (!Engine.TryReadRoots(out var roots) || !Engine.TryReadMarked(out var marked))
            {
                Hint.Text = (result ?? "") + " 暂时无法读取共享盘或标记清单，请稍后重试。";
                return;
            }
            RootList.ItemsSource = null;
            if (roots.Count == 0)
            {
                Hint.Text = result ?? "还没有绑定共享盘——未绑定的盘不会自动重建图标缓存";
                return;
            }

            Hint.Text = "正在检查共享盘连通性…";

            // Directory.Exists 打在休眠的 NAS 上可能卡十几秒，放到后台算，别冻界面
            var probe = await Task.Run(() =>
            {
                var list = new List<Tuple<string, int, bool>>();
                foreach (string r in roots)
                {
                    int n = 0;
                    string prefix = r.TrimEnd('\\') + "\\";
                    foreach (string m in marked)
                    {
                        if (m.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                            m.TrimEnd('\\').Equals(r.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) n++;
                    }
                    bool ok = false;
                    try { ok = Directory.Exists(r); } catch { }
                    list.Add(Tuple.Create(r, n, ok));
                }
                return list;
            });

            if (version != _reloadVersion) return;
            var items = new List<RootItem>();
            foreach (var t in probe)
            {
                items.Add(new RootItem
                {
                    Path = t.Item1,
                    MarkText = t.Item2 > 0 ? t.Item2 + " 个标记" : "暂无标记",
                    Status = t.Item3 ? "可访问" : "当前连不上",
                    StatusBrush = new SolidColorBrush(t.Item3 ? Colors.SeaGreen : Colors.Orange)
                });
            }
            RootList.ItemsSource = items;

            int offline = probe.Count(x => !x.Item3);
            Hint.Text = result ?? (offline == 0
                ? $"已绑定 {roots.Count} 个目录，守护进程会定期扫描"
                : $"已绑定 {roots.Count} 个目录，其中 {offline} 个当前访问不到（离线或休眠时会跳过，不影响已有标记）");
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            string r = (RootInput.Text ?? "").Trim();
            if (r.Length == 0)
            {
                Hint.Text = "先填一个共享盘路径，或把文件夹拖进来。";
                return;
            }
            try { r = Path.GetFullPath(r); } catch { Hint.Text = "目录路径无效。"; return; }
            if (!Engine.AddRoot(r)) { Hint.Text = "保存失败，请检查目录清单是否被占用。"; return; }
            RootInput.Text = "";
            Reload();
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            var sel = RootList.SelectedItem as RootItem;
            if (sel == null) return;
            if (!Engine.RemoveRoot(sel.Path)) { Hint.Text = "移除失败，请检查目录清单是否被占用。"; return; }
            Reload();
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            var sel = RootList.SelectedItem as RootItem;
            string root = sel != null ? sel.Path : (RootInput.Text ?? "").Trim();
            if (root.Length == 0)
            {
                Hint.Text = "先选中一个目录，或在上面填路径。";
                return;
            }

            var btn = sender as Button;
            if (btn != null) { btn.IsEnabled = false; btn.Content = "导入中…"; }
            ++_reloadVersion;
            Hint.Text = "正在导入：" + root;

            // 引擎会递归扫该根下所有 desktop.ini，为本机重建缓存 ico；大根可能要几分钟
            bool ok = await Task.Run(() => Engine.RunEngine($"import \"{root}\"", true));

            if (btn != null) { btn.IsEnabled = true; btn.Content = "导入选中（立即扫描）"; }
            Reload(ok ? "导入完成：" + root : "导入失败，请检查目录是否可访问，或到「日志」页查看 refresh.log。");
        }

        // ---------------- 把文件夹拖进输入框 ----------------

        private void RootInput_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.Handled = true;
            }
        }

        private async void RootInput_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.Handled = true;   // 必须拦住冒泡，否则窗口级的 Drop 会把同一批文件夹标上色

            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var folder = items.OfType<StorageFolder>().FirstOrDefault();
                if (folder != null) RootInput.Text = folder.Path;
            }
            catch { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    // ---------------- 数据模型 ----------------

    public class FolderItem : INotifyPropertyChanged
    {
        public string Path { get; set; }
        public string Name { get; set; }
        public string ColorTitle { get; set; }
        public string CacheText { get; set; }
        public string DirText { get; set; }
        public SolidColorBrush DotBrush { get; set; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        private double _rowHeight = 44;
        /// <summary>
        /// 行高（模板根 Grid 绑定它）。展开前先把要加进列表的行设成 0，
        /// 这样容器实例化出来的第一帧就是 0 高——否则会先闪一帧完整行，再收回去动。
        /// </summary>
        public double RowHeight
        {
            get => _rowHeight;
            set
            {
                if (Math.Abs(_rowHeight - value) < 0.01) return;
                _rowHeight = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowHeight)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class FolderGroup : ObservableCollection<FolderItem>, INotifyPropertyChanged
    {
        public string Title { get; set; }

        private string _countText;
        public string CountText
        {
            get => _countText;
            set { _countText = value; Raise(nameof(CountText)); }
        }

        private bool _isCollapsed;
        /// <summary>折叠状态只用来切箭头；行本身在动画收尾时才真正从集合里移除。</summary>
        public bool IsCollapsed
        {
            get => _isCollapsed;
            set
            {
                if (_isCollapsed == value) return;
                _isCollapsed = value;
                Raise(nameof(IsCollapsed));
                Raise(nameof(ChevronGlyph));
            }
        }

        public string ChevronGlyph => IsCollapsed ? "\uE76C" : "\uE70D";

        private void Raise(string name)
            => OnPropertyChanged(new PropertyChangedEventArgs(name));
    }

    // ---------------- 页面 ----------------

    public sealed partial class MarksPage : Page, IRefreshable
    {
        /// <summary>行模板的自然高度（展开动画的目标高度）。</summary>
        private const double RowNaturalHeight = 44;

        private readonly List<FolderItem> _all = new List<FolderItem>();
        private readonly HashSet<string> _collapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _query = "";

        // 分组列表只建一次（绑定不换源），这样展开/收起才能对已经实例化的行做高度动画
        private readonly ObservableCollection<FolderGroup> _groups = new ObservableCollection<FolderGroup>();
        private readonly Dictionary<string, List<FolderItem>> _groupItems =
            new Dictionary<string, List<FolderItem>>(StringComparer.OrdinalIgnoreCase);
        private Microsoft.UI.Xaml.Data.CollectionViewSource _cvs;
        private RowAnimHandle _groupAnim;
        private int _expandSeq;

        /// <summary>拖放标色用的当前颜色（底部下拉框的选中项，默认红）。</summary>
        public static string DropColorToken = "red";

        private string _lastSignature;
        private bool _readFailed;
        private bool _managerVisible = true;
        private bool _operationRunning;
        private bool _restoringSelection;
        private Microsoft.UI.Xaml.DispatcherTimer _timer;
        // 详情抽屉动画句柄，必须持有以 Cancel 旧循环
        private DrawerAnimHandle _detailAnim;
        private bool _detailOpen;

        public MarksPage()
        {
            this.InitializeComponent();

            _cvs = new Microsoft.UI.Xaml.Data.CollectionViewSource
            {
                IsSourceGrouped = true,
                Source = _groups
            };
            MarkList.ItemsSource = _cvs.View;

            FilterBox.Items.Add("全部颜色");
            foreach (var t in Engine.ColorTitles) FilterBox.Items.Add(t);
            FilterBox.SelectedIndex = 0;

            foreach (var t in Engine.ColorTitles) ColorBox.Items.Add(t);
            ColorBox.Items.Add("自定义…");
            ColorBox.SelectedIndex = 0;
            ColorBox.SelectionChanged += ColorBox_SelectionChanged;

            DetailSizeBox.Items.Add("预览 64");
            DetailSizeBox.Items.Add("预览 96");
            DetailSizeBox.Items.Add("预览 128");
            DetailSizeBox.SelectedIndex = 0;

            LoadMarks();

            // 别的窗口/右键菜单标了色，停在这一页也能自动跟上（2.x 的 3 秒轮询）
            _lastSignature = MarksSignature();
            _timer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (s, e) =>
            {
                if (_operationRunning) return;
                string sig = MarksSignature();
                if (_readFailed || sig != _lastSignature) { _lastSignature = sig; LoadMarks(); }
            };
            this.Loaded += (s, e) => { if (_managerVisible) _timer.Start(); };
            this.Unloaded += (s, e) => { try { _timer.Stop(); } catch { } };
        }

        internal void SetManagerVisible(bool visible)
        {
            _managerVisible = visible;
            if (!IsLoaded) return;
            if (visible) _timer.Start();
            else _timer.Stop();
        }
        private static string MarksSignature()
        {
            try
            {
                string p = Path.Combine(Engine.AppDir, "marked.txt");
                if (!File.Exists(p)) return "none";
                var fi = new FileInfo(p);
                return fi.LastWriteTimeUtc.Ticks + ":" + fi.Length;
            }
            catch { return null; }
        }

        public void Refresh() { if (!_operationRunning) LoadMarks(); }

        public void FocusSearch()
        {
            SearchBox.Focus(FocusState.Programmatic);
        }

        private void ColorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int ci = ColorBox.SelectedIndex;
            if (ci >= 0 && ci < Engine.Colors.Length)
                DropColorToken = Engine.Colors[ci];
        }

        // ---------------- 数据加载 ----------------

        private void LoadMarks()
        {
            _readFailed = !Engine.TryReadMarked(out var paths);
            if (_readFailed)
            {
                CountText.Text = "清单暂时无法读取，正在重试…";
                EmptyPanel.Visibility = Visibility.Collapsed;
                return;
            }
            _all.Clear();
            foreach (var path in paths)
            {
                string color = Engine.DescribeIni(path, out string cache);
                var item = new FolderItem
                {
                    Path = path,
                    Name = SafeName(path),
                    ColorTitle = Engine.ColorTitleOf(color),
                    CacheText = cache,
                    DirText = Directory.Exists(path) ? "正常" : "已失效",
                    DotBrush = new SolidColorBrush(ParseColor(Engine.DotColor(color)))
                };
                _all.Add(item);
            }
            ApplyFilter();
        }

        private static string SafeName(string path)
        {
            try
            {
                string t = path.TrimEnd('\\');
                string n = Path.GetFileName(t);
                return string.IsNullOrEmpty(n) ? t : n;
            }
            catch { return path; }
        }

        private static Windows.UI.Color ParseColor(string hex)
        {
            try
            {
                hex = hex.TrimStart('#');
                if (hex.Length == 8) hex = hex.Substring(2);
                byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                return ColorHelper.FromArgb(255, r, g, b);
            }
            catch { return Colors.Gray; }
        }

        private void ApplyFilter()
        {
            var selected = new HashSet<string>(SelectedTargets().Select(it => it.Path), StringComparer.OrdinalIgnoreCase);
            // Refresh creates new model objects: restore the preview by path, not object identity.
            string previewPath = (MarkList.SelectedItem as FolderItem)?.Path;
            _restoringSelection = true;
            try
            {
            // 列表整体重建，进行中的行动画先收掉（行容器马上会换掉）
            _expandSeq++;
            if (_groupAnim != null) { _groupAnim.Cancel(); _groupAnim = null; }

            int ci = Math.Max(0, FilterBox.SelectedIndex);

            var shown = new List<FolderItem>();
            foreach (var it in _all)
            {
                if (_query.Length > 0 && it.Path.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (ci > 0 && !string.Equals(it.ColorTitle, Engine.ColorTitles[ci - 1], StringComparison.Ordinal))
                    continue;
                shown.Add(it);
            }

            // 先按父目录分桶，再按标题排序后顺序建组（ObservableCollection 不好中途排序）
            var buckets = new Dictionary<string, List<FolderItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in shown)
            {
                string key = ParentOf(it.Path);
                if (!buckets.TryGetValue(key, out var list))
                {
                    list = new List<FolderItem>();
                    buckets[key] = list;
                }
                list.Add(it);
            }

            var keys = new List<string>(buckets.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);

            _groupItems.Clear();
            foreach (var item in _all) item.IsSelected = false;
            _groups.Clear();
            foreach (var key in keys)
            {
                var items = buckets[key];
                items.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
                _groupItems[key] = items;

                var grp = new FolderGroup
                {
                    Title = key,
                    CountText = items.Count.ToString(),
                    IsCollapsed = _collapsed.Contains(key)
                };
                // 折叠组不放占位行：空组的组头仍由 GroupStyle 渲染，
                // 而占位行会留下一个孤零零的 ListView 多选 checkbox。
                if (!grp.IsCollapsed)
                {
                    foreach (var it in items) grp.Add(it);
                }
                _groups.Add(grp);
            }

            CountText.Text = shown.Count == _all.Count
                ? $"共 {_all.Count} 个"
                : $"筛选出 {shown.Count} / 共 {_all.Count} 个";
            EmptyPanel.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var group in _groups)
                foreach (var item in group)
                    item.IsSelected = selected.Contains(item.Path);
            MarkList.SelectedItem = _groups.SelectMany(group => group).FirstOrDefault(item =>
                string.Equals(item.Path, previewPath, StringComparison.OrdinalIgnoreCase));
            }
            finally { _restoringSelection = false; }
            UpdateDetail();
        }

        private static string ParentOf(string path)
        {
            try
            {
                string p = Path.GetDirectoryName(path.TrimEnd('\\'));
                return string.IsNullOrEmpty(p) ? "（根目录）" : p;
            }
            catch { return "（其他）"; }
        }

        // ---------------- 交互 ----------------

        private void GroupHeader_Click(object sender, RoutedEventArgs e)
        {
            var grp = (sender as FrameworkElement)?.DataContext as FolderGroup;
            if (grp == null) return;
            if (!_groupItems.TryGetValue(grp.Title, out var items)) return;

            // 连点打断上一次动画：容器高度先还原，再按新目标重新跑
            _expandSeq++;
            if (_groupAnim != null) { _groupAnim.Cancel(); _groupAnim = null; }

            if (!grp.IsCollapsed)
            {
                _collapsed.Add(grp.Title);
                grp.IsCollapsed = true;          // 箭头立刻转向，跟抽屉一样

                var rows = RealizedRows(items);
                if (rows.Count == 0)
                {
                    ClearGroupRows(grp);
                    return;
                }
                // 收到 0 高之后再删行：此刻行已经看不见了，删掉不会有跳动，
                // 同时也顺手去掉多选 checkbox（空组只剩组头）
                _groupAnim = ListRowAnimation.Collapse(rows, ListRowAnimation.CollapseMs,
                    () => ClearGroupRows(grp));
            }
            else
            {
                _collapsed.Remove(grp.Title);
                grp.IsCollapsed = false;

                bool added = false;
                foreach (var it in items)
                {
                    if (grp.Contains(it)) continue;
                    // 还没实例化的行先压成 0 高：新容器建出来就是 0，不会闪一帧完整行
                    if (MarkList.ContainerFromItem(it) == null) it.RowHeight = 0;
                    grp.Add(it);
                    added = true;
                }
                if (!added && grp.Count == 0) return;

                StartExpand(items);
            }
        }

        private void ClearGroupRows(FolderGroup group)
        {
            _restoringSelection = true;
            try
            {
                foreach (var item in group) item.IsSelected = false;
                if (group.Contains(MarkList.SelectedItem as FolderItem)) MarkList.SelectedItem = null;
                group.Clear();
            }
            finally { _restoringSelection = false; }
            UpdateDetail();
        }

        /// <summary>
        /// 展开：等布局实例化行容器后再动高度，每帧重试，最多 8 次。
        /// </summary>
        private void StartExpand(List<FolderItem> items)
        {
            int seq = ++_expandSeq;
            ExpandStepAsync(items, 0, seq);
        }

        private async void ExpandStepAsync(List<FolderItem> items, int attempt, int seq)
        {
            if (seq != _expandSeq) return;          // 又被点了，这次作废
            MarkList.UpdateLayout();
            var rows = RealizedRows(items);
            if (rows.Count == 0)
            {
                if (attempt >= 8)
                {
                    // 等不到容器就别再压着了，直接让行以正常高度出现，不能留下 0 高的隐形行
                    foreach (var it in items) it.RowHeight = RowNaturalHeight;
                    return;
                }
                await System.Threading.Tasks.Task.Delay(16);
                ExpandStepAsync(items, attempt + 1, seq);
                return;
            }
            // 交还自然高度再量：量完立刻在同一个 tick 里钉成 0 起步，中间不渲染
            foreach (var it in items) it.RowHeight = 44;
            _groupAnim = ListRowAnimation.Expand(rows, ListRowAnimation.ExpandMs, null, RowNaturalHeight);
        }

        /// <summary>取这一组里已经实例化的行容器（虚拟化没实例化的行不用管，反正看不见）。</summary>
        private List<ListViewItem> RealizedRows(List<FolderItem> items)
        {
            var rows = new List<ListViewItem>();
            foreach (var it in items)
            {
                var c = MarkList.ContainerFromItem(it) as ListViewItem;
                if (c != null && c.IsLoaded) rows.Add(c);
            }
            return rows;
        }

        private void Search_Changed(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            _query = sender.Text.Trim();
            ApplyFilter();
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (FilterBox.SelectedIndex >= 0) ApplyFilter();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            SetVisibleSelection(true);
        }

        private void ClearSelection_Click(object sender, RoutedEventArgs e)
        {
            SetVisibleSelection(false);
        }

        private void SetVisibleSelection(bool selected)
        {
            _restoringSelection = true;
            try
            {
                foreach (var group in _groups)
                    foreach (var item in group) item.IsSelected = selected;
            }
            finally { _restoringSelection = false; }
        }

        private void RowCheckBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox check) return;
            // Let CheckBox process its own input, then stop it reaching ListViewItem.
            // handledEventsToo also covers control templates that already handle the press.
            var pressed = new Microsoft.UI.Xaml.Input.PointerEventHandler(RowCheckBox_PointerPressed);
            var tapped = new Microsoft.UI.Xaml.Input.TappedEventHandler(RowCheckBox_Tapped);
            check.RemoveHandler(UIElement.PointerPressedEvent, pressed);
            check.RemoveHandler(UIElement.TappedEvent, tapped);
            check.AddHandler(UIElement.PointerPressedEvent, pressed, true);
            check.AddHandler(UIElement.TappedEvent, tapped, true);
        }

        private void RowCheckBox_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
            => e.Handled = true;

        private void RowCheckBox_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
            => e.Handled = true;

        private void RowCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox check || check.DataContext is not FolderItem item) return;
            // Checked can run before the two-way binding has updated the model.
            item.IsSelected = check.IsChecked == true;
        }

        private void MarkList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_restoringSelection) UpdateDetail();
        }

        private async void Apply_Click(object sender, RoutedEventArgs e)
            => await RunOperationAsync(ApplySelectedAsync);

        private async System.Threading.Tasks.Task ApplySelectedAsync()
        {
            var targets = SelectedTargets();
            if (targets.Count == 0)
            {
                await ShowDialog("还没选文件夹", "请点击左侧复选框勾选要处理的文件夹，或点「全选」。");
                return;
            }

            string color;
            if (ColorBox.SelectedIndex == Engine.ColorTitles.Length)
            {
                // 「自定义…」：和右键菜单同一个取色器，选完再统一套到选中项
                color = await ColorPickerWindow.PickAsync(targets[0].Path);
                if (string.IsNullOrEmpty(color)) return;
                DropColorToken = color;
            }
            else
            {
                int ci = Math.Max(0, ColorBox.SelectedIndex);
                if (ci >= Engine.Colors.Length) ci = 0;
                color = Engine.Colors[ci];
            }

            await RunBatchAsync(targets, "set", color);
        }

        // ---------------- 详情条 ----------------

        private void UpdateDetail()
        {
            var it = MarkList.SelectedItem as FolderItem;
            if (it == null)
            {
                if (_detailOpen) _detailAnim = DrawerAnimation.Toggle(DetailPanel, false, _detailAnim);
                _detailOpen = false;
                DetailIcon.Source = null;
                DetailTitle.Text = "";
                DetailMeta.Text = "";
                return;
            }

            // 先把内容填好再展开，动画过程中看到的就是新内容
            DetailTitle.Text = it.Path;
            DetailMeta.Text = it.ColorTitle + " · 缓存" + it.CacheText + " · 目录" + it.DirText;

            try
            {
                string ico = Engine.IconPathOf(it.Path);
                DetailIcon.Source = string.IsNullOrEmpty(ico)
                    ? null
                    : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage
                    {
                        CreateOptions = Microsoft.UI.Xaml.Media.Imaging.BitmapCreateOptions.IgnoreImageCache,
                        UriSource = new Uri(ico)
                    };
            }
            catch { DetailIcon.Source = null; }

            if (!_detailOpen) _detailAnim = DrawerAnimation.Toggle(DetailPanel, true, _detailAnim);
            _detailOpen = true;

            DetailSize_Changed(null, null);
        }

        private void DetailSize_Changed(object sender, SelectionChangedEventArgs e)
        {
            double s = DetailSizeBox.SelectedIndex == 1 ? 96
                : DetailSizeBox.SelectedIndex == 2 ? 128 : 64;
            DetailIconBox.Width = s;
            DetailIconBox.Height = s;
        }

        private void MarkList_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            var item = ItemFromRowContent(e.OriginalSource as DependencyObject);
            if (item == null) return;
            e.Handled = true;
            OpenPath(item.Path);
        }

        internal static FolderItem ItemFromRowContent(DependencyObject source)
        {
            for (var current = source; current != null; current = VisualTreeHelper.GetParent(current))
            {
                // Rapid checkbox clicks must not also open Explorer.
                if (current is CheckBox) return null;
                if (current is ListViewItem row) return row.Content as FolderItem;
            }
            return null;
        }

        private void OpenPath(string path)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"")
                { UseShellExecute = true };
                System.Diagnostics.Process.Start(psi);
            }
            catch { }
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

        private async void RemoveMark_Click(object sender, RoutedEventArgs e)
        {
            await RunOperationAsync(() => RunBatchAsync(SelectedTargets(), "clear", "none"));
        }

        private async void Clean_Click(object sender, RoutedEventArgs e)
            => await RunOperationAsync(CleanAsync);

        private async System.Threading.Tasks.Task CleanAsync()
        {
            Engine.CleanResult found = null;
            try { found = await System.Threading.Tasks.Task.Run(() => Engine.FindDeadEntries()); }
            catch { }

            if (found == null)
            {
                await ShowDialog("扫描失败", "读标记清单时出错，稍后再试。");
                return;
            }

            if (found.Dead == 0)
            {
                await ShowDialog("没有失效条目", found.Offline > 0
                    ? $"有 {found.Offline} 个文件夹当前访问不到（共享盘可能离线或休眠）。为了不误删，这次没有清理它们；等共享盘恢复后再试。"
                    : "所有已标记的文件夹都还在。");
                return;
            }

            string extra = found.Offline > 0
                ? $"\n\n另有 {found.Offline} 个当前访问不到（共享盘离线），这次不动它们。"
                : "";
            var dlg = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "清理失效条目",
                Content = $"有 {found.Dead} 个已标记的文件夹找不到了（可能被删除或移动）。清理后从列表移除它们，不影响其他文件夹。{extra}",
                PrimaryButtonText = "清理",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(dlg) != ContentDialogResult.Primary) return;

            int removed = await System.Threading.Tasks.Task.Run(() => Engine.RemoveDeadEntries(found.Removed));
            LoadMarks();
            await ShowDialog("清理结果", $"移除了 {removed} 个失效条目。" + (removed < found.Dead
                ? $"另有 {found.Dead - removed} 个已恢复、不可访问或状态已变化，未清理。" : ""));
        }

        /// <summary>撤销选中文件夹的上一次颜色（引擎会读 prev 记录再套回去）。</summary>
        private async void Undo_Click(object sender, RoutedEventArgs e)
        {
            await RunOperationAsync(() => RunBatchAsync(SelectedTargets(), "undo", "none"));
        }

        /// <summary>强制把所有标记按当前内容重画一遍（含内容预览）。</summary>
        private async void RebuildAll_Click(object sender, RoutedEventArgs e)
            => await RunOperationAsync(RebuildAllAsync);

        private async System.Threading.Tasks.Task RebuildAllAsync()
        {
            var dlg = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "全部重画",
                Content = "按当前内容重新生成所有标记的图标。文件夹多的时候要几分钟，期间资源管理器会陆续刷新。",
                PrimaryButtonText = "开始",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(dlg) != ContentDialogResult.Primary) return;

            bool ok = await System.Threading.Tasks.Task.Run(Engine.RebuildIcons);
            LoadMarks();

            var done = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = ok ? "重画完成" : "重画失败",
                Content = ok ? "全部标记已按当前内容更新。" : "有标记未能刷新。请检查共享盘连接和文件占用，稍后重试。详情见「日志」页的 refresh.log。",
                CloseButtonText = "知道了"
            };
            await Dialogs.ShowAsync(done);
        }

        private async System.Threading.Tasks.Task RunBatchAsync(List<FolderItem> targets, string action, string color)
        {
            if (targets.Count == 0) return;
            int failed = await System.Threading.Tasks.Task.Run(() =>
            {
                int count = 0;
                foreach (var item in targets)
                    if (item.Path.IndexOf('"') >= 0 || !Engine.RunEngine($"{action} {color} \"{item.Path}\" quiet", true)) count++;
                return count;
            });
            LoadMarks();
            if (failed > 0) await ShowDialog("部分操作失败", $"{targets.Count} 个文件夹中有 {failed} 个未能完成。请检查共享盘连接和写入权限后重试。");
        }

        private async System.Threading.Tasks.Task RunOperationAsync(Func<System.Threading.Tasks.Task> operation)
        {
            if (_operationRunning) return;
            _operationRunning = true;
            SetOperationControlsEnabled(false);
            try { await operation(); }
            catch (Exception ex) { await ShowDialog("操作失败", ex.Message); }
            finally
            {
                SetOperationControlsEnabled(true);
                _operationRunning = false;
                // Leave the signature untouched: polling must retry any external change.
            }
        }

        private void SetOperationControlsEnabled(bool enabled)
        {
            MarkList.IsEnabled = enabled;
            foreach (var control in FilterRow.Children.Concat(ActionsRow.Children).OfType<Control>())
                control.IsEnabled = enabled;
        }

        private List<FolderItem> SelectedTargets()
        {
            var list = new List<FolderItem>();
            foreach (var group in _groups)
                foreach (var item in group)
                    if (item.IsSelected) list.Add(item);
            return list;
        }
    }
}

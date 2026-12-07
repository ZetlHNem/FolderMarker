using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    // ---------------- 数据模型 ----------------

    /// <summary>日志页的一行：普通记录 / 异常记录 / 段落标题。</summary>
    public class LogLine
    {
        public string Time { get; set; } = "";
        public string Message { get; set; } = "";
        /// <summary>段落标题右侧的小字（如「· 128 行」）。</summary>
        public string Meta { get; set; } = "";
        public bool IsError { get; set; }
        public bool IsSection { get; set; }
        /// <summary>菜单注册日志带完整日期，时间列要比普通日志宽。</summary>
        public bool HasDate { get; set; }
        /// <summary>排序键：带日期的用完整时间；老日志只有时分秒时用文件日期补齐。</summary>
        public DateTime SortAt { get; set; }
        /// <summary>原始行（复制用）。</summary>
        public string Raw { get; set; } = "";
    }

    public class LogTemplateSelector : DataTemplateSelector
    {
        public DataTemplate Normal { get; set; }
        public DataTemplate Dated { get; set; }
        public DataTemplate Error { get; set; }
        public DataTemplate DatedError { get; set; }
        public DataTemplate Section { get; set; }

        protected override DataTemplate SelectTemplateCore(object item)
        {
            var line = item as LogLine;
            if (line == null) return Normal;
            if (line.IsSection) return Section;
            if (line.IsError) return line.HasDate ? DatedError : Error;
            return line.HasDate ? Dated : Normal;
        }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
            => SelectTemplateCore(item);
    }

    // ---------------- 页面 ----------------

    public sealed partial class LogPage : Page, IRefreshable
    {
        /// <summary>
        /// 两种日志时间格式都要认：
        ///   refresh.log（含新版）：yyyy-MM-dd HH:mm:ss.fff 消息；老行是 HH:mm:ss.fff
        ///   register_menu.log：yyyy-MM-dd HH:mm:ss 消息
        /// 以前只认后者之外的一种，菜单日志整份被当成上一条续行，显示成「菜单注册 · 1 行」一大坨。
        /// </summary>
        private static readonly Regex TimeRx = new Regex(
            @"^(?<t>(?:\d{4}-\d{2}-\d{2}[ T])?\d{1,2}:\d{2}:\d{2}(?:\.\d+)?)\s+(?<m>.*)$",
            RegexOptions.Compiled);

        private readonly List<LogLine> _all = new List<LogLine>();
        private List<LogLine> _view = new List<LogLine>();
        private string _rawRefresh = "";
        private string _rawMenu = "";
        private string _query = "";

        public LogPage()
        {
            this.InitializeComponent();

            SourceBox.Items.Add("全部");
            SourceBox.Items.Add("刷新日志");
            SourceBox.Items.Add("菜单注册");
            SourceBox.SelectedIndex = 0;

            Load();
        }

        public void Refresh() => Load();

        private void Load()
        {
            _rawRefresh = Engine.ReadLogTail("refresh.log", 500);
            _rawMenu = Engine.ReadLogTail("register_menu.log", 80);
            Rebuild();
            ApplyFilter(true);
        }

        // ---------------- 解析 ----------------

        /// <summary>
        /// 把原始文本切成行，并把续行（没有时间戳的行）贴回上一条。
        /// fallbackDate：老日志只有「HH:mm:ss.fff」没有日期，用日志文件修改日期补齐排序键。
        /// </summary>
        private static List<LogLine> Parse(string raw, DateTime fallbackDate)
        {
            var list = new List<LogLine>();
            if (string.IsNullOrEmpty(raw)) return list;

            foreach (string rawLine in raw.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.TrimEnd();
                if (line.Length == 0) continue;
                // Engine.ReadLogTail 的占位提示不是日志内容
                if (line.StartsWith("（暂无日志）") || line.StartsWith("（暂无")) continue;

                if (line.StartsWith("读取失败："))
                {
                    list.Add(new LogLine { Message = line, IsError = true, Raw = line, SortAt = fallbackDate });
                    continue;
                }

                Match m = TimeRx.Match(line);
                if (m.Success)
                {
                    string msg = m.Groups["m"].Value;
                    string stamp = m.Groups["t"].Value;
                    bool hasDate = stamp.IndexOf('-') >= 0;
                    DateTime at;
                    if (hasDate)
                    {
                        DateTime.TryParse(stamp, out at);
                    }
                    else
                    {
                        TimeSpan tod;
                        TimeSpan.TryParse(stamp, out tod);
                        at = fallbackDate.Date.Add(tod);
                        // 老格式只有时分秒，展示时补上文件日期，和菜单日志的列宽/样式对齐。
                        // Raw 保持原样，复制出去的还是原始日志。
                        stamp = at.ToString("yyyy-MM-dd HH:mm:ss.fff");
                    }
                    list.Add(new LogLine
                    {
                        Time = stamp,
                        Message = msg,
                        IsError = IsErrorLine(msg),
                        HasDate = true,
                        SortAt = at,
                        Raw = line
                    });
                }
                else if (list.Count > 0)
                {
                    LogLine prev = list[list.Count - 1];
                    prev.Message += "\n" + line;
                    prev.Raw += "\n" + line;
                    prev.IsError |= IsErrorLine(line);
                }
                else
                {
                    list.Add(new LogLine { Message = line, IsError = IsErrorLine(line), Raw = line, SortAt = fallbackDate });
                }
            }
            return list;
        }

        /// <summary>老日志没有日期，用文件最后写入时间补齐；取不到就用今天。</summary>
        private static DateTime LogDate(string file)
        {
            try
            {
                string p = Engine.LogFilePath(file);
                if (File.Exists(p)) return File.GetLastWriteTime(p);
            }
            catch { }
            return DateTime.Today;
        }

        private static bool IsErrorLine(string line)
        {
            return line.IndexOf("失败", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("错误", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("异常", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 按当前选的数据源重建行表。两个日志合并后按时间升序排：旧的在上、最新的在下。
        /// 老 refresh.log 行没有日期，Parse 已用文件修改日期补齐，所以跨文件也能正确排序。
        /// </summary>
        private void Rebuild()
        {
            _all.Clear();

            int source = Math.Max(0, SourceBox.SelectedIndex);
            var lines = new List<LogLine>();
            if (source == 0 || source == 1) lines.AddRange(Parse(_rawRefresh, LogDate("refresh.log")));
            if (source == 0 || source == 2) lines.AddRange(Parse(_rawMenu, LogDate("register_menu.log")));

            // OrderBy 是稳定排序：同一时间戳的行保持文件里的原始顺序
            var ordered = lines.OrderBy(l => l.SortAt).ToList();
            if (ordered.Count == 0) return;

            string title = source == 0 ? "全部日志" : source == 1 ? "刷新日志" : "菜单注册";
            _all.Add(Section(title, ordered.Count));
            _all.AddRange(ordered);
        }

        private static LogLine Section(string title, int count)
        {
            return new LogLine
            {
                IsSection = true,
                Message = title,
                Meta = "· " + count + " 行",
                Raw = "==== " + title + " ===="
            };
        }

        // ---------------- 筛选 ----------------

        private bool Match(LogLine line)
        {
            if (ErrorToggle.IsChecked == true && !line.IsError) return false;
            if (_query.Length > 0
                && line.Message.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0
                && line.Time.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        private void ApplyFilter(bool jumpToEnd)
        {
            int total = 0;
            foreach (var l in _all) if (!l.IsSection) total++;

            var output = new List<LogLine>();
            int shown = 0, errors = 0;

            LogLine section = null;
            var bucket = new List<LogLine>();

            void Flush()
            {
                var keep = new List<LogLine>();
                foreach (var l in bucket) if (Match(l)) keep.Add(l);
                if (keep.Count > 0)
                {
                    if (section != null)
                    {
                        section.Meta = "· " + keep.Count + " 行";
                        output.Add(section);
                    }
                    output.AddRange(keep);
                    shown += keep.Count;
                    foreach (var l in keep) if (l.IsError) errors++;
                }
                bucket.Clear();
            }

            foreach (var l in _all)
            {
                if (l.IsSection) { Flush(); section = l; }
                else bucket.Add(l);
            }
            Flush();

            _view = output;
            LogList.ItemsSource = _view;

            bool filtered = _query.Length > 0 || ErrorToggle.IsChecked == true;
            CountText.Text = filtered
                ? $"显示 {shown} / 共 {total} 行"
                : $"共 {total} 行";

            ErrorBadge.Visibility = errors > 0 ? Visibility.Visible : Visibility.Collapsed;
            ErrorBadgeText.Text = "异常 " + errors;

            bool empty = shown == 0;
            EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            JumpBtn.IsEnabled = !empty;
            CopyBtn.IsEnabled = !empty;
            if (empty)
            {
                EmptyTitle.Text = filtered ? "没有匹配的日志" : "暂无日志";
                EmptyHint.Text = filtered
                    ? "换个关键字，或关掉「只看异常」"
                    : "守护进程跑起来后，记录会出现在这里";
            }

            if (empty) return;
            // 默认打开/切换数据源/重新读取都停在最新（最下面）。
            // 构造函数里 Load 时 ListView 还没布局，ScrollIntoView 会被吞掉 ——
            // 排到 UI 队列、等页面 Loaded 后再滚。
            if (jumpToEnd) QueueScrollToBottom();
            else ScrollTo(0);
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // 页面第一次显示时把滚动条放到底（最新日志），构造阶段的尝试太早会失效
            if (_view.Count > 0) QueueScrollToBottom();
        }

        private void QueueScrollToBottom()
        {
            // 虚拟化列表第一次布局时 ScrollableHeight 还没算准，滚一次往往差几行；
            // 同一消息循环里排两次也不够。用定时器隔 120ms 连滚三次，等高度收敛。
            void ScrollOnce()
            {
                try
                {
                    LogList.UpdateLayout();
                    ScrollViewer sv = FindDescendant<ScrollViewer>(LogList);
                    if (sv != null && sv.ScrollableHeight > 0)
                    {
                        sv.ChangeView(null, sv.ScrollableHeight, null, false);
                    }
                    if (_view.Count > 0)
                    {
                        LogList.ScrollIntoView(_view[_view.Count - 1]);
                    }
                }
                catch { }
            }

            try
            {
                ScrollOnce();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                int ticks = 0;
                timer.Tick += (s, e) =>
                {
                    ScrollOnce();
                    if (++ticks >= 3) timer.Stop();
                };
                timer.Start();
            }
            catch { }
        }

        private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T hit) return hit;
                T deeper = FindDescendant<T>(child);
                if (deeper != null) return deeper;
            }
            return null;
        }

        private void ScrollTo(int index)
        {
            if (index < 0 || index >= _view.Count) return;
            try
            {
                LogList.UpdateLayout();
                LogList.ScrollIntoView(_view[index]);
            }
            catch { }
        }

        // ---------------- 交互 ----------------

        private void Search_Changed(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            _query = (sender.Text ?? "").Trim();
            ApplyFilter(false);
        }

        private void Source_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (SourceBox.SelectedIndex < 0) return;
            Rebuild();
            ApplyFilter(true);
        }

        private void Error_Toggled(object sender, RoutedEventArgs e) => ApplyFilter(false);

        private void Refresh_Click(object sender, RoutedEventArgs e) => Load();

        private void Jump_Click(object sender, RoutedEventArgs e) => QueueScrollToBottom();

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var l in _view) sb.AppendLine(l.Raw);
                var package = new DataPackage();
                package.SetText(sb.ToString());
                Clipboard.SetContent(package);
            }
            catch { }
        }

        private void OpenFile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string p = Engine.LogFilePath("refresh.log");
                if (!File.Exists(p)) return;
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + p + "\"") { UseShellExecute = true });
            }
            catch { }
        }
    }
}

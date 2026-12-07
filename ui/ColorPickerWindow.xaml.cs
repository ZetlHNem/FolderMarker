using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 右键菜单「自定义颜色」的取色窗口。
    /// HSV 矩形（SV 面板 + 色相条）选色，RGB 三根滑杆精调，HEX 可直接输入；
    /// 预设色、最近使用、写入 token 和跨进程主题跟随都保留。
    /// </summary>
    public sealed partial class ColorPickerWindow : Window
    {
        private readonly string _folder;
        private bool _loading = true;
        private Color _current = Color.FromArgb(255, 0x00, 0x67, 0xC0);
        private Color _originalColor = Color.FromArgb(255, 0x00, 0x67, 0xC0);
        private double _h = 205, _s = 100, _v = 75;

        // 取色器是独立进程，管理台改主题时的进程内事件通知不到这里。
        // 用 DispatcherTimer 轻量轮询 settings.txt + 系统深浅色，变了才刷界面。
        private DispatcherTimer _themeTimer;
        private string _themeKey;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // 「批量上自定义色」用：只返回 token，不直接写 desktop.ini
        private readonly bool _returnOnly;
        private string _result;
        private TaskCompletionSource<string> _tcs;

        public ColorPickerWindow(string folder) : this(folder, false) { }

        public ColorPickerWindow(string folder, bool returnOnly)
        {
            this.InitializeComponent();
            // 任务列表（Alt+Tab / Win+Tab）里的图标
            WindowIcon.Apply(this, TitleBarIcon);
            WindowTitleBar.Apply(this, AppTitleBar);
            _folder = folder;
            _returnOnly = returnOnly;

            FolderText.Text = folder;

            try
            {
                var aw = this.AppWindow;
                aw.Resize(new Windows.Graphics.SizeInt32(600, 620));
                // 外观页可开关「取色器置顶」，开着就常驻顶层。
                // AppWindow.IsAlwaysOnTop 是 1.7 才有的，1.6 要走 OverlappedPresenter
                if (aw.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                {
                    presenter.IsAlwaysOnTop = Engine.GetSetting("PickerTopmost", 0) == 1;
                }
                var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                    aw.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
                if (area != null)
                {
                    var r = area.WorkArea;
                    aw.Move(new Windows.Graphics.PointInt32(
                        r.X + (r.Width - 600) / 2, r.Y + (r.Height - 620) / 2));
                }
            }
            catch { }

            ApplyTheme();
            _themeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _themeTimer.Tick += (s, e) => { SyncTopmost(); ApplyTheme(); };
            _themeTimer.Start();
            Closed += (s, e) => _themeTimer.Stop();
            RootGrid.Loaded += (s, e) => SyncControls();   // 布局完成后按实际尺寸摆游标

            BuildPresets();
            BuildRecents();

            // 初始色：文件夹当前颜色 → 最近用过的第一个 → 默认蓝
            string initial = null;
            try
            {
                string token = Engine.DescribeIni(folder, out _);
                if (!string.IsNullOrEmpty(token) && token.StartsWith("c", StringComparison.OrdinalIgnoreCase)
                    && token.Length >= 7)
                {
                    initial = token.Substring(1, 6);
                }
                else if (!string.IsNullOrEmpty(token))
                {
                    int idx = Array.IndexOf(Engine.Colors, token);
                    if (idx >= 0) initial = PresetHex[idx];
                }
            }
            catch { }

            if (string.IsNullOrEmpty(initial))
            {
                var recent = Engine.RecentColors();
                if (recent.Length > 0) initial = recent[0];
            }

            SetColor(ParseHex(initial) ?? Color.FromArgb(255, 0x00, 0x67, 0xC0));
            // 左侧「旧」色块固定显示打开窗口时文件夹的颜色，右侧「新」跟着选色实时变
            _originalColor = _current;
            OldPreviewBox.Background = new SolidColorBrush(_originalColor);
            _loading = false;
            SyncControls();
        }

        private static readonly string[] PresetHex =
        {
            "E84A3F", "F2A33C", "E8C21C", "4CAF50", "4285E0", "9C5BC8", "8A8A8A"
        };

        private static readonly string[] PresetTitles =
        {
            "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "灰色"
        };

        /// <summary>轮询「取色器置顶」设置，变了就地切 IsAlwaysOnTop（管理台开着也能即时生效）。</summary>
        private void SyncTopmost()
        {
            try
            {
                bool top = Engine.GetSetting("PickerTopmost", 0) == 1;
                if (this.AppWindow?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p
                    && p.IsAlwaysOnTop != top)
                {
                    p.IsAlwaysOnTop = top;
                }
            }
            catch { }
        }

        private void ApplyTheme()
        {
            try
            {
                // PickerTheme：0 跟随主窗口（沿用主窗口的 Theme 设置）/ 1 浅色 / 2 深色
                int picker = Engine.GetSetting("PickerTheme", 0);
                int theme = picker == 1 ? 1 : picker == 2 ? 2 : Engine.GetSetting("Theme", 0);
                bool systemDark = MainWindow.IsSystemDarkTheme();
                string key = theme + "|" + systemDark;
                if (key == _themeKey) return;   // 没变就别碰 XAML，免得闪烁
                _themeKey = key;

                WindowRoot.RequestedTheme = theme == 1 ? ElementTheme.Light
                    : theme == 2 ? ElementTheme.Dark : ElementTheme.Default;

                // 标题栏和按钮跟随取色器主题，DWM 仅负责窗口外框明暗。
                bool dark = theme == 2 || (theme == 0 && systemDark);
                try { AppTheme.ApplyAppLevel(dark); } catch { }
                WindowTitleBar.UpdateColors(this, dark);

                int flag = dark ? 1 : 0;
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                DwmSetWindowAttribute(hwnd, 20, ref flag, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
        }

        private void BuildPresets()
        {
            for (int i = 0; i < PresetHex.Length; i++)
            {
                var btn = new Button
                {
                    Width = 32,
                    Height = 32,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(16),
                    Background = new SolidColorBrush(ParseHex(PresetHex[i]) ?? Colors.Gray),
                    BorderBrush = new SolidColorBrush(Colors.Black),
                    BorderThickness = new Thickness(0.5)
                };
                ToolTipService.SetToolTip(btn, PresetTitles[i]);
                string hex = PresetHex[i];
                btn.Click += (s, e) => SetColor(ParseHex(hex) ?? Colors.Gray);
                PresetPanel.Children.Add(btn);
            }
        }

        private void BuildRecents()
        {
            RecentPanel.Children.Clear();
            var recent = Engine.RecentColors();
            int shown = 0;
            foreach (var hex in recent)
            {
                var rgb = ParseHex(hex);
                if (rgb == null) continue;
                var btn = new Button
                {
                    Width = 32,
                    Height = 32,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(16),
                    Background = new SolidColorBrush(rgb.Value),
                    BorderBrush = new SolidColorBrush(Colors.Black),
                    BorderThickness = new Thickness(0.5)
                };
                ToolTipService.SetToolTip(btn, "#" + hex.ToUpperInvariant());
                string h = hex;
                btn.Click += (s, e) => SetColor(ParseHex(h) ?? Colors.Gray);
                RecentPanel.Children.Add(btn);
                if (++shown >= 10) break;
            }
            if (shown == 0)
            {
                RecentPanel.Children.Add(new TextBlock
                {
                    Text = "选过的颜色会记在这里，下次一点即用",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Colors.Gray)
                });
            }
        }

        // ---------------- 颜色状态 ----------------

        private void SetColor(Color c)
        {
            _current = c;
            RgbToHsv(c, out _h, out _s, out _v);
            SyncControls();
        }

        private Color CurrentColor() => _current;

        private void SyncControls()
        {
            bool prev = _loading;
            _loading = true;   // 赋值会触发 ValueChanged/TextChanged，避免递归

            // SV 面板：底色是当前色相的纯色；横轴饱和度、纵轴明度（上亮下暗）。
            SvBase.Background = new SolidColorBrush(HsvToRgb(_h, 100, 100));
            double sw = SvField.ActualWidth > 0 ? SvField.ActualWidth : 290;
            double sh = SvField.ActualHeight > 0 ? SvField.ActualHeight : 290;
            SvCursor.Margin = new Thickness(
                Clamp(_s / 100.0 * sw - 8, 0, sw - 16),
                Clamp((1 - _v / 100.0) * sh - 8, 0, sh - 16), 0, 0);

            // 色相游标：0° 最左，360° 最右。
            double hw = HueField.ActualWidth > 0 ? HueField.ActualWidth : 552;
            HueCursor.Margin = new Thickness(Clamp(_h / 360.0 * hw - 7, 0, hw - 14), 0, 0, 0);

            RSlider.Value = _current.R;
            GSlider.Value = _current.G;
            BSlider.Value = _current.B;
            RBox.Value = _current.R;
            GBox.Value = _current.G;
            BBox.Value = _current.B;
            HexBox.Text = "#" + Hex6(_current);
            HsvText.Text = "H " + ((int)Math.Round(_h)) + "°   S " + ((int)Math.Round(_s))
                + "%   V " + ((int)Math.Round(_v)) + "%";
            PreviewBox.Background = new SolidColorBrush(_current);
            TokenText.Text = "写入颜色：c" + Hex6(_current);
            _loading = prev;
        }

        private static double Clamp(double v, double lo, double hi) =>
            v < lo ? lo : v > hi ? hi : v;

        private static string Hex6(Color c) => c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        // ---------------- HSV 矩形 + 色相条 ----------------

        private bool _svDragging, _hueDragging;

        private void Sv_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _svDragging = true;
            SvField.CapturePointer(e.Pointer);
            UpdateSv(e);
        }

        private void Sv_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_svDragging) UpdateSv(e);
        }

        private void Sv_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            _svDragging = false;
            try { SvField.ReleasePointerCapture(e.Pointer); } catch { }
        }

        private void UpdateSv(PointerRoutedEventArgs e)
        {
            var p = e.GetCurrentPoint(SvField).Position;
            double w = SvField.ActualWidth, h = SvField.ActualHeight;
            if (w <= 0 || h <= 0) return;
            _s = Clamp(p.X / w * 100.0, 0, 100);
            _v = Clamp((1 - p.Y / h) * 100.0, 0, 100);
            _current = HsvToRgb(_h, _s, _v);
            SyncControls();
        }

        private void Hue_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _hueDragging = true;
            HueField.CapturePointer(e.Pointer);
            UpdateHue(e);
        }

        private void Hue_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_hueDragging) UpdateHue(e);
        }

        private void Hue_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            _hueDragging = false;
            try { HueField.ReleasePointerCapture(e.Pointer); } catch { }
        }

        private void UpdateHue(PointerRoutedEventArgs e)
        {
            var p = e.GetCurrentPoint(HueField).Position;
            double w = HueField.ActualWidth;
            if (w <= 0) return;
            _h = Clamp(p.X / w * 360.0, 0, 360);
            _current = HsvToRgb(_h, _s, _v);
            SyncControls();
        }

        // ---------------- RGB 滑杆 / 数字框 / HEX ----------------

        private void ApplyRgb(byte r, byte g, byte b)
        {
            _current = Color.FromArgb(255, r, g, b);
            RgbToHsv(_current, out _h, out _s, out _v);
            SyncControls();
        }

        private void RgbSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_loading) return;
            ApplyRgb((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value);
        }

        private static byte ChannelNumber(double v)
        {
            // NumberBox 清空时 Value 是 NaN，先忽略，别把颜色写成 0
            if (double.IsNaN(v)) return 0;
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)Math.Round(v);
        }

        private void RgbInput_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs e)
        {
            if (_loading) return;
            // 任一框正在输入时只取当前有效值；NaN 交给 SyncControls 回填
            if (double.IsNaN(RBox.Value) || double.IsNaN(GBox.Value) || double.IsNaN(BBox.Value)) return;
            ApplyRgb(ChannelNumber(RBox.Value), ChannelNumber(GBox.Value), ChannelNumber(BBox.Value));
        }

        private void Hex_Changed(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            var c = ParseHex(HexBox.Text);
            if (c == null) return;
            SetColor(c.Value);
        }

        private static Color? ParseHex(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = text.Trim().TrimStart('#');
            if (s.Length != 6) return null;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return null;
            return Color.FromArgb(255, (byte)((v >> 16) & 0xFF), (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF));
        }

        private static void RgbToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double d = max - min;

            v = max * 100.0;
            s = max <= 0 ? 0 : d / max * 100.0;

            if (d <= 0) { h = 0; return; }
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
            if (h < 0) h += 360;
        }

        private static Color HsvToRgb(double h, double s, double v)
        {
            double sat = s / 100.0, val = v / 100.0;
            double c = val * sat;
            double hp = (h % 360) / 60.0;
            double x = c * (1 - Math.Abs((hp % 2) - 1));
            double r = 0, g = 0, b = 0;
            if (hp < 1) { r = c; g = x; }
            else if (hp < 2) { r = x; g = c; }
            else if (hp < 3) { g = c; b = x; }
            else if (hp < 4) { g = x; b = c; }
            else if (hp < 5) { r = x; b = c; }
            else { r = c; b = x; }
            double m = val - c;
            return Color.FromArgb(255,
                (byte)Math.Round((r + m) * 255),
                (byte)Math.Round((g + m) * 255),
                (byte)Math.Round((b + m) * 255));
        }

        // ---------------- 按钮 ----------------

        /// <summary>
        /// 打开取色器并等用户选完，返回 c&lt;hex6&gt; token；取消返回 null。
        /// 批量标记用（选中项统一上同一个自定义色），不在这里落盘。
        /// </summary>
        public static async Task<string> PickAsync(string folder)
        {
            var tcs = new TaskCompletionSource<string>();
            var w = new ColorPickerWindow(folder, true);
            w._tcs = tcs;
            w.Closed += (s, e) => tcs.TrySetResult(w._result);
            w.Activate();
            return await tcs.Task;
        }

        private async void Apply_Click(object sender, RoutedEventArgs e)
        {
            var c = CurrentColor();
            string hex = Hex6(c);
            string token = "c" + hex;

            if (_returnOnly)
            {
                Engine.PushRecentColor(hex);
                _result = token;
                Close();
                return;
            }

            string args = "set " + token + " \"" + _folder + "\" quiet";

            _loading = true;
            bool ok = await Task.Run(() => Engine.RunEngine(args, true));
            if (ok) Engine.PushRecentColor(hex);

            if (!ok)
            {
                _loading = false;
                var dlg = new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    Title = "设置颜色失败",
                    Content = "引擎没有返回成功。可以打开「日志」页查看刷新型记录，或确认这个文件夹还在。",
                    CloseButtonText = "知道了"
                };
                await Dialogs.ShowAsync(dlg);
                return;
            }

            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}

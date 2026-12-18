using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    /// <summary>
    /// 外观页：主题、文件夹样式和窗口材质。
    /// 头部一行放主设置（下拉框），点开头部后在缩进区里排详细行
    /// （取色器主题 / 纯色不透明度 / 深色亚克力加深），改动即时生效。
    /// </summary>
    public sealed partial class AppearancePage : Page
    {
        private bool _loading = true;

        // 抽屉动画句柄必须长期持有，Cancel 旧循环 / 防 Timer 被回收
        private DrawerAnimHandle _themeAnim;
        private DrawerAnimHandle _materialAnim;
        private DrawerAnimHandle _folderStyleAnim;
        // 页面可在重建期间重新打开；只让最后一次选择完成刷新并给出提示。
        private static CancellationTokenSource _folderStyleRefresh;

        // 主题：0 跟随系统 / 1 浅色 / 2 深色
        private static readonly int[] ThemeValues = { 0, 1, 2 };
        private static readonly string[] ThemeTitles = { "跟随系统", "浅色", "深色" };
        // 取色器主题：0 跟随主窗口 / 1 浅色 / 2 深色
        private static readonly int[] PickerValues = { 0, 1, 2 };
        private static readonly string[] PickerTitles = { "跟随主窗口", "浅色", "深色" };
        // 旧值不变；跟随系统 (3) 放在最后。
        private static readonly string[] TrayIconTitles = IconStylePolicy.Titles;
        private static readonly string[] MenuIconTitles = IconStylePolicy.Titles;
        // 材质 id：0 云母 / 1 云母 Alt / 2 轻薄亚克力 / 3 标准亚克力 / 4 纯色
        private static readonly int[] MaterialValues = { 2, 3, 0, 1, 4 };
        private static readonly string[] MaterialTitles = { "轻薄亚克力", "标准亚克力", "云母", "云母 Alt", "纯色" };

        public AppearancePage()
        {
            this.InitializeComponent();

            for (int i = 0; i < ThemeTitles.Length; i++) ThemeBox.Items.Add(ThemeTitles[i]);
            for (int i = 0; i < PickerTitles.Length; i++) PickerBox.Items.Add(PickerTitles[i]);
            for (int i = 0; i < TrayIconTitles.Length; i++) TrayIconBox.Items.Add(TrayIconTitles[i]);
            for (int i = 0; i < MenuIconTitles.Length; i++) MenuIconBox.Items.Add(MenuIconTitles[i]);
            for (int i = 0; i < MaterialTitles.Length; i++) MaterialBox.Items.Add(MaterialTitles[i]);

            int theme = Engine.GetSetting("Theme", 0);
            int ti = Array.IndexOf(ThemeValues, theme);
            ThemeBox.SelectedIndex = ti >= 0 ? ti : 0;

            int picker = Engine.GetSetting("PickerTheme", 0);
            int pi = Array.IndexOf(PickerValues, picker);
            PickerBox.SelectedIndex = pi >= 0 ? pi : 0;
            TrayIconBox.SelectedIndex = Engine.TrayIconStyle;
            MenuIconBox.SelectedIndex = Engine.MenuIconStyle;

            int material = Engine.GetSetting("Material", 0);
            int mi = Array.IndexOf(MaterialValues, material);
            MaterialBox.SelectedIndex = mi >= 0 ? mi : 2;   // 默认云母

            int opacity = Engine.GetSetting("SolidOpacity", 100);
            if (opacity < 0 || opacity > 100) { opacity = 100; }
            SolidOpacitySlider.Value = opacity;
            SolidOpacityText.Text = opacity + "%";
            // 纯色不透明度只有纯色材质用得上，其它材质置灰
            SolidOpacitySlider.IsEnabled = material == 4;

            int density = Engine.GetSetting("MaterialDensity", 0);
            if (density < 0 || density > 100) { density = 0; }
            MaterialDensitySlider.Value = density;
            MaterialDensityText.Text = density + "%";

            DarkScrimSwitch.IsOn = Engine.GetSetting("DarkScrim", 1) == 1;
            InactiveFadeSwitch.IsOn = Engine.GetSetting("InactiveFade", 1) == 1;
            PickerTopSwitch.IsOn = Engine.GetSetting("PickerTopmost", 0) == 1;

            LoadFolderStylePreview(FolderStyleWin10Preview, FolderIconStylePolicy.Win10);
            LoadFolderStylePreview(FolderStyleWin11Preview, FolderIconStylePolicy.Win11);
            LoadFolderStylePreview(FolderStyleMacPreview, FolderIconStylePolicy.MacOS);
            UpdateFolderStyleCards(Engine.FolderIconStyle);
            // 卡片头部的彩色图标（和侧边栏同一套 Fluent 资源，从输出目录读）
            LoadHeaderIcon(ThemeIcon, "appearance.png");
            LoadHeaderIcon(MaterialIcon, "window-material.png");

            _loading = false;
        }

        private static void LoadHeaderIcon(Image target, string fileName)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "icons", "sidebar-fluent", fileName);
                if (File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.DecodePixelWidth = 24;   // 源图 20px，按 24 解码避免拉糊
                    bmp.UriSource = new Uri(path);
                    target.Source = bmp;
                }
            }
            catch { }
        }

        private static void LoadFolderStylePreview(Image target, int style)
        {
            try
            {
                string path = Engine.FolderIconPreviewPath(style);
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var bitmap = new BitmapImage();
                    bitmap.DecodePixelWidth = 112;
                    bitmap.UriSource = new Uri(path);
                    target.Source = bitmap;
                }
            }
            catch { }
        }

        private void UpdateFolderStyleCards(int style)
        {
            bool loading = _loading;
            _loading = true;
            try
            {
                var normal = (Style)Resources["FolderStyleCard"];
                var selected = (Style)Resources["SelectedFolderStyleCard"];
                FolderStyleWin10Radio.IsChecked = style == FolderIconStylePolicy.Win10;
                FolderStyleWin11Radio.IsChecked = style == FolderIconStylePolicy.Win11;
                FolderStyleMacRadio.IsChecked = style == FolderIconStylePolicy.MacOS;
                FolderStyleWin10Card.Style = style == FolderIconStylePolicy.Win10 ? selected : normal;
                FolderStyleWin11Card.Style = style == FolderIconStylePolicy.Win11 ? selected : normal;
                FolderStyleMacCard.Style = style == FolderIconStylePolicy.MacOS ? selected : normal;
                FolderStyleSub.Text = FolderIconStylePolicy.Titles[style];
                FolderStyleHeaderIcon.Source = style switch
                {
                    FolderIconStylePolicy.Win10 => FolderStyleWin10Preview.Source,
                    FolderIconStylePolicy.MacOS => FolderStyleMacPreview.Source,
                    _ => FolderStyleWin11Preview.Source
                };
            }
            finally { _loading = loading; }
        }

        /// <summary>Explicit feedback; shared host survives page navigation.</summary>
        private void Flash(string message) => AppNotifications.Show(message);

        // ---- 卡片折叠/展开：只翻展开区和箭头，头部下拉框不参与折叠 ----

        private void ToggleThemeCard(object sender, RoutedEventArgs e)
        {
            bool open = ThemeDetails.Visibility == Visibility.Collapsed;
            _themeAnim = DrawerAnimation.Toggle(ThemeDetails, open, _themeAnim, ThemeChevron);
        }

        private void ToggleMaterialCard(object sender, RoutedEventArgs e)
        {
            bool open = MaterialDetails.Visibility == Visibility.Collapsed;
            _materialAnim = DrawerAnimation.Toggle(MaterialDetails, open, _materialAnim, MaterialChevron);
        }
        private void ToggleFolderStyleCard(object sender, RoutedEventArgs e)
        {
            bool open = FolderStyleDetails.Visibility == Visibility.Collapsed;
            _folderStyleAnim = DrawerAnimation.Toggle(FolderStyleDetails, open, _folderStyleAnim, FolderStyleChevron);
        }

        private async void FolderStyle_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading || !(sender is RadioButton radio)
                || radio.IsChecked != true || !int.TryParse(radio.Tag?.ToString(), out int style)) return;
            style = FolderIconStylePolicy.Validate(style);
            if (style == Engine.FolderIconStyle) return;

            Engine.FolderIconStyle = style;
            int saved = Engine.FolderIconStyle;
            UpdateFolderStyleCards(saved);
            if (saved != style) { Flash("文件夹样式保存失败，请检查设置文件是否可写。"); return; }
            await RebuildFolderStyleIconsAsync(false);
        }

        private async Task RebuildFolderStyleIconsAsync(bool resetting)
        {
            using var request = new CancellationTokenSource();
            var previous = _folderStyleRefresh;
            _folderStyleRefresh = request;
            previous?.Cancel();
            if (previous == null) Flash("正在刷新已有文件夹标记…");
            bool ok = false;
            try
            {
                // 快速连点时，卡片立即高亮，不排队重绘每个中间样式。
                await Task.Delay(80, request.Token);
                ok = await Task.Run(() => Engine.RefreshFolderStyle(request.Token), request.Token);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            finally
            {
                if (_folderStyleRefresh == request) _folderStyleRefresh = null;
            }
            if (request.IsCancellationRequested) return;
            Flash(ok ? (resetting ? "已恢复默认外观" : "已应用 " + FolderIconStylePolicy.Titles[Engine.FolderIconStyle] + " 文件夹样式")
                : "样式已保存，部分标记未能刷新。可稍后在管理页重建图标。");
        }

        // ---- 设置项 ----

        private void Theme_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || ThemeBox.SelectedIndex < 0) return;
            int v = ThemeValues[ThemeBox.SelectedIndex];
            Engine.SetSetting("Theme", v);
            // 立即生效：不走重启，直接把主题套到当前窗口
            try { App.CurrentMain?.ApplyTheme(v); } catch { }
            Flash("主题已设为" + ThemeTitles[ThemeBox.SelectedIndex]);
        }

        private void Picker_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || PickerBox.SelectedIndex < 0) return;
            Engine.SetSetting("PickerTheme", PickerValues[PickerBox.SelectedIndex]);
            // 取色器每 500ms 轮询 settings.txt，开着的话马上就会跟上
            Flash("取色器主题已设为" + PickerTitles[PickerBox.SelectedIndex]);
        }

        private void TrayIcon_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || TrayIconBox.SelectedIndex < 0) return;
            Engine.TrayIconStyle = TrayIconBox.SelectedIndex;
            // 托盘进程每 2 秒读一次这个值，自己换图标；不需要重启托盘
            Flash("托盘图标已设为" + TrayIconTitles[TrayIconBox.SelectedIndex]);
        }

        private void MenuIcon_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || MenuIconBox.SelectedIndex < 0) return;
            // 更新注册表 Icon 值，下次打开右键菜单生效
            Engine.MenuIconStyle = MenuIconBox.SelectedIndex;
            Flash("快捷菜单图标已设为" + MenuIconTitles[MenuIconBox.SelectedIndex]);
        }

        private void Material_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || MaterialBox.SelectedIndex < 0) return;
            int v = MaterialValues[MaterialBox.SelectedIndex];
            Engine.SetSetting("Material", v);
            // 立即生效：直接换当前窗口的 SystemBackdrop
            try { App.CurrentMain?.ApplyMaterial(v); } catch { }
            // 纯色不透明度只有纯色材质用得上，其它材质置灰
            SolidOpacitySlider.IsEnabled = v == 4;
            Flash("窗口材质已设为" + MaterialTitles[MaterialBox.SelectedIndex]);
        }

        private void SolidOpacity_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            int v = (int)Math.Round(SolidOpacitySlider.Value);
            SolidOpacityText.Text = v + "%";
            Engine.SetSetting("SolidOpacity", v);
            try { App.CurrentMain?.RefreshBackdropTint(); } catch { }
        }

        private void DarkScrim_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.SetSetting("DarkScrim", DarkScrimSwitch.IsOn ? 1 : 0);
            try { App.CurrentMain?.RefreshBackdropTint(); } catch { }
            Flash(DarkScrimSwitch.IsOn ? "深色亚克力加深已开启" : "深色亚克力加深已关闭");
        }

        private void MaterialDensity_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            int v = (int)Math.Round(MaterialDensitySlider.Value);
            MaterialDensityText.Text = v + "%";
            Engine.SetSetting("MaterialDensity", v);
            try { App.CurrentMain?.RefreshBackdropTint(); } catch { }
        }

        private void InactiveFade_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.SetSetting("InactiveFade", InactiveFadeSwitch.IsOn ? 1 : 0);
            Flash(InactiveFadeSwitch.IsOn ? "非活动变淡已开启" : "非活动变淡已关闭");
        }

        private void PickerTop_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Engine.SetSetting("PickerTopmost", PickerTopSwitch.IsOn ? 1 : 0);
            // 取色器 500ms 轮询 settings.txt，开着的话马上就会顶上去/下来
            Flash(PickerTopSwitch.IsOn ? "取色器置顶已开启" : "取色器置顶已关闭");
        }

        /// <summary>一键还原所有外观设置为默认值（主题 0 / 材质云母 / 其余开关按默认）。</summary>
        private async void ResetAppearance_Click(object sender, RoutedEventArgs e)
        {
            int previousFolderStyle = Engine.FolderIconStyle;
            try
            {
                _loading = true;   // 批量回填控件时不触发各 handler，只闪一条提示
                try
                {
                    Engine.SetSetting("Theme", 0);
                    Engine.SetSetting("PickerTheme", 0);
                    Engine.TrayIconStyle = 0;
                    Engine.FolderIconStyle = FolderIconStylePolicy.Default;
                    Engine.MenuIconStyle = 0;
                    Engine.SetSetting("Material", 0);
                    Engine.SetSetting("SolidOpacity", 100);
                    Engine.SetSetting("MaterialDensity", 0);
                    Engine.SetSetting("DarkScrim", 1);
                    Engine.SetSetting("InactiveFade", 1);
                    Engine.SetSetting("PickerTopmost", 0);
                }
                catch { }

                ThemeBox.SelectedIndex = 0;
                PickerBox.SelectedIndex = 0;
                TrayIconBox.SelectedIndex = 0;
                MenuIconBox.SelectedIndex = 0;
                UpdateFolderStyleCards(Engine.FolderIconStyle);
                MaterialBox.SelectedIndex = Array.IndexOf(MaterialValues, 0);
                SolidOpacitySlider.Value = 100;
                SolidOpacityText.Text = "100%";
                SolidOpacitySlider.IsEnabled = false;   // 默认云母不是纯色
                MaterialDensitySlider.Value = 0;
                MaterialDensityText.Text = "0%";
                DarkScrimSwitch.IsOn = true;
                InactiveFadeSwitch.IsOn = true;
                PickerTopSwitch.IsOn = false;

                try { App.CurrentMain?.ApplyTheme(0); } catch { }
                try { App.CurrentMain?.ApplyMaterial(0); } catch { }
                try { App.CurrentMain?.RefreshBackdropTint(); } catch { }
            }
            finally
            {
                _loading = false;
            }
            if (Engine.FolderIconStyle != FolderIconStylePolicy.Default)
            {
                Flash("文件夹样式未能恢复，请检查设置文件是否可写。");
                return;
            }
            if (previousFolderStyle != FolderIconStylePolicy.Default)
            {
                await RebuildFolderStyleIconsAsync(true);
                return;
            }
            Flash("已恢复默认外观");
        }
    }
}

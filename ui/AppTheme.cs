#if FM_WINUI3
using Microsoft.UI.Xaml;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 主题单一来源：设置文件里的 Theme（0 跟随系统 / 1 浅色 / 2 深色）+ 系统明暗。
    /// 主窗口以前只把 RequestedTheme 设在 RootGrid 上，ContentDialog / MenuFlyout /
    /// ToolTip 都是独立弹层，继承不到，于是深色窗口里弹出白色对话框。
    /// 统一在这里解析，并同时设应用级主题（覆盖所有弹层）+ 各窗口根元素。
    /// </summary>
    internal static class AppTheme
    {
        public static ElementTheme Current
        {
            get
            {
                int t = Engine.GetSetting("Theme", 0);
                if (t == 1) return ElementTheme.Light;
                if (t == 2) return ElementTheme.Dark;
                return MainWindow.IsSystemDarkTheme() ? ElementTheme.Dark : ElementTheme.Light;
            }
        }

        public static bool IsDark(ElementTheme theme)
        {
            return theme == ElementTheme.Dark
                || (theme == ElementTheme.Default && MainWindow.IsSystemDarkTheme());
        }

        /// <summary>应用级主题：弹窗、浮层、工具提示等独立 XamlRoot 都从这里继承。</summary>
        public static void ApplyAppLevel(bool dark)
        {
            try
            {
                Application.Current.RequestedTheme =
                    dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            }
            catch { }
        }

        /// <summary>单独进程开的窗口（安装/卸载/取色器）用这个，把根元素和应用级一起设。</summary>
        public static void ApplyToWindow(Window window, ElementTheme theme)
        {
            try
            {
                var root = window?.Content as FrameworkElement;
                if (root != null) root.RequestedTheme = theme;
            }
            catch { }
            ApplyAppLevel(IsDark(theme));
        }
    }
}
#endif

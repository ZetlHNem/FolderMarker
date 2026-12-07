using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace FolderMarker.WinUI3
{
    /// <summary>Shared 48px window chrome, including caption buttons and theme changes.</summary>
    internal static class WindowTitleBar
    {
        public static void Apply(Window window, FrameworkElement titleBar)
        {
            window.ExtendsContentIntoTitleBar = true;
            window.SetTitleBar(titleBar);
            void Refresh(FrameworkElement sender, object args) =>
                UpdateColors(window, titleBar.ActualTheme == ElementTheme.Dark);
            titleBar.ActualThemeChanged += Refresh;
            window.Closed += (sender, args) => titleBar.ActualThemeChanged -= Refresh;
            UpdateColors(window, titleBar.ActualTheme == ElementTheme.Dark);
        }

        public static void UpdateColors(Window window, bool dark)
        {
            var bar = window.AppWindow.TitleBar;
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            bar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
            bar.ButtonInactiveForegroundColor = dark
                ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x66, 0x00, 0x00, 0x00);
            bar.ButtonHoverBackgroundColor = dark
                ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0F, 0x00, 0x00, 0x00);
            bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
            bar.ButtonPressedBackgroundColor = dark
                ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0x00, 0x00, 0x00);
        }
    }
}

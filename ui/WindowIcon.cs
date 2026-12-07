#if FM_WINUI3
using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 所有窗口共用管理台的应用图标：自绘标题栏用 app-1024.png，
    /// 系统标题栏及任务切换器用同款 app.ico。
    /// </summary>
    internal static class WindowIcon
    {
        public static void Apply(Window window, Image titleBarIcon = null)
        {
            if (window == null) return;
            try
            {
                string imagePath = Path.Combine(AppContext.BaseDirectory, "icons", "app-1024.png");
                if (titleBarIcon != null && File.Exists(imagePath))
                    titleBarIcon.Source = new BitmapImage(new Uri(imagePath));
            }
            catch { }
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
                if (!File.Exists(path)) return;
                window.AppWindow?.SetIcon(path);
            }
            catch { }
        }
    }
}
#endif

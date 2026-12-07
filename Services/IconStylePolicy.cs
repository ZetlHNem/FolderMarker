using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>Persist choices, not the resolved theme: 0 color, 1 white, 2 black, 3 system.</summary>
    internal static class IconStylePolicy
    {
        public const int FollowSystem = 3;
        public static readonly string[] Titles = { "彩色", "白色", "黑色", "跟随系统" };

        public static int Validate(int value) => value >= 0 && value <= FollowSystem ? value : 0;
        public static int Resolve(int choice, bool dark) => Validate(choice) == FollowSystem
            ? (dark ? 1 : 2) : Validate(choice);

        public static bool ReadDark(bool taskbar)
        {
            try
            {
                object value = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    taskbar ? "SystemUsesLightTheme" : "AppsUseLightTheme", 1);
                return value is int light && light == 0;
            }
            catch { return false; }
        }

        public static int Tray(int choice) => Resolve(choice, ReadDark(taskbar: true));
        public static int Menu(int choice) => Resolve(choice, ReadDark(taskbar: false));
    }
}

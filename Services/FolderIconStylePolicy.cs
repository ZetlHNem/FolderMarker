namespace FolderMarker.WinUI3.Services
{
    internal static class FolderIconStylePolicy
    {
        public const int Win10 = 0;
        public const int Win11 = 1;
        public const int MacOS = 2;
        // Bump only the changed artwork. The portable INI paths stay intact.
        public const int Win10RenderVersion = 7;
        public const int MacRenderVersion = 2;
        // 原有七色 ICO 和原生内容预览归到 Win11，升级时保留现有标记。
        public const int Default = Win11;
        public static readonly string[] Titles = { "Win10", "Win11", "macOS" };
        private static readonly string[] DirectoryNames = { "win10", "win11", "macos" };

        public static int Validate(int value) => value >= Win10 && value <= MacOS ? value : Default;
        public static string DirectoryName(int value) => DirectoryNames[Validate(value)];
        public static string AssetDirectoryName(int value) => Validate(value) switch
        {
            Win10 => "win10-v" + Win10RenderVersion,
            MacOS => "macos-v" + MacRenderVersion,
            _ => DirectoryName(Default)
        };
        public static string CacheStamp(int value) => Validate(value) switch
        {
            Win10 => Win10 + "@" + Win10RenderVersion,
            MacOS => MacOS + "@" + MacRenderVersion,
            _ => Default.ToString()
        };

        public static bool RequiresRebuild(int? previousStyle, int currentStyle) =>
            Validate(previousStyle ?? Default) != Validate(currentStyle);

        public static bool RequiresRenderRebuild(string previousStamp, int currentStyle)
        {
            int current = Validate(currentStyle);
            if (string.IsNullOrWhiteSpace(previousStamp)) return current != Default;

            // Bare 0 and 2 predate the versioned artwork. Win11 retains its original stamp.
            return !string.Equals(previousStamp.Trim(), CacheStamp(current), System.StringComparison.Ordinal);
        }
    }
}

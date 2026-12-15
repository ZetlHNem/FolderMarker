using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal static partial class Program
{
    internal sealed class UpdateInfo
    {
        public string Version;
        public string DownloadUrl;
        public string Error;
        public bool Ok => Error == null && ParseVersion(Version) != null && !string.IsNullOrWhiteSpace(DownloadUrl);
        public bool HasUpdate => Ok && IsNewerVersion(Version, AppVersion);
    }

    // 仅接受完整的稳定版标签，不能把 v3.0.10-beta 或损坏的缓存截成 v3.0.10。
    private static Version ParseVersion(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var number = text.AsSpan();
        if (number[0] is 'v' or 'V') number = number[1..];
        if (number.ContainsAnyExcept("0123456789.") || !Version.TryParse(number, out var version)
            || version.Build < 0) return null;
        // GitHub 的三段版本和 Windows 的四段文件版本按末位补 0 比较。
        return version.Revision < 0 ? new Version(version.Major, version.Minor, version.Build, 0) : version;
    }

    private static bool IsNewerVersion(string latest, string current) =>
        ParseVersion(latest) is Version remote && ParseVersion(current) is Version local && remote > local;

    private static string TagFromLocation(string location)
    {
        if (string.IsNullOrEmpty(location)) return null;
        Match m = Regex.Match(location, @"\A[^?#]*/releases/tag/([^/?#]+)/?(?:[?#].*)?\z");
        string tag = m.Groups[1].Value;
        return ParseVersion(tag) != null ? tag : null;
    }

    private static string TrayUpdatePath() => Path.Combine(DataDirPath(), "update_available.txt");

    // 升级会保留数据目录。即使关闭自动检查或尚未联网，也不能把旧缓存当作更新。
    internal static string TrayUpdateVersion()
    {
        try
        {
            string path = TrayUpdatePath();
            if (!File.Exists(path)) return "";
            string tag = File.ReadAllText(path, Encoding.UTF8).Trim();
            return IsNewerVersion(tag, AppVersion) ? tag : "";
        }
        catch (Exception ex) { TryLog(ex); return ""; }
    }

    private static void SaveTrayUpdate(UpdateInfo info)
    {
        try
        {
            string path = TrayUpdatePath();
            if (info.HasUpdate)
            {
                Directory.CreateDirectory(DataDirPath());
                File.WriteAllText(path, info.Version, Encoding.UTF8);
            }
            else if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) { TryLog(ex); }
    }
}

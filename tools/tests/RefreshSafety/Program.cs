using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using FolderMarker.WinUI3.Services;

// Use the real engine, Shell and ICO renderer. Both the shared directory and
// the two independent LocalAppData profiles live in a unique temporary tree.
internal static partial class Program
{
    private static readonly string Sandbox = Path.Combine(Path.GetTempPath(), "FM-RefreshSafety-" + Guid.NewGuid().ToString("N"));
    private static string Profile;
    private static string DataDirPath() => Path.Combine(Sandbox, Profile, "FolderMarker");
    private static bool IsNetworkPath(string path) => path.StartsWith(Path.Combine(Sandbox, "share") + "\\", StringComparison.OrdinalIgnoreCase);
    private static int CmdUpdate(string[] args) => throw new NotSupportedException();
    private static int RunSelfTest() => throw new NotSupportedException();
    private static int RunDiagnose(string folder) => throw new NotSupportedException();
    private static int passed, failed;

    private static void SelectProfile(string name, int style)
    {
        Profile = name;
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(Sandbox, name));
        SetSetting("AutoCleanCopies", "0");
        SetSetting("FolderIconStyle", style.ToString());
        Require(FolderIconStyle == style, "test profile did not load");
    }
    private static string NewTarget(string name, bool shared = false) =>
        Directory.CreateDirectory(Path.Combine(Sandbox, shared ? "share" : "local", name)).FullName;
    private static string Ini(string f) => Path.Combine(f, "desktop.ini");
    private static string Icon(string f)
    {
        string path = Environment.ExpandEnvironmentVariables(IconReferencePath(ReadIconResourceRaw(Ini(f))));
        Require(Path.GetFullPath(path).StartsWith(DataDirPath() + "\\", StringComparison.OrdinalIgnoreCase), "unexpected icon path");
        return path;
    }
    private static void Mark(string f, string color = "red")
    {
        Require(f.StartsWith(Sandbox + "\\", StringComparison.OrdinalIgnoreCase), "outside test root");
        Require(EngineMain(new[] { "set", color, f }) == 0 && IsUsableFolderIcon(Icon(f)), "initial mark failed");
    }
    private static int Rebuild() => EngineMain(new[] { "refresh", "none", "force" });
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Check(string title, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + title); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + title + " " + e); }
    }

    [STAThread]
    private static int Main()
    {
        Environment.SetEnvironmentVariable("FM_QUIET", "1");
        Directory.CreateDirectory(Sandbox);
        try
        {
            Check("two profiles share a stable reference across empty, document, media and style changes", () =>
            {
                SelectProfile("sender", 2);
                string f = NewTarget("common", true);
                Mark(f);
                byte[] original = File.ReadAllBytes(Ini(f));
                Require(Icon(f).StartsWith(CacheIconDir() + "\\"), "shared reference cannot hold a per-folder preview");
                foreach (string item in new[] { "note.txt", "cover.png", "" })
                {
                    string note = Path.Combine(f, "note.txt"), picture = Path.Combine(f, "cover.png");
                    if (item == "note.txt") File.WriteAllText(note, "test");
                    else if (item == "cover.png")
                    {
                        using var bitmap = new Bitmap(256, 256);
                        using var g = Graphics.FromImage(bitmap);
                        g.Clear(Color.Blue);
                        bitmap.Save(picture, ImageFormat.Png);
                    }
                    else { File.Delete(note); File.Delete(picture); }
                    var stamp = Directory.GetLastWriteTimeUtc(f);
                    foreach (var (profile, style) in new[] { ("receiver", 1), ("sender", 2), ("receiver", 0), ("receiver", 1), ("sender", 2) })
                    {
                        SelectProfile(profile, style);
                        AddMarked(f);
                        RefreshAll(null, false, out int failures);
                        Require(failures == 0 && IsUsableFolderIcon(Icon(f)), "missing local icon for " + item + " style=" + style);
                        Require(ReadCacheSig(Icon(f)) == ContentSignature(f), "wrong per-client signature");
                        Require(RefreshAll(null, false, out failures) == 0 && failures == 0, "unchanged share repainted");
                        Require(RefreshFolderStyle(default) && Rebuild() == 0, "shared style or manual refresh failed");
                        Require(File.ReadAllBytes(Ini(f)).SequenceEqual(original), "other client rewrote the shared INI");
                        Require(Directory.GetLastWriteTimeUtc(f) == stamp, "share timestamp changed");
                    }
                }
            });
            Check("a failed legacy plain preview retries without another folder edit", () =>
            {
                SelectProfile("legacyFailure", FolderIconStylePolicy.Win10);
                string f = NewTarget(Profile);
                Mark(f);
                string plain = Icon(f), state = PlainStatePath(f, "red");
                File.WriteAllText(Path.Combine(f, "content.txt"), "test");
                string sig = ContentSignature(f);
                Require(!string.IsNullOrEmpty(sig), "expected a content signature");
                WritePlainState(state, FolderTicks(f), sig);
                Require(File.Exists(state), "missing legacy state");
                Require(RefreshOne(f, false) && Icon(f) != plain && IsUsableFolderIcon(Icon(f)), "old failure suppressed retry");
                Require(!File.Exists(state) && ReadCacheSig(Icon(f)) == ContentSignature(f), "retry state was not committed");
                Require(RefreshAll(null, false, out int failures) == 0 && failures == 0, "retried again after success");
            });
            Check("a shared plain mark from an older release migrates once when a preview is needed", () =>
            {
                SelectProfile("legacySender", FolderIconStylePolicy.Win11);
                string f = NewTarget("legacyShare", true);
                string doc = Path.Combine(f, "document.txt");
                Mark(f);
                Require(SetIconValue(Ini(f), PlainIconValue("red")) && Icon(f) == FolderStyleIconPath("red"), "failed to seed old marker");
                File.WriteAllText(doc, "test");
                Require(RefreshAll(null, false, out int failures) == 0 && failures == 0, "non-media triggered a Win11 preview");
                SelectProfile("legacyReceiver", FolderIconStylePolicy.MacOS);
                AddMarked(f);
                var stamp = Directory.GetLastWriteTimeUtc(f);
                Require(RefreshAll(null, false, out failures) == 1 && failures == 0, "legacy share did not upgrade");
                Require(Icon(f).StartsWith(CacheIconDir() + "\\") && IsUsableFolderIcon(Icon(f)), "missing migrated icon");
                Require(Directory.GetLastWriteTimeUtc(f) == stamp, "migration changed the shared timestamp");
                byte[] migrated = File.ReadAllBytes(Ini(f));
                File.Delete(doc);
                stamp = Directory.GetLastWriteTimeUtc(f);
                foreach (var (profile, style) in new[] { ("legacySender", 1), ("legacyReceiver", 2) })
                {
                    SelectProfile(profile, style);
                    RefreshAll(null, false, out failures);
                    Require(failures == 0 && IsUsableFolderIcon(Icon(f)), "failed to restore local empty icon");
                    Require(ReadCacheSig(Icon(f)) == ContentSignature(f), "stale local preview");
                    Require(migrated.SequenceEqual(File.ReadAllBytes(Ini(f))) && Directory.GetLastWriteTimeUtc(f) == stamp, "shared reference changed again");
                }
            });
            Check("locked ICO preserves original signature and retries after unlock", () =>
            {
                SelectProfile("lockedIcon", 0);
                string f = NewTarget("lockedIcon"), doc = Path.Combine(f, "data.txt");
                File.WriteAllText(doc, "test");
                Mark(f, "c123456");
                string ico = Icon(f), sig = ReadCacheSig(ico);
                byte[] original = File.ReadAllBytes(Ini(f));
                File.Delete(doc);
                using (File.Open(ico, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Require(Rebuild() != 0, "failed render reported success");
                    Require(ReadCacheSig(ico) == sig && original.SequenceEqual(File.ReadAllBytes(Ini(f))), "committed a failed render");
                }
                Require(RefreshOne(f, false) && ReadCacheSig(ico) == ContentSignature(f), "did not retry");
                Require(!RefreshOne(f, false), "repeated successful render");
            });
            Check("locked INI returns failure with missing cache, then recovers", () =>
            {
                SelectProfile("lockedIni", 2);
                string f = NewTarget("lockedIni");
                File.WriteAllText(Path.Combine(f, "note.txt"), "test");
                Mark(f);
                string icon = Icon(f);
                File.Delete(icon);
                using (File.Open(Ini(f), FileMode.Open, FileAccess.Read, FileShare.None))
                    Require(Rebuild() != 0 && !File.Exists(icon), "false success");
                Require(Rebuild() == 0 && IsUsableFolderIcon(icon), "manual retry failed");
            });
            Check("read-only INI allows a missing local preview to be repaired", () =>
            {
                SelectProfile("readonly", 0);
                string f = NewTarget("readonly");
                File.WriteAllText(Path.Combine(f, "test.txt"), "test");
                Mark(f);
                var original = File.ReadAllBytes(Ini(f));
                File.SetAttributes(Ini(f), File.GetAttributes(Ini(f)) | FileAttributes.ReadOnly);
                File.Delete(Icon(f));
                SelectProfile("readonly", 2);
                Require(Rebuild() == 0 && IsUsableFolderIcon(Icon(f)), "read-only reference was not recovered");
                Require(File.ReadAllBytes(Ini(f)).SequenceEqual(original), "changed read-only mark");
            });
            foreach (int style in new[] { 0, 1, 2 })
            {
                Check("custom empty folder has no time or index drift, style " + style, () =>
                {
                    SelectProfile("drift" + style, style);
                    string f = NewTarget(Profile);
                    Mark(f, "c123456");
                    var stamp = Directory.GetLastWriteTimeUtc(f);
                    var original = File.ReadAllBytes(Ini(f));
                    for (int i = 0; i < 3; i++) Require(Rebuild() == 0, "forced refresh failed");
                    Require(Directory.GetLastWriteTimeUtc(f) == stamp && File.ReadAllBytes(Ini(f)).SequenceEqual(original), "metadata drift");
                });
                Check("rebuild damaged plain ICO and generated source, style " + style, () =>
                {
                    SelectProfile("corrupt" + style, style);
                    string f = NewTarget(Profile);
                    Mark(f);
                    string ico = Icon(f);
                    byte[] initial = File.ReadAllBytes(ico);
                    File.WriteAllBytes(ico, Array.Empty<byte>());
                    if (style != 1) File.WriteAllBytes(Path.Combine(DataDirPath(), "icons", "folder-styles", FolderIconStylePolicy.AssetDirectoryName(style), "red.ico"), new byte[64]);
                    Require(Rebuild() == 0 && initial.SequenceEqual(File.ReadAllBytes(ico)), "damaged asset survived rebuild");
                });
                Check("AutoFollow disabled preserves both plain and preview icons, style " + style, () =>
                {
                    SelectProfile("disabled" + style, style);
                    SetSetting("AutoFollow", "0");
                    string f = NewTarget(Profile), picture = Path.Combine(f, "cover.png");
                    Mark(f);
                    string plain = Icon(f);
                    using (var bitmap = new Bitmap(250, 250))
                    {
                        using var g = Graphics.FromImage(bitmap);
                        g.Clear(Color.Red);
                        bitmap.Save(picture, ImageFormat.Png);
                    }
                    Require(!RefreshOne(f, false) && Icon(f) == plain, "auto upgrade while disabled");
                    Require(Rebuild() == 0 && Icon(f) != plain, "explicit rebuild ignored");
                    File.Delete(picture);
                    string preview = Icon(f);
                    Require(!RefreshOne(f, false) && Icon(f) == preview, "auto downgrade while disabled");
                    SetSetting("AutoFollow", "1");
                    Require(RefreshOne(f, false) && Icon(f) == plain, "re-enabling follow did not apply change");
                });
            }
            Console.WriteLine($"RESULT: {passed} passed / {failed} failed");
            return failed == 0 ? 0 : 1;
        }
        finally
        {
            string full = Path.GetFullPath(Sandbox);
            if (full.StartsWith(Path.Combine(Path.GetTempPath(), "FM-RefreshSafety-"), StringComparison.OrdinalIgnoreCase)
                && !File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))
            {
                foreach (string file in Directory.GetFiles(full, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                foreach (string dir in Directory.GetDirectories(full, "*", SearchOption.AllDirectories)) File.SetAttributes(dir, FileAttributes.Directory);
                Directory.Delete(full, true);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3.Services;

// Compile the real INI/cache/command code. Only paths, rendering and Shell calls are
// replaced: no test can access the installed profile or register/change a Shell icon.
internal static partial class Program
{
    private static string TestRoot;
    private static readonly Dictionary<string, string> TestSettings = new(StringComparer.OrdinalIgnoreCase);
    private static string GetSetting(string key, string fallback) => TestSettings.TryGetValue(key, out string value) ? value : fallback;
    private static void SetSetting(string key, string value) => TestSettings[key] = value;
    private static readonly object _refreshGate = new();
    private static int ShellCalls;
    private static Action<string, string> ShellAction;
    private static Func<string, string, int, int> StyleShellAction;
    private static Action<string> AfterThumbnail;
    private static readonly string[] ValidColors = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };
    private const string StateSection = "[FolderMarkerState]";
    private const string LocalIconName = "FolderMarker.ico";
    private const uint FCSM_ICONFILE = 16, FCS_FORCEWRITE = 2;
    private const uint SHCNE_UPDATEITEM = 1, SHCNE_UPDATEDIR = 2, SHCNF_PATHW_FLUSH = 0;
    private const uint SHCNF_PATHW_FLUSHNOWAIT = 0x2005;

    private struct SHFOLDERCUSTOMSETTINGS
    {
        public uint dwSize, dwMask;
        public string pszIconFile;
        public uint cchIconFile;
        public int iIconIndex;
    }

    private static string Io(string p) => p;
    private static string Plain(string p) => p;
    private static string DataDirPath() => Path.Combine(TestRoot, "data");
    private static int FolderIconStyle = FolderIconStylePolicy.Default;
    private static string BundledIconDir() => Path.Combine(TestRoot, "bundled");
    // These fixtures use text in place of ICO frames. RefreshSafety covers the real decoder.
    private static bool IsUsableFolderIcon(string path) => File.Exists(path) && new FileInfo(path).Length > 0;
    private static bool BuildFolderStyleIcon(int style, string name, string path)
    {
        File.WriteAllText(path, style + ":" + name);
        return true;
    }
    private static string LogDir() => DataDirPath();
    private static string CacheIconDir() => Path.Combine(DataDirPath(), "cache");
    private static string CustomIconDir() => Path.Combine(DataDirPath(), "custom");
    private static string PathHash(string p) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(p)))[..16];
    private static string CacheIconName(string f, string c) => PathHash(f) + "-" + c + ".ico";
    private static bool IsNetworkPath(string p) => p.StartsWith(@"\\", StringComparison.Ordinal);
    private static bool IsCustomToken(string c) => c != null && c.Length == 7 && c[0] == 'c';
    private static bool ResolveColor(string c, out int i, out double h, out double s)
    {
        i = Array.IndexOf(ValidColors, c); h = 0; s = 1;
        return i >= 0 || IsCustomToken(c);
    }
    private static string FindFirstMediaFile(string f) => Directory.GetFiles(f, "*.png").FirstOrDefault();
    private static List<string> FindFolderPreviewEntries(string f)
    {
        var files = Directory.GetFiles(f).Where(p => !Path.GetFileName(p).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        files.AddRange(Directory.GetDirectories(f).OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).Take(1));
        return files;
    }
    private static string PrevColorPath(string f) => Path.Combine(DataDirPath(), "undo", PathHash(f) + ".prev");
    private static string ReadPrevColor(string f) => File.Exists(PrevColorPath(f)) ? File.ReadAllText(PrevColorPath(f)) : null;
    private static void NotifyPath(uint a, uint b, string f, IntPtr z) { }
    private static void DebugLog(string s) => File.AppendAllText(Path.Combine(LogDir(), "test.log"), s + Environment.NewLine);
    private static void BuildPlainCustomIco(string p, double h, double s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, "plain icon");
    }
    private static string TryBuildThumbnailIcon(string f, string c, string p)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, "new thumbnail");
        AfterThumbnail?.Invoke(f); return p;
    }
    private static void DeleteTintedIcons(string f) => DeleteCacheIcons(f);
    private static int SHGetSetFolderCustomSettings(ref SHFOLDERCUSTOMSETTINGS fcs, string folder, uint flags)
    {
        ShellCalls++;
        if (StyleShellAction != null) return StyleShellAction(folder, fcs.pszIconFile, fcs.iIconIndex);
        ShellAction?.Invoke(folder, fcs.pszIconFile);
        return unchecked((int)0x80004005);
    }
    private static int EngineMain(string[] args) => RunFolderCommand(args[0], args[1], args);
    private static string ReadIconResourceRaw(string path)
    {
        bool section = false;
        foreach (string line in ReadIni(path))
        {
            string t = line.Trim();
            if (t.StartsWith("[") && t.EndsWith("]")) { section = t.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase); continue; }
            if (section && t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase)) return t.Substring(13).Trim();
        }
        return null;
    }
    private static bool TryReadMarkedIcon(string path, out string name, out string color, out bool cached)
        => TryParseMarker(ReadIconResourceRaw(path), out name, out color, out cached);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    private static string NewFolder(string name)
    {
        string f = Path.Combine(TestRoot, name); Directory.CreateDirectory(f); return f;
    }
    private static string Seed(string folder, bool userKeys = true)
    {
        string ini = Path.Combine(folder, "desktop.ini");
        var lines = new List<string> { "[.ShellClassInfo]", "IconResource=" + CacheIconValue(CacheIconName(folder, "red")) };
        if (userKeys) lines.Add("InfoTip=keep this text");
        lines.AddRange(new[] { StateSection, "Attributes=16", "WriteUtc=" + DateTime.UtcNow.AddDays(-1).Ticks, "PrevIcon=C:\\Branding\\original.ico,3", "Path=" + folder });
        File.WriteAllLines(ini, lines, Encoding.Unicode);
        File.WriteAllText(Path.Combine(CacheIconDir(), CacheIconName(folder, "red")), "original icon");
        File.WriteAllText(Path.Combine(CacheIconDir(), CacheIconName(folder, "red")) + ".sig", "original signature");
        AddMarked(folder);
        return ini;
    }
    private static FileStream Lock(string p, FileShare share) => new FileStream(p, FileMode.Open, FileAccess.Read, share);

    private static void WithOtherThreadLock(string path, Action action)
    {
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Exception workerError = null;
        var worker = new Thread(() =>
        {
            try { using (PathLock(path)) { ready.Set(); release.Wait(); } }
            catch (Exception ex) { workerError = ex; ready.Set(); }
        });
        worker.Start();
        try
        {
            Require(ready.Wait(TimeSpan.FromSeconds(10)), "lock owner did not start");
            if (workerError != null) throw workerError;
            action();
        }
        finally { release.Set(); Require(worker.Join(10000), "lock owner did not finish"); }
    }

    private static int Main(string[] args)
    {
        TestRoot = Path.Combine(Path.GetTempPath(), "FM-IniSafety-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(CacheIconDir());
        Directory.CreateDirectory(BundledIconDir());
        foreach (string name in ValidColors)
            File.WriteAllText(Path.Combine(BundledIconDir(), name + ".ico"), "bundled:" + name);
        Environment.SetEnvironmentVariable("FM_QUIET", "1");
        int passed = 0, failed = 0;
        var tests = new List<(string, Action)>
        {
            ("style changes reuse native previews until folder contents change", CheckNativePreviewStyleSwitches),
            ("style switches preserve shared references and isolate versioned Win10 artwork", () =>
            {
                string value = PlainIconValue("red");
                foreach (int style in new[] { FolderIconStylePolicy.Win11, FolderIconStylePolicy.Win10,
                    FolderIconStylePolicy.MacOS, FolderIconStylePolicy.Win11 })
                {
                    FolderIconStyle = style;
                    Require(EnsureFolderStyleIcon("blue"), "style failed to activate");
                    Require(PlainIconValue("red") == value, "shared desktop.ini path changed");
                    foreach (string name in ValidColors)
                        Require(File.ReadAllText(FolderStyleIconPath(name)) ==
                            (style == FolderIconStylePolicy.Default ? "bundled:" : style + ":") + name, "wrong local style");
                }
            }),
            ("old Win10 artwork and plain-state stamps are invalidated once", () =>
            {
                FolderIconStyle = FolderIconStylePolicy.Win10;
                string oldAsset = Path.Combine(DataDirPath(), "icons", "folder-styles", "win10", "yellow.ico");
                Directory.CreateDirectory(Path.GetDirectoryName(oldAsset));
                File.WriteAllText(oldAsset, "legacy-horizontal");
                Require(EnsureFolderStyleIcon("yellow"), "versioned Win10 style did not activate");
                string upgraded = Path.Combine(DataDirPath(), "icons", "folder-styles", "win10-v" + FolderIconStylePolicy.Win10RenderVersion, "yellow.ico");
                Require(File.ReadAllText(upgraded) == "0:yellow", "legacy horizontal source was reused");
                Require(File.ReadAllText(Path.Combine(DataDirPath(), "icons", ".folder-style-active")) == "0@" + FolderIconStylePolicy.Win10RenderVersion,
                    "active marker missed the render version");
                string statePath = PlainStatePath(NewFolder("style-stamp"), "yellow");
                WritePlainState(statePath, 123, "");
                Require(ReadPlainState(statePath)[2] == "0@" + FolderIconStylePolicy.Win10RenderVersion, "plain-folder state missed the render version");
                Require(!FolderIconStylePolicy.RequiresRenderRebuild(ReadPlainState(statePath)[2], FolderIconStylePolicy.Win10),
                    "current Win10 plain-state stamp repeats the rebuild");
                FolderIconStyle = FolderIconStylePolicy.Default;
            }),
            ("switching styles invalidates thumbnail signatures and restores legacy format", () =>
            {
                string f = NewFolder("style-signature");
                File.WriteAllText(Path.Combine(f, "file.png"), "dummy");
                File.WriteAllText(Path.Combine(f, "second.txt"), "second preview");
                string child = Path.Combine(f, "inner");
                Directory.CreateDirectory(child);
                string old = ContentSignature(f);
                Require(old.StartsWith("v2\t"), "legacy signature lost");
                FolderIconStyle = FolderIconStylePolicy.Win10;
                string classic = ComputeSignature(f, old);
                Require(classic.StartsWith("v4\t0@" + FolderIconStylePolicy.Win10RenderVersion + "\t") && classic != old, "legacy thumbnail did not switch to Win10 render signature");
                string legacyWin10 = "v3\t0\t" + old.Substring(3);
                Require(ComputeSignature(f, legacyWin10) != legacyWin10, "old Win10 thumbnail signature was reused");
                string secondPath = Path.Combine(f, "second.txt");
                File.SetLastWriteTimeUtc(secondPath, DateTime.UtcNow.AddMinutes(-5));
                string secondChanged = ComputeSignature(f, classic);
                Require(secondChanged != classic, "a changed second preview file reused the thumbnail signature");
                Directory.SetLastWriteTimeUtc(child, DateTime.UtcNow.AddMinutes(-7));
                string folderChanged = ComputeSignature(f, secondChanged);
                Require(folderChanged != secondChanged, "a changed child-folder preview reused the thumbnail signature");
                FolderIconStyle = FolderIconStylePolicy.MacOS;
                string mac = ComputeSignature(f, folderChanged);
                Require(classic != old && mac != folderChanged && mac == ComputeSignature(f, mac), "stale style reused");
                FolderIconStyle = FolderIconStylePolicy.Win11;
                Require(ComputeSignature(f, mac) == old, "switching back did not restore the original signature");
            }),
            ("locked downgrade reports failure and retains icon/signature", () =>
            {
                string f = NewFolder("downgrade"), ini = Seed(f);
                byte[] before = File.ReadAllBytes(ini);
                using (Lock(ini, FileShare.Read)) Require(!DowngradeToPlain(f, ini, "red"), "downgrade reported success");
                Require(File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "active icon was deleted");
                Require(File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red")) + ".sig"), "signature was deleted");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "INI changed on failure");
            }),
            ("locked SetIconValue reports failure", () =>
            {
                string f = NewFolder("write-locked"), ini = Seed(f);
                using (Lock(ini, FileShare.Read)) Require(!SetIconValue(ini, PlainIconValue("blue")), "failed write reported success");
            }),
            ("unreadable INI is not replaced by an empty snapshot", () =>
            {
                string f = NewFolder("read-locked"), ini = Seed(f);
                byte[] before = File.ReadAllBytes(ini);
                using (Lock(ini, FileShare.None)) Require(!SetIconValue(ini, PlainIconValue("blue")), "unreadable update reported success");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "original INI was lost");
            }),
            ("failed clear retains cache, list and original state", () =>
            {
                string f = NewFolder("clear-locked"), ini = Seed(f);
                byte[] before = File.ReadAllBytes(ini);
                using (Lock(ini, FileShare.Read)) Require(EngineMain(new[] { "clear", "none", f }) != 0, "failed clear returned zero");
                Require(File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "clear deleted active cache");
                Require(ReadMarked().Contains(f), "clear removed failed entry");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "clear lost recovery state");
            }),
            ("unreadable clear stops before Shell and retains tracking", () =>
            {
                string f = NewFolder("clear-unreadable"), ini = Seed(f);
                int calls = ShellCalls;
                using (Lock(ini, FileShare.None)) Require(EngineMain(new[] { "clear", "none", f }) != 0, "unreadable clear returned zero");
                Require(ShellCalls == calls, "Shell was called without a reliable snapshot");
                Require(ReadMarked().Contains(f), "unreadable entry was removed");
                Require(File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "unreadable clear deleted cache");
            }),
            ("successful downgrade preserves user keys and removes old cache", () =>
            {
                string f = NewFolder("downgrade-ok"), ini = Seed(f);
                Require(DowngradeToPlain(f, ini, "red"), "successful downgrade failed");
                Require(IconReferencePath(ReadIconResourceRaw(ini)) == IconReferencePath(PlainIconValue("red")), "wrong reference");
                Require(File.ReadAllText(ini).Contains("InfoTip=keep this text"), "user key lost");
                Require(LoadState(ini).Valid, "state lost during downgrade");
                Require(!File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "old cache was not removed");
                byte[] raw = File.ReadAllBytes(ini);
                Require(raw[0] == 255 && raw[1] == 254, "missing UTF-16 LE BOM");
            }),
            ("successful clear restores original icon and preserves user keys", () =>
            {
                string f = NewFolder("clear-ok"), ini = Seed(f);
                Require(EngineMain(new[] { "clear", "none", f }) == 0, "clear failed");
                Require(ReadIconResourceRaw(ini) == @"C:\Branding\original.ico,3", "original icon not restored");
                Require(File.ReadAllText(ini).Contains("InfoTip=keep this text"), "user key lost");
                Require(!LoadState(ini).Valid, "completed clear retained state");
                Require(!ReadMarked().Contains(f), "completed clear retained entry");
                Require(!File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "completed clear retained cache");
            }),
            ("path alias lock timeout refuses writes", () =>
            {
                string f = NewFolder("mutex-timeout"), ini = Seed(f);
                byte[] before = File.ReadAllBytes(ini);
                WithOtherThreadLock(ini, () =>
                    Require(!SetIconValue(Path.Combine(f, ".", "DESKTOP.INI"), PlainIconValue("blue")), "unowned alias write succeeded"));
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "lock timeout modified INI");
                Require(SetIconValue(ini, PlainIconValue("blue")), "lock was not released");
            }),
            ("set lock timeout happens before rendering or tracking changes", () =>
            {
                string f = NewFolder("set-timeout"), ini = Seed(f);
                string customIcon = Path.Combine(CacheIconDir(), CacheIconName(f, "c112233"));
                byte[] before = File.ReadAllBytes(ini);
                WithOtherThreadLock(ini, () => Require(EngineMain(new[] { "set", "c112233", f }) != 0, "unowned set succeeded"));
                Require(!File.Exists(customIcon) && before.SequenceEqual(File.ReadAllBytes(ini)), "set rendered or wrote without ownership");
            }),
            ("atomic write never consumes thumbnail recovery snapshot", () =>
            {
                string f = NewFolder("parked-write"), ini = Seed(f);
                string parked = ini + ".fm_tmp";
                File.WriteAllText(parked, "recovery snapshot");
                Require(WriteIni(ini, new List<string> { "[User]", "Key=keep" }), "write failed");
                Require(File.ReadAllText(parked) == "recovery snapshot", "parked snapshot overwritten");
                Require(Directory.GetFiles(f, "*.fm_write_tmp").Length == 0, "temporary write leaked");
                Require(!SetIconValue(ini, PlainIconValue("red")), "mark ignored recovery conflict");
                Require(!ClearOne(f), "clear ignored recovery conflict");
            }),
            ("corrupt INI is not treated as an empty file", () =>
            {
                string f = NewFolder("corrupt"), ini = Path.Combine(f, "desktop.ini");
                File.WriteAllBytes(ini, new byte[] { 255, 254, 0, 0, 0, 0 });
                byte[] before = File.ReadAllBytes(ini);
                Require(!SetIconValue(ini, PlainIconValue("red")), "corrupt file overwritten");
                Require(!HealIni(ini), "corrupt file healed to empty");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "corrupt original lost");
            }),
            ("crash recovery restores only a missing INI", () =>
            {
                string f = NewFolder("recovery"), ini = Seed(f);
                byte[] before = File.ReadAllBytes(ini);
                File.Move(ini, ini + ".fm_tmp");
                Require(RecoverParkedIniFile(ini), "crash snapshot not restored");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "recovery changed content");
                File.WriteAllText(ini + ".fm_tmp", "second snapshot");
                Require(!RecoverParkedIniFile(ini), "recovery replaced existing INI");
                Require(File.ReadAllText(ini + ".fm_tmp") == "second snapshot", "second snapshot deleted");
            }),
            ("recovery cannot interrupt thumbnail owner", () =>
            {
                string f = NewFolder("recovery-lock"), ini = Path.Combine(f, "desktop.ini");
                File.WriteAllText(ini + ".fm_tmp", "owner snapshot");
                WithOtherThreadLock(ini, () =>
                {
                    bool busy = false;
                    try { RecoverParkedIniFile(ini); } catch (IOException) { busy = true; }
                    Require(busy && !File.Exists(ini), "recovery interrupted owner");
                });
                Require(RecoverParkedIniFile(ini), "recovery did not resume after release");
            }),
            ("concurrent icon and state updates preserve both transactions", () =>
            {
                string f = NewFolder("concurrent"), ini = Seed(f);
                Require(WriteIni(ini, ReadIni(ini).Where(l => !l.StartsWith("Path=")).ToList()), "seed failed");
                using var start = new ManualResetEventSlim();
                bool writesOk = true;
                var writer = new Thread(() => { start.Wait(); for (int i = 0; i < 30; i++) if (!SetIconValue(ini, PlainIconValue("blue"))) writesOk = false; });
                var state = new Thread(() => { start.Wait(); for (int i = 0; i < 30; i++) EnsureStatePath(ini, f); });
                writer.Start(); state.Start(); start.Set();
                writer.Join(); state.Join();
                Require(writesOk && LoadState(ini).Path == f, "state or update lost");
                Require(ReadIconResourceRaw(ini) == PlainIconValue("blue"), "icon update lost");
                Require(File.ReadAllText(ini).Contains("InfoTip=keep this text"), "user key lost");
            }),
            ("payload copy rolls back overwritten and newly created files", () =>
            {
                string f = NewFolder("install-rollback");
                string source = Path.Combine(f, "source"), old = Path.Combine(f, "old"), fresh = Path.Combine(f, "fresh");
                File.WriteAllText(source, "new payload"); File.WriteAllText(old, "old payload");
                bool failed = false;
                try { PayloadCopy.Copy(new[] { (source, old), (source, fresh), (Path.Combine(f, "missing"), Path.Combine(f, "third")) }, CancellationToken.None); }
                catch (IOException) { failed = true; }
                Require(failed, "failed install reported success");
                Require(File.ReadAllText(old) == "old payload" && !File.Exists(fresh), "rollback failed");
                Require(Directory.GetFiles(f, "*.fm_install_tmp").Length == 0, "staging leaked");
            }),
            ("payload cancellation rolls back committed files", () =>
            {
                string f = NewFolder("install-cancel"), source = Path.Combine(f, "source"), target = Path.Combine(f, "target");
                File.WriteAllText(source, "new"); File.WriteAllText(target, "old");
                using var cancel = new CancellationTokenSource();
                bool failed = false;
                try { PayloadCopy.Copy(new[] { (source, target) }, cancel.Token, (i, n) => cancel.Cancel()); }
                catch (IOException) { failed = true; }
                Require(failed && File.ReadAllText(target) == "old", "cancellation did not roll back");
            }),
            ("successful payload copy commits every file", () =>
            {
                string f = NewFolder("install-ok"), source = Path.Combine(f, "source"), target = Path.Combine(f, "nested", "target");
                File.WriteAllText(source, "complete");
                PayloadCopy.Copy(new[] { (source, target) }, CancellationToken.None);
                Require(File.ReadAllText(target) == "complete", "payload incomplete");
            }),
            ("deep copied mark is found below unchanged ancestors", () =>
            {
                string root = NewFolder("deep-scan"), a = Path.Combine(root, "a"), b = Path.Combine(a, "b");
                string copy = Path.Combine(b, "copy"); Directory.CreateDirectory(copy);
                string source = NewFolder("deep-original"), originalIni = Seed(source);
                File.Copy(originalIni, Path.Combine(copy, "desktop.ini"));
                Directory.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-10));
                Directory.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddDays(-10));
                int scanned = 0, reverted = 0, errors = 0;
                DemarkWalk(root, 0, 8, ref scanned, ref reverted, ref errors);
                Require(scanned == 4 && reverted == 1 && errors == 0, "deep copy was missed");
                Require(!HasMarkerIcon(Path.Combine(copy, "desktop.ini")), "copy not cleared");
                Require(HasMarkerIcon(originalIni), "original mark was changed");
            }),
            ("failed copied mark clear is not counted as restored", () =>
            {
                string root = NewFolder("deep-scan-failure"), copy = Path.Combine(root, "copy");
                Directory.CreateDirectory(copy);
                string source = NewFolder("deep-source-failure"), ini = Path.Combine(copy, "desktop.ini");
                File.Copy(Seed(source), ini);
                int scanned = 0, reverted = 0, errors = 0;
                using (Lock(ini, FileShare.Read)) DemarkWalk(root, 0, 8, ref scanned, ref reverted, ref errors);
                Require(errors == 1 && reverted == 0 && HasMarkerIcon(ini), "failed clear counted as success");
            }),
            ("cleanup refuses an unreadable tracking list", () =>
            {
                byte[] before = File.ReadAllBytes(MarkedListPath());
                using (Lock(MarkedListPath(), FileShare.None)) Require(RunCleanup() != 0, "unreadable list looked empty");
                Require(before.SequenceEqual(File.ReadAllBytes(MarkedListPath())), "unreadable list changed");
            }),
            ("cleanup retains offline tracking and referenced cache", () =>
            {
                string offline = Path.Combine(TestRoot, "offline-not-mounted");
                AddMarked(offline);
                string icon = Path.Combine(CacheIconDir(), CacheIconName(offline, "red"));
                File.WriteAllText(icon, "offline icon");
                Require(RunCleanup() != 0, "offline cleanup returned success");
                Require(ReadMarked().Contains(offline), "offline recovery record lost");
                Require(File.ReadAllText(icon) == "offline icon", "offline icon lost");
            })
        };
        try
        {
            var selectedTests = args.Contains("--native-shell") ? EmbeddedIconNativeTests().Concat(FolderNoteNativeTests())
                : MarkerSafetyTests().Concat(tests).Concat(CustomIconTests()).Concat(EmbeddedIconTests()).Concat(StyleRefreshTests());
            foreach (var test in selectedTests)
            {
                ShellAction = null; StyleShellAction = null; AfterThumbnail = null;
                TestSettings.Clear();
                FolderIconStyle = FolderIconStylePolicy.Default;
                try { test.Item2(); passed++; Console.WriteLine("PASS " + test.Item1); }
                catch (Exception ex) { failed++; Console.WriteLine("FAIL " + test.Item1 + ": " + ex.Message); }
            }
            Console.WriteLine("RESULT: " + passed + " passed / " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
        finally
        {
            foreach (string f in Directory.GetFiles(TestRoot, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            foreach (string d in Directory.GetDirectories(TestRoot, "*", SearchOption.AllDirectories)) File.SetAttributes(d, FileAttributes.Directory);
            Directory.Delete(TestRoot, true);
        }
    }
}

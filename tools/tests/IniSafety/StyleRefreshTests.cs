using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    private static IEnumerable<(string, Action)> StyleRefreshTests()
    {
        yield return ("switching built-in styles replaces a mapped plain ICO at its existing path", () =>
        {
            Require(EnsureFolderStyleIcon("red"), "failed to prepare Win11 icons");
            string path = FolderStyleIconPath("red");
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var mapped = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, true);
            using var view = mapped.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            FolderIconStyle = FolderIconStylePolicy.MacOS;
            Require(EnsureFolderStyleIcon("red") && File.ReadAllText(path) == "2:red", "mapped plain ICO not replaced");
            Require(view.ReadByte(0) == (byte)'b', "old reader lost the original bundled icon");
        });
        yield return ("style switches change the Shell key without changing the ICO path or folder metadata", () =>
        {
            string f = NewFolder("live-style"), ini = Seed(f);
            File.WriteAllText(Path.Combine(f, "preview.png"), "image");
            File.SetAttributes(ini, FileAttributes.System | FileAttributes.Hidden);
            File.SetAttributes(f, FileAttributes.System);
            var stamp = Directory.GetLastWriteTimeUtc(f);
            string path = IconReferencePath(ReadIconResourceRaw(ini));
            var keys = new List<int>();
            StyleShellAction = (folder, icon, index) =>
            {
                Require(folder == f && icon == path && index < -1, "unexpected Shell reference");
                // Simulate Shell replacing the whole file and dropping unrelated user keys.
                File.SetAttributes(ini, FileAttributes.Normal);
                File.WriteAllText(ini, "[.ShellClassInfo]\r\nIconResource=" + icon + "," + index, Encoding.Unicode);
                File.SetAttributes(f, FileAttributes.ReadOnly);
                keys.Add(index);
                return 0;
            };
            foreach (int style in new[] { 1, 0, 2, 1 })
            {
                FolderIconStyle = style;
                using (PathLock(ini)) Require(RefreshStyleMark(f, ini, style, default), "switch failed");
                Require(ReadIconResourceRaw(ini) == path + "," + keys[^1], "INI and Shell disagree");
                Require(ReadIni(ini).Contains("InfoTip=keep this text") && LoadState(ini).Path == f, "lost user or recovery data");
                Require(Directory.GetLastWriteTimeUtc(f) == stamp && File.GetAttributes(f).HasFlag(FileAttributes.System)
                    && !File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly), "folder metadata changed");
                Require(File.GetAttributes(ini).HasFlag(FileAttributes.System | FileAttributes.Hidden), "lost INI attributes");
            }
            Require(keys.Count == 4 && keys.Distinct().Count() == 4, "returning to Win11 reused a stale list key");
        });
        yield return ("list icon indices rotate within bounded disjoint slots across restarts and legacy references", () =>
        {
            const string path = @"%LOCALAPPDATA%\FolderMarker\icons\red.ico,";
            var keys = new HashSet<int>();
            foreach (int style in new[] { 0, 1, 2 })
            {
                int first = NextStyleIconIndex(path + "0", style);
                foreach (string legacy in new[] { "-1", "-2", "-12336", "-30001", "-2147483648", "bad" })
                    Require(NextStyleIconIndex(path + legacy, style) == first, "legacy index was not migrated");
                int index = first;
                for (int i = 0; i < StyleSlots; i++)
                {
                    Require(index is < -30001 and > -32768 && keys.Add(index), "overlapping or unbounded Shell keys");
                    index = NextStyleIconIndex(path + index, style);
                }
                Require(index == first, "resource slots did not wrap");
            }
        });
        yield return ("an interrupted Win10 write cannot poison a later Win11 list refresh", () =>
        {
            string f = NewFolder("list-stale"), ini = Seed(f);
            string path = FolderStyleIconPath("red");
            StyleShellAction = (_, _, _) => 0;
            using (PathLock(ini))
            {
                bool Switch(int style)
                {
                    FolderIconStyle = style;
                    return EnsureFolderStyleIcon("red") && RefreshStyleMark(f, ini, style, default);
                }
                Require(Switch(1), "initial Win11 failed");
                string stale = ReadIconResourceRaw(ini);
                FolderIconStyle = 0;
                Require(EnsureFolderStyleIcon("red") && File.ReadAllText(path) == "0:red" && stale == ReadIconResourceRaw(ini),
                    "failed to simulate an Explorer read before the Win10 INI commit");
                Require(Switch(0) && Switch(1), "switching back failed");
                string fresh = ReadIconResourceRaw(ini);
                Require(fresh != stale && IconReferencePath(fresh) == IconReferencePath(stale)
                    && File.ReadAllText(path) == "bundled:red", "Explorer can still reuse the poisoned Win11 key");
            }
        });
        yield return ("Finder content signatures ignore metadata and distinguish only empty from nonempty", () =>
        {
            string f = NewFolder("mac-signature");
            FolderIconStyle = FolderIconStylePolicy.MacOS;
            foreach (string name in new[] { "Desktop.INI", ".DS_Store", "Thumbs.db", "ehthumbs.db", "a.fm_tmp", "b.fm_write_tmp" })
                File.WriteAllText(Path.Combine(f, name), "metadata");
            string empty = ComputeSignature(f, "v3\t2\told");
            Require(!HasThumbnailContent(f) && empty == "v4\t2@2\t0", "metadata made an empty folder look full");
            foreach (string name in new[] { "document.txt", "invalid.mp4", "photo.png" })
            {
                string p = Path.Combine(f, name);
                File.WriteAllText(p, "not decodable");
                string full = ComputeSignature(f, empty);
                Require(HasThumbnailContent(f) && full == "v4\t2@2\t1", "real file did not reveal the rim");
                File.AppendAllText(p, "new content");
                Require(ComputeSignature(f, full) == full, "a document edit invalidated identical artwork");
                File.Delete(p);
                Require(ComputeSignature(f, full) == empty, "last delete did not hide the rim");
            }
            string child = Path.Combine(f, "empty child");
            Directory.CreateDirectory(child);
            Require(HasThumbnailContent(f) && ContentSignature(f) == "v4\t2@2\t1", "empty child did not count");
            Directory.Delete(child);
            Require(ContentSignature(child) == "" && ContentSignature(f) == empty, "unavailable and empty must differ");
        });
        yield return ("Finder document add and last delete keep advancing the style key", () =>
        {
            string f = NewFolder("mac-document"), ini = Seed(f);
            string doc = Path.Combine(f, "document.txt");
            FolderIconStyle = FolderIconStylePolicy.MacOS;
            StyleShellAction = (_, _, _) => 0;
            using (PathLock(ini))
            {
                Require(EnsureFolderStyleIcon("red") && RefreshStyleMark(f, ini, FolderIconStyle, default), "initial empty mark failed");
                string empty = ReadIconResourceRaw(ini);
                File.WriteAllText(doc, "file");
                Require(TryUpgradePlain(f, ini, "red", true, out string name), "ordinary document did not trigger an upgrade");
                string full = ReadIconResourceRaw(ini);
                Require(full.EndsWith("," + NextStyleIconIndex(empty, FolderIconStyle))
                    && ReadCacheSig(Path.Combine(CacheIconDir(), name)) == "v4\t2@2\t1", "upgrade lost the rotating key or signature");
                File.Delete(doc);
                Require(RefreshStyleMark(f, ini, FolderIconStyle, default, out string plain) && plain == "red.ico"
                    && ReadIconResourceRaw(ini) == IconReferencePath(empty) + ","
                    + NextStyleIconIndex(full, FolderIconStyle), "downgrade resurrected the stale key");
            }
        });
        yield return ("reapplying a custom color to an empty Finder folder removes stale artwork and advances its list key", () =>
        {
            FolderIconStyle = FolderIconStylePolicy.MacOS;
            const string color = "c224466";
            string f = NewFolder("mac-recolor"), ini = Path.Combine(f, "desktop.ini");
            string file = Path.Combine(f, "memo.txt"), ico = Path.Combine(CacheIconDir(), CacheIconName(f, color));
            File.WriteAllText(file, "hello");
            Require(EngineMain(new[] { "set", color, f }) == 0 && File.ReadAllText(ico) == "new thumbnail"
                && ReadCacheSig(ico) == MacContentSignature(true), "initial custom color did not include the rim");
            string first = ReadIconResourceRaw(ini);
            File.Delete(file);
            Require(EngineMain(new[] { "set", color, f }) == 0 && File.ReadAllText(ico) == "plain icon"
                && ReadCacheSig(ico) == MacContentSignature(false), "stale custom icon reused");
            Require(ReadIconResourceRaw(ini) == IndexedIcon(IconReferencePath(first), NextStyleIconIndex(first, FolderIconStyle)),
                "the fallback writer reset the key when recoloring");
        });
        yield return ("plain, preview and custom-color styles follow the actual cached file", () =>
        {
            string f = NewFolder("live-variants"), ini = Seed(f);
            string name = CacheIconName(f, "red");
            StyleShellAction = (_, _, _) => 0;
            FolderIconStyle = FolderIconStylePolicy.Win10;
            Require(EnsureFolderStyleIcon("red"), "failed to prepare icons");
            using (PathLock(ini))
            {
                Require(RefreshStyleMark(f, ini, FolderIconStyle, default) &&
                    IconReferencePath(ReadIconResourceRaw(ini)) == IconReferencePath(PlainIconValue("red")), "empty folder did not use plain icon");
                string image = Path.Combine(f, "cover.png");
                File.WriteAllText(image, "photo");
                Require(RefreshStyleMark(f, ini, FolderIconStyle, default) &&
                    IconReferencePath(ReadIconResourceRaw(ini)) == IconReferencePath(CacheIconValue(name)), "preview not published");
                File.Delete(image);
                const string shared = "12345678-cabcdef.ico";
                Require(SetIconValue(ini, CacheIconValue(shared)), "custom color setup failed");
                Require(RefreshStyleMark(f, ini, FolderIconStyle, default) &&
                    IconReferencePath(ReadIconResourceRaw(ini)) == IconReferencePath(CacheIconValue(shared)) &&
                    File.Exists(Path.Combine(CacheIconDir(), shared)), "custom-color shared filename changed");
            }
        });
        yield return ("superseded render, parked INI and external icon edit never publish a stale style", () =>
        {
            string f = NewFolder("live-cancel"), ini = Seed(f);
            File.WriteAllText(Path.Combine(f, "preview.png"), "image");
            byte[] original = File.ReadAllBytes(ini);
            int calls = ShellCalls;
            using var cancel = new CancellationTokenSource();
            AfterThumbnail = _ => cancel.Cancel();
            using (PathLock(ini))
            {
                Require(!RefreshStyleMark(f, ini, FolderIconStyle, cancel.Token) && original.SequenceEqual(File.ReadAllBytes(ini)), "cancelled choice published");
                Require(File.ReadAllText(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))) == "original icon",
                    "cancelled render overwrote the active icon");
                File.WriteAllText(ini + ".fm_tmp", "recovery");
                Require(!RefreshStyleMark(f, ini, FolderIconStyle, default) && File.ReadAllText(ini + ".fm_tmp") == "recovery", "parked INI overwritten");
                File.Delete(ini + ".fm_tmp");
                AfterThumbnail = _ => File.WriteAllText(ini, "[.ShellClassInfo]\r\nIconResource=other.ico,0\r\n");
                Require(!RefreshStyleMark(f, ini, FolderIconStyle, default) && ReadIconResourceRaw(ini) == "other.ico,0", "external icon change lost");
                Require(RefreshStyleMark(f, ini, FolderIconStyle, default) && ShellCalls == calls, "unrelated icon reached Shell");
            }
        });
        yield return ("failed style application restores user keys and keeps the previous signature", () =>
        {
            string f = NewFolder("live-rollback"), ini = Seed(f);
            File.WriteAllText(Path.Combine(f, "preview.png"), "image");
            byte[] original = File.ReadAllBytes(ini);
            StyleShellAction = (_, _, _) => { File.WriteAllText(ini, "incomplete"); return -1; };
            using (PathLock(ini)) Require(!RefreshStyleMark(f, ini, FolderIconStyle, default), "failed Shell call reported success");
            Require(original.SequenceEqual(File.ReadAllBytes(ini)), "incomplete Shell write survived");
            Require(ReadCacheSig(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))) == "original signature", "failed render was cached");
            Require(File.ReadAllText(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))) == "original icon",
                "failed Shell commit left the new image under the old index");
            Require(!Directory.EnumerateFiles(CacheIconDir(), "*.new*").Any(), "temporary style files leaked");
        });
        yield return ("locked or read-only INI stops a style switch before rendering or Shell", () =>
        {
            string f = NewFolder("live-protected"), ini = Seed(f);
            string ico = Path.Combine(CacheIconDir(), CacheIconName(f, "red"));
            File.WriteAllText(Path.Combine(f, "preview.png"), "image");
            byte[] original = File.ReadAllBytes(ini);
            int calls = ShellCalls;
            using (PathLock(ini))
            {
                using (Lock(ini, FileShare.None))
                    Require(!RefreshStyleMark(f, ini, FolderIconStyle, default), "locked INI reported success");
                File.SetAttributes(ini, FileAttributes.ReadOnly);
                Require(!RefreshStyleMark(f, ini, FolderIconStyle, default), "read-only INI reported success");
            }
            Require(ShellCalls == calls && File.ReadAllText(ico) == "original icon", "protected folder reached Shell or renderer");
            Require(original.SequenceEqual(File.ReadAllBytes(ini)) && File.GetAttributes(ini).HasFlag(FileAttributes.ReadOnly), "protected INI changed");
        });
        yield return ("an external icon set during Shell application survives success and rollback", () =>
        {
            foreach (int result in new[] { 0, -1 })
            {
                string f = NewFolder("live-external-" + result), ini = Seed(f);
                File.WriteAllText(Path.Combine(f, "preview.png"), "image");
                const string userData = "[.ShellClassInfo]\r\nIconResource=other.ico,3\r\nInfoTip=changed remotely\r\n";
                StyleShellAction = (_, _, _) => { File.WriteAllText(ini, userData, Encoding.Unicode); return result; };
                using (PathLock(ini)) Require(!RefreshStyleMark(f, ini, FolderIconStyle, default), "conflicting icon reported success");
                Require(File.ReadAllText(ini) == userData, "external edit lost");
            }
        });
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    private static IEnumerable<(string, Action)> MarkerSafetyTests()
    {
        yield return ("first color to image creates undo directory and restores the color", () =>
        {
            string f = NewFolder("first-undo");
            Require(EngineMain(new[] { "set", "c112233", f }) == 0, "first mark failed");
            Require(!Directory.Exists(Path.GetDirectoryName(PrevColorPath(f))), "expected a fresh profile");
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            Require(UiSetImportedIcon(f, token) && ReadPrevColor(f) == "c112233", "no undo record");
            Require(EngineMain(new[] { "undo", "none", f }) == 0 && CurrentFolderColor(f) == "c112233", "undo failed");
        });
        yield return ("unowned and lookalike references are not markers and never reach Shell", () =>
        {
            string f = NewFolder("not-ours"), ini = Path.Combine(f, "desktop.ini");
            int calls = ShellCalls;
            foreach (string icon in new[] { "artwork.ico", "FolderMarker.ico", @".\FolderMarker.ico",
                @"C:\MyIcons\red.ico", @"C:\Other\FolderMarker\icons\red.ico", @"C:\Other\cache\01234567-red.ico",
                @"%LOCALAPPDATA%\FolderMarker\cache\0123456x-red.ico", @"%LOCALAPPDATA%\FolderMarker\icons\other.ico" })
            {
                File.WriteAllText(ini, $"[.ShellClassInfo]\r\nIconResource={icon},3\r\nInfoTip=keep", Encoding.Unicode);
                byte[] before = File.ReadAllBytes(ini);
                Require(!HasMarkerIcon(ini) && !TryReadMarkedIcon(ini, out _, out _, out _), icon);
                Require(EngineMain(new[] { "clear", "none", f }) == 0, "clear failed");
                Require(ShellCalls == calls && before.SequenceEqual(File.ReadAllBytes(ini)), "touched " + icon);
            }
            Require(IsOwnIcon(CacheIconValue("01234567-red.ico")) && IsOwnIcon(CacheIconValue("0123456789ABCDEF-red.ico")), "legacy hash not supported");
        });
        yield return ("user ICO bytes and original legacy icon fields survive multiple marks", () =>
        {
            string f = NewFolder("user-ico"), ini = Path.Combine(f, "desktop.ini"), ico = Path.Combine(f, LocalIconName);
            byte[] user = CustomIconImage.ConvertImage(Picture(), ".png");
            File.WriteAllBytes(ico, user);
            File.WriteAllLines(ini, new[] { "[.ShellClassInfo]", @"IconResource=C:\MyIcons\red.ico,7",
                @"IconFile=C:\original.dll", "IconIndex=-23", "InfoTip=keep", "[User]", "Key=Value" }, Encoding.Unicode);
            foreach (string color in new[] { "c112233", "c334455" })
                Require(EngineMain(new[] { "set", color, f }) == 0, "set failed");
            ShellAction = (folder, icon) => File.Delete(ini);
            Require(EngineMain(new[] { "clear", "none", f }) == 0, "clear failed");
            Require(user.SequenceEqual(File.ReadAllBytes(ico)), "user ICO lost or changed");
            var restored = ReadIni(ini);
            Require(ReadIconResourceLines(restored) == @"C:\MyIcons\red.ico,7" && ReadShellKey(restored, "IconFile") == @"C:\original.dll"
                && ReadShellKey(restored, "IconIndex") == "-23" && restored.Contains("InfoTip=keep") && restored.Contains("Key=Value"), "user fields lost");
        });
        yield return ("a user replacement after marking is never cleared", () =>
        {
            string f = NewFolder("user-replaced"), ini = Seed(f);
            Require(WriteIni(ini, SetIconResource(StripMarkKeys(ReadIni(ini)), "new.ico,4")), "seed failed");
            int calls = ShellCalls;
            byte[] before = File.ReadAllBytes(ini);
            Require(EngineMain(new[] { "clear", "none", f }) == 0, "clear failed");
            Require(ShellCalls == calls && before.SequenceEqual(File.ReadAllBytes(ini)), "replacement touched");
        });
        yield return ("interrupted Shell clear restores the exact INI, tracking and cache", () =>
        {
            string f = NewFolder("shell-failure"), ini = Seed(f);
            byte[] before = File.ReadAllBytes(ini);
            ShellAction = (folder, icon) => { File.Delete(ini); throw new IOException("simulated Shell failure"); };
            Require(EngineMain(new[] { "clear", "none", f }) != 0, "false success");
            Require(before.SequenceEqual(File.ReadAllBytes(ini)) && !File.Exists(ini + ".fm_tmp"), "snapshot lost");
            Require(ReadMarked().Contains(f) && File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "tracking lost");
        });
        yield return ("locked or nonreplaceable list prevents Shell mutation", () =>
        {
            string f = NewFolder("list-unwritable"), ini = Path.Combine(f, "desktop.ini");
            int calls = ShellCalls;
            byte[] before = File.ReadAllBytes(MarkedListPath());
            foreach (FileShare share in new[] { FileShare.None, FileShare.Read })
            {
                using (Lock(MarkedListPath(), share))
                    Require(EngineMain(new[] { "set", "c112233", f }) != 0, "set returned success");
                Require(!File.Exists(ini) && ShellCalls == calls && before.SequenceEqual(File.ReadAllBytes(MarkedListPath())), "mutated before commit");
                Require(Directory.GetFiles(DataDirPath(), "marked.txt.*.tmp").Length == 0, "list temp leaked");
            }
        });
        yield return ("dead-entry cleanup revalidates a restored folder before deleting its cache", () =>
        {
            string f = Path.Combine(TestRoot, "reappeared");
            AddMarked(f);
            Require(UiConfirmedMissing(f), "folder unexpectedly present");
            Directory.CreateDirectory(f);
            Seed(f);
            Require(!UiRemoveDeadEntry(f) && ReadMarked().Contains(f), "removed a live entry");
            Require(File.Exists(Path.Combine(CacheIconDir(), CacheIconName(f, "red"))), "removed live icon");
        });
    }
}

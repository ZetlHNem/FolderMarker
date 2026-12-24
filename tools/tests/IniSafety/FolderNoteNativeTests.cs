using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class FolderCommentPropertyProbe
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pwszVal;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx,
        uint flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("ole32.dll", PreserveSig = true)]
    private static extern int PropVariantClear(ref PROPVARIANT value);

    internal static string Read(string path)
    {
        Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out var store);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        var key = new PROPERTYKEY
        {
            fmtid = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"),
            pid = 6
        };
        try
        {
            hr = store.GetValue(ref key, out var value);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            try
            {
                return value.vt switch
                {
                    0 => string.Empty,
                    31 => Marshal.PtrToStringUni(value.pwszVal) ?? string.Empty,
                    _ => "<unsupported VARTYPE " + value.vt + ">"
                };
            }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }
}

internal static partial class Program
{
    private static IEnumerable<(string, Action)> FolderNoteNativeTests()
    {
        yield return ("native folder note round-trips through InfoTip and System.Comment", () =>
        {
            string folder = NewFolder("native-folder-note");
            FileAttributes beforeAttributes = (new DirectoryInfo(folder)).Attributes;
            const string note = "FolderMarker 原生备注测试 — 项目资料 123";

            Require(TrySaveFolderInfoTip(folder, note, out string saveError), "save failed: " + saveError);
            Require(TryReadFolderInfoTip(folder, out string readBack, out string readError), "read failed: " + readError);
            Require(readBack == note, "InfoTip did not round-trip");
            string comment = FolderCommentPropertyProbe.Read(folder);
            Require(comment == note, "Explorer System.Comment did not match InfoTip; got [" + comment + "]");

            string ini = Path.Combine(folder, "desktop.ini");
            List<string> lines = ReadIni(ini);
            Require(ReadShellKey(lines, "InfoTip") == note, "desktop.ini InfoTip missing");
            Require(lines.Exists(line => line.StartsWith("[" + FolderNoteStateSection + "]", StringComparison.OrdinalIgnoreCase)),
                "folder-attribute recovery record missing");

            Require(TrySaveFolderInfoTip(folder, string.Empty, out saveError), "clear failed: " + saveError);
            Require(TryReadFolderInfoTip(folder, out readBack, out readError), "empty read failed: " + readError);
            Require(readBack.Length == 0, "cleared InfoTip returned a value");
            Require(FolderCommentPropertyProbe.Read(folder).Length == 0, "Explorer System.Comment was not cleared");
            Require(!File.Exists(ini), "empty note left an empty desktop.ini behind");
            Require((new DirectoryInfo(folder)).Attributes == beforeAttributes, "folder attributes were not restored after clearing the note");
        });

        yield return ("folder note column preference follows its containing Explorer view", () =>
        {
            string firstView = NewFolder("note-column-view-first");
            string firstItem = Path.Combine(firstView, "item-a");
            string siblingItem = Path.Combine(firstView, "item-b");
            Directory.CreateDirectory(firstItem);
            Directory.CreateDirectory(siblingItem);
            string secondView = NewFolder("note-column-view-second");
            string otherItem = Path.Combine(secondView, "item-c");
            Directory.CreateDirectory(otherItem);

            SaveFolderNoteColumnPreference(firstItem, true);
            Require(TryReadFolderNoteColumnPreference(siblingItem, out bool visible) && visible,
                "same parent view did not share its local column choice");
            Require(!TryReadFolderNoteColumnPreference(otherItem, out visible),
                "a different parent view unexpectedly inherited the choice");

            SaveFolderNoteColumnPreference(siblingItem, false);
            Require(TryReadFolderNoteColumnPreference(firstItem, out visible) && !visible,
                "updating one item did not update the shared parent-view preference");
            SaveFolderNoteColumnPreference(otherItem, true);
            Require(TryReadFolderNoteColumnPreference(otherItem, out visible) && visible,
                "the second parent view did not retain its independent choice");
            Require(TryReadFolderNoteColumnPreference(firstItem, out visible) && !visible,
                "the second parent view changed the first view's choice");
        });

        yield return ("folder note display flags follow the current contract", () =>
        {
            string folder = NewFolder("native-folder-note-display-modes");
            const string note = "independent display option test";
            Require(TrySaveFolderNoteDisplayModes(folder, note, true, false, true, out string error),
                "save InfoTip-disabled mode failed: " + error);
            Require(TryReadFolderNoteDisplayModes(folder, true, out bool showColumn, out bool showTip, out bool showPropertyPage, out error),
                "read InfoTip-disabled mode failed: " + error);
            Require(!showColumn && !showTip && showPropertyPage,
                "column did not follow InfoTip or property-page state was lost");
            Require(TryReadFolderInfoTip(folder, out string readBack, out error) && readBack == note,
                "stored note value was not saved independently of InfoTip");
            Require(FolderCommentPropertyProbe.Read(folder).Length == 0,
                "System.Comment remained visible while InfoTip was disabled");

            Require(TrySaveFolderNoteDisplayModes(folder, note, false, true, false, out error),
                "save InfoTip-only mode failed: " + error);
            Require(TryReadFolderNoteDisplayModes(folder, true, out showColumn, out showTip, out showPropertyPage, out error),
                "read InfoTip-only mode failed: " + error);
            Require(!showColumn && showTip && !showPropertyPage,
                "InfoTip and property-page switches were not persisted independently");
            Require(FolderCommentPropertyProbe.Read(folder) == note,
                "Windows did not expose the native note through System.Comment");

            Require(TrySaveFolderNoteDisplayModes(folder, string.Empty, false, false, false, out error),
                "clear note failed: " + error);
            Require(TryReadFolderInfoTip(folder, out readBack, out error) && readBack.Length == 0,
                "clearing the note did not remove the stored value");
        });
        yield return ("native folder comment survives marker apply and clear", () =>
        {
            string folder = NewFolder("native-folder-note-mark");
            const string note = "备注在图标标记前后保持一致";
            Require(TrySaveFolderInfoTip(folder, note, out string error), "save failed: " + error);
            Require(FolderCommentPropertyProbe.Read(folder) == note, "comment missing before mark");
            Require(EngineMain(new[] { "set", "red", folder }) == 0, "mark failed");
            Require(FolderCommentPropertyProbe.Read(folder) == note, "mark hid the native comment");
            Require(EngineMain(new[] { "clear", "none", folder }) == 0, "clear mark failed");
            Require(FolderCommentPropertyProbe.Read(folder) == note, "clearing the icon mark hid the native comment");
        });        yield return ("native folder note preserves unrelated desktop.ini settings", () =>
        {
            string folder = NewFolder("native-folder-note-preserve");
            string ini = Path.Combine(folder, "desktop.ini");
            File.WriteAllText(ini,
                "[.ShellClassInfo]\r\nIconResource=C:\\Custom\\folder.ico,3\r\nInfoTip=old note\r\nIconArea_Image=wallpaper.jpg\r\n[User]\r\nKey=keep\r\n",
                Encoding.Unicode);
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);

            const string note = "updated note";
            Require(TrySaveFolderInfoTip(folder, note, out string error), "save failed: " + error);
            List<string> lines = ReadIni(ini);
            Require(ReadShellKey(lines, "InfoTip") == note, "new InfoTip missing");
            Require(ReadShellKey(lines, "IconResource") == @"C:\Custom\folder.ico,3", "user icon reference changed");
            Require(ReadShellKey(lines, "IconArea_Image") == "wallpaper.jpg", "folder background setting lost");
            Require(lines.Contains("Key=keep"), "unrelated INI section was lost");
        });
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeIconSettings
    {
        public uint Size, Mask;
        public IntPtr ViewId;
        public string Template;
        public uint TemplateLength;
        public string TemplateVersion, InfoTip;
        public uint InfoTipLength;
        public IntPtr ClassId;
        public uint Flags;
        public string Icon;
        public uint IconLength;
        public int IconIndex;
        public string Logo;
        public uint LogoLength;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetSetFolderCustomSettings")]
    private static extern int NativeSetIcon(ref NativeIconSettings settings, string folder, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetPrivateProfileStringW(string section, string key, string fallback,
        StringBuilder value, uint length, string path);

    private static IEnumerable<(string, Action)> EmbeddedIconNativeTests()
    {
        // Explicitly opt-in: real Shell calls only touch this run's newly
        // created folders. No installed settings, registry or real shares.
        yield return ("real Shell receives and preserves rotating indices on color marks and style switches", () =>
        {
            string folder = NewFolder("native-style"), ini = Path.Combine(folder, "desktop.ini");
            var indices = new List<int>();
            StyleShellAction = (target, path, index) =>
            {
                Require(SamePath(target.TrimEnd('\\'), folder), "unexpected Shell target");
                var settings = new NativeIconSettings { Size = (uint)Marshal.SizeOf<NativeIconSettings>(), Mask = 16, Icon = path, IconIndex = index };
                indices.Add(index);
                return NativeSetIcon(ref settings, target, 2);
            };
            Require(EngineMain(new[] { "set", "red", folder }) == 0, "initial native color mark failed");
            Require(indices.Count == 1 && indices[0] < -1 && ReadIconResourceRaw(ini).EndsWith("," + indices[0]), "initial index lost");
            foreach (int style in new[] { 0, 1, 2, 1 })
            {
                FolderIconStyle = style;
                using (PathLock(ini))
                    Require(EnsureFolderStyleIcon("red") && RefreshStyleMark(folder, ini, style, default), "native style switch failed");
                var value = new StringBuilder(2048);
                GetPrivateProfileStringW(".ShellClassInfo", "IconResource", "", value, 2048, ini);
                Require(value.ToString() == IndexedIcon(IconReferencePath(PlainIconValue("red")), indices[^1]), "Shell read a different key");
            }
            Require(indices.Distinct().Count() == 5, "style switches reused an old key");
        });
        foreach (int size in new[] { 64 * 1024, 512 * 1024, CustomIconImage.MaxBytes })
        {
            int bytes = size;
            yield return ("real Shell custom-icon apply/query/clear with " + bytes + " byte ICO", () =>
            {
                string folder = NewFolder("native-shell-" + bytes), ini = Seed(folder);
                using var stream = new MemoryStream(); SystemIcons.Information.Save(stream);
                byte[] icon = RandomNumberGenerator.GetBytes(bytes); stream.ToArray().CopyTo(icon, 0);
                string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
                int nativeCalls = 0;
                ShellAction = (target, path) =>
                {
                    Require(SamePath(target.TrimEnd('\\'), folder), "Shell target escaped owned test folder");
                    var settings = new NativeIconSettings { Size = (uint)Marshal.SizeOf<NativeIconSettings>(), Mask = 16, Icon = path };
                    int hr = NativeSetIcon(ref settings, target, 2);
                    Require(hr == 0, "real Shell returned " + hr.ToString("X8"));
                    nativeCalls++;
                };
                Require(UiSetImportedIcon(folder, token), "native Shell apply failed");
                Require(nativeCalls == 1, "native Shell was not called");
                Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "native Shell lost image data");
                var value = new StringBuilder(2048);
                GetPrivateProfileStringW(".ShellClassInfo", "IconResource", "", value, 2048, ini);
                Require(value.ToString() == CacheIconValue(name), "Windows could not read final icon reference");
                Require(ReadIni(ini).Contains("InfoTip=keep this text") && LoadState(ini).Valid, "native Shell lost unrelated data");
                InFreshIconClient("native-client-" + bytes, () =>
                {
                    Require(RefreshImportedIcon(folder, name, token), "fresh client could not restore native mark");
                    Require(ReadImportedSource(token).SequenceEqual(icon), "fresh client changed native icon");
                });
                Require(EngineMain(new[] { "clear", "none", folder }) == 0, "native clear failed");
                Require(nativeCalls == 2 && !EmbeddedIcon.IsPresent(ReadIni(ini)), "native clear retained payload");
                Require(ReadIconResourceRaw(ini) == @"C:\Branding\original.ico,3", "native clear lost original icon");
            });
        }
    }
}

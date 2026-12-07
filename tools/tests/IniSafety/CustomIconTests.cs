using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    private static string DataDir() => DataDirPath();
    private static bool IsUncPath(string path) => path.StartsWith(@"\\");
    private static string ShareRoot(string path) => path;
    private static bool ShareReachable(string path) => false;
    private static string CurrentFolderColor(string folder)
        => TryReadMarkedIcon(Path.Combine(folder, "desktop.ini"), out _, out string token, out _) ? token : null;
    private static byte[] Picture(int width = 80, int height = 40, bool jpeg = false)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(jpeg ? Color.White : Color.FromArgb(170, 30, 120, 220));
        using var stream = new MemoryStream();
        bitmap.Save(stream, jpeg ? ImageFormat.Jpeg : ImageFormat.Png);
        return stream.ToArray();
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is System.Runtime.InteropServices.ExternalException || ex is DecoderFallbackException) { return; }
        throw new Exception("invalid input accepted");
    }

    private static string Request(byte[] bytes)
    {
        // Match GetTempFileNameW's name contract; never overwrite an existing file.
        for (int i = 0; i < 65536; i++)
        {
            string path = Path.Combine(Path.GetTempPath(), "fmi" + ((Environment.TickCount + i) & 65535).ToString("X4") + ".tmp");
            try { using var file = new FileStream(path, FileMode.CreateNew); file.Write(bytes); return path; }
            catch (IOException) { }
        }
        throw new IOException("no free request name");
    }

    private static IEnumerable<(string, Action)> CustomIconTests()
    {
        yield return ("image generates nine valid multi-resolution frames", () =>
        {
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png");
            CustomIconImage.ValidateIcon(icon);
            Require(BitConverter.ToUInt16(icon, 4) == 9, "frame count");
            for (int i = 0; i < CustomIconImage.Sizes.Length; i++)
            {
                int entry = 6 + i * 16, size = CustomIconImage.Sizes[i];
                Require((icon[entry] == 0 ? 256 : icon[entry]) == size, "frame size");
                using var stream = new MemoryStream(icon, BitConverter.ToInt32(icon, entry + 12), BitConverter.ToInt32(icon, entry + 8));
                using var bitmap = new Bitmap(stream);
                Require(bitmap.Width == size && bitmap.Height == size, "PNG size");
                Require(bitmap.GetPixel(size / 2, 0).A == 0, "aspect padding is not transparent");
                Require(Math.Abs(bitmap.GetPixel(size / 2, size / 2).A - 170) < 4, "source transparency changed");
            }
            Require(CustomIconImage.IsToken(CustomIconImage.Token(icon)), "token rejected");
            Require(!CustomIconImage.IsToken("i" + new string('g', 64)), "invalid hash accepted");
        });
        yield return ("JPEG background retained and ICO bytes preserved", () =>
        {
            byte[] icon = CustomIconImage.ConvertImage(Picture(jpeg: true), ".JPEG");
            Require(icon.SequenceEqual(CustomIconImage.ConvertImage(icon, ".ico")), "ICO re-encoded");
            using var stream = new MemoryStream(icon, BitConverter.ToInt32(icon, 18), BitConverter.ToInt32(icon, 14));
            using var frame = new Bitmap(stream);
            Color center = frame.GetPixel(8, 8);
            Require(center.A == 255 && center.R > 250 && center.G > 250 && center.B > 250, "JPEG white removed");
        });
        yield return ("dimension and byte boundaries enforced before decode", () =>
        {
            CustomIconImage.ValidateIcon(CustomIconImage.ConvertImage(Picture(1024, 1), ".png"));
            Reject(() => CustomIconImage.ConvertImage(Picture(1025, 1), ".png"));
            Reject(() => CustomIconImage.ConvertImage(Picture(1, 1025, true), ".jpg"));
            Reject(() => CustomIconImage.ConvertImage(new byte[CustomIconImage.MaxBytes + 1], ".png"));
            byte[] forged = Picture(); forged[16] = 0x7f;
            Reject(() => CustomIconImage.ConvertImage(forged, ".png"));
        });
        yield return ("traditional Windows ICO retains original DIB frames", () =>
        {
            using var stream = new MemoryStream();
            SystemIcons.Information.Save(stream);
            byte[] original = stream.ToArray();
            Require(original.SequenceEqual(CustomIconImage.ConvertImage(original, ".ICO")), "traditional ICO was changed");
        });
        yield return ("invalid formats and corrupt frames rejected", () =>
        {
            Reject(() => CustomIconImage.ConvertImage(Picture(), ".jpg"));
            Reject(() => CustomIconImage.ConvertImage(Picture(jpeg: true), ".png"));
            Reject(() => CustomIconImage.ConvertImage(Picture(), ".gif"));
            Reject(() => CustomIconImage.ConvertImage(new byte[] { 1, 2 }, ".png"));
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png");
            byte[] truncated = icon.Take(100).ToArray();
            Reject(() => CustomIconImage.ValidateIcon(truncated));
            icon[18] = 0xff; icon[19] = 0xff; icon[20] = 0xff; icon[21] = 0xff;
            Reject(() => CustomIconImage.ValidateIcon(icon));
        });
        yield return ("original file released and durable import survives deletion", () =>
        {
            string source = Path.Combine(NewFolder("image-source"), "source.png");
            File.WriteAllBytes(source, Picture());
            byte[] icon = CustomIconImage.Load(source);
            string token = UiImportCustomIcon(icon);
            File.Delete(source);
            Require(ReadImportedSource(token).SequenceEqual(icon), "independent copy missing");
        });
        yield return ("custom icon preserves user keys and restores pre-mark icon", () =>
        {
            string folder = NewFolder("import-original"), ini = Path.Combine(folder, "desktop.ini");
            File.WriteAllLines(ini, new[] { "[.ShellClassInfo]", @"IconResource=C:\Branding\own.ico,7", "InfoTip=my original tip" }, Encoding.Unicode);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(IsImportedFolderIcon(folder), "not classified as imported");
            Require(LoadState(ini).PrevIcon == @"C:\Branding\own.ico,7", "wrong original icon");
            Require(ReadIconResourceRaw(ini) == CacheIconValue(CacheIconName(folder, token)), "not independent cache");
            Require(File.ReadAllText(ini).Contains("InfoTip=my original tip"), "tip lost");
            Require(EngineMain(new[] { "clear", "none", folder }) == 0, "clear failed");
            Require(ReadIconResourceRaw(ini) == @"C:\Branding\own.ico,7", "original not restored");
            Require(File.Exists(ImportedIconSource(token)), "clear deleted durable source");
        });
        yield return ("color custom color sequence keeps first recovery state", () =>
        {
            string folder = NewFolder("import-recolor"), ini = Seed(folder);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            Require(UiSetImportedIcon(folder, token), "import over color failed");
            Require(LoadState(ini).PrevIcon == @"C:\Branding\original.ico,3", "original overwritten");
            Require(ReadPrevColor(folder) == "red", "last real color lost on import");
            Require(EngineMain(new[] { "set", "c112233", folder }) == 0, "explicit recolor failed");
            Require(ReadPrevColor(folder) == "red", "image token replaced last color");
            Require(!IsImportedFolderIcon(folder), "explicit color still imported");
            Require(EngineMain(new[] { "clear", "none", folder }) == 0, "clear failed");
            Require(ReadIconResourceRaw(ini) == @"C:\Branding\original.ico,3", "first original lost");
        });
        yield return ("cache repair preserves exact custom image without repaint loop", () =>
        {
            string folder = NewFolder("import-repair");
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png");
            string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            string cache = Path.Combine(CacheIconDir(), name);
            Require(!RefreshImportedIcon(folder, name, token), "valid icon repainted");
            File.Delete(cache);
            Require(RefreshImportedIcon(folder, name, token) && File.ReadAllBytes(cache).SequenceEqual(icon), "missing cache not restored");
            File.WriteAllText(cache, "corrupt");
            Require(RefreshImportedIcon(folder, name, token) && File.ReadAllBytes(cache).SequenceEqual(icon), "corrupt cache not restored");
            Require(!RefreshImportedIcon(folder, name, token), "repair causes loop");
        });
        yield return ("locked unreadable and parked INI stop before Shell", () =>
        {
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            foreach (FileShare share in new[] { FileShare.Read, FileShare.None })
            {
                string folder = NewFolder("import-locked-" + share), ini = Seed(folder);
                byte[] before = File.ReadAllBytes(ini); int calls = ShellCalls;
                using (Lock(ini, share)) Require(!UiSetImportedIcon(folder, token), "locked apply succeeded");
                Require(ShellCalls == calls && before.SequenceEqual(File.ReadAllBytes(ini)), "locked icon changed");
            }
            string parkedFolder = NewFolder("import-parked"), parkedIni = Seed(parkedFolder);
            File.WriteAllText(parkedIni + ".fm_tmp", "recovery"); int shell = ShellCalls;
            Require(!UiSetImportedIcon(parkedFolder, token) && ShellCalls == shell, "parked snapshot ignored");
        });
        yield return ("mixed batch retains individual success and failure results", () =>
        {
            string good = NewFolder("import-batch-good"), bad = NewFolder("import-batch-locked"), ini = Seed(bad);
            string missing = Path.Combine(TestRoot, "import-batch-missing");
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            byte[] before = File.ReadAllBytes(ini);
            bool[] result;
            using (Lock(ini, FileShare.Read)) result = new[] { good, bad, missing }.Select(f => UiSetImportedIcon(f, token)).ToArray();
            Require(result.SequenceEqual(new[] { true, false, false }), "batch result overstates success");
            Require(IsImportedFolderIcon(good) && before.SequenceEqual(File.ReadAllBytes(ini)), "mixed batch changed failed target");
        });
        yield return ("failed post-Shell verification rolls back original INI", () =>
        {
            string folder = NewFolder("import-rollback"), ini = Seed(folder);
            var before = ReadIni(ini); var attributes = File.GetAttributes(ini);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            ShellAction = (f, i) => File.WriteAllText(ini, "[User]\nBad=changed");
            Require(!UiSetImportedIcon(folder, token), "corrupt post-Shell result accepted");
            Require(before.Where(l => l.Length > 0).SequenceEqual(ReadIni(ini).Where(l => l.Length > 0)), "snapshot not restored");
            Require(attributes == File.GetAttributes(ini), "INI attributes changed");
        });
        yield return ("missing image library cannot replace current icon", () =>
        {
            string folder = NewFolder("import-missing"), ini = Seed(folder);
            byte[] before = File.ReadAllBytes(ini); int shell = ShellCalls;
            Require(!UiSetImportedIcon(folder, "i" + new string('0', 64)), "missing source accepted");
            Require(shell == ShellCalls && before.SequenceEqual(File.ReadAllBytes(ini)), "original changed");
        });
        yield return ("automatic rules cannot overwrite user custom icons", () =>
        {
            string folder = NewFolder("import-rule-protection");
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            Require(UiSetImportedIcon(folder, token), "apply failed");
            string ini = Path.Combine(folder, "desktop.ini");
            byte[] before = File.ReadAllBytes(ini); int shell = ShellCalls;
            File.WriteAllText(RulesPath(), "contains:import-rule-protection => c112233");
            Require(ApplyRules(new List<string> { folder }, out var changed) == 0 && changed.Count == 0, "rule reported a custom image change");
            Require(!ApplyAutomaticColor(folder, "c112233"), "watch rule bypassed protection");
            Require(ShellCalls == shell && before.SequenceEqual(File.ReadAllBytes(ini)), "automatic rule changed custom image");
        });
        yield return ("selection request deduplicates full batch and consumes once", () =>
        {
            string one = Path.Combine(TestRoot, "folder 中文"), two = Path.Combine(TestRoot, "folder 2");
            string request = Request(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(one + "\r\n" + two + "\r\n" + one.ToUpperInvariant() + "\r\n")).ToArray());
            string[] paths = IconSelectionFile.Consume(request);
            Require(paths.SequenceEqual(new[] { one, two }), "selection not preserved");
            Require(!File.Exists(request), "request not consumed");
        });
        yield return ("selection rejects arbitrary deletion targets and malformed requests", () =>
        {
            string arbitrary = Path.Combine(NewFolder("request-protect"), "fmiABCD.tmp");
            File.WriteAllText(arbitrary, "not a request");
            Reject(() => IconSelectionFile.Consume(arbitrary));
            Require(File.Exists(arbitrary), "arbitrary file deleted");
            string malformed = Request(Encoding.UTF8.GetBytes("relative/path"));
            Reject(() => IconSelectionFile.Consume(malformed));
            Require(!File.Exists(malformed), "malformed request leaked");
            string relative = Request(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("relative/path")).ToArray());
            Reject(() => IconSelectionFile.Consume(relative));
            Require(!File.Exists(relative), "relative request leaked");
        });
        yield return ("selection count and request size limits enforced", () =>
        {
            string text = string.Join("\r\n", Enumerable.Range(0, 4097).Select(i => Path.Combine(TestRoot, "selection" + i)));
            string request = Request(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray());
            Reject(() => IconSelectionFile.Consume(request));
            Require(!File.Exists(request), "oversized selection leaked");
            string oversized = Request(new byte[2 * 1024 * 1024 + 1]);
            Reject(() => IconSelectionFile.Consume(oversized));
            Require(!File.Exists(oversized), "oversized request leaked");
        });
    }
}

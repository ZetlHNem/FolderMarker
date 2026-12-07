using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    private static void InFreshIconClient(string label, Action action)
    {
        string previous = TestRoot;
        TestRoot = NewFolder(label);
        Directory.CreateDirectory(CacheIconDir());
        try { action(); }
        finally { TestRoot = previous; }
    }

    private static List<string> RawIconPayload(byte[] icon)
    {
        string encoded = EmbeddedIcon.Encode(icon);
        int parts = (encoded.Length + EmbeddedIcon.ChunkSize - 1) / EmbeddedIcon.ChunkSize;
        var result = new List<string> { EmbeddedIcon.Header, "Version=1", "Encoding=Z85", "Compression=None",
            "Bytes=" + icon.Length, "PackedBytes=" + icon.Length, "SHA256=" + CustomIconImage.Token(icon).Substring(1), "Parts=" + parts };
        for (int i = 0; i < parts; i++) result.Add("Data" + i.ToString("D4") + "="
            + encoded.Substring(i * EmbeddedIcon.ChunkSize, Math.Min(EmbeddedIcon.ChunkSize, encoded.Length - i * EmbeddedIcon.ChunkSize)));
        return result;
    }

    private static IEnumerable<(string, Action)> EmbeddedIconTests()
    {
        yield return ("production Z85 matches the standard vector and handles every padding length", () =>
        {
            byte[] vector = { 0x86, 0x4f, 0xd2, 0x6f, 0xb5, 0x59, 0xf7, 0x5b };
            Require(EmbeddedIcon.Encode(vector) == "HelloWorld", "standard vector changed");
            for (int i = 0; i < 65; i++)
            {
                byte[] bytes = RandomNumberGenerator.GetBytes(i);
                Require(bytes.SequenceEqual(EmbeddedIcon.Decode(EmbeddedIcon.Encode(bytes), i)), "Z85 padding changed bytes");
            }
            Reject(() => EmbeddedIcon.Decode("#####", 4));
            Reject(() => EmbeddedIcon.Decode("00001", 1));
            Reject(() => EmbeddedIcon.Decode("0000;", 4));
        });
        yield return ("raw and losslessly compressed payloads retain every ICO byte and layer", () =>
        {
            using var stream = new MemoryStream(); SystemIcons.Information.Save(stream);
            byte[] dib = stream.ToArray(), png = CustomIconImage.ConvertImage(Picture(), ".png");
            foreach (byte[] icon in new[] { dib, png })
            {
                Require(EmbeddedIcon.Read(RawIconPayload(icon), CustomIconImage.Token(icon)).SequenceEqual(icon), "raw bytes changed");
                var payload = EmbeddedIcon.Create(icon);
                Require(EmbeddedIcon.Read(payload, CustomIconImage.Token(icon)).SequenceEqual(icon), "compressed bytes changed");
                int packed = int.Parse(payload.Single(l => l.StartsWith("PackedBytes=")).Substring(12));
                Require(packed <= icon.Length, "compression made transport larger");
            }
            Require(EmbeddedIcon.Create(dib).Contains("Compression=Brotli"), "compressible DIB was not compressed");
        });
        yield return ("new custom marks commit complete transport alongside recovery and user keys", () =>
        {
            string folder = NewFolder("embedded-commit"), ini = Seed(folder);
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "committed bytes missing");
            Require(LoadState(ini).PrevIcon == @"C:\Branding\original.ico,3", "recovery state lost");
            Require(ReadIni(ini).Contains("InfoTip=keep this text"), "user keys lost");
            Require(Directory.GetFiles(folder).Select(Path.GetFileName).SequenceEqual(new[] { "desktop.ini" }), "sidecar file created");
        });
        yield return ("fresh PC restores exact icon library and referenced cache without rewriting shared INI", () =>
        {
            string folder = NewFolder("embedded-two-pc"), ini = Path.Combine(folder, "desktop.ini");
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed"); byte[] before = File.ReadAllBytes(ini);
            DateTime write = File.GetLastWriteTimeUtc(ini), folderWrite = Directory.GetLastWriteTimeUtc(folder);
            InFreshIconClient("embedded-client-b", () =>
            {
                Require(!File.Exists(ImportedIconSource(token)), "test is not an empty client");
                Require(RefreshImportedIcon(folder, name, token), "receiving client did not repair");
                Require(File.ReadAllBytes(ImportedIconSource(token)).SequenceEqual(icon), "local library missing");
                Require(File.ReadAllBytes(Path.Combine(CacheIconDir(), name)).SequenceEqual(icon), "referenced cache missing");
                Require(!RefreshImportedIcon(folder, name, token), "repeat refresh repainted icon");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)) && File.GetLastWriteTimeUtc(ini) == write, "receiving client rewrote INI");
                Require(Directory.GetLastWriteTimeUtc(folder) == folderWrite, "receiving client changed folder mtime");
            });
        });
        yield return ("read-only shared INI still restores into local cache", () =>
        {
            string folder = NewFolder("embedded-readonly"), ini = Path.Combine(folder, "desktop.ini");
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            File.SetAttributes(ini, File.GetAttributes(ini) | FileAttributes.ReadOnly);
            byte[] before = File.ReadAllBytes(ini);
            InFreshIconClient("embedded-readonly-client", () =>
            {
                using (Lock(ini, FileShare.Read)) Require(RefreshImportedIcon(folder, name, token), "read-only receive failed");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "read-only INI changed");
            });
        });
        yield return ("damaged local source and cache recover from complete shared payload", () =>
        {
            string folder = NewFolder("embedded-local-corruption"), ini = Path.Combine(folder, "desktop.ini");
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            File.WriteAllText(ImportedIconSource(token), "bad source"); File.WriteAllText(Path.Combine(CacheIconDir(), name), "bad cache");
            Require(RefreshImportedIcon(folder, name, token), "repair failed");
            Require(File.ReadAllBytes(ImportedIconSource(token)).SequenceEqual(icon), "source not recovered");
            Require(File.ReadAllBytes(Path.Combine(CacheIconDir(), name)).SequenceEqual(icon), "cache not recovered");
        });
        yield return ("existing custom marks backfill payload from their original local source", () =>
        {
            string folder = NewFolder("embedded-legacy-source"), ini = Seed(folder);
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(WriteIni(ini, EmbeddedIcon.Remove(ReadIni(ini))), "could not seed old mark");
            File.Delete(Path.Combine(CacheIconDir(), name));
            Require(RefreshImportedIcon(folder, name, token), "old cache not repaired");
            Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "legacy mark not upgraded");
        });
        yield return ("legacy backfill can use a valid cache and preserves original folder state", () =>
        {
            string folder = NewFolder("embedded-legacy-cache"), ini = Seed(folder);
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(WriteIni(ini, EmbeddedIcon.Remove(ReadIni(ini))), "could not seed old mark");
            File.Delete(ImportedIconSource(token));
            var state = LoadState(ini); DateTime write = Directory.GetLastWriteTimeUtc(folder);
            Require(!RefreshImportedIcon(folder, name, token), "migration reported repaint");
            Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "cache-only backfill failed");
            Require(LoadState(ini).PrevIcon == state.PrevIcon && LoadState(ini).WriteUtc == state.WriteUtc, "original state changed");
            Require(Directory.GetLastWriteTimeUtc(folder) == write, "backfill changed folder time");
        });
        yield return ("legacy read-only backfill failure retains working cache and retries with backoff", () =>
        {
            string folder = NewFolder("embedded-legacy-locked"), ini = Seed(folder);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png")), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(WriteIni(ini, EmbeddedIcon.Remove(ReadIni(ini))), "could not seed old mark");
            byte[] before = File.ReadAllBytes(ini);
            using (Lock(ini, FileShare.Read)) Require(!RefreshImportedIcon(folder, name, token), "valid cache repainted");
            Require(before.SequenceEqual(File.ReadAllBytes(ini)), "locked migration changed INI");
            Require(ImportedBackfillRetry.ContainsKey(ini + "|" + token), "failure has no backoff");
            Require(File.Exists(Path.Combine(CacheIconDir(), name)), "working cache removed");
        });
        yield return ("explicit recolor clear and image replacement remove obsolete embedded data", () =>
        {
            string folder = NewFolder("embedded-lifecycle"), ini = Seed(folder);
            byte[] first = CustomIconImage.ConvertImage(Picture(), ".png"), second = CustomIconImage.ConvertImage(Picture(jpeg: true), ".jpg");
            string tokenA = UiImportCustomIcon(first), tokenB = UiImportCustomIcon(second);
            Require(UiSetImportedIcon(folder, tokenA) && UiSetImportedIcon(folder, tokenB), "replacement failed");
            Require(ReadIni(ini).Count(l => l.Trim() == EmbeddedIcon.Header) == 1, "duplicate payload survived replacement");
            Require(EmbeddedIcon.Read(ReadIni(ini), tokenB).SequenceEqual(second), "old payload survived");
            Require(EngineMain(new[] { "set", "c112233", folder }) == 0, "recolor failed");
            Require(!EmbeddedIcon.IsPresent(ReadIni(ini)), "recolor retained image bytes");
            Require(UiSetImportedIcon(folder, tokenA), "reapply failed");
            Require(EngineMain(new[] { "clear", "none", folder }) == 0, "clear failed");
            Require(!EmbeddedIcon.IsPresent(ReadIni(ini)), "clear retained image bytes");
            Require(ReadIconResourceRaw(ini) == @"C:\Branding\original.ico,3", "original not restored");
        });
        yield return ("successful Shell path also removes transport on explicit recolor", () =>
        {
            string folder = NewFolder("embedded-shell-recolor"), ini = Seed(folder);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png"));
            Require(UiSetImportedIcon(folder, token), "apply failed");
            ShellAction = (f, icon) => WriteIni(ini, SetIconResource(ReadIni(ini), icon + ",0"));
            Require(EngineMain(new[] { "set", "c112233", folder }) == 0, "recolor failed");
            Require(!EmbeddedIcon.IsPresent(ReadIni(ini)), "Shell path left payload");
        });
        yield return ("Shell dropping the transport is repaired before custom apply succeeds", () =>
        {
            string folder = NewFolder("embedded-shell-rewrite"), ini = Seed(folder);
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = UiImportCustomIcon(icon);
            ShellAction = (f, path) => WriteIni(ini, EmbeddedIcon.Remove(ReadIni(ini)));
            Require(UiSetImportedIcon(folder, token), "Shell payload removal not handled");
            Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "payload not reattached");
        });
        yield return ("malformed duplicate missing and future-version payloads are rejected", () =>
        {
            byte[] icon = CustomIconImage.ConvertImage(Picture(), ".png"); string token = CustomIconImage.Token(icon);
            var valid = EmbeddedIcon.Create(icon); int data = valid.FindIndex(l => l.StartsWith("Data0000="));
            foreach (string bad in new[] { "Version=2", "Encoding=Base64", "Compression=Zip", "Bytes=2147483647", "PackedBytes=0", "Parts=999999", "SHA256=" + new string('0', 64) })
            {
                string key = bad.Split('=')[0] + "=";
                Reject(() => EmbeddedIcon.Read(valid.Select(l => l.StartsWith(key) ? bad : l).ToList(), token));
            }
            var missing = new List<string>(valid); missing.RemoveAt(data); Reject(() => EmbeddedIcon.Read(missing, token));
            var duplicate = new List<string>(valid) { valid[data] }; Reject(() => EmbeddedIcon.Read(duplicate, token));
            Reject(() => EmbeddedIcon.Read(valid.Concat(valid).ToList(), token));
            var changed = new List<string>(valid); changed[data] = "Data0000=;" + changed[data].Substring(10); Reject(() => EmbeddedIcon.Read(changed, token));
            var unknown = new List<string>(valid) { "Path=..\\elsewhere.ico" }; Reject(() => EmbeddedIcon.Read(unknown, token));
            byte[] notIcon = new byte[100];
            Reject(() => EmbeddedIcon.Read(RawIconPayload(notIcon), CustomIconImage.Token(notIcon)));
        });
        yield return ("Brotli corruption trailing bytes and forged decoded length cannot publish an icon", () =>
        {
            using var stream = new MemoryStream(); SystemIcons.Information.Save(stream);
            byte[] icon = stream.ToArray(); string token = CustomIconImage.Token(icon);
            var valid = EmbeddedIcon.Create(icon);
            Require(valid.Contains("Compression=Brotli"), "test requires Brotli");
            Reject(() => EmbeddedIcon.Read(valid.Select(l => l.StartsWith("Bytes=") ? "Bytes=" + (icon.Length - 1) : l).ToList(), token));
            Reject(() => EmbeddedIcon.Read(valid.Select(l => l.StartsWith("Bytes=") ? "Bytes=" + (icon.Length + 1) : l).ToList(), token));
            int length = int.Parse(valid.Single(l => l.StartsWith("PackedBytes=")).Substring(12));
            byte[] packed = EmbeddedIcon.Decode(string.Concat(valid.Where(l => l.StartsWith("Data")).Select(l => l.Substring(9))), length);
            foreach (byte[] bad in new[] { packed.Take(packed.Length - 1).ToArray(), packed.Concat(new byte[] { 0 }).ToArray(), new byte[packed.Length] })
            {
                string text = EmbeddedIcon.Encode(bad);
                var damaged = valid.Take(8).Select(l => l.StartsWith("PackedBytes=") ? "PackedBytes=" + bad.Length : l).ToList();
                int parts = (text.Length + 999) / 1000; damaged[7] = "Parts=" + parts;
                for (int i = 0; i < parts; i++) damaged.Add("Data" + i.ToString("D4") + "=" + text.Substring(i * 1000, Math.Min(1000, text.Length - i * 1000)));
                Reject(() => EmbeddedIcon.Read(damaged, token));
            }
        });
        yield return ("corrupt shared transport creates no local files and leaves original shared data", () =>
        {
            string folder = NewFolder("embedded-corrupt-share"), ini = Seed(folder);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png")), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(WriteIni(ini, ReadIni(ini).Select(l => l == "Version=1" ? "Version=999" : l).ToList()), "tamper failed");
            byte[] before = File.ReadAllBytes(ini);
            InFreshIconClient("embedded-corrupt-client", () =>
            {
                Require(!RefreshImportedIcon(folder, name, token), "invalid payload repaired");
                Require(!File.Exists(ImportedIconSource(token)) && !File.Exists(Path.Combine(CacheIconDir(), name)), "invalid payload published");
                Require(before.SequenceEqual(File.ReadAllBytes(ini)), "invalid share overwritten");
            });
        });
        yield return ("valid local cache avoids decoding damaged or future shared transport", () =>
        {
            string folder = NewFolder("embedded-fast-cache"), ini = Seed(folder);
            string token = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png")), name = CacheIconName(folder, token);
            Require(UiSetImportedIcon(folder, token), "apply failed");
            Require(WriteIni(ini, ReadIni(ini).Select(l => l == "Version=1" ? "Version=999" : l).ToList()), "tamper failed");
            byte[] before = File.ReadAllBytes(ini);
            Require(!RefreshImportedIcon(folder, name, token), "valid cache repainted");
            Require(before.SequenceEqual(File.ReadAllBytes(ini)), "future format rewritten");
        });
        yield return ("stale refresh cannot revive a replaced image or a cleared folder", () =>
        {
            string folder = NewFolder("embedded-stale-refresh"), ini = Seed(folder);
            string a = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(), ".png")), nameA = CacheIconName(folder, a);
            string b = UiImportCustomIcon(CustomIconImage.ConvertImage(Picture(jpeg: true), ".jpg"));
            Require(UiSetImportedIcon(folder, a) && UiSetImportedIcon(folder, b), "apply failed");
            File.Delete(Path.Combine(CacheIconDir(), nameA));
            Require(!RefreshImportedIcon(folder, nameA, a) && !File.Exists(Path.Combine(CacheIconDir(), nameA)), "stale image revived");
            Require(EngineMain(new[] { "clear", "none", folder }) == 0, "clear failed");
            Require(!RefreshImportedIcon(folder, nameA, a) && !EmbeddedIcon.IsPresent(ReadIni(ini)), "clear revived");
        });
        yield return ("2 MiB valid ICO transport round-trips and oversized INI cannot overwrite user data", () =>
        {
            using var stream = new MemoryStream(); SystemIcons.Information.Save(stream);
            byte[] icon = RandomNumberGenerator.GetBytes(CustomIconImage.MaxBytes); stream.ToArray().CopyTo(icon, 0);
            var payload = RawIconPayload(icon); string token = CustomIconImage.Token(icon);
            string folder = NewFolder("embedded-boundary"), ini = Path.Combine(folder, "desktop.ini");
            Require(WriteIni(ini, payload) && TryReadIni(ini, out var loaded), "maximum ICO INI not supported");
            Require(EmbeddedIcon.Read(ReadIni(ini), token).SequenceEqual(icon), "maximum icon bytes changed");
            byte[] before = File.ReadAllBytes(ini);
            Require(!WriteIni(ini, new List<string> { new string('x', MaxIniBytes) }), "oversized write accepted");
            Require(before.SequenceEqual(File.ReadAllBytes(ini)), "oversized write replaced original");
            string large = Path.Combine(folder, "oversized.ini");
            using (var file = new FileStream(large, FileMode.CreateNew)) file.SetLength(MaxIniBytes + 1L);
            Require(!TryReadIni(large, out _), "oversized read accepted");
        });
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    private static string ImportedIconLibrary() => Path.Combine(DataDirPath(), "imported-icons");
    private static string ImportedIconSource(string token) => Path.Combine(ImportedIconLibrary(), token + ".ico");

    // One validated, durable copy per image. Separate from disposable thumbnail caches.
    internal static string UiImportCustomIcon(byte[] icon)
    {
        CustomIconImage.ValidateIcon(icon);
        string token = CustomIconImage.Token(icon);
        StoreImportedFile(ImportedIconSource(token), icon);
        return token;
    }

    private static void StoreImportedFile(string path, byte[] bytes)
    {
        using (PathLock(path))
        {
            Directory.CreateDirectory(Io(Path.GetDirectoryName(path)));
            if (File.Exists(Io(path)) && new FileInfo(Io(path)).Length == bytes.Length
                && CustomIconImage.Token(File.ReadAllBytes(Io(path))) == CustomIconImage.Token(bytes)) return;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(Io(temporary), bytes);
                File.Move(Io(temporary), Io(path), overwrite: true);
            }
            finally { if (File.Exists(Io(temporary))) File.Delete(Io(temporary)); }
        }
    }

    private static byte[] ReadImportedSource(string token)
    {
        if (!CustomIconImage.IsToken(token)) throw new InvalidDataException("自定义图标标识无效。");
        string source = ImportedIconSource(token);
        using var stream = new FileStream(Io(source), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 22 || stream.Length > CustomIconImage.MaxBytes) throw new InvalidDataException("保存的自定义图标已损坏。");
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (CustomIconImage.Token(bytes) != token) throw new InvalidDataException("保存的自定义图标校验失败。");
        CustomIconImage.ValidateIcon(bytes);
        return bytes;
    }

    internal static bool UiSetImportedIcon(string target, string token)
    {
        try
        {
            string folder = Path.GetFullPath(Plain(target));
            if (folder.Length > 3) folder = folder.TrimEnd('\\');
            if (!Directory.Exists(Io(folder))) return false;
            string ini = Path.Combine(Io(folder), "desktop.ini");
            using (PathLock(ini))
            {
                if (File.Exists(ini + ".fm_tmp")) return false;
                bool hadIni = File.Exists(ini);
                List<string> original = new();
                if (hadIni && !TryReadIni(ini, out original)) return false;
                var attributes = CaptureIniAttributes(ini);
                FolderState before = FolderState.Capture(Io(folder));
                FolderState stored = LoadState(ini);
                if (!before.Valid) return false;
                TryReadMarkedIcon(ini, out _, out string previousColor, out _);
                string previous = ExtractIconResource(ini) ?? (stored.Valid ? stored.PrevIcon : null);
                byte[] bytes = ReadImportedSource(token);
                var payload = EmbeddedIcon.Create(bytes);
                string name = CacheIconName(folder, token);
                string icon = Path.Combine(CacheIconDir(), name);
                StoreImportedFile(icon, bytes);
                var updated = SetIconResource(StripMarkKeys(original), CacheIconValue(name));
                if (!stored.Valid)
                {
                    updated = StripSection(updated, "FolderMarkerState");
                    updated.Add(StateSection);
                    updated.Add("Attributes=" + (int)before.Attributes);
                    updated.Add("WriteUtc=" + before.WriteUtc.Ticks);
                    updated.Add("AccessUtc=" + before.AccessUtc.Ticks);
                    updated.Add("Path=" + before.Path);
                    if (!string.IsNullOrEmpty(previous)) updated.Add("PrevIcon=" + previous);
                }
                updated = EmbeddedIcon.Attach(updated, payload);
                // Commit the icon and its recovery data together before asking Shell
                // to refresh. A locked/unreadable INI never reaches the Shell call.
                if (!WriteIni(ini, updated)) { KeepInvisible(Io(folder), before); return false; }
                try
                {
                    ApplyIcon(folder, "%LOCALAPPDATA%\\FolderMarker\\cache\\" + name);
                    if (!RewriteIconAsEnvPath(ini, name, "cache\\" + name) || !MarkApplied(ini, name) || !LoadState(ini).Valid)
                        throw new IOException("自定义图标写入后校验失败。");
                    // Shell profile APIs can rewrite unrelated sections. Reattach
                    // our exact payload after Shell, then verify it before success.
                    if (!TryReadIni(ini, out var committed)
                        || !WriteIni(ini, EmbeddedIcon.Attach(committed, payload)))
                        throw new IOException("自定义图标同步数据写入失败。");
                    EmbeddedIcon.Read(ReadIni(ini), token);
                    File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
                    KeepInvisible(Io(folder), before);
                    AddMarked(folder);
                    if (!string.IsNullOrEmpty(previousColor) && !CustomIconImage.IsToken(previousColor))
                    {
                        try { File.WriteAllText(Io(PrevColorPath(folder)), previousColor, new System.Text.UTF8Encoding(false)); }
                        catch (Exception ex) { TryLog(ex); }
                    }
                    NotifyFolder(folder);
                    DateTime basis = stored.Valid && (before.WriteUtc - stored.WriteUtc).TotalSeconds is >= 0 and < 10
                        ? stored.WriteUtc : before.WriteUtc;
                    NudgeWriteTime(folder, basis, 1);
                    return true;
                }
                catch (Exception ex)
                {
                    bool restored;
                    if (hadIni) restored = WriteIni(ini, original);
                    else
                    {
                        try { File.SetAttributes(ini, FileAttributes.Normal); File.Delete(ini); restored = true; }
                        catch { restored = false; }
                    }
                    if (restored && attributes.HasValue && File.Exists(ini)) File.SetAttributes(ini, attributes.Value);
                    KeepInvisible(Io(folder), before);
                    if (!restored) { AddMarked(folder); DebugLog("custom icon rollback incomplete: " + folder); }
                    NotifyFolder(folder);
                    TryLog(ex);
                    return false;
                }
            }
        }
        catch (Exception ex) { TryLog(ex); return false; }
    }

    private static bool IsImportedFolderIcon(string folder)
    {
        return TryReadMarkedIcon(Path.Combine(Io(folder), "desktop.ini"), out _, out string token, out _)
            && CustomIconImage.IsToken(token);
    }

    // Failed legacy backfills are retried later; a read-only share must not
    // perform eight write retries on every watch tick.
    private static readonly Dictionary<string, DateTime> ImportedBackfillRetry = new(StringComparer.OrdinalIgnoreCase);

    private static byte[] TryReadImportedFile(string path, string token)
    {
        try
        {
            using var stream = new FileStream(Io(path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 22 || stream.Length > CustomIconImage.MaxBytes) return null;
            byte[] bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
            return CustomIconImage.Token(bytes) == token ? bytes : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void BackfillEmbeddedIcon(string folder, string ini, string token, List<string> lines, byte[] bytes)
    {
        if (EmbeddedIcon.IsPresent(lines)) return;
        string key = ini + "|" + token;
        lock (ImportedBackfillRetry)
        {
            if (ImportedBackfillRetry.TryGetValue(key, out var retry) && DateTime.UtcNow < retry) return;
            if (ImportedBackfillRetry.Count >= 1024) ImportedBackfillRetry.Clear();
            ImportedBackfillRetry[key] = DateTime.UtcNow.AddMinutes(5);
        }
        FolderState before = FolderState.Capture(Io(folder));
        if (!before.Valid) return;
        try
        {
            // Do not backfill an obsolete snapshot if another PC has changed
            // its icon or user keys while we compressed the local image.
            var upgraded = EmbeddedIcon.Attach(lines, EmbeddedIcon.Create(bytes));
            if (!TryReadIni(ini, out var latest) || !latest.SequenceEqual(lines)) return;
            if (!WriteIni(ini, upgraded))
                throw new IOException("无法补写自定义图标同步数据：" + Plain(ini));
            lock (ImportedBackfillRetry) ImportedBackfillRetry.Remove(key);
        }
        finally { KeepInvisible(Io(folder), before); }
    }

    // Never render folder contents or apply a color rule over a user-selected icon.
    // Complete embedded data is read-only on receiving PCs, including read-only shares.
    private static bool RefreshImportedIcon(string folder, string name, string token)
    {
        try
        {
            string ini = Path.Combine(Io(folder), "desktop.ini");
            using (PathLock(ini))
            {
                if (File.Exists(ini + ".fm_tmp") || !TryReadMarkedIcon(ini, out string currentName, out string currentToken, out _)
                    || currentName != name || currentToken != token || !TryReadIni(ini, out var lines)) return false;
                // Check the reference from the SAME snapshot as the payload;
                // another PC can replace the INI between the two reads above.
                string reference = ReadIconResourceLines(lines);
                if (string.IsNullOrEmpty(reference) || !IsOwnIcon(reference)
                    || !string.Equals(Path.GetFileName(reference.Split(',')[0].Replace('/', '\\')), name, StringComparison.OrdinalIgnoreCase))
                    return false;
                string cache = Path.Combine(CacheIconDir(), name);
                byte[] bytes = TryReadImportedFile(cache, token);
                bool repaired = bytes == null;
                if (bytes == null)
                {
                    bytes = TryReadImportedFile(ImportedIconSource(token), token);
                    if (bytes == null)
                    {
                        // Decode, hash-check and validate every ICO frame before
                        // creating either local file. Never rewrite the shared INI.
                        bytes = EmbeddedIcon.Read(lines, token);
                        StoreImportedFile(ImportedIconSource(token), bytes);
                    }
                    StoreImportedFile(cache, bytes);
                    NotifyFolder(folder);
                }
                // Valid cache: no Z85/Brotli decoding or frame decoding on watch ticks.
                // Old marks are upgraded only when the payload is absent, never
                // overwrite an unknown future version or damaged shared payload.
                try { BackfillEmbeddedIcon(folder, ini, token, lines, bytes); }
                catch (Exception ex) { TryLog(ex); }
                return repaired;
            }
        }
        catch (Exception ex) { TryLog(ex); return false; }
    }
}

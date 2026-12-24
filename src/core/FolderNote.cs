using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3.Services;

// Folder notes are stored in the local FolderMarker data directory, keyed by
// the bound folder path. desktop.ini remains only as a Windows display
// projection when InfoTip is enabled (the native column still reads it).
internal static partial class Program
{
    private const uint FCSM_INFOTIP_NOTE = 0x00000004;
    private const uint FCS_READ_NOTE = 0x00000001;
    private const uint FCS_FORCEWRITE_NOTE = 0x00000002;
    private const int InfoTipCapacity = 4096;
    private const int MaxFolderInfoTipLength = 500;
    private const string FolderNoteStateSection = "FolderMarkerNoteState";
    private const string FolderNoteStoreSection = "FolderMarkerNote";
    private const string FolderNoteStoreDirectoryName = "notes";
    private const string FolderNoteColumnSettingPrefix = "FolderNoteColumnVisible_";

    private sealed class FolderNoteRecord
    {
        internal string FolderPath;
        internal string Note;
        internal bool ShowInfoTip;
        internal bool ShowCommentColumn;
        internal bool ShowPropertyPage;
        internal bool ShowAlias;
        internal bool AppendAlias;
        internal bool OriginalAliasPresent;
        internal string OriginalAlias;
        internal string FileIdentity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformationNote
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private const uint FolderNoteFileReadAttributes = 0x00000080;
    private const uint FolderNoteFileShareRead = 0x00000001;
    private const uint FolderNoteFileShareWrite = 0x00000002;
    private const uint FolderNoteFileShareDelete = 0x00000004;
    private const uint FolderNoteOpenExisting = 3;
    private const uint FolderNoteBackupSemantics = 0x02000000;
    private static readonly IntPtr InvalidFolderNoteHandle = new IntPtr(-1);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern IntPtr CreateFolderNoteHandle(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(IntPtr handle, out ByHandleFileInformationNote information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static readonly object FolderNoteRepairLock = new object();
    private static readonly object FolderNoteWatcherLock = new object();
    private static readonly Dictionary<string, FileSystemWatcher> FolderNoteWatchers =
        new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
    private static int FolderNoteRepairQueued;

    /// <summary>
    /// The column belongs to the Explorer view containing the annotated folder,
    /// so keep this per-user preference keyed by that local view path, not in the
    /// shared folder's desktop.ini.
    /// </summary>
    internal static bool TryReadFolderNoteColumnPreference(string folder, out bool visible)
    {
        visible = false;
        try
        {
            string view = ExplorerCommentColumn.GetContainingFolder(folder);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(view.ToUpperInvariant())));
            string value = GetSetting(FolderNoteColumnSettingPrefix + hash, null);
            if (value == "1") { visible = true; return true; }
            if (value == "0") return true;
        }
        catch { }
        return false;
    }

    internal static void SaveFolderNoteColumnPreference(string folder, bool visible)
    {
        string view = ExplorerCommentColumn.GetContainingFolder(folder);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(view.ToUpperInvariant())));
        SetSetting(FolderNoteColumnSettingPrefix + hash, visible ? "1" : "0");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFOLDERCUSTOMSETTINGS_NOTE
    {
        public uint dwSize;
        public uint dwMask;
        public IntPtr pvid;
        public IntPtr pszWebViewTemplate;
        public uint cchWebViewTemplate;
        public IntPtr pszWebViewTemplateVersion;
        public IntPtr pszInfoTip;
        public uint cchInfoTip;
        public IntPtr pclsid;
        public uint dwFlags;
        public IntPtr pszIconFile;
        public uint cchIconFile;
        public int iIconIndex;
        public IntPtr pszLogo;
        public uint cchLogo;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode,
        EntryPoint = "SHGetSetFolderCustomSettings", PreserveSig = true)]
    private static extern int SHGetSetFolderInfoTip(ref SHFOLDERCUSTOMSETTINGS_NOTE settings,
        string path, uint readWrite);

    internal static bool TryReadFolderInfoTip(string folder, out string infoTip, out string error)
    {
        infoTip = string.Empty;
        error = string.Empty;
        if (!TryNormalizeNoteFolder(folder, out string fullFolder, out string iniPath, out error))
            return false;

        if (!TryReadFolderNoteStore(fullFolder, out FolderNoteRecord stored, out bool storeFound, out error))
            return false;
        if (storeFound)
        {
            infoTip = stored.Note ?? string.Empty;
            return true;
        }

        try
        {
            using (PathLock(iniPath))
            {
                if (File.Exists(iniPath + ".fm_tmp"))
                {
                    error = "这个文件夹正在恢复 desktop.ini，请稍后再打开备注窗口。";
                    return false;
                }
                if (!TrySnapshotIni(iniPath, out bool exists, out List<string> lines))
                {
                    error = "读取 desktop.ini 失败，未加载备注，避免覆盖已有内容。";
                    return false;
                }
                if (!exists) return true;

                // FolderMarker keeps the raw note in its state section so the
                // display label below never gets duplicated in the editor.
                string storedNote = ReadFolderNoteStateValue(lines, "Note");
                if (storedNote != null)
                {
                    infoTip = storedNote;
                    return true;
                }

                IntPtr buffer = Marshal.AllocHGlobal(InfoTipCapacity * sizeof(char));
                try
                {
                    Marshal.WriteInt16(buffer, 0);
                    var settings = new SHFOLDERCUSTOMSETTINGS_NOTE
                    {
                        dwSize = (uint)Marshal.SizeOf<SHFOLDERCUSTOMSETTINGS_NOTE>(),
                        dwMask = FCSM_INFOTIP_NOTE,
                        pszInfoTip = buffer,
                        cchInfoTip = InfoTipCapacity
                    };
                    int hr = SHGetSetFolderInfoTip(ref settings, fullFolder, FCS_READ_NOTE);
                    if (hr >= 0)
                    {
                        infoTip = Marshal.PtrToStringUni(buffer) ?? string.Empty;
                        if (infoTip.Length == 0)
                            infoTip = ReadFolderNoteStateValue(lines, "Note") ?? string.Empty;
                        return true;
                    }

                    // A readable INI is authoritative even on Shell versions that
                    // decline FCS_READ for a folder without an InfoTip value.
                    infoTip = ReadShellKey(lines, "InfoTip") ?? string.Empty;
                    if (infoTip.Length == 0)
                        infoTip = ReadFolderNoteStateValue(lines, "Note") ?? string.Empty;
                    return true;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        catch (Exception ex)
        {
            error = "读取文件夹备注失败：" + ex.Message;
            return false;
        }
    }

    /// <summary>读取数据目录中的全部备注，供备注管理页展示。</summary>
    internal static List<FolderNoteSummary> ReadFolderNoteSummaries()
    {
        var result = new List<FolderNoteSummary>();
        try
        {
            string storeDirectory = FolderNoteStoreDirectory();
            if (!Directory.Exists(Io(storeDirectory))) return result;

            foreach (string storePath in Directory.EnumerateFiles(Io(storeDirectory), "*.ini", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (!TryReadFolderNoteStoreFile(storePath, out FolderNoteRecord record, out _)
                        || record == null || string.IsNullOrWhiteSpace(record.FolderPath))
                        continue;

                    string folder = Path.GetFullPath(Plain(record.FolderPath));
                    bool exists = Directory.Exists(Io(folder));
                    string trimmed = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string name = Path.GetFileName(trimmed);
                    if (string.IsNullOrWhiteSpace(name)) name = folder;

                    result.Add(new FolderNoteSummary
                    {
                        FolderPath = folder,
                        FolderName = name,
                        Note = record.Note ?? string.Empty,
                        FolderExists = exists,
                        ShowInfoTip = record.ShowInfoTip,
                        ShowCommentColumn = record.ShowCommentColumn,
                        ShowPropertyPage = record.ShowPropertyPage
                    });
                }
                catch { }
            }
        }
        catch { }

        return result
            .OrderBy(x => x.FolderName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.FolderPath, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    internal static bool TryReadFolderNoteDisplayModes(string folder, bool noteExists,
        out bool showCommentColumn, out bool showInfoTip, out bool showPropertyPage,
        out string error)
    {
        showCommentColumn = noteExists;
        showInfoTip = noteExists;
        showPropertyPage = noteExists;
        error = string.Empty;
        if (!TryNormalizeNoteFolder(folder, out string fullFolder, out string iniPath, out error))
            return false;

        if (!TryReadFolderNoteStore(fullFolder, out FolderNoteRecord stored, out bool storeFound, out error))
            return false;
        if (storeFound)
        {
            showCommentColumn = stored.ShowCommentColumn;
            showInfoTip = stored.ShowInfoTip;
            showPropertyPage = stored.ShowPropertyPage;
            return true;
        }

        try
        {
            using (PathLock(iniPath))
            {
                if (File.Exists(iniPath + ".fm_tmp"))
                {
                    error = "这个文件夹正在恢复 desktop.ini，请稍后重试。";
                    return false;
                }
                if (!TrySnapshotIni(iniPath, out bool exists, out List<string> lines))
                {
                    error = "读取 desktop.ini 失败，无法加载显示选项。";
                    return false;
                }
                if (!exists)
                {
                    showCommentColumn = false;
                    showInfoTip = false;
                    return true;
                }

                if (TryReadFolderNoteDisplayFlags(lines, out bool column, out bool tip,
                    out bool propertyPage))
                {
                    showCommentColumn = column;
                    showInfoTip = tip;
                    showPropertyPage = propertyPage;
                }
                return true;
            }
        }
        catch (Exception ex)
        {
            error = "读取备注显示选项失败：" + ex.Message;
            return false;
        }
    }

    internal static bool TrySaveFolderInfoTip(string folder, string infoTip, out string error)
    {
        bool enabled = !string.IsNullOrWhiteSpace(infoTip);
        return TrySaveFolderNoteDisplayModes(folder, infoTip, enabled, enabled, enabled, out error);
    }

    internal static bool TrySaveFolderNoteDisplayModes(string folder, string note,
        bool showCommentColumn, bool showInfoTip, bool showPropertyPage, out string error)
    {
        error = string.Empty;
        if (!TryNormalizeNoteFolder(folder, out string fullFolder, out string iniPath, out error))
            return false;

        // Windows exposes a folder's Comment property from the same native
        // folder-note value currently used by InfoTip. The InfoTip is therefore
        // the master switch: the comment column cannot remain enabled alone.
        showCommentColumn = showInfoTip && showCommentColumn;
        string noteValue = NormalizeFolderInfoTip(note);
        string value = showInfoTip ? noteValue : string.Empty;
        if (noteValue.Length > MaxFolderInfoTipLength)
        {
            error = $"备注最多 {MaxFolderInfoTipLength} 个字符。";
            return false;
        }
        string backupPath = iniPath + ".fm_tmp";
        bool hadIni = false;
        bool backupCreated = false;
        FileAttributes? iniAttributes = null;
        FolderState folderBefore = new FolderState();

        try
        {
            using (PathLock(iniPath))
            {
                if (File.Exists(backupPath))
                {
                    error = "这个文件夹正在恢复 desktop.ini，请稍后重试。";
                    return false;
                }
                if (!TrySnapshotIni(iniPath, out hadIni, out List<string> snapshot))
                {
                    error = "读取 desktop.ini 失败，没有保存任何更改。";
                    return false;
                }

                // Saving an empty value to a folder that has no app note is a no-op.
                // A non-empty note still needs to be persisted in FolderMarkerNoteState
                // when InfoTip is disabled, so it can be restored later.
                bool hasNoteState = TryReadFolderNoteOriginalAttributes(snapshot, out FileAttributes noteOriginalAttributes);
                if (!TryReadFolderNoteStore(fullFolder, out FolderNoteRecord storedRecord,
                    out bool storeFound, out string storeReadError))
                {
                    error = storeReadError;
                    return false;
                }

                bool legacyAliasEnabled = ParseBoolean(
                    ReadFolderNoteStateValue(snapshot, "ShowAlias"), false);
                string legacyOriginalAliasValue = ReadFolderNoteStateValue(
                    snapshot, "OriginalLocalizedResourceName");
                bool legacyOriginalAliasPresent = ParseBoolean(
                    ReadFolderNoteStateValue(snapshot, "OriginalLocalizedResourceNamePresent"),
                    legacyOriginalAliasValue != null);
                bool previousAliasEnabled = storeFound
                    ? storedRecord.ShowAlias
                    : legacyAliasEnabled;
                if (!previousAliasEnabled && storeFound
                    && HasLegacyFolderAliasStoreFields(FolderNoteStorePath(fullFolder)))
                    previousAliasEnabled = true;
                bool originalAliasPresent = storeFound
                    ? storedRecord.OriginalAliasPresent
                    : legacyOriginalAliasPresent;
                string originalAlias = storeFound
                    ? storedRecord.OriginalAlias ?? string.Empty
                    : legacyOriginalAliasValue ?? string.Empty;

                // Reuse an already verified InfoTip when only display flags or
                // legacy alias cleanup are changing. The alias feature is no
                // longer exposed, but old records must be restored safely.
                bool reuseExistingInfoTip = storeFound
                    && string.Equals(storedRecord.Note ?? string.Empty, noteValue,
                        StringComparison.Ordinal)
                    && storedRecord.ShowInfoTip == showInfoTip
                    && string.Equals(ReadShellKey(snapshot, "InfoTip") ?? string.Empty,
                        showInfoTip ? noteValue : string.Empty, StringComparison.Ordinal);

                if (noteValue.Length == 0 && ReadShellKey(snapshot, "InfoTip") == null
                    && !hasNoteState && !storeFound && !previousAliasEnabled)
                    return true;

                iniAttributes = CaptureIniAttributes(iniPath);
                folderBefore = FolderState.Capture(Io(fullFolder));
                if (!folderBefore.Valid)
                {
                    error = "无法读取文件夹属性，未保存备注。";
                    return false;
                }

                if (hadIni)
                {
                    File.Copy(iniPath, backupPath, overwrite: false);
                    backupCreated = true;
                }

                try
                {
                    List<string> merged;
                    if (reuseExistingInfoTip)
                    {
                        merged = new List<string>(snapshot);
                    }
                    else
                    {
                        IntPtr text = Marshal.StringToHGlobalUni(value);
                        int hr;
                        try
                        {
                            var settings = new SHFOLDERCUSTOMSETTINGS_NOTE
                            {
                                dwSize = (uint)Marshal.SizeOf<SHFOLDERCUSTOMSETTINGS_NOTE>(),
                                dwMask = FCSM_INFOTIP_NOTE,
                                pszInfoTip = text,
                                cchInfoTip = 0
                            };
                            hr = SHGetSetFolderInfoTip(ref settings, fullFolder, FCS_FORCEWRITE_NOTE);
                        }
                        finally { Marshal.FreeHGlobal(text); }

                        if (hr < 0)
                            Marshal.ThrowExceptionForHR(hr);
                        merged = SetFolderInfoTipLines(snapshot, value);
                    }
                    if (previousAliasEnabled)
                    {
                        merged = SetFolderLocalizedResourceNameLines(merged,
                            originalAliasPresent ? originalAlias : string.Empty);
                    }

                    if (noteValue.Length > 0)
                    {
                        FileAttributes baselineAttributes = folderBefore.Attributes;
                        if (hasNoteState)
                        {
                            baselineAttributes = noteOriginalAttributes;
                        }
                        else if (HasMarkerIconLines(snapshot))
                        {
                            FolderState markedState = ParseState(snapshot);
                            if (markedState.Valid) baselineAttributes = markedState.Attributes;
                        }
                        merged = SetFolderNoteState(merged, baselineAttributes, noteValue,
                            showCommentColumn, showInfoTip, showPropertyPage);
                    }
                    else
                    {
                        merged = StripSection(merged, FolderNoteStateSection);
                    }

                    bool hasContent = merged.Any(line => !string.IsNullOrWhiteSpace(line));
                    if (!hasContent)
                    {
                        if (File.Exists(iniPath))
                        {
                            File.SetAttributes(iniPath, FileAttributes.Normal);
                            File.Delete(iniPath);
                        }
                    }
                    else if (!WriteIniLocked(iniPath, merged))
                    {
                        throw new IOException("无法安全写入 desktop.ini。");
                    }

                    if (File.Exists(iniPath))
                    {
                        File.SetAttributes(iniPath,
                            iniAttributes ?? (FileAttributes.Hidden | FileAttributes.System));
                    }

                    if (File.Exists(iniPath))
                    {
                        if (!TryReadIni(iniPath, out List<string> verified))
                            throw new IOException("保存后无法校验 desktop.ini。");
                        string actual = ReadShellKey(verified, "InfoTip") ?? string.Empty;
                        if (!string.Equals(actual, value, StringComparison.Ordinal))
                            throw new IOException("Windows 没有写入预期的 InfoTip 内容。");

                        if (previousAliasEnabled)
                        {
                            string expectedAlias = originalAliasPresent ? originalAlias : string.Empty;
                            string actualAlias = ReadShellKey(verified, "LocalizedResourceName")
                                ?? string.Empty;
                            if (!string.Equals(actualAlias, expectedAlias, StringComparison.Ordinal))
                                throw new IOException("Windows 没有清理旧的文件夹副名称。");
                        }
                    }
                    else if (value.Length > 0)
                    {
                        throw new IOException("保存后 desktop.ini 不存在。");
                    }

                    if (value.Length > 0)
                    {
                        // Shell recognizes desktop.ini customizations after the
                        // folder gets the same system attribute used by InfoTip.
                        KeepInvisible(Io(fullFolder), folderBefore, clearing: false);
                        RestoreFolderNoteTimestamps(Io(fullFolder), folderBefore);
                    }
                    else
                    {
                        List<string> remaining = new List<string>();
                        if (File.Exists(iniPath) && TryReadIni(iniPath, out List<string> current))
                            remaining = current;

                        bool keepShellCustomization = HasMarkerIconLines(remaining)
                            || HasOtherShellClassInfoKeys(remaining);
                        if (keepShellCustomization)
                        {
                            RestoreFolderNoteTimestamps(Io(fullFolder), folderBefore);
                        }
                        else
                        {
                            FolderState restore = folderBefore;
                            if (hasNoteState) restore.Attributes = noteOriginalAttributes;
                            KeepInvisible(Io(fullFolder), restore, clearing: true);
                        }
                    }

                    if (noteValue.Length > 0)
                    {
                        TryGetFolderFileIdentity(fullFolder, out string fileIdentity);
                        var record = new FolderNoteRecord
                        {
                            FolderPath = fullFolder,
                            Note = noteValue,
                            ShowInfoTip = showInfoTip,
                            ShowCommentColumn = showCommentColumn,
                            ShowPropertyPage = showPropertyPage,
                            FileIdentity = fileIdentity ?? string.Empty
                        };
                        if (!TryWriteFolderNoteStore(record, out string storeError))
                            throw new IOException(storeError);
                    }
                    else if (!TryDeleteFolderNoteStore(fullFolder, out string deleteStoreError))
                    {
                        throw new IOException(deleteStoreError);
                    }

                    if (backupCreated)
                    {
                        File.Delete(backupPath);
                        backupCreated = false;
                    }
                    NotifyFolder(fullFolder, waitForShell: false);
                    return true;
                }
                catch (Exception ex)
                {
                    error = "保存文件夹备注失败：" + ex.Message;
                    RestoreFolderInfoTipSnapshot(iniPath, backupPath, hadIni, backupCreated,
                        iniAttributes, Io(fullFolder), folderBefore);
                    backupCreated = false;
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            error = "保存文件夹备注失败：" + ex.Message;
            if (folderBefore.Valid)
                RestoreFolderInfoTipSnapshot(iniPath, backupPath, hadIni, backupCreated,
                    iniAttributes, Io(fullFolder), folderBefore);
            return false;
        }
    }    private static string FolderNoteStoreDirectory()
    {
        return Path.Combine(DataDirPath(), FolderNoteStoreDirectoryName);
    }

    private static string FolderNotePathHash(string fullFolder)
    {
        ulong hash = 14695981039346656037UL;
        string key = (fullFolder ?? string.Empty).ToLowerInvariant();
        unchecked
        {
            foreach (char ch in key)
            {
                hash ^= ch;
                hash *= 1099511628211UL;
            }
        }
        return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string FolderNoteStorePath(string fullFolder)
    {
        return Path.Combine(FolderNoteStoreDirectory(), FolderNotePathHash(fullFolder) + ".ini");
    }

    private static string ReadFolderNoteStoreValue(List<string> source, string wantedKey)
    {
        bool inSection = false;
        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inSection = trimmed.Equals("[" + FolderNoteStoreSection + "]",
                    StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed.Substring(0, equals).Trim();
            if (key.Equals(wantedKey, StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(equals + 1).Trim();
        }
        return null;
    }

    private static bool TryReadFolderNoteStoreFile(string storePath,
        out FolderNoteRecord record, out string error)
    {
        record = null;
        error = string.Empty;
        try
        {
            string[] raw = File.ReadAllLines(Io(storePath), Encoding.Unicode);
            List<string> lines = new List<string>(raw);
            string storedPath = ReadFolderNoteStoreValue(lines, "Path");
            string note = ReadFolderNoteStoreValue(lines, "Note");
            if (string.IsNullOrWhiteSpace(storedPath) || string.IsNullOrWhiteSpace(note))
                return false;

            bool showInfoTip = ParseBoolean(ReadFolderNoteStoreValue(lines, "ShowInfoTip"), true);
            bool showCommentColumn = ParseBoolean(ReadFolderNoteStoreValue(lines, "ShowCommentColumn"), false);
            bool showPropertyPage = ParseBoolean(ReadFolderNoteStoreValue(lines, "ShowPropertyPage"), showInfoTip);
            bool showAlias = ParseBoolean(ReadFolderNoteStoreValue(lines, "ShowAlias"), false);
            string aliasMode = ReadFolderNoteStoreValue(lines, "AliasMode");
            bool appendAlias = string.Equals(aliasMode, "append", StringComparison.OrdinalIgnoreCase)
                || ParseBoolean(ReadFolderNoteStoreValue(lines, "AppendAlias"), false);
            string originalAlias = ReadFolderNoteStoreValue(lines, "OriginalLocalizedResourceName") ?? string.Empty;
            bool originalAliasPresent = ParseBoolean(
                ReadFolderNoteStoreValue(lines, "OriginalLocalizedResourceNamePresent"),
                ReadFolderNoteStoreValue(lines, "OriginalLocalizedResourceName") != null);

            record = new FolderNoteRecord
            {
                FolderPath = storedPath,
                Note = note,
                ShowInfoTip = showInfoTip,
                ShowCommentColumn = showInfoTip && showCommentColumn,
                ShowPropertyPage = showPropertyPage,
                ShowAlias = showAlias,
                AppendAlias = appendAlias,
                OriginalAliasPresent = originalAliasPresent,
                OriginalAlias = originalAlias,
                FileIdentity = ReadFolderNoteStoreValue(lines, "FileId") ?? string.Empty
            };
            return true;
        }
        catch (Exception ex)
        {
            error = "读取文件夹备注数据失败：" + ex.Message;
            return false;
        }
    }

    private static bool TryReadFolderNoteStore(string fullFolder, out FolderNoteRecord record,
        out bool found, out string error)
    {
        record = null;
        found = false;
        error = string.Empty;
        string storePath = FolderNoteStorePath(fullFolder);
        try
        {
            // The path hash changes when Explorer renames the directory. Recover
            // the record by the stable Windows directory ID before giving up.
            if (!File.Exists(Io(storePath)))
                TryRecoverFolderNoteStore(fullFolder);
            if (!File.Exists(Io(storePath))) return true;

            using (PathLock(storePath))
            {
                if (!File.Exists(Io(storePath))) return true;
                if (!TryReadFolderNoteStoreFile(storePath, out FolderNoteRecord loaded,
                    out string readError))
                {
                    if (readError.Length > 0) error = readError;
                    return true;
                }
                if (!SamePath(loaded.FolderPath, fullFolder)) return true;
                if (!string.IsNullOrEmpty(loaded.FileIdentity)
                    && TryGetFolderFileIdentity(fullFolder, out string currentIdentity)
                    && !string.Equals(loaded.FileIdentity, currentIdentity,
                        StringComparison.OrdinalIgnoreCase))
                    return true;
                loaded.FolderPath = fullFolder;
                record = loaded;
                found = true;
                return true;
            }
        }
        catch (Exception ex)
        {
            error = "读取文件夹备注数据失败：" + ex.Message;
            return false;
        }
    }

    private static bool TryWriteFolderNoteStore(FolderNoteRecord record, out string error)
    {
        error = string.Empty;
        string storePath = FolderNoteStorePath(record.FolderPath);
        try
        {
            Directory.CreateDirectory(Io(FolderNoteStoreDirectory()));
            using (PathLock(storePath))
            {
                string tempPath = storePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    List<string> lines = new List<string>
                    {
                        "[" + FolderNoteStoreSection + "]",
                        "Path=" + record.FolderPath,
                        "Note=" + (record.Note ?? string.Empty),
                        "ShowInfoTip=" + (record.ShowInfoTip ? "1" : "0"),
                        "ShowCommentColumn=" + (record.ShowCommentColumn ? "1" : "0"),
                        "ShowPropertyPage=" + (record.ShowPropertyPage ? "1" : "0"),
                        "FileId=" + (record.FileIdentity ?? string.Empty)
                    };
                    File.WriteAllLines(Io(tempPath), lines, Encoding.Unicode);
                    File.Move(Io(tempPath), Io(storePath), overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(Io(tempPath))) File.Delete(Io(tempPath)); } catch { }
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = "保存文件夹备注数据失败：" + ex.Message;
            return false;
        }
    }

    private static bool TryGetFolderFileIdentity(string folder, out string identity)
    {
        identity = string.Empty;
        IntPtr handle = InvalidFolderNoteHandle;
        try
        {
            string path = Io(Plain(folder ?? string.Empty));
            handle = CreateFolderNoteHandle(path, FolderNoteFileReadAttributes,
                FolderNoteFileShareRead | FolderNoteFileShareWrite | FolderNoteFileShareDelete,
                IntPtr.Zero, FolderNoteOpenExisting, FolderNoteBackupSemantics, IntPtr.Zero);
            if (handle == InvalidFolderNoteHandle) return false;
            if (!GetFileInformationByHandle(handle, out ByHandleFileInformationNote info))
                return false;
            identity = info.VolumeSerialNumber.ToString("x8", System.Globalization.CultureInfo.InvariantCulture)
                + ":" + info.FileIndexHigh.ToString("x8", System.Globalization.CultureInfo.InvariantCulture)
                + info.FileIndexLow.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch { return false; }
        finally
        {
            if (handle != InvalidFolderNoteHandle)
            {
                try { CloseHandle(handle); } catch { }
            }
        }
    }

    private static bool TryRecoverFolderNoteStore(string fullFolder)
    {
        if (!TryGetFolderFileIdentity(fullFolder, out string targetIdentity)
            || targetIdentity.Length == 0)
            return false;

        string targetStorePath = FolderNoteStorePath(fullFolder);
        if (File.Exists(Io(targetStorePath))) return true;
        string storeDirectory = FolderNoteStoreDirectory();
        if (!Directory.Exists(Io(storeDirectory))) return false;

        try
        {
            foreach (string candidatePath in Directory.EnumerateFiles(Io(storeDirectory), "*.ini",
                SearchOption.TopDirectoryOnly))
            {
                if (SamePath(candidatePath, targetStorePath)) continue;
                FolderNoteRecord candidate;
                try
                {
                    using (PathLock(candidatePath))
                    {
                        if (!File.Exists(Io(candidatePath))
                            || !TryReadFolderNoteStoreFile(candidatePath, out candidate, out _))
                            continue;
                    }
                }
                catch { continue; }

                if (!string.Equals(candidate.FileIdentity, targetIdentity,
                    StringComparison.OrdinalIgnoreCase)) continue;
                if (SamePath(candidate.FolderPath, fullFolder)) continue;

                if (HasLegacyFolderAliasStoreFields(candidatePath)
                    && !candidate.ShowAlias && !candidate.OriginalAliasPresent)
                    candidate.ShowAlias = true;

                candidate.FolderPath = fullFolder;
                candidate.FileIdentity = targetIdentity;
                TryRestoreFolderNoteProjection(fullFolder, candidate);
                ClearLegacyFolderAliasState(candidate);
                if (!TryWriteFolderNoteStore(candidate, out _)) return false;
                try
                {
                    using (PathLock(candidatePath))
                    {
                        if (File.Exists(Io(candidatePath))) File.Delete(Io(candidatePath));
                    }
                }
                catch { }
                return true;
            }
        }
        catch { }
        return false;
    }

    private static string FindFolderByFileIdentity(string oldFolder, string identity)
    {
        if (string.IsNullOrWhiteSpace(identity)) return string.Empty;
        try
        {
            string parent = Path.GetDirectoryName(Plain(oldFolder));
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(Io(parent)))
                return string.Empty;
            foreach (string candidate in Directory.EnumerateDirectories(Io(parent), "*",
                SearchOption.TopDirectoryOnly))
            {
                string plainCandidate = Plain(candidate);
                if (TryGetFolderFileIdentity(plainCandidate, out string currentIdentity)
                    && string.Equals(currentIdentity, identity, StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(plainCandidate);
            }
        }
        catch { }
        return string.Empty;
    }

    private static bool TryMigrateFolderNoteStore(string oldStorePath, FolderNoteRecord record,
        string newFolder, string identity)
    {
        if (record == null || string.IsNullOrWhiteSpace(newFolder)) return false;
        string targetStorePath = FolderNoteStorePath(newFolder);
        if (SamePath(oldStorePath, targetStorePath)) return false;
        record.FolderPath = newFolder;
        record.FileIdentity = identity ?? string.Empty;
        TryRestoreFolderNoteProjection(newFolder, record);
        ClearLegacyFolderAliasState(record);
        if (!TryWriteFolderNoteStore(record, out _)) return false;
        try
        {
            using (PathLock(oldStorePath))
            {
                if (File.Exists(Io(oldStorePath))) File.Delete(Io(oldStorePath));
            }
        }
        catch { }
        return true;
    }

    private static bool FolderNoteProjectionNeedsRepair(string folder, FolderNoteRecord record)
    {
        if (record == null) return false;
        string iniPath = Path.Combine(Io(folder), "desktop.ini");
        if (!File.Exists(iniPath))
            return record.ShowInfoTip || record.ShowAlias || record.OriginalAliasPresent;
        if (!TryReadIni(iniPath, out List<string> lines)) return false;

        string expectedInfoTip = record.ShowInfoTip ? (record.Note ?? string.Empty) : string.Empty;
        string actualInfoTip = ReadShellKey(lines, "InfoTip") ?? string.Empty;
        if (!string.Equals(actualInfoTip, expectedInfoTip, StringComparison.Ordinal))
            return true;
        if (ReadFolderNoteStateValue(lines, "ShowAlias") != null
            || ReadFolderNoteStateValue(lines, "AliasMode") != null
            || ReadFolderNoteStateValue(lines, "AppendAlias") != null
            || ReadFolderNoteStateValue(lines, "OriginalLocalizedResourceNamePresent") != null
            || ReadFolderNoteStateValue(lines, "OriginalLocalizedResourceName") != null)
            return true;
        if (!record.ShowAlias && !record.OriginalAliasPresent) return false;
        string expectedAlias = record.OriginalAliasPresent ? record.OriginalAlias ?? string.Empty : string.Empty;
        string actualAlias = ReadShellKey(lines, "LocalizedResourceName") ?? string.Empty;
        return !string.Equals(actualAlias, expectedAlias, StringComparison.Ordinal);
    }

    private static bool TryRestoreFolderNoteProjection(string folder, FolderNoteRecord record)
    {
        if (!FolderNoteProjectionNeedsRepair(folder, record)) return true;
        return TrySaveFolderNoteDisplayModes(folder, record.Note ?? string.Empty,
            record.ShowCommentColumn, record.ShowInfoTip, record.ShowPropertyPage,
            out _);
    }

    private static void ClearLegacyFolderAliasState(FolderNoteRecord record)
    {
        if (record == null) return;
        record.ShowAlias = false;
        record.AppendAlias = false;
        record.OriginalAliasPresent = false;
        record.OriginalAlias = string.Empty;
    }

    private static bool HasLegacyFolderAliasStoreFields(string storePath)
    {
        try
        {
            if (!File.Exists(Io(storePath))) return false;
            List<string> lines = new List<string>(File.ReadAllLines(Io(storePath), Encoding.Unicode));
            return ReadFolderNoteStoreValue(lines, "ShowAlias") != null
                || ReadFolderNoteStoreValue(lines, "AliasMode") != null
                || ReadFolderNoteStoreValue(lines, "AppendAlias") != null
                || ReadFolderNoteStoreValue(lines, "OriginalLocalizedResourceNamePresent") != null
                || ReadFolderNoteStoreValue(lines, "OriginalLocalizedResourceName") != null;
        }
        catch { return false; }
    }
    /// <summary>
    /// Reconciles local note records after Explorer renames a folder or rewrites
    /// desktop.ini. The path hash remains the fast lookup, while FileId follows
    /// the same directory through a rename.
    /// </summary>
    internal static void ReconcileFolderNotes()
    {
        lock (FolderNoteRepairLock)
        {
            var watchFolders = new List<string>();
            try
            {
                string storeDirectory = FolderNoteStoreDirectory();
                if (!Directory.Exists(Io(storeDirectory)))
                {
                    EnsureFolderNoteWatchers(Array.Empty<string>());
                    return;
                }
                foreach (string storePath in Directory.EnumerateFiles(Io(storeDirectory), "*.ini",
                    SearchOption.TopDirectoryOnly))
                {
                    if (!TryReadFolderNoteStoreFile(storePath, out FolderNoteRecord record, out _))
                        continue;
                    bool legacyAliasState = HasLegacyFolderAliasStoreFields(storePath)
                        || record.ShowAlias || record.AppendAlias
                        || record.OriginalAliasPresent || !string.IsNullOrEmpty(record.OriginalAlias);
                    if (legacyAliasState && !record.ShowAlias && !record.OriginalAliasPresent)
                        record.ShowAlias = true;
                    string folder = Path.GetFullPath(Plain(record.FolderPath));
                    if (Directory.Exists(Io(folder)))
                    {
                        if (TryGetFolderFileIdentity(folder, out string currentIdentity))
                        {
                            if (string.IsNullOrEmpty(record.FileIdentity))
                            {
                                record.FileIdentity = currentIdentity;
                                TryWriteFolderNoteStore(record, out _);
                            }
                            else if (!string.Equals(record.FileIdentity, currentIdentity,
                                StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                        }
                        TryRestoreFolderNoteProjection(folder, record);
                        if (legacyAliasState)
                        {
                            ClearLegacyFolderAliasState(record);
                            TryWriteFolderNoteStore(record, out _);
                        }
                        watchFolders.Add(folder);
                        continue;
                    }

                    if (!string.IsNullOrEmpty(record.FileIdentity))
                    {
                        string moved = FindFolderByFileIdentity(folder, record.FileIdentity);
                        if (moved.Length > 0
                            && TryMigrateFolderNoteStore(storePath, record, moved, record.FileIdentity))
                        {
                            watchFolders.Add(moved);
                            continue;
                        }
                    }
                    watchFolders.Add(folder);
                }
            }
            catch { }
            EnsureFolderNoteWatchers(watchFolders);
        }
    }

    private static void EnsureFolderNoteWatchers(IEnumerable<string> folders)
    {
        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in folders ?? Array.Empty<string>())
        {
            try
            {
                string parent = Path.GetDirectoryName(Plain(folder));
                if (string.IsNullOrWhiteSpace(parent) || IsNetworkPath(parent)) continue;
                if (Directory.Exists(Io(parent)))
                    parents.Add(Path.GetFullPath(Plain(parent)));
            }
            catch { }
        }

        lock (FolderNoteWatcherLock)
        {
            var stale = new List<string>();
            foreach (var pair in FolderNoteWatchers)
                if (!parents.Contains(pair.Key)) stale.Add(pair.Key);
            foreach (string parent in stale)
            {
                try { FolderNoteWatchers[parent].Dispose(); } catch { }
                FolderNoteWatchers.Remove(parent);
            }

            foreach (string parent in parents)
            {
                if (FolderNoteWatchers.ContainsKey(parent)) continue;
                try
                {
                    var watcher = new FileSystemWatcher(Io(parent), "*")
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.DirectoryName,
                        InternalBufferSize = 16 * 1024,
                        EnableRaisingEvents = true
                    };
                    watcher.Created += FolderNoteWatcherChanged;
                    watcher.Deleted += FolderNoteWatcherChanged;
                    watcher.Renamed += FolderNoteWatcherRenamed;
                    watcher.Error += FolderNoteWatcherError;
                    FolderNoteWatchers[parent] = watcher;
                }
                catch { }
            }
        }
    }

    private static void FolderNoteWatcherChanged(object sender, FileSystemEventArgs e)
        => QueueFolderNoteRepair();

    private static void FolderNoteWatcherRenamed(object sender, RenamedEventArgs e)
        => QueueFolderNoteRepair();

    private static void FolderNoteWatcherError(object sender, ErrorEventArgs e)
        => QueueFolderNoteRepair();

    private static void QueueFolderNoteRepair()
    {
        if (Interlocked.Exchange(ref FolderNoteRepairQueued, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { ReconcileFolderNotes(); }
            finally { Volatile.Write(ref FolderNoteRepairQueued, 0); }
        });
    }

    /// <summary>删除备注及其显示投影；文件夹已不存在时只清理本地记录。</summary>
    internal static bool TryRemoveFolderNote(string folder, out string error)
    {
        error = string.Empty;
        try
        {
            string fullFolder = Path.GetFullPath(Plain(folder ?? string.Empty));
            if (Directory.Exists(Io(fullFolder)))
                return TrySaveFolderNoteDisplayModes(fullFolder, string.Empty, false, false, false, out error);

            return TryDeleteFolderNoteStore(fullFolder, out error);
        }
        catch (Exception ex)
        {
            error = "清除文件夹备注失败：" + ex.Message;
            return false;
        }
    }

    private static bool TryDeleteFolderNoteStore(string fullFolder, out string error)
    {
        error = string.Empty;
        string storePath = FolderNoteStorePath(fullFolder);
        try
        {
            using (PathLock(storePath))
            {
                if (File.Exists(Io(storePath))) File.Delete(Io(storePath));
            }
            return true;
        }
        catch (Exception ex)
        {
            error = "清除文件夹备注数据失败：" + ex.Message;
            return false;
        }
    }

    private static bool ParseBoolean(string value, bool fallback)
    {
        if (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (value == "0" || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) return false;
        return fallback;
    }

    private static string NormalizeFolderInfoTip(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Replace('\0', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static bool TryNormalizeNoteFolder(string folder, out string fullFolder, out string iniPath, out string error)
    {
        fullFolder = string.Empty;
        iniPath = string.Empty;
        error = string.Empty;
        try
        {
            fullFolder = Path.GetFullPath(Plain(folder ?? string.Empty));
            if (fullFolder.Length > 3)
                fullFolder = fullFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullFolder.Length >= 260)
            {
                error = "Windows 文件夹 InfoTip 接口暂不支持超过 MAX_PATH 的路径。";
                return false;
            }
            if (!Directory.Exists(Io(fullFolder)))
            {
                error = "目标文件夹不存在或不可访问。";
                return false;
            }
            iniPath = Path.Combine(Io(fullFolder), "desktop.ini");
            return true;
        }
        catch (Exception ex)
        {
            error = "无效的文件夹路径：" + ex.Message;
            return false;
        }
    }

    private static List<string> SetFolderInfoTipLines(List<string> source, string value)
    {
        var result = new List<string>(source.Count + 2);
        bool inShellClassInfo = false;
        bool inserted = false;
        bool foundSection = false;

        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inShellClassInfo = trimmed.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                result.Add(line);
                if (inShellClassInfo)
                {
                    foundSection = true;
                    if (value.Length > 0 && !inserted)
                    {
                        result.Add("InfoTip=" + value);
                        inserted = true;
                    }
                }
                continue;
            }

            if (inShellClassInfo && trimmed.StartsWith("InfoTip=", StringComparison.OrdinalIgnoreCase))
                continue;
            result.Add(line);
        }

        if (value.Length > 0 && !inserted)
        {
            while (result.Count > 0 && string.IsNullOrWhiteSpace(result[result.Count - 1]))
                result.RemoveAt(result.Count - 1);
            if (result.Count > 0) result.Add(string.Empty);
            result.Add("[.ShellClassInfo]");
            result.Add("InfoTip=" + value);
        }

        return foundSection && value.Length == 0
            ? DropEmptySection(result, ".ShellClassInfo")
            : result;
    }

    private static List<string> SetFolderLocalizedResourceNameLines(List<string> source, string value)
    {
        var result = new List<string>(source.Count + 2);
        bool inShellClassInfo = false;
        bool inserted = false;
        bool foundSection = false;

        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inShellClassInfo = trimmed.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                result.Add(line);
                if (inShellClassInfo)
                {
                    foundSection = true;
                    if (value.Length > 0 && !inserted)
                    {
                        result.Add("LocalizedResourceName=" + value);
                        inserted = true;
                    }
                }
                continue;
            }

            if (inShellClassInfo
                && trimmed.StartsWith("LocalizedResourceName=", StringComparison.OrdinalIgnoreCase))
                continue;
            result.Add(line);
        }

        if (value.Length > 0 && !inserted)
        {
            while (result.Count > 0 && string.IsNullOrWhiteSpace(result[result.Count - 1]))
                result.RemoveAt(result.Count - 1);
            if (result.Count > 0) result.Add(string.Empty);
            result.Add("[.ShellClassInfo]");
            result.Add("LocalizedResourceName=" + value);
        }

        return foundSection && value.Length == 0
            ? DropEmptySection(result, ".ShellClassInfo")
            : result;
    }
    private static List<string> SetFolderNoteState(List<string> source, FileAttributes attributes,
        string note, bool showCommentColumn, bool showInfoTip, bool showPropertyPage)
    {
        List<string> result = StripSection(source, FolderNoteStateSection);
        while (result.Count > 0 && string.IsNullOrWhiteSpace(result[result.Count - 1]))
            result.RemoveAt(result.Count - 1);
        if (result.Count > 0) result.Add(string.Empty);
        result.Add("[" + FolderNoteStateSection + "]");
        result.Add("OriginalAttributes=" + ((int)attributes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        result.Add("Note=" + note);
        result.Add("ShowCommentColumn=" + (showCommentColumn ? "1" : "0"));
        result.Add("ShowInfoTip=" + (showInfoTip ? "1" : "0"));
        result.Add("ShowPropertyPage=" + (showPropertyPage ? "1" : "0"));
        return result;
    }

    private static string ReadFolderNoteStateValue(List<string> source, string wantedKey)
    {
        bool inSection = false;
        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inSection = trimmed.Equals("[" + FolderNoteStateSection + "]",
                    StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed.Substring(0, equals).Trim();
            if (key.Equals(wantedKey, StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(equals + 1).Trim();
        }
        return null;
    }

    private static bool TryReadFolderNoteDisplayFlags(List<string> source,
        out bool showCommentColumn, out bool showInfoTip, out bool showPropertyPage)
    {
        showCommentColumn = false;
        showInfoTip = false;
        showPropertyPage = false;
        bool foundColumn = false;
        bool foundInfoTip = false;
        bool foundPropertyPage = false;
        bool inSection = false;
        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inSection = trimmed.Equals("[" + FolderNoteStateSection + "]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed.Substring(0, equals).Trim();
            string value = trimmed.Substring(equals + 1).Trim();
            bool parsed = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
            bool falseValue = value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase);
            if (key.Equals("ShowCommentColumn", StringComparison.OrdinalIgnoreCase) && (parsed || falseValue))
            {
                showCommentColumn = parsed;
                foundColumn = true;
            }
            else if (key.Equals("ShowInfoTip", StringComparison.OrdinalIgnoreCase) && (parsed || falseValue))
            {
                showInfoTip = parsed;
                foundInfoTip = true;
            }
            else if (key.Equals("ShowPropertyPage", StringComparison.OrdinalIgnoreCase) && (parsed || falseValue))
            {
                showPropertyPage = parsed;
                foundPropertyPage = true;
            }
        }
        if (!foundPropertyPage)
            showPropertyPage = showInfoTip;
        return foundColumn && foundInfoTip;
    }

    private static bool TryReadFolderNoteOriginalAttributes(List<string> source, out FileAttributes attributes)
    {
        attributes = FileAttributes.Normal;
        bool inSection = false;
        foreach (string line in source)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inSection = trimmed.Equals("[" + FolderNoteStateSection + "]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            int equals = trimmed.IndexOf('=');
            if (equals <= 0 || !trimmed.Substring(0, equals).Trim()
                    .Equals("OriginalAttributes", StringComparison.OrdinalIgnoreCase)) continue;
            if (int.TryParse(trimmed.Substring(equals + 1).Trim(),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int parsed))
            {
                attributes = (FileAttributes)parsed;
                return true;
            }
            return false;
        }
        return false;
    }

    private static bool HasOtherShellClassInfoKeys(List<string> lines)
    {
        bool inShellClassInfo = false;
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                inShellClassInfo = trimmed.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (inShellClassInfo && trimmed.Length > 0
                && !trimmed.StartsWith(";", StringComparison.Ordinal)
                && !trimmed.StartsWith("#", StringComparison.Ordinal)
                && !trimmed.StartsWith("InfoTip=", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void RestoreFolderNoteTimestamps(string folder, FolderState before)
    {
        if (!before.Valid) return;
        try { Directory.SetLastAccessTimeUtc(folder, before.AccessUtc); } catch { }
        try { Directory.SetLastWriteTimeUtc(folder, before.WriteUtc); } catch { }
    }
    private static void RestoreFolderInfoTipSnapshot(string iniPath, string backupPath, bool hadIni,
        bool backupCreated, FileAttributes? iniAttributes, string folder, FolderState folderBefore)
    {
        try
        {
            if (hadIni && backupCreated && File.Exists(backupPath))
            {
                if (File.Exists(iniPath))
                {
                    try { File.SetAttributes(iniPath, FileAttributes.Normal); } catch { }
                }
                File.Move(backupPath, iniPath, overwrite: true);
                if (iniAttributes.HasValue) File.SetAttributes(iniPath, iniAttributes.Value);
            }
            else if (!hadIni && File.Exists(iniPath))
            {
                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
            }
        }
        catch (Exception ex) { TryLog(ex); }
        try { KeepInvisible(folder, folderBefore, clearing: true); }
        catch (Exception ex) { TryLog(ex); }
    }
}

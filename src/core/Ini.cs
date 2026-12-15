using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// desktop.ini 的数据层：标记键增删、[FolderMarkerState] 存取、图标资源读写、复制来源判定。
// 从 FolderMarker.cs 拆出来 —— 这些是所有功能共用的地方，集中一处方便核对「值到底怎么写进去的」。

internal static partial class Program
{
    private static string ReadIconResourceLines(List<string> lines) => ReadShellKey(lines, "IconResource");

    private static string ReadShellKey(List<string> lines, string key)
    {
        bool inSection = false;
        foreach (string line in lines)
        {
            string text = line.Trim();
            if (text.StartsWith("[") && text.EndsWith("]"))
                inSection = text.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
            else if (inSection && text.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                return text.Substring(key.Length + 1).Trim();
        }
        return null;
    }

    /// <summary>段里一条键都不剩时，把段标题一起拿掉（连带段内的空行）</summary>
    private static List<string> DropEmptySection(List<string> lines, string section)
    {
        List<string> result = new List<string>();

        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();

            if (trimmed.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase))
            {
                int j = i + 1;
                bool hasBody = false;

                for (; j < lines.Count; j++)
                {
                    string tj = lines[j].Trim();
                    if (tj.StartsWith("[") && tj.EndsWith("]")) break;
                    if (tj.Length > 0) { hasBody = true; break; }
                }

                if (!hasBody)
                {
                    i = j - 1;
                    continue;
                }
            }

            result.Add(lines[i]);
        }

        while (result.Count > 0 && result[result.Count - 1].Trim().Length == 0)
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    /// <summary>
    /// desktop.ini 里是否真的写上了本次要用的图标。
    /// 判断"是否生效"只能看 ini 的实际内容 —— SHGetSetFolderCustomSettings 在
    /// 目录 ACL 拒绝写入时也可能返回 S_OK，返回码不可信。
    /// 比的是图标文件名：内置的 red.ico 和合成出来的 &lt;hash&gt;-red.ico 都不会撞名。
    /// </summary>
    private static bool MarkApplied(string iniPath, string icoFileName)
    {
        if (string.IsNullOrEmpty(icoFileName))
        {
            return false;
        }

        return TryReadIni(iniPath, out var lines)
            && TryParseMarker(ReadIconResourceLines(lines), out var actual, out _, out _)
            && string.Equals(actual, icoFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>desktop.ini 里是否还留着本程序的图标引用</summary>
    private static bool HasMarkerIcon(string iniPath)
    {
        try
        {
            return HasMarkerIconLines(ReadIni(iniPath));
        }
        catch { }

        return false;
    }

    private static bool HasMarkerIconLines(List<string> lines)
    {
        string value = ReadIconResourceLines(lines);
        if (IsOwnIcon(value)) return true;
        // 旧版相对路径只有附带有效的恢复记录才认；同名文件本身不能证明归属。
        string path = IconReferencePath(value);
        return (path.Equals(LocalIconName, StringComparison.OrdinalIgnoreCase) ||
                path.Equals(@".\" + LocalIconName, StringComparison.OrdinalIgnoreCase)) && ParseState(lines).Valid;
    }

    // 在 Shell 改写 INI 之前捕获原始格式。外部程序重新指定图标后，旧状态不再适用。
    private static FolderState OriginalState(List<string> lines, FolderState before)
    {
        if (HasMarkerIconLines(lines))
        {
            FolderState stored = ParseState(lines);
            return stored.Valid ? stored : before;
        }
        before.PrevIcon = ReadIconResourceLines(lines);
        before.PrevIconFile = ReadShellKey(lines, "IconFile");
        before.PrevIconIndex = ReadShellKey(lines, "IconIndex");
        return before;
    }

    private static List<string> WithOriginalState(List<string> lines, FolderState state)
    {
        var result = StripSection(lines, "FolderMarkerState");
        while (result.Count > 0 && result[result.Count - 1].Trim().Length == 0)
            result.RemoveAt(result.Count - 1);
        if (result.Count > 0) result.Add("");
        result.Add(StateSection);
        result.Add("Attributes=" + (int)state.Attributes);
        result.Add("WriteUtc=" + state.WriteUtc.Ticks);
        result.Add("AccessUtc=" + state.AccessUtc.Ticks);
        if (!string.IsNullOrEmpty(state.Path)) result.Add("Path=" + state.Path);
        if (!string.IsNullOrEmpty(state.PrevIcon)) result.Add("PrevIcon=" + state.PrevIcon);
        if (state.PrevIconFile != null) result.Add("PrevIconFile=" + state.PrevIconFile);
        if (state.PrevIconIndex != null) result.Add("PrevIconIndex=" + state.PrevIconIndex);
        return result;
    }

    private static FolderState LoadState(string iniPath) => ParseState(ReadIni(iniPath));

    private static FolderState ParseState(List<string> lines)
    {
        FolderState state = new FolderState();
        try
        {
            bool inSection = false;
            int attrs = -1;
            long write = 0, access = 0;
            string prevIcon = null;
            string ownerPath = null;

            foreach (string line in lines)
            {
                string trimmed = line.Trim();

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inSection = trimmed.Equals(StateSection, StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inSection)
                {
                    continue;
                }

                int eq = trimmed.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = trimmed.Substring(0, eq).Trim();
                string value = trimmed.Substring(eq + 1).Trim();

                if (key.Equals("Attributes", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(value, out attrs);
                }
                else if (key.Equals("WriteUtc", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(value, out write);
                }
                else if (key.Equals("AccessUtc", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(value, out access);
                }
                else if (key.Equals("PrevIcon", StringComparison.OrdinalIgnoreCase))
                {
                    prevIcon = value;
                }
                else if (key.Equals("PrevIconFile", StringComparison.OrdinalIgnoreCase)) state.PrevIconFile = value;
                else if (key.Equals("PrevIconIndex", StringComparison.OrdinalIgnoreCase)) state.PrevIconIndex = value;
                else if (key.Equals("Path", StringComparison.OrdinalIgnoreCase))
                {
                    ownerPath = value;
                }
            }

            state.PrevIcon = prevIcon;
            state.Path = ownerPath;

            if (attrs >= 0 && write > 0)
            {
                state.Attributes = (FileAttributes)attrs;
                state.WriteUtc = new DateTime(write, DateTimeKind.Utc);
                state.AccessUtc = access > 0 ? new DateTime(access, DateTimeKind.Utc) : state.WriteUtc;
                state.Valid = true;
            }
        }
        catch { }

        return state;
    }

    // ================= 复制/移动来的「副本标记」=================

    /// <summary>
    /// 老标记的 [FolderMarkerState] 里没有 Path=：补写当前路径（只补一次）。
    /// 补上之后，desktop.ini 被复制/移动到别处时就能通过「记录路径 ≠ 实际路径」识别出来。
    /// </summary>
    private static readonly object _statePathLock = new object();
    private static readonly Dictionary<string, bool> _statePathSkip =
        new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

    private static void EnsureStatePath(string iniPath, string folder)
    {
        try
        {
            using (PathLock(iniPath)) { EnsureStatePathLocked(iniPath, folder); }
        }
        catch (IOException ex) { TryLog(ex); }
    }

    private static void EnsureStatePathLocked(string iniPath, string folder)
    {
        try
        {
            if (!File.Exists(iniPath)) { return; }

            lock (_statePathLock)
            {
                if (_statePathSkip.ContainsKey(iniPath)) { return; }
            }

            List<string> lines;
            if (!TryReadIni(iniPath, out lines))
            {
                lock (_statePathLock) { _statePathSkip[iniPath] = true; }
                return;
            }
            bool inState = false, hasState = false, hasPath = false;
            int lastStateLine = -1;

            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    inState = t.Equals(StateSection, StringComparison.OrdinalIgnoreCase);
                    if (inState) { hasState = true; lastStateLine = i; }
                    continue;
                }
                if (!inState) { continue; }
                lastStateLine = i;
                if (t.StartsWith("Path=", StringComparison.OrdinalIgnoreCase)) { hasPath = true; break; }
            }

            if (!hasState || hasPath || !HasMarkerIconLines(lines)) { return; }

            string full;
            try { full = Path.GetFullPath(Plain(folder)); }
            catch { full = Plain(folder); }

            lines.Insert(lastStateLine + 1, "Path=" + full);

            FileAttributes attrs = FileAttributes.Hidden | FileAttributes.System;
            try { attrs = File.GetAttributes(Io(iniPath)); } catch { }

            if (!WriteIni(iniPath, lines))
            {
                lock (_statePathLock) { _statePathSkip[iniPath] = true; }
                DebugLog("state path: write failed, skip this path " + iniPath);
                return;
            }
            try { File.SetAttributes(Io(iniPath), attrs); } catch { }

            // 校验是否真的写进去了（共享盘只读 / 权限不足时 WriteIni 会静默失败）。
            // 失败就记住，避免每轮巡检都重复写一次共享盘。
            bool ok = false;
            List<string> check;
            if (!TryReadIni(iniPath, out check))
            {
                lock (_statePathLock) { _statePathSkip[iniPath] = true; }
                return;
            }
            foreach (string l in check)
            {
                if (l.Trim().StartsWith("Path=", StringComparison.OrdinalIgnoreCase)) { ok = true; break; }
            }
            if (!ok)
            {
                lock (_statePathLock) { _statePathSkip[iniPath] = true; }
                DebugLog("state path: 写入失败，本轮起跳过 " + iniPath);
                return;
            }

            DebugLog("state path: 补写 " + full);
        }
        catch { }
    }

    /// <summary>
    /// 判断这个 desktop.ini 是否属于「另一个路径」（复制或移动出来的副本）。
    /// 只对本地路径判定 —— UNC 一律不判、不还原，否则会把「另一台电脑标的共享盘文件夹」
    /// 当成副本清掉，共享盘同步就废了。
    /// </summary>
    private static bool IsForeignMark(string folder, string iniPath, out string ownerPath)
    {
        ownerPath = null;

        try
        {
            // 当前路径是共享盘（UNC 或映射盘符 Z:\）：一律不判 ——
            // 那里是跨电脑同步，不能当副本清掉。映射盘符必须算进来，
            // 否则同一份共享盘用 UNC 标、用 Z: 访问时会被误判成副本删除。
            if (IsNetworkPath(folder)) { return false; }

            string cur;
            try { cur = Path.GetFullPath(Plain(folder)); }
            catch { cur = Plain(folder); }

            FolderState st = LoadState(iniPath);

            // 新数据：以 State 里记录的标记路径为准
            if (st.Valid && !string.IsNullOrEmpty(st.Path))
            {
                // 记录里的源路径本身就在共享盘上（另一台电脑用 UNC 标的），
                // 说明这是共享盘同步来的标记，本地无论从哪访问都不能当副本清。
                if (IsNetworkPath(st.Path)) { return false; }

                if (SamePath(cur, st.Path)) { return false; }
                ownerPath = st.Path;
                return true;
            }

            // 老数据没有 Path=：用缓存图标名里的路径 hash 兜底
            // 缓存名格式 <源路径hash>-<color>.ico，和当前路径的 hash 不一致就是复制/移动来的。
            // 纯色图标（icons 里的 red.ico 等）不含 hash，无法判定，保持不动。
            string iconName, color;
            bool isCache;
            if (TryReadMarkedIcon(iniPath, out iconName, out color, out isCache) &&
                isCache && !string.IsNullOrEmpty(iconName))
            {
                int dash = iconName.IndexOf('-');
                if (dash > 0)
                {
                    string fileHash = iconName.Substring(0, dash);
                    if (!string.Equals(fileHash, PathHash(cur), StringComparison.OrdinalIgnoreCase))
                    {
                        ownerPath = "(按图标 hash 判定：源 " + fileHash + ")";
                        return true;
                    }
                }
            }

            return false;
        }
        catch { return false; }
    }

    private static readonly object _parentScanLock = new object();
    private static readonly Dictionary<string, DateTime> _parentScanAt =
        new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 复制检测：扫一遍已标记文件夹的同级目录，把「别人路径的标记」还原成普通文件夹。
    /// 只处理本地父目录（共享盘交给 roots/import），同一父目录 5 分钟内只扫一次。
    /// </summary>
    private static void TryRevertForeignCopies(string folder)
    {
        try
        {
            // 共享盘（UNC / 映射盘符）交给 roots/import 做同步，绝不当副本扫
            if (IsNetworkPath(folder)) { return; }

            string parent;
            try { parent = Path.GetDirectoryName(Path.GetFullPath(Plain(folder))); }
            catch { return; }
            if (string.IsNullOrEmpty(parent) || IsNetworkPath(parent)) { return; }

            lock (_parentScanLock)
            {
                DateTime last;
                if (_parentScanAt.TryGetValue(parent, out last) &&
                    (DateTime.UtcNow - last) < TimeSpan.FromMinutes(5))
                {
                    return;
                }
                if (_parentScanAt.Count > 512) { _parentScanAt.Clear(); }
                _parentScanAt[parent] = DateTime.UtcNow;
            }

            foreach (string d in Directory.GetDirectories(Io(parent)))
            {
                try
                {
                    string name = Path.GetFileName(d);
                    if (name.StartsWith(".") ||
                        name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (SamePath(d, folder)) { continue; }

                    string ini = Path.Combine(d, "desktop.ini");
                    if (!File.Exists(ini)) { continue; }

                    using (PathLock(ini))
                    {
                        if (!HasMarkerIcon(ini) || !IsForeignMark(d, ini, out string owner)) continue;
                        if (EngineMain(new string[] { "clear", "none", Plain(d), "quiet" }) == 0)
                            DebugLog("revert copy: " + d + " <- 原路径 " + owner);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static string IconReferencePath(string value)
    {
        string path = (value ?? "").Trim().Replace('/', '\\');
        int comma = path.LastIndexOf(',');
        if (comma >= 0 && int.TryParse(path.Substring(comma + 1), out _)) path = path.Substring(0, comma);
        return path.Trim().Trim('"');
    }

    private static bool IsOwnIcon(string value) => TryParseMarker(value, out _, out _, out _);

    // 清除、巡检、共享盘导入和 UI 统一按完整目录和文件名识别，不能只匹配 icons\red.ico 后缀。
    private static bool TryParseMarker(string value, out string name, out string color, out bool cache)
    {
        name = color = null;
        cache = false;
        string path = IconReferencePath(value);
        int slash = path.LastIndexOf('\\');
        if (slash <= 0 || !path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return false;
        string dir = Plain(path.Substring(0, slash));
        string file = path.Substring(slash + 1);
        if (file.Length <= 4) return false;
        string token = file.Substring(0, file.Length - 4).ToLowerInvariant();
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        bool InData(string subdir) => dir.Equals(@"%LOCALAPPDATA%\FolderMarker\" + subdir, cmp)
            || dir.Equals(Path.Combine(DataDirPath(), subdir), cmp);
        bool hashed = InData("cache") || InData("custom");
        if (hashed)
        {
            int dash = token.IndexOf('-');
            if (dash != 8 && dash != 16) return false;
            for (int i = 0; i < dash; i++) if (!Uri.IsHexDigit(token[i])) return false;
            token = token.Substring(dash + 1);
            if (Array.IndexOf(ValidColors, token) < 0 && !IsCustomToken(token) &&
                !FolderMarker.WinUI3.Services.CustomIconImage.IsToken(token)) return false;
        }
        else if ((!InData("icons") && !dir.Equals(Path.Combine(AppContext.BaseDirectory, "icons"), cmp))
            || Array.IndexOf(ValidColors, token) < 0) return false;
        name = file;
        color = token;
        cache = hashed;
        return true;
    }

    private static List<string> SetIconResource(List<string> lines, string iconValue)
    {
        return SetShellKey(lines, "IconResource", iconValue);
    }

    private static List<string> SetShellKey(List<string> lines, string key, string value)
    {
        List<string> result = new List<string>(lines);
        int header = -1;

        for (int i = 0; i < result.Count; i++)
        {
            string trimmed = result[i].Trim();
            if (trimmed.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase))
            {
                header = i;
                break;
            }
        }

        if (header >= 0)
        {
            result.Insert(header + 1, key + "=" + value);
        }
        else
        {
            if (result.Count > 0 && result[result.Count - 1].Trim().Length > 0)
            {
                result.Add("");
            }
            result.Add("[.ShellClassInfo]");
            result.Add(key + "=" + value);
        }

        return result;
    }
}

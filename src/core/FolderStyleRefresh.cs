using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    // 不扫描共享盘、不运行规则或回收缓存。新选择只需要等当前一个文件夹完成。
    internal static bool RefreshFolderStyle(CancellationToken stop)
    {
        lock (_refreshGate)
        {
            int style = FolderIconStyle;
            if (stop.IsCancellationRequested || !EnsureFolderStyleIcon(ValidColors[0])) return false;
            bool complete = true;
            // 映射盘掉线时单次访问可能超时，先刷新本机文件夹。
            foreach (string entry in ReadMarked().OrderBy(IsNetworkPath))
            {
                if (stop.IsCancellationRequested || style != FolderIconStyle) return false;
                if (string.IsNullOrWhiteSpace(entry)) continue;
                try
                {
                    string folder = Plain(entry.Trim());
                    string ini = Path.Combine(Io(folder), "desktop.ini");
                    using (PathLock(ini))
                    {
                        if (stop.IsCancellationRequested) return false;
                        if (!RefreshStyleMark(folder, ini, style, stop)) complete = false;
                    }
                }
                catch (Exception ex) { TryLog(ex); complete = false; }
            }
            return complete && !stop.IsCancellationRequested;
        }
    }

    // 小图标列表按“路径 + 资源号”缓存。换 ICO 和更新 INI 之间，旧资源号可能
    // 已经读到了新样式，切回来时不能再按图像哈希复用它。直接从 INI 取上一次
    // 提交的位置，三种样式各自轮换，避开旧哈希区间 -2..-30001 以及特殊值 -1。
    // 独立 ICO 只有一组图像，资源号不选择尺寸帧，也不改变共享目录的可移植路径。
    private const int FirstStyleIndex = -30002;
    private const int StyleSlots = 257;

    private static string IndexedIcon(string path, int index) => path + "," + index.ToString(CultureInfo.InvariantCulture);

    private static int NextStyleIconIndex(string reference, int style)
    {
        int slot = 0;
        int comma = reference?.LastIndexOf(',') ?? -1;
        if (comma >= 0 && int.TryParse(reference.AsSpan(comma + 1), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int index) && index <= FirstStyleIndex && index > FirstStyleIndex - 3 * StyleSlots)
            slot = ((FirstStyleIndex - index) / 3 + 1) % StyleSlots;
        return FirstStyleIndex - 3 * slot - FolderIconStylePolicy.Validate(style);
    }

    // 调用方持有该 desktop.ini 的锁。先生成最终图标，再一次提交引用；不经过
    // 巡检的升级/降级通知和 mtime 偏移，避免先把旧图发布出去、重复挪动时间。
    private static bool RefreshStyleMark(string folder, string ini, int style, CancellationToken stop) =>
        RefreshStyleMark(folder, ini, style, stop, out _);

    private static bool RefreshStyleMark(string folder, string ini, int style, CancellationToken stop, out string liveIcon, bool localOnly = false)
    {
        liveIcon = null;
        if (stop.IsCancellationRequested || File.Exists(ini + ".fm_tmp") || !TryReadIni(ini, out var original)) return false;
        string reference = ReadIconResourceLines(original);
        if (!TryParseMarker(reference, out string name, out string color, out bool cached)
            || CustomIconImage.IsToken(color)) return true;
        liveIcon = name;

        // 多台电脑可以对同一份共享标记选不同样式。只替换本机的图标，不碰
        // 共享 INI、资源号、目录属性和时间。旧的纯色引用在首次出现预览时单向升级。
        localOnly |= IsNetworkPath(folder);
        if (localOnly && !cached)
        {
            if (!EnsureFolderStyleIcon(color)) return false;
            NotifyFolder(folder);
            return true;
        }
        FolderState before = FolderState.Capture(folder);
        if (!before.Valid) return false;
        FileAttributes iniAttributes = File.GetAttributes(ini);
        if (!localOnly && (iniAttributes & FileAttributes.ReadOnly) != 0) return false;
        // 仅本机暂存。渲染很慢时，已经取消的请求不能先改掉 Explorer 正在用的图标。
        if (!cached) name = CacheIconName(folder, color);
        string local = Path.Combine(CacheIconDir(), name);
        string pending = local + "." + Guid.NewGuid().ToString("N") + ".new";
        string backup = pending + ".bak";
        bool useCache = false;
        bool applied = false;
        bool hasContents = false;
        bool failedPreview = false;
        try
        {
            hasContents = HasThumbnailContent(folder);
            if (hasContents)
            {
                useCache = TryBuildThumbnailIcon(folder, color, pending) != null;
                if (!useCache)
                {
                    // 不能为未更新的旧 ICO 写新签名、提示成功或删除旧预览。
                    if (cached || style == FolderIconStylePolicy.MacOS) return false;
                    failedPreview = true;
                }
            }
            if (!useCache && IsCustomToken(color))
            {
                if (!ResolveColor(color, out _, out double hue, out double sat)) return false;
                BuildPlainCustomIco(pending, hue, sat);
                useCache = true;
            }
            if (!useCache && localOnly)
            {
                if (!EnsureFolderStyleIcon(color)) return false;
                Directory.CreateDirectory(Io(CacheIconDir()));
                File.Copy(Io(FolderStyleIconPath(color)), Io(pending));
                useCache = true;
            }
            if (stop.IsCancellationRequested || style != FolderIconStyle) return false;
            string portable = IconReferencePath(useCache ? CacheIconValue(name) : PlainIconValue(color));
            int index = NextStyleIconIndex(reference, style);
            // 抓原生预览可能暂时移走 INI；没有完整放回或外部已改标记时绝不覆盖。
            if (File.Exists(ini + ".fm_tmp") || !TryReadIni(ini, out var current) || !current.SequenceEqual(original)
                || stop.IsCancellationRequested || style != FolderIconStyle) return false;
            // 从这里开始完成单个目录的提交，不在 ICO 与 INI 之间接受取消。
            if (useCache)
            {
                if (File.Exists(Io(local))) File.Replace(Io(pending), Io(local), Io(backup));
                else File.Move(Io(pending), Io(local));
            }
            else if (!File.Exists(Io(FolderStyleIconPath(color)))) return false;
            applied = localOnly || ApplyStyleReference(folder, ini, original, portable, index);
        }
        finally
        {
            try
            {
                if (File.Exists(Io(pending))) File.Delete(Io(pending));
                if (File.Exists(Io(backup)))
                {
                    if (applied) File.Delete(Io(backup));
                    else File.Replace(Io(backup), Io(local), null);
                }
            }
            catch (Exception ex) { TryLog(ex); }
            if (!localOnly)
            {
                // Shell 会附加 ReadOnly；抓取预览和改写 INI 都可能触碰目录时间。
                try { File.SetAttributes(ini, iniAttributes); } catch { }
                try { File.SetAttributes(Io(folder), before.Attributes); } catch { }
                try { Directory.SetLastAccessTimeUtc(Io(folder), before.AccessUtc); } catch { }
                try { Directory.SetLastWriteTimeUtc(Io(folder), before.WriteUtc); } catch { }
            }
        }
        if (!applied) return false;
        liveIcon = useCache ? name : color + ".ico";
        NotifyFolder(folder);
        if (stop.IsCancellationRequested || style != FolderIconStyle) return false;
        if (useCache) return WriteCacheSig(local, style == FolderIconStylePolicy.MacOS
            ? MacContentSignature(hasContents) : ContentSignature(folder));
        // 保留当前纯色显示，下一轮仍需重试未生成的预览。
        WritePlainState(PlainStatePath(folder, color), FolderTicks(folder), failedPreview ? "retry" : "");
        return !failedPreview;
    }

    private static bool ApplyStyleReference(string folder, string ini, List<string> original, string portable, int index)
    {
        string value = IndexedIcon(portable, index);
        var expected = SetIconResource(StripMarkKeys(original), value);
        // TryReadIni 保留最后一个换行拆出的空串，而 WriteIni 自带结尾换行。
        if (expected[^1].Length == 0) expected.RemoveAt(expected.Count - 1);
        // 跨机器的写入不受本机 PathLock 保护。Shell 调用期间如果另一个程序
        // 设置了不同的图标，既不发布，也不拿原来的快照覆盖它。
        bool CanRepair(List<string> lines)
        {
            string current = ReadIconResourceLines(lines) ?? ReadShellKey(lines, "IconFile");
            return string.IsNullOrEmpty(current) || current == ReadIconResourceLines(original)
                || string.Equals(IconReferencePath(current), portable, StringComparison.OrdinalIgnoreCase);
        }
        bool committed = false;
        try
        {
            // FCS 刷新 Shell 的文件夹设置；始终直接传环境变量形式，不先写绝对路径。
            if (ApplyIcon(folder, portable, index) != 0) return false;
            // Shell 可能重排甚至截断自定义段。只有内容完全相同时才省去原子回写。
            if (File.Exists(ini + ".fm_tmp") || !TryReadIni(ini, out var actual) || !CanRepair(actual)) return false;
            committed = actual.SequenceEqual(expected.Append("")) || WriteIni(ini, expected);
            return committed;
        }
        finally
        {
            if (!committed && !File.Exists(ini + ".fm_tmp") &&
                (!File.Exists(ini) || (TryReadIni(ini, out var lines) && CanRepair(lines) && !lines.SequenceEqual(original))))
            {
                if (original.Count > 0 && original[^1].Length == 0) original.RemoveAt(original.Count - 1);
                if (!WriteIni(ini, original)) DebugLog("样式刷新失败，未能恢复 desktop.ini：" + folder);
            }
        }
    }
}

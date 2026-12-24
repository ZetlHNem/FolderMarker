using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using FolderMarker.WinUI3.Services;
#if !FM_WINUI3
using WF = System.Windows.Forms;
#endif

// 巡检与守护：RefreshAll / RefreshOne 主循环、缓存回收、自动清理副本（RunAutoDemark）、
// FileSystemWatcher 即时响应（RebuildWatchers）、后台守护 RunWatch。
// 从 FolderMarker.cs 拆出来 —— 这是最长的一条业务链，独立成文件后排查巡检问题不用翻全文。

internal static partial class Program
{
    private enum RefreshResult { Unchanged, Updated, Failed }

    private static bool RefreshOne(string folder, bool force) =>
        RefreshOne(folder, force, out _) == RefreshResult.Updated;

    // liveIcon 返回本机仍在使用的文件名。未变化与失败必须分开，避免 CLI 和界面误报。
    private static RefreshResult RefreshOne(string folder, bool force, out string liveIcon)
    {
        liveIcon = null;
        try
        {
            using (PathLock(Path.Combine(Io(folder), "desktop.ini")))
                return RefreshOneLocked(folder, force, out liveIcon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            TryLog(ex);
            return RefreshResult.Failed;
        }
    }

    private static RefreshResult RefreshOneLocked(string folder, bool force, out string liveIcon)
    {
        liveIcon = null;
        string iniPath = Path.Combine(Io(folder), "desktop.ini");
        if (File.Exists(iniPath + ".fm_tmp") || !TryReadMarkedIcon(iniPath, out string iconName, out string color, out bool isCache))
            return RefreshResult.Failed;
        liveIcon = iconName;
        if (CustomIconImage.IsToken(color))
        {
            bool repaired = RefreshImportedIcon(folder, iconName, color, out bool valid);
            return !valid ? RefreshResult.Failed : repaired ? RefreshResult.Updated : RefreshResult.Unchanged;
        }

        int style = FolderIconStyle;
        bool follow = force || GetSettingInt("AutoFollow", 1) != 0;
        if (!IsCustomToken(color) && !EnsureFolderStyleIcon(color)) return RefreshResult.Failed;
        if (!isCache)
        {
            string[] plainState = ReadPlainState(PlainStatePath(folder, color));
            string previous = plainState?.Length >= 3 ? plainState[2] : null;
            bool styleChanged = FolderIconStylePolicy.RequiresRenderRebuild(previous, style);
            if (styleChanged && !string.IsNullOrEmpty(previous) && !IsNetworkPath(folder))
                return RefreshStyleMark(folder, iniPath, style, default, out liveIcon) ? RefreshResult.Updated : RefreshResult.Failed;
            // 关闭自动跟随时，纯色和预览都保持不变。缺失的本机原图已经在上面补齐。
            if (!follow) return RefreshResult.Unchanged;
            bool updated = TryUpgradePlain(folder, iniPath, color, force || styleChanged, out liveIcon, out bool failed);
            return failed ? RefreshResult.Failed : updated ? RefreshResult.Updated : RefreshResult.Unchanged;
        }

        string ico = Path.Combine(CacheIconDir(), iconName);
        string cachedSig = ReadCacheSig(ico);
        bool missing = !IsUsableFolderIcon(ico);
        bool styleMismatch = !string.IsNullOrEmpty(cachedSig) && !cachedSig.StartsWith(ContentSignaturePrefix(style), StringComparison.Ordinal);
        if (!follow && !missing && !styleMismatch) return RefreshResult.Unchanged;
        string sig = ComputeSignature(folder, cachedSig);
        if (string.IsNullOrEmpty(sig) || style != FolderIconStyle) return RefreshResult.Failed;
        bool changed = !string.Equals(cachedSig, sig, StringComparison.Ordinal);
        if (!force && !missing && !changed) return RefreshResult.Unchanged;

        // 共享盘、只读标记只更新 INI 已引用的本机文件。当前样式不显示预览、
        // 但其他样式会显示时，同样保留独立缓存引用，避免两端反复升降级。
        bool protectedReference = IsNetworkPath(folder) || (File.GetAttributes(iniPath) & FileAttributes.ReadOnly) != 0;
        bool hasPreview = HasThumbnailContent(folder);
        bool keepLocal = protectedReference || (!hasPreview && !IsCustomToken(color) && HasMacFolderContent(folder));
        // 自定义色无预览也使用同一 ICO。强制重建时只需重画，不要反复改 INI 和时间。
        if (!hasPreview && IsCustomToken(color) && !changed) keepLocal = true;
        if (keepLocal || styleMismatch || (changed && (style == FolderIconStylePolicy.MacOS || IsCustomToken(color))))
        {
            return RefreshStyleMark(folder, iniPath, style, default, out liveIcon, localOnly: keepLocal)
                ? RefreshResult.Updated : RefreshResult.Failed;
        }

        if (!hasPreview)
        {
            if (!DowngradeToPlain(folder, iniPath, color)) return RefreshResult.Failed;
            liveIcon = color + ".ico";
            return RefreshResult.Updated;
        }

        if (TryBuildThumbnailIcon(folder, color, ico) == null)
        {
            DebugLog("refresh skip: 合成失败，下轮重试 " + folder);
            return RefreshResult.Failed;
        }
        NotifyFolder(folder);
        if (changed || missing)
        {
            NudgeWriteTime(folder, 1 + ValidColorIndex(color));
            sig = ContentSignature(folder);
        }
        if (style != FolderIconStyle || !WriteCacheSig(ico, sig)) return RefreshResult.Failed;
        DebugLog("refresh ok: " + (force ? "强制重画" : (missing ? "缓存重建" : "内容变化重画")) + " -> " + iconName);
        return RefreshResult.Updated;
    }

    // 托盘手动巡检和后台巡检共用扫描状态；不能并发回收尚在生成的缓存。
    private static readonly object _refreshGate = new();

    private static int RefreshAll(string root, bool force, CancellationToken stop = default) =>
        RefreshAll(root, force, out _, stop);

    private static int RefreshAll(string root, bool force, out int failures, CancellationToken stop = default)
    {
        lock (_refreshGate) return RefreshCore(root, force, stop, out failures);
    }

    private static int RefreshCore(string root, bool force, CancellationToken stop, out int skipped)
    {
        skipped = 0;
        if (stop.IsCancellationRequested) return 0;
        // 守护进程巡检是恢复 .fm_tmp 的主要时机（Main 里那次的清单可能不含共享盘新标记）
        try { RecoverParkedIni(stop); } catch { }

        Dictionary<string, string> folders =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string p in ReadMarked())
        {
            if (!string.IsNullOrEmpty(p.Trim()))
            {
                string f = Plain(p.Trim());
                try { f = Path.GetFullPath(f); }
                catch { }
                folders[f] = f;
            }
        }

        // 自动发现新标记：A 电脑上新标的文件夹，desktop.ini 会同步过来，
        // 但 B 的 marked.txt 里没有它。定期扫一次配置过的共享盘根，把新发现的记进清单，
        // 之后每轮巡检就都会带上。开机（force）和手动指定 root 时立即扫，平时按自适应间隔。
        List<string> roots = new List<string>();
        if (!string.IsNullOrEmpty(root)) { roots.Add(root); }
        foreach (string r in ReadRoots())
        {
            bool dup = false;
            for (int i = 0; i < roots.Count; i++)
            {
                if (SamePath(roots[i], r)) { dup = true; break; }
            }
            if (!dup) { roots.Add(r); }
        }

        if (roots.Count > 0)
        {
            // _nextRootScanAt 里已含随机抖动；开机强制 / 手动指定 root 立即执行
            bool due = force || !string.IsNullOrEmpty(root) ||
                       DateTime.UtcNow >= _nextRootScanAt;

            if (due)
            {
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                int added = 0;
                foreach (string r in roots)
                {
                    if (stop.IsCancellationRequested) return 0;
                    if (!TryScanMarkedFolders(r, out var found, stop)) { skipped++; continue; }
                    foreach (string f in found)
                    {
                        if (stop.IsCancellationRequested) return 0;
                        if (!folders.ContainsKey(f))
                        {
                            AddMarked(f);   // 新发现的，写进清单
                            added++;
                        }
                        folders[f] = f;
                    }
                }

                if (stop.IsCancellationRequested) return 0;
                sw.Stop();
                int configured = _rootScanSettingMinutes > 0
                    ? _rootScanSettingMinutes : DefaultRootScanMinutes;
                // 只对实际耗时的扫描限速；不能把用户设的 60/120 分钟缩短为 30 分钟。
                int actual = RootScanMinutes(configured, sw.Elapsed);
                _rootScanInterval = TimeSpan.FromMinutes(actual);
                SaveRootInterval(configured, actual);
                TimeSpan delay = NextRootScanDelay();
                _nextRootScanAt = DateTime.UtcNow + delay;

                DebugLog("root scan: " + sw.ElapsedMilliseconds.ToString() +
                         "ms 新增=" + added.ToString() +
                         " 下次=" + delay.TotalSeconds.ToString("F1") + "秒后(含抖动)");
            }
        }

        int n = 0;
        Dictionary<string, bool> live = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        List<string> ghosts = new List<string>();
        Dictionary<string, bool> reach = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        // 自动规则：先按规则把颜色改到位，再走正常巡检渲染
        List<AutoRule> autoRules = ReadRules();
        bool autoCleanCopies = GetSettingInt("AutoCleanCopies", 1) != 0;

        foreach (string f in folders.Keys)
        {
            if (stop.IsCancellationRequested) return n;
            try
            {
                if (autoRules.Count > 0 && !IsImportedFolderIcon(f))
                {
                    AutoRule hit = MatchRule(f, autoRules);
                    if (hit != null)
                    {
                        string iniPath0 = Path.Combine(Io(f), "desktop.ini");
                        if (File.Exists(iniPath0))
                        {
                            string curColor = CurrentFolderColor(f);
                            bool same = string.Equals(curColor, hit.Color, StringComparison.OrdinalIgnoreCase);
                            if (!same)
                            {
                                if (ApplyAutomaticColor(f, hit.Color)) DebugLog("rule: " + hit.Raw + " -> " + f);
                                else skipped++;
                            }
                        }
                    }
                }

                if (!PathReachable(f, reach))
                {
                    skipped++;
                    continue;
                }

                string ini = Path.Combine(Io(f), "desktop.ini");

                // 老标记补 Path=（一次性）。共享盘也补 —— 从共享盘复制到本地时靠它识别；
                // 单台机器每个标记只写一次，失败就跳过（只读共享盘不会反复尝试）。
                try { EnsureStatePath(ini, f); } catch { }

                // 幽灵条目：另一台电脑把标记清了、或者用户自己换了图标，
                // 这台的清单还留着这条，缓存也一直占着。读不到 ini 时不敢动（可能是权限/抖动）。
                // 抓缩略图时 ini 会被临时改名成 .fm_tmp（几百毫秒）。这期间
                // ini 不存在只是暂时的，不能当「幽灵」删标记 + 删缓存。
                if (File.Exists(ini + ".fm_tmp")) { skipped++; continue; }

                if (!File.Exists(ini))
                {
                    // 网络盘（UNC / 映射盘符）读不到 ini 绝不当幽灵：
                    // SMB 瞬时抖动、另一台电脑正在改写 ini、权限波动都会让
                    // File.Exists 这一刻返回 false、下一刻又恢复。以前这里直接
                    // ghosts.Add → 删清单 + 删缓存，正是共享盘标记「过段时间自动没了」。
                    // 本地盘保持原逻辑（文件夹还在、ini 被删 = 真失效，照常清理）。
                    if (!IsNetworkPath(f) && Directory.Exists(Io(f)))
                    {
                        ghosts.Add(f);
                    }
                    else { skipped++; }
                    continue;
                }

                string iconName, color;
                bool isCache;
                if (!TryReadMarkedIcon(ini, out iconName, out color, out isCache) && !HasMarkerIcon(ini))
                {
                    List<string> check;
                    if (TryReadIni(ini, out check))
                    {
                        ghosts.Add(f);
                        continue;
                    }
                }

                // 上一轮读这个 ini 时发现过「[FolderMarkerState] 粘在 IconResource 后面」
                // 的坏行（读的时候已在内存里拆开）：这里把拆好的内容写回文件并通知
                // Explorer 重读。不修的话 Windows 把 "0[FolderMarkerState]" 当进图标值，
                // 整条 IconResource 作废，文件夹永远掉回默认缩略图。
                if (TakeIniHealed(ini))
                {
                    try
                    {
                        bool healedOk = HealIni(ini);
                        if (!healedOk)
                        {
                            RecordIniHealed(ini);
                        }
                        else
                        {
                            NotifyFolder(f);
                            DebugLog("ini heal: desktop.ini fixed " + f);
                        }
                    }
                    catch { RecordIniHealed(ini); }
                }

                string liveIcon;
                // A busy/unreadable refresh must not make the current icon orphaned.
                if (!string.IsNullOrEmpty(iconName)) { live[iconName] = true; }
                var result = RefreshOne(f, force, out liveIcon);
                if (result == RefreshResult.Updated) n++;
                if (!string.IsNullOrEmpty(liveIcon)) live[liveIcon] = true;
                if (result == RefreshResult.Failed)
                {
                    skipped++;
                    DebugLog("refresh failed: 无法更新标记，保留缓存并稍后重试 " + f);
                }

                // 复制检测：同级目录里如果有「别的路径」的标记，按策略还原
                if (autoCleanCopies) TryRevertForeignCopies(f);

                // 纯色标记还有一份「上次看到的 mtime / 上次失败的签名」状态文件，别被当成孤儿删掉
                if (!isCache)
                {
                    live[PathHash(f) + "-" + color + ".lm"] = true;
                }
            }
            catch (Exception ex) { skipped++; DebugLog("巡检 " + f + " 失败: " + ex.Message); }
        }

        if (ghosts.Count > 0)
        {
            int removed = 0;
            foreach (string g in ghosts)
            {
                if (stop.IsCancellationRequested) return n;
                try
                {
                    string ini = Path.Combine(Io(g), "desktop.ini");
                    using (PathLock(ini))
                    {
                        if (File.Exists(ini + ".fm_tmp")) { skipped++; continue; }
                        if (!TrySnapshotIni(ini, out _, out var snapshot) || HasMarkerIconLines(snapshot))
                        { skipped++; continue; }
                        if (!Directory.Exists(Io(g))) { skipped++; continue; }
                        if (RemoveMarked(g)) { DeleteCacheIcons(g); removed++; }
                    }
                }
                catch { skipped++; }
            }
            DebugLog("ghost cleanup: 移除 " + removed.ToString() + " 个已不再标记的条目");
        }

        if (skipped > 0)
        {
            DebugLog("refresh: 失败或跳过 " + skipped + " 项，已更新 " + n + " 项。");
        }

        // 有文件夹这轮没读到（共享盘离线），它的缓存不在 live 里。
        // 这时候做回收会把还能用的图标当孤儿删掉，等它恢复再清。
        if (stop.IsCancellationRequested) return n;
        if (skipped == 0)
        {
            // 巡检期间可能有新条目录入。只在清单仍完整且没有漏扫项时回收。
            using (PathLock(MarkedListPath()))
            {
                if (ReadMarked().TrueForAll(p => folders.ContainsKey(Plain(p)))) SweepCache(live, force);
                else DebugLog("cache sweep: 清单已变化，跳过本轮回收");
            }
        }
        else
        {
            DebugLog("cache sweep: 本轮跳过（有文件夹读不到，避免误删）");
        }

        return n;
    }

    /// <summary>
    /// 回收没人用的缓存文件：文件夹被删除/移走、从缩略图降级成纯色、另一台电脑清了标记……
    /// 以前这些 ico 会一直留在 cache 里，越攒越多。
    /// </summary>
    private static void SweepCache(Dictionary<string, bool> live, bool force)
    {
        try
        {
            if (!force && (DateTime.UtcNow - _lastCacheSweep) < TimeSpan.FromHours(6))
            {
                return;
            }
            _lastCacheSweep = DateTime.UtcNow;

            string dir = CacheIconDir();
            if (!Directory.Exists(Io(dir)))
            {
                return;
            }

            int removed = 0;

            foreach (string f in Directory.GetFiles(Io(dir)))
            {
                string name = Path.GetFileName(f);
                if (live.ContainsKey(name))
                {
                    continue;
                }

                string stem = Path.GetFileNameWithoutExtension(name);
                string ext = Path.GetExtension(name);

                if (ext.Equals(".sig", StringComparison.OrdinalIgnoreCase))
                {
                    // 侧车文件名是 xxx.ico.sig，要退两层才是主图标名
                    string baseName = Path.GetFileNameWithoutExtension(stem);
                    if (File.Exists(Io(Path.Combine(dir, baseName + ".ico"))))
                    {
                        continue;   // 主图标还在，签名跟着留着
                    }
                }
                else if (ext.Equals(".lm", StringComparison.OrdinalIgnoreCase))
                {
                    // 纯色标记的状态文件，没有对应的 ico。只有没被任何标记引用、
                    // 且放了一天的才回收（live 里已经登记了在用的那些）。
                    DateTime lt;
                    try { lt = File.GetLastWriteTimeUtc(f); }
                    catch { continue; }

                    if ((DateTime.UtcNow - lt).TotalDays < 1)
                    {
                        continue;
                    }
                }
                else if (ext.Equals(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    // 只回收一天以上没动过的，避免误删刚建好、这轮还没登记的缓存
                    DateTime t;
                    try { t = File.GetLastWriteTimeUtc(f); }
                    catch { continue; }

                    if ((DateTime.UtcNow - t).TotalDays < 1)
                    {
                        continue;
                    }
                }
                else
                {
                    continue;
                }

                try
                {
                    File.Delete(f);
                    removed++;
                }
                catch { }
            }

            if (removed > 0)
            {
                DebugLog("cache sweep: 回收 " + removed.ToString() + " 个孤儿文件");
            }
        }
        catch { }
    }

    /// <summary>防止有人把整个盘当根 import，最多扫这么多目录（正常共享盘几百到几千个）</summary>
    private const int MaxScanDirs = 20000;
    private static bool TryScanMarkedFolders(string root, out List<string> found, CancellationToken stop = default)
    {
        found = new List<string>();
        try
        {
            if (IsNetworkPath(root) && !ShareReachable(ShareRoot(root) ?? root))
            {
                DebugLog("scan skip: 共享盘不可达 " + root);
                return false;
            }
            int scanned = 0;
            ScanDir(Io(Plain(root)), 0, 8, found, ref scanned, stop);
            return !stop.IsCancellationRequested;
        }
        catch (Exception ex)
        {
            DebugLog("scan failed: " + root + " " + ex.Message);
            return false;
        }
    }

    private static void ScanDir(string dir, int depth, int maxDepth, List<string> found, ref int scanned, CancellationToken stop)
    {
        if (stop.IsCancellationRequested || depth > maxDepth || ++scanned > MaxScanDirs) return;
        try
        {
            string ini = Path.Combine(dir, "desktop.ini");
            string iconName, color;
            bool isCache;
            // 纯色标记也要认（cache + icons 两种）。以前只认 cache，
            // 结果不含图片/视频的文件夹在另一台电脑上永远同步不过去。
            if (File.Exists(ini) && TryReadMarkedIcon(ini, out iconName, out color, out isCache))
            {
                // 递归扫出来的路径可能混用 / 和 \（GetImage 会因此取不到缩略图），统一规范化
                string normalized;
                try { normalized = Path.GetFullPath(Plain(dir)); }
                catch { normalized = Plain(dir); }
                found.Add(normalized);
            }

            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("."))
                {
                    continue;
                }

                if (stop.IsCancellationRequested) return;
                ScanDir(sub, depth + 1, maxDepth, found, ref scanned, stop);
            }
        }
        // 根目录不能枚举时导入必须失败；部分子目录无权限时保留可读的结果。
        catch (Exception ex) when (depth > 0 && (ex is IOException || ex is UnauthorizedAccessException))
        {
            DebugLog("scan skip: " + dir + " " + ex.Message);
        }
    }

    /// <summary>
    /// 手动清理：递归扫描一个目录，把「复制/移动出来的副本标记」还原成普通文件夹。
    /// 共享盘路径跳过（那里是跨电脑同步，不能当副本清掉）。
    /// 结果依次为扫描数、成功数、目录、失败数。无请求编号的旧 CLI 仍写 demark_result.txt。
    /// </summary>
    private static int RunDemark(string root, bool showResult, Guid? request = null)
    {
        if (string.IsNullOrEmpty(root))
        {
            return 1;
        }

        string norm;
        try { norm = Path.GetFullPath(Plain(root)); }
        catch { norm = Plain(root); }

        if (!Directory.Exists(Io(norm)))
        {
            DebugLog("demark: 目录不存在 " + norm);
            return 2;
        }

        if (!TryScanMarkedFolders(norm, out var found)) return 2;
        int n = 0, failed = 0;

        foreach (string f in found)
        {
            try
            {
                // 共享盘（UNC / 映射盘符）是跨电脑同步，不是副本，跳过
                if (IsNetworkPath(f)) { continue; }

                string ini = Path.Combine(Io(f), "desktop.ini");
                using (PathLock(ini))
                {
                    if (!HasMarkerIcon(ini) || !IsForeignMark(f, ini, out string owner)) continue;
                    if (EngineMain(new[] { "clear", "none", f, "quiet" }) != 0)
                    {
                        failed++;
                        DebugLog("demark: 未能还原 " + f);
                        continue;
                    }
                    n++;
                    DebugLog("demark: " + f + " <- " + owner);
                }
            }
            catch (Exception ex) { failed++; TryLog(ex); }
        }

        string summary = $"扫描到 {found.Count} 个标记，还原 {n} 个副本，失败 {failed} 个，跳过 {found.Count - n - failed} 个。";
        DebugLog("demark: " + summary + " " + norm);
        try
        {
            File.WriteAllLines(DemarkResultPath(request),
                new string[] { found.Count.ToString(), n.ToString(), norm, failed.ToString() },
                new UTF8Encoding(false));
        }
        catch (Exception ex) { TryLog(ex); return 6; }

        if (showResult)
        {
            try
            {
                string msg = summary + "\r\n\r\n" + norm;
#if FM_WINUI3
                NativeMessageBox(msg, "文件夹标记", 0x00000040);   // MB_ICONINFORMATION
#else
                WF.MessageBox.Show(msg, "文件夹标记", WF.MessageBoxButtons.OK, WF.MessageBoxIcon.Information);
#endif
            }
            catch { }
        }

        return failed == 0 ? 0 : 6;
    }

    private static string DemarkResultPath(Guid? request) => Path.Combine(DataDir(),
        request.HasValue ? $"demark_result-{request.Value:N}.txt" : "demark_result.txt");

    // 两个入口可能同时清理同一目录。每次独占一个结果文件，绝不展示前一次的统计。
    internal static (bool Ok, string Message) DemarkAndReadResult(string folder, Func<string, bool> run)
    {
        Guid request = Guid.NewGuid();
        string path = null;
        try
        {
            path = DemarkResultPath(request);
            bool ok = run(request.ToString("N"));
            string[] r = File.ReadAllLines(path, Encoding.UTF8);
            if (r.Length == 4 && SamePath(r[2], folder) && int.TryParse(r[0], out int found) && found >= 0
                && int.TryParse(r[1], out int restored) && restored >= 0 && int.TryParse(r[3], out int failed)
                && failed >= 0 && (long)restored + failed <= found)
            {
                ok &= failed == 0;
                string title = ok ? "扫描完成。" : "未全部完成，请检查文件占用和 refresh.log。";
                return (ok, $"{title}\n扫描到 {found} 个标记，还原 {restored} 个副本，失败 {failed} 个，跳过 {found - restored - failed} 个。\n{r[2]}");
            }
        }
        catch (Exception ex) { TryLog(ex); }
        finally { try { if (path != null) File.Delete(path); } catch (Exception ex) { TryLog(ex); } }
        return (false, "无法确认本次清理结果，请检查目录是否可访问，或查看 refresh.log。");
    }

    private static DateTime _lastAutoDemark = DateTime.MinValue;
    private static bool _lastAutoDemarkLoaded;
    private static DateTime _autoDemarkAfter = DateTime.MinValue;

    private static string AutoDemarkStampPath()
    {
        return Path.Combine(DataDirPath(), "last_autodemark.txt");
    }

    /// <summary>
    /// 上次扫描时间落到文件：不落盘的话每次重启守护都会当成「首次」全量扫一遍（实测 20 秒）。
    /// 落盘之后重启只需走增量。
    /// </summary>
    private static void LoadAutoDemarkStamp()
    {
        if (_lastAutoDemarkLoaded) { return; }
        _lastAutoDemarkLoaded = true;

        try
        {
            string p = AutoDemarkStampPath();
            if (!File.Exists(Io(p))) { return; }
            long ticks;
            if (long.TryParse(File.ReadAllText(Io(p)).Trim(), out ticks) && ticks > 0)
            {
                DateTime t = new DateTime(ticks, DateTimeKind.Utc);
                if (t <= DateTime.UtcNow) { _lastAutoDemark = t; }
            }
        }
        catch { }
    }

    private static void SaveAutoDemarkStamp()
    {
        try
        {
            File.WriteAllText(Io(AutoDemarkStampPath()),
                _lastAutoDemark.Ticks.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>
    /// 自动清理：把所有固定盘扫一遍，还原「从别处复制/移动过来」的副本标记。
    /// 只读目录项和 desktop.ini，不读文件内容；跳过系统/隐藏/依赖目录；
    /// 不用父目录 mtime 剪掉子树：深层复制并不会更新祖先的 mtime。
    /// </summary>
    private static int RunAutoDemark(bool force, CancellationToken stop = default)
    {
        if (!force && GetSettingInt("AutoCleanCopies", 1) == 0) { return 0; }

        LoadAutoDemarkStamp();
        // Full bounded traversal is needed for deep copies; throttle disk work.
        if (!force && DateTime.UtcNow - _lastAutoDemark < TimeSpan.FromMinutes(30)) { return 0; }

        DateTime started = DateTime.UtcNow;
        int scanned = 0, reverted = 0, failed = 0;
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                try
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) { continue; }
                    if (stop.IsCancellationRequested) return 0;
                    DemarkWalk(di.RootDirectory.FullName, 0, 8, ref scanned, ref reverted, ref failed, stop);
                }
                catch (Exception ex) { failed++; TryLog(ex); }
            }
        }
        catch (Exception ex) { failed++; TryLog(ex); }

        sw.Stop();
        if (stop.IsCancellationRequested) return 0; // 中途取消不能推进全盘清理时间戳
        _lastAutoDemark = started;
        SaveAutoDemarkStamp();

        if (force || failed > 0 || reverted > 0 || sw.ElapsedMilliseconds > 2000)
        {
            DebugLog("auto demark: 扫描 " + scanned.ToString() + " 个目录，还原 "
                + reverted.ToString() + " 个副本，失败 " + failed + " 个，用时 " + sw.ElapsedMilliseconds.ToString() + "ms");
        }
        return failed == 0 ? 0 : 6;
    }

    /// <summary>另一台电脑：导入共享盘上别人标好的文件夹，并立刻生成自己的缓存 ico</summary>
    private static int ImportRoot(string root)
    {
        if (string.IsNullOrEmpty(root))
        {
            return 1;
        }

        // 命令行传进来的 UNC/盘符路径可能混用 / 和 \，先规范化，
        // 免得存进 roots.txt 后扫盘和比较路径时对不上。
        string normRoot;
        try { normRoot = Path.GetFullPath(root); }
        catch (Exception ex) { TryLog(ex); return 2; }

        // 未绑定的目录只有在根目录可枚举后才保存。离线的已绑定根保留供以后重试。
        if (!TryScanMarkedFolders(normRoot, out var found)) return 2;
        AddRoot(normRoot);
        foreach (string f in found)
        {
            AddMarked(f);
        }

        int n = 0;
        foreach (string f in found)
        {
            try { if (RefreshOne(f, false)) { n++; } }
            catch { }
        }

        DebugLog("import: 发现 " + found.Count.ToString() + " 个标记，重建 " + n.ToString() + " 个缓存");
        return 0;
    }

#if FM_WINUI3
    internal static void RunResidentWatch(int seconds, CancellationToken stop, WaitHandle reload)
    {
        try { RunWatch(seconds, stop, reload); }
        catch (Exception ex) { TryLog(ex); }
    }
#endif

    // 仅在工作线程运行。停止和修改间隔均可唤醒长达一小时的等待。
    private static int RunWatch(int seconds, CancellationToken stop = default, WaitHandle reload = null)
    {
        using var m = new Mutex(true, "FolderMarkerWatchSingleton", out bool created);
        if (!created) return 0;
        if (stop.IsCancellationRequested) { m.ReleaseMutex(); return 0; }
        try
        {
            var signals = reload == null ? new[] { stop.WaitHandle } : new[] { stop.WaitHandle, reload };
            try
            {
                Directory.CreateDirectory(DataDirPath());
                File.WriteAllText(Io(WatchPidPath()), Environment.ProcessId.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { TryLog(ex); }

            lock (_refreshGate)
            {
                _rootScanSettingMinutes = Math.Max(1, GetSettingInt("RootScanMinutes", DefaultRootScanMinutes));
                _rootScanInterval = TimeSpan.FromMinutes(_rootScanSettingMinutes);
                _nextRootScanAt = DateTime.MinValue;
            }

            // 自动清理副本：首次安装（还没有时间戳）等 5 分钟避开开机高峰；
            // 之后先等 30 秒；RunAutoDemark 内部再按持久时间戳节流全量遍历。
            LoadAutoDemarkStamp();
            _autoDemarkAfter = _lastAutoDemark > DateTime.MinValue
                ? DateTime.UtcNow.AddSeconds(30)
                : DateTime.UtcNow.AddMinutes(5);

            // 关闭自动跟随时，开机仅修补缺损的缓存。显式手动重建仍可强制刷新。
            try { RefreshAll(null, GetSettingInt("AutoFollow", 1) != 0, stop); }
            catch (Exception ex) { DebugLog("watch 开机全量刷新失败: " + ex.Message); }
            if (stop.IsCancellationRequested) return 0;
            try { RebuildWatchers(ReadMarkedNormalized(), stop); }
            catch (Exception ex) { DebugLog("watch 建立 watcher 失败: " + ex.Message); }
            try { ReconcileFolderNotes(); }
            catch (Exception ex) { DebugLog("watch 备注恢复失败: " + ex.Message); }

            while (!stop.IsCancellationRequested)
            {
                // 每轮重读设置，设置页改完不用重启进程就能生效（最长等一轮）
                int iv = GetSettingInt("WatchInterval", seconds);
                if (iv < 10) { iv = 10; }
                if (iv > 3600) { iv = 3600; }

                // 只有用户真的改过设置才重置（大根自适应出的 30 分钟不该被打回）。
                // 同时把 deadline 清零，让新间隔立刻生效，不用等旧倒计时走完。
                int scanMin = Math.Max(1,
                    GetSettingInt("RootScanMinutes", DefaultRootScanMinutes));
                lock (_refreshGate)
                {
                    if (scanMin != _rootScanSettingMinutes)
                    {
                        _rootScanSettingMinutes = scanMin;
                        _rootScanInterval = TimeSpan.FromMinutes(scanMin);
                        _nextRootScanAt = DateTime.MinValue;
                    }
                }

                int signal = WaitHandle.WaitAny(signals, iv * 1000);
                if (signal == 0) break;
                if (signal == 1) continue;

                try { ReconcileFolderNotes(); }
                catch (Exception ex) { DebugLog("watch 备注恢复失败: " + ex.Message); }

                // 托盘里可暂停：暂停时只跳过巡检，watcher 即时响应照常
                if (GetSettingInt("Paused", 0) == 1) { continue; }

                try { RefreshAll(null, false, stop); }
                catch (Exception ex) { DebugLog("watch 巡检失败: " + ex.Message); }

                if (stop.IsCancellationRequested) break;
                // 每轮检查是否到期；完整遍历由 RunAutoDemark 节流到 30 分钟。
                try
                {
                    if (DateTime.UtcNow >= _autoDemarkAfter &&
                        (DateTime.UtcNow - _lastAutoDemark) > TimeSpan.FromMinutes(1))
                    {
                        RunAutoDemark(false, stop);
                    }
                }
                catch (Exception ex) { DebugLog("watch 自动清理副本失败: " + ex.Message); }

                if (stop.IsCancellationRequested) break;
                try { RebuildWatchers(ReadMarkedNormalized(), stop); }
                catch (Exception ex) { DebugLog("watch 重建 watcher 失败: " + ex.Message); }
            }
            return 0;
        }
        finally
        {
            StopWatchPump();
            lock (_refreshGate)
            {
                _rootScanSettingMinutes = -1;
                try { File.Delete(Io(WatchPidPath() + ".scan")); } catch { }
                try { File.Delete(Io(WatchPidPath())); } catch { }
            }
            m.ReleaseMutex();
        }
    }

    // ---------------- 即时响应：本地盘 FileSystemWatcher ----------------
    // 轮询能兜底但最慢要等一整个巡检周期；本地盘挂 watcher 后，
    // 文件夹内容一变 0.5 秒内就重建预览。网络盘（UNC）事件不可靠，交给轮询。

    private static readonly object _watchLock = new object();
    private static readonly Dictionary<string, FileSystemWatcher> _watchers =
        new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
    private static readonly object _pendingLock = new object();
    private static readonly Dictionary<string, DateTime> _pendingFolders =
        new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    /// <summary>把标记清单规范成绝对路径（和 RefreshAll 的口径一致）</summary>
    private static List<string> ReadMarkedNormalized()
    {
        List<string> list = new List<string>();
        foreach (string raw in ReadMarked())
        {
            string f = raw.Trim();
            if (f.Length == 0) { continue; }
            try { f = Path.GetFullPath(Plain(f)); } catch { continue; }
            list.Add(f);
        }
        return list;
    }

    private static void RebuildWatchers(List<string> folders, CancellationToken stop = default)
    {
        // 泵随 watcher 一起启动（守护进程和 selftest 都可能先建 watcher）
        StartWatchPump();

        lock (_watchLock)
        {
            List<string> dead = new List<string>();
            foreach (KeyValuePair<string, FileSystemWatcher> kv in _watchers)
            {
                if (stop.IsCancellationRequested) return;
                bool alive = false;
                foreach (string f in folders)
                {
                    if (SamePath(f, kv.Key)) { alive = true; break; }
                }
                if (!alive) { dead.Add(kv.Key); }
            }
            foreach (string k in dead)
            {
                try { _watchers[k].Dispose(); } catch { }
                _watchers.Remove(k);
            }

            foreach (string f in folders)
            {
                if (stop.IsCancellationRequested) return;
                if (_watchers.ContainsKey(f)) { continue; }
                if (f.StartsWith(@"\", StringComparison.Ordinal)) { continue; }   // UNC 交给轮询
                try
                {
                    FileSystemWatcher w = new FileSystemWatcher(Io(f))
                    {
                        IncludeSubdirectories = false,
                        InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                                       NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    w.Created += WatcherOnFsEvent;
                    w.Changed += WatcherOnFsEvent;
                    w.Deleted += WatcherOnFsEvent;
                    w.Renamed += WatcherOnFsEvent;
                    w.Error += WatcherOnFsError;
                    try { w.EnableRaisingEvents = true; }
                    catch { w.Dispose(); throw; }
                    _watchers[f] = w;
                }
                catch { }
            }
        }
    }
}

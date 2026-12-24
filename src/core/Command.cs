using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

// 单文件夹命令（set / clear / undo / pick）的实现。
// Main 只做分发；路径校验、图标选择、ini 写入、属性/时间戳还原都在这里。
// 从 FolderMarker.cs 拆出来 —— 这是整个程序最常改的一段。

internal static partial class Program
{
    private static void SavePreviousColor(string folder, string color)
    {
        if (string.IsNullOrEmpty(color) || FolderMarker.WinUI3.Services.CustomIconImage.IsToken(color)) return;
        try
        {
            string path = PrevColorPath(folder);
            Directory.CreateDirectory(Io(Path.GetDirectoryName(path)));
            File.WriteAllText(Io(path), color, new UTF8Encoding(false));
        }
        catch (Exception ex) { TryLog(ex); }
    }

    private static bool RestoreFailedMark(string ini, bool hadIni, List<string> original, FileAttributes? attributes)
    {
        try
        {
            if (hadIni)
            {
                if (!WriteIni(ini, original)) return false;
                if (attributes.HasValue) File.SetAttributes(ini, attributes.Value);
            }
            else if (File.Exists(ini))
            {
                if (!TryReadIni(ini, out var snapshot) || !HasMarkerIconLines(snapshot)) return false;
                File.SetAttributes(ini, FileAttributes.Normal);
                File.Delete(ini);
            }
            return true;
        }
        catch (Exception ex) { TryLog(ex); return false; }
    }

    /// <summary>
    /// 针对单个文件夹的命令（set / clear / undo / pick）。
    /// 路径校验、\?\ 长路径、返回码都收在这里，Main 只负责分发。
    /// </summary>
    private static int RunFolderCommand(string action, string color, string[] args)
    {
        string target = args[2];

        try
        {
            // 超过 MAX_PATH 的路径，.NET 的 Directory.Exists 会直接返回 false，
            // 只有加上 \\?\ 前缀才认。两种写法都试一次。
            if (!Directory.Exists(target) && !Directory.Exists(Io(target)))
            {
                // 以前这里静默 return 2，用户点完右键菜单毫无反应，根本不知道发生了什么
                ShowFailure("找不到这个文件夹：\r\n\r\n" + target + "\r\n\r\n它可能已经被删除、改名，或者所在磁盘/共享盘当前不可访问。");
                return 2;
            }

            string folder = Path.GetFullPath(target);
            if (folder.Length > 3)
            {
                folder = folder.TrimEnd('\\');
            }

            string ioFolder = Io(folder);
            string iniPath = Path.Combine(ioFolder, "desktop.ini");

            if (action == "set")
            {
                using (PathLock(iniPath))
                {
                int ci;
                double cHue, cSat;
                if (!ResolveColor(color, out ci, out cHue, out cSat))
                {
                    ShowFailure("不支持的颜色：" + color + "\r\n\r\n预设 7 色，或 #RRGGBB 自定义色。");
                    return 3;
                }
                color = color.ToLowerInvariant();
                bool isCustom = ci < 0;

                int style = FolderIconStyle;
                // 自定义色的纯色和预览共用同一缓存名。等判断完内容再生成，
                // 不能直接沿用上次换色前的壳或已经不该显示的 macOS 纸边。
                string iconPath;
                if (isCustom)
                {
                    iconPath = Path.Combine(CacheIconDir(), CacheIconName(folder, color));
                }
                else
                {
                    iconPath = FolderStyleIconPath(color);
                    if (!EnsureFolderStyleIcon(color))
                    {
                        ShowFailure("找不到内置图标文件：\r\n\r\n" + iconPath
                            + "\r\n\r\n安装目录里的 icons 被清理掉了，重新安装一次即可。");
                        return 4;
                    }
                }

                int hr;
                bool applied;
                bool fallbackWritten = true;
                bool renderedContent = false;
                string cacheIcoPath = null;
                DateTime nudgeBase = DateTime.MinValue;
                using (PathLock(iniPath))
                {
                    if (!TrySnapshotIni(iniPath, out bool hadIni, out var snapshot)) return 6;
                    if (File.Exists(iniPath + ".fm_tmp")) return 6;
                    var iniAttrs = CaptureIniAttributes(iniPath);
                    FolderState before = FolderState.Capture(ioFolder);
                    if (!before.Valid) return 6;
                    FolderState stored = OriginalState(snapshot, before);
                    string previous = ReadIconResourceLines(snapshot);
                    TryParseMarker(previous, out _, out string previousColor, out _);
                    int iconIndex = NextStyleIconIndex(previous, style);

                    // Win10 文件夹预览将最多两个原生 Shell 缩略图和一个内层文件夹叠在 imageres 5/6 两层之间
                    // 合成「彩色外壳 + 内容预览」。ico 只写进本机缓存，绝不落到共享盘文件夹里。
                    // 普通文件夹仍然直接用安装包里现成的纯色 ico。
                    string cacheIconName = null;
                    if (HasThumbnailContent(folder))
                    {
                        string cname = CacheIconName(folder, color);
                        string cpath = Path.Combine(CacheIconDir(), cname);
                        string built = TryBuildThumbnailIcon(folder, color, cpath);
                        if (built != null)
                        {
                            renderedContent = true;
                            iconPath = built;
                            cacheIconName = cname;
                            cacheIcoPath = cpath;
                        }
                        else
                        {
                            DebugLog("thumb skip: 合成失败，退回纯色图标 " + folder);
                        }
                    }
                    if (isCustom && !renderedContent) BuildPlainCustomIco(iconPath, cHue, cSat);
                    // 新共享标记从一开始就分配独立文件名，即使当前电脑只显示纯色，
                    // 另一台电脑也能在本地显示纸边或缩略图而不需要改写共享标记。
                    if (!isCustom && !renderedContent && IsNetworkPath(folder))
                    {
                        cacheIconName = CacheIconName(folder, color);
                        cacheIcoPath = Path.Combine(CacheIconDir(), cacheIconName);
                        StoreImportedFile(cacheIcoPath, File.ReadAllBytes(Io(iconPath)));
                        iconPath = cacheIcoPath;
                    }

                    string icoName = Path.GetFileName(iconPath);
                    System.Diagnostics.Stopwatch swStep = System.Diagnostics.Stopwatch.StartNew();
                    // 先登记，再写 Shell。清单忙时不能留下无法追踪的标记。
                    bool added = AddMarked(folder);
                    try { hr = ApplyIcon(folder, iconPath, iconIndex); }
                    catch (Exception ex)
                    {
                        TryLog(ex);
                        if (RestoreFailedMark(iniPath, hadIni, snapshot, iniAttrs) && added) RemoveMarked(folder);
                        KeepInvisible(ioFolder, before, clearing: true);
                        return 6;
                    }
                    long tApi = swStep.ElapsedMilliseconds;

                    // shell 也可能"返回成功但其实没写进去"（例如目录 ACL 拒绝写入，
                    // 它内部把错误吞掉了）。所以不看返回码，直接看 ini 里到底有没有这条图标。
                    if (hr != 0 || !MarkApplied(iniPath, icoName))
                    {
                        DebugLog("api set hr=0x" + hr.ToString("X8") + " no-icon-in-ini -> legacy for " + folder);
                        fallbackWritten = WriteMark(iniPath, iconPath, folder, iconIndex);
                    }

                    // SHGetSetFolderCustomSettings 写的是本机绝对路径（含用户名/盘符），
                    // 换台电脑就找不到文件。改写成 %LOCALAPPDATA% 环境变量形式：
                    // 两台电脑各自解析到自己的缓存/安装目录，共享盘上同一份 desktop.ini 都能用。
                    string envRel;
                    if (cacheIconName != null || isCustom)
                    {
                        if (cacheIconName == null)
                        {
                            // 自定义纯色：ico 也在 cache，让缓存+签名机制接管
                            cacheIconName = CacheIconName(folder, color);
                            cacheIcoPath = iconPath;
                        }
                        envRel = "cache" + Path.DirectorySeparatorChar + cacheIconName;
                    }
                    else
                    {
                        envRel = "icons" + Path.DirectorySeparatorChar + color + ".ico";
                    }

                    bool envPathWritten = RewriteIconAsEnvPath(iniPath, icoName, envRel, iconIndex);

                    // 颜色替换图片时，同时提交恢复记录并移除内嵌图片。
                    applied = fallbackWritten && envPathWritten && MarkApplied(iniPath, icoName);
                    if (applied)
                    {
                        // Shell 有时会截断其他段；只接受它的图标变更，其余字段来自原始快照。
                        var updated = SetIconResource(StripMarkKeys(snapshot), IndexedIcon(@"%LOCALAPPDATA%\FolderMarker\" + envRel, iconIndex));
                        applied = WriteIni(iniPath, WithOriginalState(updated, stored));
                    }
                    if (!applied)
                    {
                        if (RestoreFailedMark(iniPath, hadIni, snapshot, iniAttrs) && added) RemoveMarked(folder);
                        KeepInvisible(ioFolder, before, clearing: true);
                        NotifyFolder(folder);
                        ShowFailure("无法为这个文件夹设置图标，请检查文件夹权限或稍后重试。");
                        return 6;
                    }
                    SavePreviousColor(folder, previousColor);

                    // 挪时间的基准：如果当前时间和「最初标记前」的记录只差几秒，
                    // 说明差的那点就是我们自己挪出来的，基准回到最初值，避免越换色越偏。
                    nudgeBase = before.WriteUtc;
                    if (stored.Valid)
                    {
                        double drift = (before.WriteUtc - stored.WriteUtc).TotalSeconds;
                        if (drift >= 0 && drift < 10)
                        {
                            nudgeBase = stored.WriteUtc;
                        }
                    }

                    // shell 会把文件夹标成「只读」并把时间戳刷成现在。
                    // 用户看属性面板会以为文件夹被动过，这里全部还原。
                    swStep.Restart();
                    KeepInvisible(ioFolder, before);
                    if (!string.IsNullOrWhiteSpace(ReadShellKey(snapshot, "InfoTip")))
                    {
                        // Explorer's native Comment column is backed by InfoTip and
                        // requires the Shell ReadOnly customization bit to remain set.
                        try
                        {
                            DirectoryInfo noteFolder = new DirectoryInfo(ioFolder);
                            noteFolder.Attributes |= FileAttributes.ReadOnly;
                            Directory.SetLastAccessTimeUtc(ioFolder, before.AccessUtc);
                            Directory.SetLastWriteTimeUtc(ioFolder, before.WriteUtc);
                        }
                        catch { }
                    }
                    if (tApi > 80 || swStep.ElapsedMilliseconds > 80)
                    {
                        DebugLog("slow set api=" + tApi + "ms restore=" + swStep.ElapsedMilliseconds + "ms " + folder);
                    }
                }

                // 缩略图 / 图标缓存都以路径为键，统一通知一次让资源管理器重读。
                // 以前只在 hr != 0 时通知、其余靠「同名覆盖 ico 会自动换图」，
                // 实测「文件夹本来就有缩略图」时并不可靠。
                NotifyFolder(folder);

                // 通知之后再挪时间：顺序很关键。资源管理器的「文件夹缩略图缓存」
                // 键是「路径 + 修改时间（2 秒粒度）」，标记本身不会让它失效，
                // 旧的那张「黄壳 + 内容」会继续命中，用户以为图标没换。
                // 先通知（窗口重绘一次）再挪 2~4 秒，缓存立刻作废，下一次绘制
                // 就只能用我们写的图标。时间只显示到分钟，看不出来。
                if (nudgeBase != DateTime.MinValue)
                {
                    NudgeWriteTime(folder, nudgeBase, 1 + ValidColorIndex(color));
                }

                if (cacheIcoPath != null)
                {
                    // 属性和时间戳在上面已还原（再往后挪了几毫秒），此时再写签名，
                    // 守护进程第一次巡检才不会因为 mtime 对不上白重画一次。
                    WriteCacheSig(cacheIcoPath, style == FolderMarker.WinUI3.Services.FolderIconStylePolicy.MacOS
                        ? MacContentSignature(renderedContent) : ContentSignature(folder));
                }

                return 0;
                }
            }

            if (action == "clear")
            {
                using (PathLock(iniPath))
                {
                bool cleared = ClearOne(folder);

                if (cleared)
                {
                    RemoveMarked(folder);
                    return 0;
                }

                ShowFailure("无法清除这个文件夹的标记。\r\n\r\n可能是没有写入权限，或者这个位置不支持修改文件夹图标。");
                return 6;
                }
            }

            // 恢复上次颜色：把 set 前记下的颜色 token 原样再来一次 set
            if (action == "undo")
            {
                string prev = ReadPrevColor(folder);
                if (string.IsNullOrEmpty(prev))
                {
                    ShowFailure("没有可恢复的上次颜色。\r\n\r\n这个文件夹还没有换过色。");
                    return 1;
                }

                return EngineMain(new string[] { "set", prev, folder, "quiet" });
            }


            // 自定义颜色取色器：原版 WPF 窗口只在 FM_WPF 构建里有。
            // 3.0 的取色由 WinUI 3 管理台负责，命令行 pick 直接返回不支持。
            if (action == "pick")
            {
#if FM_WPF
                string picked = ColorPickerWindow.Pick(folder);
                if (string.IsNullOrEmpty(picked))
                {
                    return 0;
                }
                return EngineMain(new string[] { "set", picked, folder, "quiet" });
#else
                return 5;
#endif
            }

            return 5;
        }
        catch (Exception ex)
        {
            TryLog(ex);
            ShowFailure("操作未完成，请检查标记清单及文件夹是否被占用。\r\n\r\n" + ex.Message);
            return 99;
        }
    }
}

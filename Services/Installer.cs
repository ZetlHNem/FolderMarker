using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    internal sealed class InstallProgress
    {
        public string Step = "";
        public string Detail = "";
        public double Percent;
    }

    /// <summary>
    /// 安装 / 卸载的全部落地操作。
    /// 3.0 之前这些是 Inno Setup 脚本里的 [Files] / [Registry] / [Code]；
    /// 为了让安装器和卸载器都长成 WinUI 3，把逻辑搬到 C# 里，安装包退化成
    /// 「解压到临时目录 + 拉起本程序」，行为与原脚本逐条对齐。
    /// </summary>
    internal static class Installer
    {
        public const string AppName = "文件夹标记";
        public const string Publisher = "FolderMarker";
        public const string Version = "3.3.2";
        public const int ShellExtVer = 25;   // v25: canonical FolderMarker.exe command target

        /// <summary>老版本 Inno 生成的卸载项，升级时要摘掉，否则「应用和功能」里会留一条死链。</summary>
        private const string OldInnoKey =
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A5C21-7B4D-4E96-9A1E-2D6C4B8F0A31}_is1";

        private const string UninstallKey =
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FolderMarker";

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string MenuRoot = @"Software\Classes\Directory\shell\FolderMarker";

        private static readonly string[] ColorTokens = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };
        private static readonly string[] ColorTitles = { "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "灰色" };

        public static string LocalAppData =>
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        public static string InstallDir => Path.Combine(LocalAppData, "Programs", "FolderMarker");
        public static string DataDir => Path.Combine(LocalAppData, "FolderMarker");
        public static string ExePath => Path.Combine(InstallDir, AppIdentity.ExecutableName);

        public static bool IsInstalled
        {
            get
            {
                if (!File.Exists(ExePath)) return false;
                using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
                return key != null;
            }
        }

        // ================= 安装 =================

        // 返回 null 表示全部成功；仅新版菜单失败时保留程序、经典菜单和卸载入口。
        public static string Install(string payload, string target, bool desktopIcon,
                                   IProgress<InstallProgress> progress, CancellationToken ct)
        {
            // 1. 复制程序文件（占进度的 5% ~ 78%）
            var files = EnumeratePayload(payload).ToList();
            var names = files.Select(f => Path.GetRelativePath(payload, f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string required in InstallPolicy.MenuFiles.Append(AppIdentity.ExecutableName).Append(UninstallEntry.FileName))
                if (!names.Contains(required) || new FileInfo(Path.Combine(payload, required)).Length == 0)
                    throw new IOException($"安装包缺少或损坏：{required}，未修改已安装文件。");

            // 必须在覆盖文件前判断是否为升级，不能把刚复制的 exe 当成旧安装。
            bool upgrade = File.Exists(Path.Combine(target, AppIdentity.ExecutableName))
                || File.Exists(Path.Combine(target, AppIdentity.LegacyProcessName + ".exe"))
                || File.Exists(Path.Combine(DataDir, AppIdentity.ExecutableName));
            using (var previous = Registry.CurrentUser.OpenSubKey(UninstallKey))
            using (var legacy = Registry.CurrentUser.OpenSubKey(OldInnoKey))
                upgrade |= previous != null || legacy != null;
            var copies = new List<(string Source, string Target)>();
            int folderIconStyle = Engine.FolderIconStyle;
            string[] folderColors = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };
            long total = 0;
            foreach (var f in files)
            {
                total += new FileInfo(f).Length;
                copies.Add((f, Path.Combine(target, Path.GetRelativePath(payload, f))));
            }
            string iconsSrc = Path.Combine(payload, "icons");
            if (Directory.Exists(iconsSrc))
            {
                foreach (var ico in Directory.GetFiles(iconsSrc, "*.ico"))
                {
                    string name = Path.GetFileNameWithoutExtension(ico);
                    // The selected Win10/macOS shells share the stable icons\\<color>.ico paths.
                    // Keep them intact during upgrades instead of replacing them with the bundled assets.
                    if (folderIconStyle != FolderIconStylePolicy.Default
                        && folderColors.Contains(name, StringComparer.OrdinalIgnoreCase))
                        continue;
                    total += new FileInfo(ico).Length;
                    copies.Add((ico, Path.Combine(DataDir, "icons", Path.GetFileName(ico))));
                }
            }
            ct.ThrowIfCancellationRequested();
            Report(progress, "正在停止运行中的程序…", "", 1);
            KillInstances();

            // 首装或缺少旧包的恢复文件时不主动注销；若 DLL 被锁，交给文件事务安全失败。
            bool canRestore = InstallPolicy.MenuFiles.All(name => File.Exists(Path.Combine(target, name)));
            string shellDll = Path.Combine(target, "FolderMarker.Shell.dll");
            bool infoTipWasRegistered = InfoTipRegistration.IsRegisteredTo(target);
            if (infoTipWasRegistered)
                InfoTipRegistration.Unregister();

            if (canRestore && !ExplorerGuard.ReleaseShellExtension(shellDll,
                progress, (step, detail, pct) => Report(progress, step, detail, pct)))
            {
                if (infoTipWasRegistered)
                    InfoTipRegistration.Register(target);
                throw new OperationCanceledException("已取消释放菜单扩展。");
            }

            bool menuWasUnregistered = canRestore && ExplorerGuard.UnregisteredThisRun;
            InstallPolicy.CopyWithRecovery(() =>
            {
                Report(progress, "正在复制程序文件…", "0 / " + copies.Count, 5);
                PayloadCopy.Copy(copies, ct, (index, done) =>
                {
                    int pct = 5 + (int)(75.0 * (total > 0 ? (double)done / total : (double)index / copies.Count));
                    if (index % 8 == 0 || index == copies.Count)
                        Report(progress, "正在复制程序文件…", index + " / " + copies.Count, pct);
                });
            }, menuWasUnregistered || infoTipWasRegistered, () =>
            {
                if (menuWasUnregistered)
                {
                    Report(progress, "正在恢复旧版右键菜单…", "", 0);
                    InstallShellExtension(target, null, restoring: true);
                    ExplorerGuard.ReloadExplorerIfNeeded();
                }
                if (infoTipWasRegistered)
                    InfoTipRegistration.Register(target);
            });

            // 3. 老布局清理：2.x 把程序文件直接铺在数据目录里
            Report(progress, "正在清理旧版本残留…", "", 83);
            CleanLegacyLayout();

            // 4. 注册表：开机自启 + 经典右键菜单
            Report(progress, "正在注册右键菜单…", "", 86);
            WriteRegistry(target, upgrade);

            // 5. 快捷方式
            Report(progress, "正在创建快捷方式…", "", 88);
            CreateShortcuts(target, desktopIcon);

            // 6. 菜单扩展（证书 + sparse 包）
            Report(progress, "正在注册资源管理器菜单…", "证书", 90);
            string menuError = RegisterMenu(target, progress);

            // 7. 卸载项
            Report(progress, "正在写入卸载信息…", "", 97);
            WriteUninstallEntry(target);
            AppIdentity.RemoveLegacyProgramFiles(target);

            // 8. 刷新图标缓存。安装结束保留成功页，由用户点击完成退出；
            //    不在这里自动启动管理窗口。
            Report(progress, "正在刷新图标缓存…", "", 99);
            RefreshIconCache();

            Report(progress, menuError == null ? "安装完成" : "新版右键菜单未注册", menuError ?? "", 100);
            return menuError;
        }

        internal static string RegisterMenu(string target, IProgress<InstallProgress> progress)
        {
            string error = null;
            try
            {
                // IQueryInfo is a classic per-user Shell association. Register it
                // independently of the optional Win11 sparse package so the
                // hover note still works when package deployment is unavailable.
                InfoTipRegistration.Register(target);
            }
            catch (Exception ex)
            {
                error = "悬停备注提示注册失败：" + ex.Message;
            }

            try
            {
                InstallShellExtension(target, progress);
                return error;
            }
            catch (Exception ex)
            {
                string menuError = ex.Message;
                return string.IsNullOrEmpty(error) ? menuError : error + Environment.NewLine + menuError;
            }
            finally
            {
                // 无论注册成功还是失败，都要让安装专用 helper 恢复 Explorer。
                ExplorerGuard.ReloadExplorerIfNeeded();
            }
        }

        // ================= 卸载 =================

        /// <summary>
        /// 卸载。返回 true 表示「程序目录还在，需要在窗口关闭后再删」——
        /// 我们自己就运行在那个目录里，运行中删不掉。
        /// </summary>
        public static void Uninstall(IProgress<InstallProgress> progress, CancellationToken ct)
        {
            Report(progress, "正在停止运行中的程序…", "", 3);
            KillInstances();

            // 1. 还原所有已标记文件夹 —— 必须在删数据之前
            Report(progress, "正在还原已标记的文件夹…", "这一步可能要几秒", 8);
            string exe = ExePath;
            if (!File.Exists(exe))
                throw new IOException("找不到还原程序，已停止卸载并保留全部数据。");
            using (var p = Process.Start(new ProcessStartInfo(exe, "cleanup none")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = InstallDir
            }))
            {
                if (p == null) throw new IOException("无法启动还原程序，已停止卸载。");
                if (!p.WaitForExit(120000))
                {
                    try { p.Kill(); } catch { }
                    throw new IOException("还原超时，已停止卸载并保留数据。请检查共享盘连接后重试。");
                }
                if (p.ExitCode != 0)
                    throw new IOException("部分文件夹未能还原，已停止卸载并保留数据。请连接共享盘并检查写入权限后重试。");
            }

            ct.ThrowIfCancellationRequested();

            // 2. 新版右键菜单来自 sparse 包。包不摘掉的话它会一直挂在 Win11 主菜单里，
            //    点下去没反应（DLL 已经被删了）。实测 Remove-AppxPackage 只要 1 秒多，
            //    但 shell 扩展被资源管理器加载时可能卡住，所以给 20 秒上限。
            Report(progress, "正在移除资源管理器菜单…", "新版右键菜单", 48);
            RemoveAppxPackage();

            // 3. 注册表
            Report(progress, "正在移除右键菜单…", "经典菜单", 55);
            RemoveRegistry();

            // 3. 快捷方式
            Report(progress, "正在删除快捷方式…", "", 62);
            RemoveShortcuts();

            // 4. 用户数据
            Report(progress, "正在清理本机数据…", "", 70);
            CleanDataDir();

            // 5. 图标缓存
            Report(progress, "正在刷新图标缓存…", "", 88);
            RefreshIconCache();

            Report(progress, "卸载完成", "", 100);
        }

        /// <summary>
        /// 真正删除程序目录。调用后本进程仍然活着，但它的 exe 已改名为 *.fm-old；
        /// 剩余文件交给 cmd 延时清理（4 秒后本进程已退出，全部可删）。
        /// </summary>
        public static void RemoveProgramDirDeferred()
        {
            try
            {
                if (!Directory.Exists(InstallDir)) return;

                // 自己的当前目录就是这个文件夹的话，Windows 不允许删它，
                // 连下面 rmdir 的子进程也会继承这个 CWD 而失败。先挪走。
                try { Directory.SetCurrentDirectory(Path.GetTempPath()); } catch { }

                foreach (var f in Directory.GetFiles(InstallDir, "*", SearchOption.AllDirectories))
                {
                    try { File.Delete(f); }
                    catch
                    {
                        // 被占用的（我们自己）改名，绕开删除失败
                        try { File.Move(f, f + ".fm-old"); } catch { }
                    }
                }

                try
                {
                    Directory.Delete(InstallDir, true);
                    return;   // 全删干净了，不用延时
                }
                catch { }

                // 还剩下本进程占用的那几个：等我们退出后再删
                Process.Start(new ProcessStartInfo("cmd.exe",
                    "/c ping 127.0.0.1 -n 4 >nul & rmdir /s /q \"" + InstallDir + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath(),
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }
        }

        // ================= 静默卸载 =================

        /// <summary>静默卸载（QuietUninstallString 用）：无窗口，跑完就把自己所在目录延后清掉。</summary>
        public static void UninstallQuiet()
        {
            Uninstall(new NullProgress(), CancellationToken.None);
            RemoveProgramDirDeferred();
        }

        private sealed class NullProgress : IProgress<InstallProgress>
        {
            public void Report(InstallProgress value) { }
        }

        // ================= 细节 =================

        private static void Report(IProgress<InstallProgress> progress, string step, string detail, double pct)
        {
            try
            {
                progress?.Report(new InstallProgress { Step = step, Detail = detail, Percent = pct });
            }
            catch { }
        }

        private static IEnumerable<string> EnumeratePayload(string payload)
        {
            var skipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "verify_shots", "obj", "bin" };
            var skipExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { ".pdb", ".log", ".dmp", ".ilk", ".obj", ".tmp" };

            foreach (var f in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(payload.Length).TrimStart(Path.DirectorySeparatorChar);
                string top = rel.Split(Path.DirectorySeparatorChar)[0];
                if (skipDirs.Contains(top)) continue;
                if (skipExt.Contains(Path.GetExtension(f))) continue;
                if (string.Equals(Path.GetFileName(f), "createdump.exe", StringComparison.OrdinalIgnoreCase)) continue;
                yield return f;
            }
        }

        private static void KillInstances()
        {
            foreach (var name in new[] { AppIdentity.ProcessName, AppIdentity.LegacyProcessName })
            foreach (var p in Process.GetProcessesByName(name))
            {
                if (p.Id == Environment.ProcessId) continue;
                try
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch { }
            }
            Thread.Sleep(200);
        }

        private static void WriteRegistry(string dir, bool upgrade)
        {
            string exe = Path.Combine(dir, AppIdentity.ExecutableName);
            string icons = Path.Combine(dir, "icons");

            // 0 彩色 / 1 白色 / 2 黑色 / 3 跟随系统菜单（解析后再选资源）。
            // 彩色/跟随系统的调色板按菜单背景选择 H/L，其他项沿用样式设置。
            // 白色/黑色：颜色圆点保持彩色，其余用 submenu/ 下保留细节的单色版。
            int menuStyle = 0;
            try
            {
                string settings = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FolderMarker", "settings.txt");
                if (File.Exists(settings))
                {
                    foreach (var line in File.ReadAllLines(settings, System.Text.Encoding.UTF8))
                    {
                        var t = line.Split('=');
                        if (t.Length == 2 && t[0].Trim() == "MenuIconStyle")
                        { int.TryParse(t[1].Trim(), out menuStyle); break; }
                    }
                }
            }
            catch { }
            var menuEntries = MenuIconRegistry.Entries(icons, menuStyle, File.Exists,
                IconStylePolicy.ReadDark(taskbar: false));
            menuStyle = IconStylePolicy.Menu(menuStyle);
            string subIcons = Path.Combine(icons, "submenu");
            string monoSuffix = menuStyle == 1 ? "white" : menuStyle == 2 ? "black" : null;
            // 通用图标（palette/clear/manage/pick/undo）：彩色用原版，单色用保留细节版
            Func<string, string> subIcon = name => {
                if (monoSuffix != null)
                {
                    string mono = Path.Combine(subIcons, name + "-" + monoSuffix + ".ico");
                    if (File.Exists(mono)) return mono;
                }
                return Path.Combine(icons, name + ".ico");
            };
            // 颜色圆点：不管什么模式都保持彩色
            Func<string, string> colorIcon = token => {
                return Path.Combine(icons, token + ".ico");
            };

            using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (run == null) throw new IOException("无法访问开机启动设置。");
                var startup = InstallPolicy.Startup(upgrade, run.GetValue("FolderMarker") != null,
                    run.GetValue("FolderMarkerCache") != null, run.GetValue("FolderMarkerTray") != null);
                if (startup.Enabled) run.SetValue("FolderMarker", $"\"{exe}\" boot", RegistryValueKind.String);
                if (startup.Tray.HasValue) Engine.TrayResident = startup.Tray.Value;
                run?.DeleteValue("FolderMarkerCache", false);
                run?.DeleteValue("FolderMarkerTray", false);
            }

            // Static cascading menus activate ExplorerCommandHandler in-process.
            // The sparse package's SurrogateServer only supplies LOCAL_SERVER;
            // without this registration an invalid child truncates the cascade.
            using (var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
                ClassicIconRegistration.Register(classes, dir);

            // 经典菜单（「显示更多选项」里的三级结构）。
            // 新版主菜单由 sparse 包的 COM Verb 提供，两者共存，DLL 会拦住重复的 COM 项。
            using (var root = Registry.CurrentUser.CreateSubKey(MenuRoot))
            {
                if (root == null) return;
                root.SetValue("MUIVerb", AppName, RegistryValueKind.String);
                // 快捷菜单图标按 MenuIconStyle 设置选对应的 ico
                string menuIconStyle = MenuIconStyleFile(icons, menuStyle);
                root.SetValue("Icon", menuIconStyle, RegistryValueKind.String);
                // 必须空字符串：本地 shell\ 子键靠 Windows 自动枚举，
                // 写成 verb 列表会被当成 CommandStore 名字解析，结果菜单点开是空的
                root.SetValue("SubCommands", "", RegistryValueKind.String);

                using (var colors = root.CreateSubKey(@"shell\1_colors"))
                {
                    colors.SetValue("MUIVerb", "颜色", RegistryValueKind.String);
                    colors.SetValue("Icon", menuEntries[@"shell\1_colors"], RegistryValueKind.String);
                    colors.SetValue("SubCommands", "", RegistryValueKind.String);

                    for (int i = 0; i < ColorTokens.Length; i++)
                    {
                        using (var c = colors.CreateSubKey(@"shell\" + (i + 1) + "_" + ColorTokens[i]))
                        {
                            c.SetValue("MUIVerb", ColorTitles[i], RegistryValueKind.String);
                            c.SetValue("Icon", colorIcon(ColorTokens[i]), RegistryValueKind.String);
                            using (var cmd = c.CreateSubKey("command"))
                                cmd.SetValue("", "\"" + exe + "\" set " + ColorTokens[i] + " \"%1\"", RegistryValueKind.String);
                        }
                    }

                    using (var pick = colors.CreateSubKey(@"shell\8_pick"))
                    {
                        pick.SetValue("MUIVerb", "自定义颜色", RegistryValueKind.String);
                        pick.SetValue("Icon", subIcon("pick"), RegistryValueKind.String);
                        using (var cmd = pick.CreateSubKey("command"))
                            cmd.SetValue("", "\"" + exe + "\" pick none \"%1\"", RegistryValueKind.String);
                    }

                    using (var undo = colors.CreateSubKey(@"shell\9_undo"))
                    {
                        undo.SetValue("MUIVerb", "恢复上次颜色", RegistryValueKind.String);
                        undo.SetValue("Icon", subIcon("undo"), RegistryValueKind.String);
                        using (var cmd = undo.CreateSubKey("command"))
                            cmd.SetValue("", "\"" + exe + "\" undo none \"%1\"", RegistryValueKind.String);
                    }
                }

                // 1.x 版本已经写过 2_clear / 3_manage / 4_note；先移除旧键，
                // 再写入新的相对顺序，避免升级后出现重复的清除或备注菜单项。
                foreach (var oldKey in new[] { @"shell\2_clear", @"shell\3_manage", @"shell\4_note" })
                    root.DeleteSubKeyTree(oldKey, false);

                using (var note = root.CreateSubKey(@"shell\2_note"))
                {
                    note.SetValue("", "添加备注", RegistryValueKind.String);
                    note.SetValue("Icon", subIcon("note"), RegistryValueKind.String);
                    using (var cmd = note.CreateSubKey("command"))
                        cmd.SetValue("", "\"" + exe + "\" note \"%1\"", RegistryValueKind.String);
                }

                using (var clear = root.CreateSubKey(@"shell\3_clear"))
                {
                    clear.SetValue("", "清除标记", RegistryValueKind.String);
                    clear.SetValue("Icon", subIcon("clear"), RegistryValueKind.String);
                    using (var cmd = clear.CreateSubKey("command"))
                        cmd.SetValue("", "\"" + exe + "\" clear none \"%1\"", RegistryValueKind.String);
                }

                using (var custom = root.CreateSubKey(@"shell\1_icon"))
                {
                    custom.SetValue("MUIVerb", "自定义图标", RegistryValueKind.String);
                    custom.SetValue("Icon", menuEntries[@"shell\1_icon"], RegistryValueKind.String);
                    custom.SetValue("MultiSelectModel", "Player", RegistryValueKind.String);
                    // IExplorerCommand receives the full IShellItemArray once, unlike
                    // a "%1" command which would open one picker per selected folder.
                    custom.SetValue("ExplorerCommandHandler", ClassicIconRegistration.ClassId, RegistryValueKind.String);
                }

                using (var manage = root.CreateSubKey(@"shell\4_manage"))
                {
                    manage.SetValue("", "管理", RegistryValueKind.String);
                    manage.SetValue("Icon", subIcon("manage"), RegistryValueKind.String);
                    using (var cmd = manage.CreateSubKey("command"))
                        cmd.SetValue("", "\"" + exe + "\" ui", RegistryValueKind.String);
                }


            }

            CleanLegacyMenuKeys();
        }

        /// <summary>旧版用扁平键名（按字母序显示）和另一套二级编号，升级时统一摘掉。</summary>
        private static void CleanLegacyMenuKeys()
        {
            string[] dead =
            {
                "shell\\red", "shell\\orange", "shell\\yellow", "shell\\green", "shell\\blue",
                "shell\\purple", "shell\\gray", "shell\\clear", "shell\\manage", "shell\\undo",
                "shell\\pick", "shell\\3_pick", "shell\\4_undo", "shell\\5_clear", "shell\\6_manage"
            };

            foreach (var sub in dead)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(MenuRoot + "\\" + sub, false); }
                catch { }
            }

            // 1.5.5 及以前在「文件夹空白处」也挂过一份，现在只要文件夹本身
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(
                    @"Software\Classes\Directory\Background\shell\FolderMarker", false);
            }
            catch { }
        }

        /// <summary>使用与子项相同的已解析样式，避免安装时父/子项读到不同状态。</summary>
        private static string MenuIconStyleFile(string icons, int style)
        {
            string name = style == 1 ? "menu-white.ico" : style == 2 ? "menu-black.ico" : "menu.ico";
            string path = Path.Combine(icons, name);
            return File.Exists(path) ? path : Path.Combine(icons, "menu.ico");
        }

        private static void CreateShortcuts(string dir, bool desktopIcon)
        {
            string exe = Path.Combine(dir, AppIdentity.ExecutableName);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            MakeShortcut(Path.Combine(programs, AppName + ".lnk"), exe, dir);

            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string lnk = Path.Combine(desktop, AppName + ".lnk");
            if (desktopIcon) MakeShortcut(lnk, exe, dir);
            else { try { if (File.Exists(lnk)) File.Delete(lnk); } catch { } }
        }

        private static void MakeShortcut(string lnkPath, string target, string workDir)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                dynamic shell = Activator.CreateInstance(t);
                dynamic lnk = shell.CreateShortcut(lnkPath);
                lnk.TargetPath = target;
                lnk.WorkingDirectory = workDir;
                lnk.IconLocation = target + ",0";
                lnk.Description = "给文件夹加颜色";
                lnk.Save();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("快捷方式失败: " + ex.Message);
            }
        }

        private static void RemoveShortcuts()
        {
            try
            {
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string a = Path.Combine(programs, AppName + ".lnk");
                if (File.Exists(a)) File.Delete(a);
            }
            catch { }

            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string b = Path.Combine(desktop, AppName + ".lnk");
                if (File.Exists(b)) File.Delete(b);
            }
            catch { }
        }

        private static void WriteUninstallEntry(string dir)
        {
            string exe = Path.Combine(dir, AppIdentity.ExecutableName);
            try { Registry.CurrentUser.DeleteSubKeyTree(OldInnoKey, false); } catch { }

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                if (k == null) return;
                k.SetValue("DisplayName", AppName, RegistryValueKind.String);
                k.SetValue("DisplayVersion", Version, RegistryValueKind.String);
                k.SetValue("DisplayIcon", exe, RegistryValueKind.String);
                k.SetValue("Publisher", Publisher, RegistryValueKind.String);
                k.SetValue("InstallLocation", dir, RegistryValueKind.String);
                UninstallEntry.WriteCommands(k, dir);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                try { k.SetValue("EstimatedSize", (int)(DirSize(dir) / 1024), RegistryValueKind.DWord); } catch { }
            }

            UninstallEntry.RemoveLegacyFiles(dir);
        }

        private static long DirSize(string dir)
        {
            try
            {
                return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
            }
            catch { return 0; }
        }

        /// <summary>摘掉 sparse 菜单包；卡住也不能挡住卸载，所以有超时。</summary>
        private static void RemoveAppxPackage()
        {
            try
            {
                string sh = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                if (!File.Exists(sh)) return;
                ExecSilent(sh,
                    "-NoProfile -NonInteractive -Command \"Get-AppxPackage -Name FolderMarkerShell | " +
                    "Remove-AppxPackage -ErrorAction SilentlyContinue\"", 20000);
            }
            catch { }
        }

        private static void RemoveRegistry()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(MenuRoot, false); } catch { }
            InfoTipRegistration.Unregister();
            try
            {
                using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
                if (classes != null) ClassicIconRegistration.Unregister(classes);
            }
            catch { }
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(
                    @"Software\Classes\Directory\Background\shell\FolderMarker", false);
            }
            catch { }

            try
            {
                using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    run?.DeleteValue("FolderMarker", false);
                    run?.DeleteValue("FolderMarkerCache", false);
                    run?.DeleteValue("FolderMarkerTray", false);
                }
            }
            catch { }

            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(OldInnoKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\FolderMarker", false); } catch { }
        }

        /// <summary>数据目录只删我们自己的东西，用户其它文件一律不动。</summary>
        private static void CleanDataDir()
        {
            if (!Directory.Exists(DataDir)) return;

            foreach (var name in new[] { "cache", "icons", "custom", "imported-icons", "undo" })
            {
                try { Directory.Delete(Path.Combine(DataDir, name), true); } catch { }
            }

            foreach (var name in new[]
            {
                "refresh.log", "error.log", "update.log", "watch.pid", "watch.pid.scan", "last_autodemark.txt",
                "register_menu.log", "diagnose.txt", "demark_result.txt", "ui_probe.png",
                "settings.ini", "settings.txt", "marked.txt", "roots.txt", "rules.txt",
                "recent_colors.txt", "ui_error.log"
            })
            {
                try
                {
                    string p = Path.Combine(DataDir, name);
                    if (File.Exists(p)) File.Delete(p);
                }
                catch { }
            }

            try
            {
                if (!Directory.EnumerateFileSystemEntries(DataDir).Any())
                    Directory.Delete(DataDir, false);
            }
            catch { }
        }

        /// <summary>2.x / 3.0.0 把程序文件铺在数据目录里，升级时清掉，数据文件保留。</summary>
        private static void CleanLegacyLayout()
        {
            if (!Directory.Exists(DataDir)) return;

            string[] patterns = { "*.dll", "*.exe", "unins*.dat", "*.winmd", "*.pri", "*.xbf",
                                  "*.json", "*.pdb", "*.cer", "*.msix", "*.ps1", "*.png" };
            foreach (var pat in patterns)
            {
                try
                {
                    foreach (var f in Directory.GetFiles(DataDir, pat))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
                catch { }
            }

            foreach (var d in new[] { "runtimes", "Microsoft.UI.Xaml", "Assets", "ui",
                                      "zh-CN", "zh-TW", "en-us", "en-US" })
            {
                try { Directory.Delete(Path.Combine(DataDir, d), true); } catch { }
            }

            try
            {
                foreach (var d in Directory.GetDirectories(DataDir))
                {
                    string name = Path.GetFileName(d);
                    if (string.Equals(name, "cache", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "custom", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "imported-icons", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "undo", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "icons", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (IsLocaleDirName(name))
                    {
                        try { Directory.Delete(d, true); } catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>xx-XX / xx-Xxxx-XX 这种语言目录名。</summary>
        private static bool IsLocaleDirName(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            int parts = 0, run = 0;
            foreach (char c in s)
            {
                if (c == '-')
                {
                    if (run < 2 || run > 8) return false;
                    parts++;
                    run = 0;
                }
                else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    run++;
                }
                else return false;
            }
            if (run < 2 || run > 8) return false;
            parts++;
            return parts == 2 || parts == 3;
        }

        private static void InstallShellExtension(string dir, IProgress<InstallProgress> progress, bool restoring = false)
        {
            string msix = Path.Combine(dir, "FolderMarkerShell.msix");
            foreach (string file in InstallPolicy.MenuFiles)
                if (!File.Exists(Path.Combine(dir, file))) throw new IOException("缺少菜单文件：" + file);

            string cer = Path.Combine(dir, "resources", "FolderMarker.cer");
            if (File.Exists(cer))
            {
                // 先写用户级信任库：旧系统上 Add-AppxPackage -AllowUnsigned 可直接过。
                // 新系统（24H2/26H2）上 AllowUnsigned 不可用，回退签名注册会撞 0x800B0109，
                // 那时由下面的 ElevateMachineTrust 抬权补导入 LocalMachine。
                Report(progress, "正在注册资源管理器菜单…", "证书", 91);
                ExecSilent("certutil.exe", "-user -addstore -f root \"" + cer + "\"", 30000);
            }

            string ps1 = Path.Combine(dir, "resources", "RegisterMenu.ps1");

            Report(progress, "正在注册资源管理器菜单…", "新版右键菜单", 92);
            string ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";

            string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\" -MsixPath \"" + msix +
                          "\" -AppDir \"" + dir + "\"";

            int code = ExecSilent(ps, args, 120000);

            // 退出码 3 = 0x800B0109，签名根证书不受信任。
            // AppX 部署服务跑在 SYSTEM 上下文，不查 CurrentUser 存储，必须 LocalMachine。
            if (code == 3 && File.Exists(cer))
            {
                Report(progress, "正在注册资源管理器菜单…", "需要管理员授权导入证书", 93);
                if (ElevateMachineTrust(cer))
                {
                    Report(progress, "正在注册资源管理器菜单…", "重试注册", 94);
                    code = ExecSilent(ps, args, 120000);
                }
            }

            InstallPolicy.CheckRegistration(code);
            if (!restoring)
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\FolderMarker"))
                        k?.SetValue("ShellExtVer", ShellExtVer, RegistryValueKind.DWord);
                }
                catch { }
            }
        }

        /// <summary>
        /// UAC 抬权把证书导入 LocalMachine\TrustedPeople。
        /// 返回 true 表示导入成功（用户点了「是」），false 表示被拒绝或失败。
        /// </summary>
        private static bool ElevateMachineTrust(string cer)
        {
            try
            {
                // 首次导入受信任根/受信任人可能出现证书确认框，属正常的系统安全提示。
                var psi = new ProcessStartInfo("certutil.exe",
                    "-addstore -f TrustedPeople \"" + cer + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    if (!p.WaitForExit(60000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                // 用户拒绝 UAC（Win32Exception 1223）或其他失败：经典菜单仍可用，不阻断安装。
                return false;
            }
        }

        private static int ExecSilent(string file, string args, int timeoutMs)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }))
                {
                    if (p == null) return -1;
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        private static void RefreshIconCache()
        {
            try
            {
                string ie = Path.Combine(Environment.SystemDirectory, "ie4uinit.exe");
                if (!File.Exists(ie)) return;
                Process.Start(new ProcessStartInfo(ie, "-show")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch { }
        }

        // ================= 小工具 =================

        public static string VersionString()
        {
            try
            {
                var v = typeof(Installer).Assembly.GetName().Version;
                return v == null ? Version : (v.Major + "." + v.Minor + "." + v.Build);
            }
            catch { return Version; }
        }

        public static string HumanSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.0") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>颜色 / 目录 / 设置等数据层：直接读原版引擎写的桌面数据，改动通过引擎 CLI 执行。</summary>
    public static class Engine
    {
        public static readonly string[] Colors = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };
        public static readonly string[] ColorTitles = { "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "灰色" };

        // 数据目录必须与 2.x 保持一致：共享盘 desktop.ini 里写死 %LOCALAPPDATA%\FolderMarker\cache\...
        public static string AppDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderMarker");

        // 3.0：引擎就在本 exe 里，自启动/版本读取都指向当前进程的可执行文件
        public static string EngineExe =>
            System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
            ?? System.Reflection.Assembly.GetExecutingAssembly().Location;
        public static string CacheDir => Path.Combine(AppDir, "cache");
        public static string IconsDir => Path.Combine(AppDir, "icons");

        private static string DataFile(string name) => Path.Combine(AppDir, name);

        // ---------------- 标记清单 ----------------

        public static List<string> ReadMarked()
        {
            var list = new List<string>();
            try
            {
                string p = DataFile("marked.txt");
                if (!File.Exists(p)) return list;
                foreach (var line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string f = line.Trim();
                    if (f.Length > 0) list.Add(f);
                }
            }
            catch { }
            return list;
        }

        /// <summary>读 desktop.ini，返回颜色名与缓存状态；读不出来返回 null 颜色。</summary>
        public static string DescribeIni(string folder, out string cacheText)
        {
            cacheText = "—";
            try
            {
                string ini = Path.Combine(folder, "desktop.ini");
                if (!File.Exists(ini)) return null;
                string raw = null;
                bool inSection = false;
                foreach (var line in File.ReadLines(ini, Encoding.Unicode))
                {
                    string t = line.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        inSection = t.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (inSection && t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
                    {
                        raw = t.Substring("IconResource=".Length).Trim();
                        break;
                    }
                }
                if (string.IsNullOrEmpty(raw)) return null;

                string name = raw;
                int comma = name.IndexOf(',');
                if (comma >= 0) name = name.Substring(0, comma);
                int slash = name.LastIndexOfAny(new[] { '\\', '/' });
                if (slash >= 0) name = name.Substring(slash + 1);

                bool atRoot = Environment.ExpandEnvironmentVariables(raw)
                    .IndexOf("%LOCALAPPDATA%", StringComparison.OrdinalIgnoreCase) >= 0;

                // 缓存图标统一叫 <hash>-<color>.ico / <hash>-cRRGGBB.ico；
                // 纯色图标则是 icons\<color>.ico（没有 hash 前缀）。
                int dash = name.IndexOf('-');
                if (dash > 0 && name.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    string color = name.Substring(dash + 1, name.Length - dash - 1 - 4);
                    string full = Path.Combine(CacheDir, name);
                    cacheText = File.Exists(full) ? "正常" : CustomIconImage.IsToken(color)
                        ? "缺失（巡检将尝试恢复）" : "缺失（会自动补）";
                    return color;
                }

                string plain = name.Replace(".ico", "");
                string iconFull = Path.Combine(IconsDir, name);
                cacheText = File.Exists(iconFull) ? "纯色（无需缓存）" : "缺失";
                return plain;
            }
            catch { return null; }
        }

        public static string ColorTitleOf(string colorToken)
        {
            if (CustomIconImage.IsToken(colorToken)) return "自定义图标";
            if (string.IsNullOrEmpty(colorToken)) return "自定义图标";
            int i = Array.IndexOf(Colors, colorToken);
            if (i >= 0) return ColorTitles[i];
            if (colorToken.StartsWith("c", StringComparison.OrdinalIgnoreCase) && colorToken.Length >= 7)
                return "自定义 #" + colorToken.Substring(1, 6).ToUpperInvariant();
            if (colorToken == "none") return "未标记";
            return colorToken;
        }

        public static string DotColor(string colorToken)
        {
            int i = Array.IndexOf(Colors, colorToken);
            switch (i)
            {
                case 0: return "#E84A3F";
                case 1: return "#F2A33C";
                case 2: return "#E8C21C";
                case 3: return "#4CAF50";
                case 4: return "#4285E0";
                case 5: return "#9C5BC8";
                case 6: return "#8A8A8A";
            }
            if (!string.IsNullOrEmpty(colorToken) && colorToken.StartsWith("c") && colorToken.Length >= 7)
                return "#" + colorToken.Substring(1, 6);
            return "#B0B0B0";
        }

        // ---------------- 共享盘根 ----------------

        public static List<string> ReadRoots()
        {
            var list = new List<string>();
            try
            {
                string p = DataFile("roots.txt");
                if (!File.Exists(p)) return list;
                foreach (var line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string r = line.Trim();
                    if (r.Length > 0) list.Add(r);
                }
            }
            catch { }
            return list;
        }

        public static void AddRoot(string root)
        {
            try
            {
                var list = ReadRoots();
                foreach (var r in list)
                    if (string.Equals(r, root, StringComparison.OrdinalIgnoreCase)) return;
                list.Add(root);
                File.WriteAllLines(DataFile("roots.txt"), list.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static void RemoveRoot(string root)
        {
            try
            {
                var kept = new List<string>();
                foreach (var r in ReadRoots())
                    if (!string.Equals(r, root, StringComparison.OrdinalIgnoreCase)) kept.Add(r);
                string p = DataFile("roots.txt");
                if (kept.Count == 0) { if (File.Exists(p)) File.Delete(p); }
                else File.WriteAllLines(p, kept.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------------- 设置 ----------------

        private static string SettingsPath => DataFile("settings.txt");

        public static int GetSetting(string key, int fallback)
        {
            try
            {
                if (!File.Exists(SettingsPath)) return fallback;
                foreach (var line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        int v;
                        if (int.TryParse(line.Substring(eq + 1).Trim(), out v)) return v;
                    }
                }
            }
            catch { }
            return fallback;
        }

        public static void SetSetting(string key, int value)
        {
            try
            {
                var lines = new List<string>();
                bool replaced = false;
                if (File.Exists(SettingsPath))
                {
                    foreach (var line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0 && line.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                        {
                            lines.Add(key + "=" + value);
                            replaced = true;
                        }
                        else lines.Add(line);
                    }
                }
                if (!replaced) lines.Add(key + "=" + value);
                File.WriteAllLines(SettingsPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------------- 开机自启 / 托盘常驻 ----------------
        // 只保留「一条」开机启动项，指向程序自己的启动入口 boot。
        // boot 再按「静默启动」「托盘常驻」决定开不开窗、起不起托盘，
        // 所以两个开关互不打架：开机自启只回答「登录时起不起」，
        // 静默启动只回答「起来后露不露脸」——两个维度，任意组合都成立。

        public const string RunValueName = "FolderMarker";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string LegacyCacheName = "FolderMarkerCache";
        private const string LegacyTrayName = "FolderMarkerTray";

        /// <summary>开机自动启动：HKCU Run\FolderMarker = "exe" boot。</summary>
        public static bool AutoStartEnabled
        {
            get
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                    return k?.GetValue(RunValueName) != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                                  ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
                    if (k == null) return;
                    if (value) k.SetValue(RunValueName, $"\"{EngineExe}\" boot");
                    else k.DeleteValue(RunValueName, throwOnMissingValue: false);
                }
                catch { }
            }
        }

        /// <summary>
        /// 托盘常驻：只在通知区域显示图标。这是运行时设置，不是开机项 ——
        /// 登录时起不起托盘由 boot 读这个值决定；关掉时托盘进程自己退出。
        /// </summary>
        public static bool TrayResident
        {
            get => GetSetting("TrayResident", 1) == 1;
            set => SetSetting("TrayResident", value ? 1 : 0);
        }

        /// <summary>
        /// 3.0 早期版本把开机启动拆成了两条 Run 项（Cache=watch、Tray=tray）。
        /// 升级到统一入口后并成一条 Run\FolderMarker，旧值清掉；只执行一次。
        /// </summary>
        public static void MigrateLegacyRunKeys()
        {
            if (GetSetting("RunMigrated", 0) == 1) return;
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                if (k == null) { SetSetting("RunMigrated", 1); return; }

                bool hadCache = k.GetValue(LegacyCacheName) != null;
                bool hadTray = k.GetValue(LegacyTrayName) != null;

                // 旧版只要装了就会写两条，所以「有旧项且没有新项」= 待迁移
                if (k.GetValue(RunValueName) == null && (hadCache || hadTray))
                {
                    k.SetValue(RunValueName, $"\"{EngineExe}\" boot");
                    SetSetting("TrayResident", hadTray ? 1 : 0);
                }

                if (hadCache) k.DeleteValue(LegacyCacheName, throwOnMissingValue: false);
                if (hadTray) k.DeleteValue(LegacyTrayName, throwOnMissingValue: false);
            }
            catch { }
            SetSetting("RunMigrated", 1);
        }

        /// <summary>托盘进程是常驻的：打开管理台时顺手拉起，跟 2.x 的 EnsureTrayRunning 一致。</summary>
        public static void EnsureTrayRunning()
        {
            try
            {
                var psi = new ProcessStartInfo(EngineExe, "tray")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = AppDir
                };
                Process.Start(psi);
            }
            catch { }
        }

        /// <summary>
        /// 静默启动：只修饰「开机自动启动」——登录时直接停在托盘，不弹管理窗口。
        /// 手动入口（双击 exe / 开始菜单 / 托盘「打开管理」）不受它影响，永远开管理窗口。
        /// 依赖托盘常驻：没有托盘就没有落脚点，这种组合在启动入口和设置页都会被挡住。
        /// 默认开：新装用户登录后不被打扰。
        /// </summary>
        public static bool SilentStart
        {
            get => GetSetting("SilentStart", 1) == 1;
            set => SetSetting("SilentStart", value ? 1 : 0);
        }

        /// <summary>
        /// 托盘图标样式：0=彩色、1=白色、2=黑色、3=跟随系统任务栏。
        /// 托盘进程启动时读；运行时改了由托盘自己的 2 秒定时器检测并热切换。
        /// </summary>
        public static int TrayIconStyle
        {
            get
            {
                int v = GetSetting("TrayIconStyle", 0);
                return IconStylePolicy.Validate(v);
            }
            set => SetSetting("TrayIconStyle", IconStylePolicy.Validate(value));
        }

        /// <summary>
        /// 快捷菜单图标样式：0=彩色、1=白色、2=黑色、3=跟随系统菜单。
        /// 改了立即更新注册表 Icon 值，下次打开右键菜单生效。
        /// </summary>
        public static int MenuIconStyle
        {
            get
            {
                int v = GetSetting("MenuIconStyle", 0);
                return IconStylePolicy.Validate(v);
            }
            set
            {
                int v = IconStylePolicy.Validate(value);
                SetSetting("MenuIconStyle", v);
                ApplyMenuIcon(v);
            }
        }

        /// <summary>把快捷菜单（右键菜单）的注册表 Icon 值指向对应样式的 ico。</summary>
        public static void ApplyMenuIcon(int style)
        {
            try
            {
                string icons = Path.Combine(AppContext.BaseDirectory, "icons");
                MenuIconRegistry.Apply(icons, style);
            }
            catch { }
        }

        /// <summary>暂停巡检（托盘菜单 / 守护页共用同一个 settings 键，守护进程每轮都会读）。</summary>
        public static bool Paused
        {
            get => GetSetting("Paused", 0) == 1;
            set => SetSetting("Paused", value ? 1 : 0);
        }

        /// <summary>自动清理复制/移动出来的副本标记（守护进程每 30 分钟遍历一次）。</summary>
        public static bool AutoCleanCopies
        {
            get => GetSetting("AutoCleanCopies", 1) == 1;
            set => SetSetting("AutoCleanCopies", value ? 1 : 0);
        }

        // ---------------- 图标预览 ----------------

        private static string ReadIconResource(string iniPath)
        {
            try
            {
                bool inSection = false;
                foreach (var line in File.ReadLines(iniPath, Encoding.Unicode))
                {
                    string t = line.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        inSection = t.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (inSection && t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
                        return t.Substring("IconResource=".Length).Trim();
                }
            }
            catch { }
            return null;
        }

        /// <summary>desktop.ini 里 IconResource 指向的 ico 绝对路径；不存在返回 null。</summary>
        public static string IconPathOf(string folder)
        {
            try
            {
                string ini = Path.Combine(folder, "desktop.ini");
                if (!File.Exists(ini)) return null;
                string raw = ReadIconResource(ini);
                if (string.IsNullOrEmpty(raw)) return null;

                string p = raw;
                int comma = p.IndexOf(',');
                if (comma >= 0) p = p.Substring(0, comma);
                p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
                if (!Path.IsPathRooted(p)) p = Path.Combine(folder, p);
                return File.Exists(p) ? p : null;
            }
            catch { return null; }
        }

        // ---------------- 清理失效条目 ----------------

        public sealed class CleanResult
        {
            public int Dead;
            public int Offline;
            public List<string> Removed = new List<string>();
        }

        private static bool IsUncPath(string p)
        {
            return !string.IsNullOrEmpty(p)
                && p.StartsWith(@"\\", StringComparison.Ordinal)
                && !p.StartsWith(@"\\?\", StringComparison.Ordinal);
        }

        /// <summary>共享盘断线 / NAS 休眠时 Directory.Exists 也返回 false，不能当成「已删除」。</summary>
        /// <summary>UNC 或「映射网络驱动器」盘符都算网络位置。</summary>
        private static bool IsNetworkFolder(string path)
        {
            if (IsUncPath(path)) return true;
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root)) return false;
                return new DriveInfo(root).DriveType == DriveType.Network;
            }
            catch { return false; }
        }

        private static bool ShareReachable(string path, Dictionary<string, bool> cache)
        {
            try
            {
                string share;
                if (IsUncPath(path))
                {
                    string[] parts = path.TrimStart('\\').Split('\\');
                    if (parts.Length < 2) return false;
                    share = @"\\" + parts[0] + "\\" + parts[1];
                }
                else
                {
                    // 映射盘：探盘根（盘符冒号反斜杠）就够判断这张盘在不在线
                    share = Path.GetPathRoot(Path.GetFullPath(path));
                    if (string.IsNullOrEmpty(share)) return false;
                }

                lock (cache)
                {
                    if (cache.TryGetValue(share, out bool known)) return known;
                }

                bool ok = false;
                try
                {
                    ok = Directory.Exists(share);
                    if (ok)
                    {
                        using var e = Directory.EnumerateFileSystemEntries(share).GetEnumerator();
                        ok = e.MoveNext();
                    }
                }
                catch { ok = false; }

                lock (cache) { cache[share] = ok; }
                return ok;
            }
            catch { return false; }
        }

        /// <summary>
        /// 扫描 marked.txt，区分「真的没了」和「共享盘暂时连不上」。
        /// 只返回结果，删除动作由调用方确认后执行（2.x 的确认弹窗语义）。
        /// </summary>
        public static CleanResult FindDeadEntries()
        {
            var result = new CleanResult();
            var cache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (string line in ReadMarked())
            {
                string f = global::Program.UiPlain(line.Trim());
                if (f.Length == 0) continue;
                if (Directory.Exists(f)) continue;

                // 共享盘（UNC 或映射盘符）掉线时 Directory.Exists 也是 false，
                // 只认 UNC 会把映射盘上的条目当成「真的没了」删掉。
                if (IsNetworkFolder(f) && !ShareReachable(f, cache))
                {
                    result.Offline++;
                    continue;
                }
                result.Dead++;
                result.Removed.Add(f);
            }
            return result;
        }

        /// <summary>真正移除失效条目（清单 + 本机缓存 ico），调用前先弹确认。</summary>
        public static void RemoveDeadEntries(IEnumerable<string> paths)
        {
            foreach (string f in paths)
            {
                try { global::Program.UiRemoveMarked(f); } catch { }
                try { global::Program.UiDeleteCacheIcons(f); } catch { }
            }
        }

        /// <summary>清除全部标记：逐个调引擎还原 desktop.ini，不能撤销。</summary>
        public static bool ClearAllMarks(Action<int, int> progress = null)
        {
            List<string> all;
            try { all = new List<string>(File.ReadAllLines(DataFile("marked.txt"), Encoding.UTF8)); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch { return false; }
            int done = 0;
            bool ok = true;
            foreach (string p in all)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                if (p.IndexOf('"') >= 0 || !RunEngine($"clear none \"{p}\" quiet", true)) ok = false;
                done++;
                progress?.Invoke(done, all.Count);
            }
            return ok;
        }


        // ---------------- 调用原版引擎 ----------------

        /// <summary>
        /// 3.0：引擎代码在本 exe 里，但仍以「独立进程 + 命令行」方式调用。
        /// 原因：shell API / 写 desktop.ini / 刷新缩略图缓存都可能阻塞，
        /// 同进程直接调 EngineMain 会让 WinUI 3 的 UI 线程假死（AppHang）。
        /// 启动自己（FolderMarker.exe + 参数）走 ProgramEntry.Main 的 CLI 分支，
        /// 与 2.x「UI 调外部引擎 exe」的架构一致，只是不再需要第二个 exe 文件。
        /// </summary>
        public static bool RunEngine(string args, bool wait)
        {
            try
            {
                string exe = EngineExe;
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = AppDir
                };
                if (wait)
                {
                    using (var p = Process.Start(psi))
                    {
                        if (p == null) return false;
                        if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } return false; }
                        return p.ExitCode == 0;
                    }
                }
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        /// <summary>按空格拆命令行，支持 "..." 包裹的带空格路径（兼容原调用点拼好的引号）。</summary>
        private static string[] SplitArgs(string line)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(line)) return result.ToArray();
            var cur = new System.Text.StringBuilder();
            bool inQuote = false;
            foreach (char c in line)
            {
                if (c == '"') { inQuote = !inQuote; continue; }
                if ((c == ' ' || c == '\t') && !inQuote)
                {
                    if (cur.Length > 0) { result.Add(cur.ToString()); cur.Clear(); }
                }
                else cur.Append(c);
            }
            if (cur.Length > 0) result.Add(cur.ToString());
            return result.ToArray();
        }

        /// <summary>守护进程把自己的 PID 写在 watch.pid 里（2.x 沿用），按 PID 判断才不会把管理台本身算进去。</summary>
        public static string WatcherPidPath => DataFile("watch.pid");

        public static int WatcherPid
        {
            get
            {
                try
                {
                    if (!File.Exists(WatcherPidPath)) return 0;
                    return int.TryParse(File.ReadAllText(WatcherPidPath).Trim(), out int pid) ? pid : 0;
                }
                catch { return 0; }
            }
        }

        public static bool IsWatcherRunning()
        {
            int pid = WatcherPid;
            if (pid <= 0) return false;
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.HasExited) return false;
                // 只认本程序的进程，避免 PID 被系统回收后误判
                return AppIdentity.IsProcessName(p.ProcessName);
            }
            catch { return false; }
        }

        /// <summary>按 PID 停守护；不要按进程名杀，否则会把管理台自己一起杀掉。</summary>
        public static void StopWatcher()
        {
            int pid = WatcherPid;
            if (pid > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    // watch.pid 是持久文件，PID 早被系统回收时杀的是别人的进程
                    if (!p.HasExited
                        && AppIdentity.IsProcessName(p.ProcessName))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch { }
            }
            try { if (File.Exists(WatcherPidPath)) File.Delete(WatcherPidPath); } catch { }
        }

        /// <summary>改了巡检间隔后让新值立刻生效：在跑才重启，没跑就不管。</summary>
        public static void RestartWatcher()
        {
            bool was = IsWatcherRunning();
            StopWatcher();
            if (was) RunEngine("watch", false);
        }

        // ---------------- 自动规则 ----------------

        public static string RulesPath => DataFile("rules.txt");

        public static string ReadRulesText()
        {
            try { return File.Exists(RulesPath) ? File.ReadAllText(RulesPath, Encoding.UTF8) : ""; }
            catch { return ""; }
        }

        public static bool WriteRulesText(string text)
        {
            try
            {
                File.WriteAllText(RulesPath, text ?? "", new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        // ---------------- 自定义颜色的最近记录 ----------------

        public static string[] RecentColors()
        {
            try { return global::Program.ReadRecentColors(); }
            catch { return new string[0]; }
        }

        public static void PushRecentColor(string hex6)
        {
            try { global::Program.PushRecentColor(hex6); } catch { }
        }

        public static string LogFilePath(string file) =>
            LogFiles.Resolve(file, global::Program.LogDir(), AppDir);

        public static string ReadLogTail(string file, int maxLines) =>
            LogFiles.ReadTail(LogFilePath(file), maxLines);
    }
}

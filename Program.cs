using System;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 3.0 入口：CLI 命令（右键菜单/守护/自检）直接跑核心引擎，不启动 XAML 窗口；
    /// 无参数才启动 WinUI 3 管理台。这正是原版 Program.Main 的分发逻辑，
    /// 只是因为 WinUI 3 用 XAML 生成的 Main，之前漏了这一层，导致右键菜单调 set 时
    /// 变成弹管理台窗口、不执行标色。
    /// </summary>
    public static class ProgramEntry
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // 右键菜单「自定义颜色」= FolderMarker.exe pick none "<文件夹>" quiet。
            // 这一步必须走 GUI，不能落到引擎里（3.0 的 pick 在 CLI 下只会返回不支持）。
            if (args != null && args.Length >= 2 &&
                args[0].Trim().Equals("pick", StringComparison.OrdinalIgnoreCase))
            {
                string folder = args.Length >= 3 ? args[2] : args[1];
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    App.StartPicker(folder);
                    return 0;
                }
            }

            // 安装 / 卸载：都是 WinUI 3 窗口，不能落到引擎里（引擎只会返回「不支持」）
            if (args != null && args.Length > 0)
            {
                string head = args[0].Trim().ToLowerInvariant();

                // 安装末尾启动的独立 helper：重启 Explorer 并恢复窗口。
                // 不能在安装向导进程里同步做（实测会卡死），所以走独立进程。
                if (head == "shell-reload")
                {
                    return Services.ExplorerShellReloader.Run(args);
                }

                if (head == "icon" || head == "icon-selection")
                {
                    try
                    {
                        string[] folders = head == "icon-selection"
                            ? Services.IconSelectionFile.Consume(args.Length == 2 ? args[1] : throw new ArgumentException("选择请求参数无效。"))
                            : System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Skip(args, 1));
                        if (folders.Length == 0 || folders.Length > Services.IconSelectionFile.MaxTargets) return 1;
                        App.StartCustomIcon(folders);
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        App.LogCrash("StartCustomIcon", ex);
                        global::Program.NativeMessageBox("无法打开自定义图标选择器：\n" + ex.Message, "文件夹标记", 0x30);
                        return 1;
                    }
                }

                if (head == "setup")
                {
                    try
                    {
                        // Inno 的启动卡会传 --ready="<临时标记文件>" 过来：
                        // 安装窗口真正显示到屏幕上时写这个文件，启动卡读到就退场。
                        string ready = null;
                        if (args != null)
                        {
                            foreach (string a in args)
                            {
                                if (a.StartsWith("--ready=", StringComparison.OrdinalIgnoreCase))
                                {
                                    ready = a.Substring("--ready=".Length).Trim('"', ' ');
                                    break;
                                }
                            }
                        }

                        App.StartSetup(ready);
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        App.LogCrash("StartSetup", ex);
                        return 1;
                    }
                }

                if (head == "uninstall")
                {
                    bool quiet = Array.Exists(args, a =>
                        a.Equals("--quiet", StringComparison.OrdinalIgnoreCase) ||
                        a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));

                    try
                    {
                        if (quiet)
                        {
                            Services.Installer.UninstallQuiet();
                            return 0;
                        }

                        App.StartUninstall();
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        App.LogCrash(quiet ? "QuietUninstall" : "StartUninstall", ex);
                        return 1;
                    }
                }

                // 开机自启走这里（Run\FolderMarker = "exe" boot）：
                // 起后台组件，静默启动开着就只停在托盘，否则露管理窗口。
                if (head == "boot")
                {
                    return BootApp(true);
                }

                // 托盘「打开管理」/安装完成后用：手动入口，一律开管理台
                if (head == "show")
                {
                    return BootApp(false);
                }

                // 托盘右键菜单：临时进程，弹 WinUI MenuFlyout，选完把命令 id 写进结果文件
                if (head == "traymenu")
                {
                    if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
                    {
                        try
                        {
                            // 右键瞬间的位置由托盘进程传过来，不能让菜单进程自己取鼠标位置：
                            // 启动 WinUI 要几百毫秒，期间鼠标一动菜单就跟着跑了。
                            int x = args.Length > 2 && int.TryParse(args[2], out int px) ? px : int.MinValue;
                            int y = args.Length > 3 && int.TryParse(args[3], out int py) ? py : int.MinValue;
                            App.StartTrayMenu(args[1], x, y);
                            return 0;
                        }
                        catch (Exception ex)
                        {
                            App.LogCrash("StartTrayMenu", ex);
                            return 1;
                        }
                    }
                    return 1;
                }
            }

            // --page=xxx 是管理台的启动参数（截图/自测直达某页），不能当成引擎命令
            if (args != null && args.Length > 0 &&
                Array.Exists(args, a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    App.StartGui();
                    return 0;
                }
                catch (Exception ex)
                {
                    App.LogCrash("StartGui(--page)", ex);
                    return 1;
                }
            }

            // 有参数 = CLI 命令，交给核心引擎，不开窗口
            if (args != null && args.Length > 0)
            {
                return global::Program.EngineMain(args);
            }

            // 无参数 = 用户双击/开始菜单：手动启动一律开管理窗口，跟「静默启动」无关
            return BootApp(false);
        }

        /// <summary>
        /// 统一的程序启动入口：Run\FolderMarker 的 boot、双击 exe、托盘「打开管理」全走这里，
        /// 但「静默启动」只对开机自启那一条路生效：
        ///   ① 管理台已经开着 → 叫到前台，不再开第二个
        ///   ② 后台组件就位：守护（巡检）必起；托盘看「托盘常驻」
        ///   ③ fromAutostart 且静默启动开 → 停在托盘不露窗口；
        ///      手动启动（双击/开始菜单/托盘菜单）→ 永远开管理窗口
        /// </summary>
        private static int BootApp(bool fromAutostart)
        {
            try { Services.Engine.MigrateLegacyRunKeys(); } catch { }

            // ① 已有管理台：激活并退出
            if (ManagerInstance.IsRunning())
            {
                ManagerInstance.ActivateExisting();
                return 0;
            }

            // ② 后台组件
            try
            {
                if (Services.Engine.TrayResident)
                {
                    Services.Engine.EnsureTrayRunning();
                }
                if (!Services.Engine.IsWatcherRunning())
                {
                    Services.Engine.RunEngine("watch", false);
                }
            }
            catch { }

            // ③ 静默启动只修饰「开机自启」：登录后直接停在托盘。
            //    没有托盘就没有落脚点，所以这个组合不成立（设置页会禁用，这里再兜一层）。
            if (fromAutostart && Services.Engine.SilentStart && Services.Engine.TrayResident) return 0;

            try
            {
                App.StartGui();
                return 0;
            }
            catch (Exception ex)
            {
                App.LogCrash(fromAutostart ? "StartGui(boot)" : "StartGui", ex);
                return 1;
            }
        }
    }
}

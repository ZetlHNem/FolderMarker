using System;

namespace FolderMarker.WinUI3
{
    // 常驻功能共用一个 WinUI 主线程。资源管理器的一次性命令、安装和选择器仍是独立入口。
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

                if (head == "note")
                {
                    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]) || !System.IO.Directory.Exists(args[1]))
                    {
                        global::Program.NativeMessageBox("目标文件夹不存在或无法访问。", "文件夹备注", 0x30);
                        return 1;
                    }
                    try
                    {
                        App.StartFolderNote(args[1]);
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        App.LogCrash("StartFolderNote", ex);
                        global::Program.NativeMessageBox("无法打开文件夹备注窗口：\n" + ex.Message, "文件夹备注", 0x30);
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

                switch (head)
                {
                    case "boot": return App.StartResident(LaunchMode.Boot);
                    case "show": return App.StartResident(LaunchMode.Open);
                    case "tray": return App.StartResident(LaunchMode.Tray);
                    case "watch":
                        int seconds = args.Length > 1 && int.TryParse(args[1], out int iv) ? iv : 60;
                        return App.StartResident(LaunchMode.Watch, Math.Clamp(seconds, 10, 3600));
                    case "ui": return App.StartResident(LaunchMode.Page);
                }

                // 仅兼容旧版托盘和独立菜单测试。常驻托盘直接在主线程显示菜单。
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

            string page = Array.Find(args ?? Array.Empty<string>(),
                arg => arg.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
            if (page != null) return App.StartResident(LaunchMode.Page, ManagerInstance.PageId(page.Substring(7)));
            if (args != null && args.Length > 0) return global::Program.EngineMain(args);
            return App.StartResident(LaunchMode.Open);
        }
    }
}

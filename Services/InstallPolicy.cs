using System;
using System.IO;

namespace FolderMarker.WinUI3.Services
{
    internal static class InstallPolicy
    {
        // 首装默认启动；升级时没有启动项就是关闭。只在确实有旧项时迁移托盘偏好。
        internal static (bool Enabled, bool? Tray) Startup(bool upgrade, bool hasBoot, bool cache, bool tray)
        {
            bool migrate = !hasBoot && (cache || tray);
            return (!upgrade || hasBoot || migrate, migrate ? tray : null);
        }

        internal static readonly string[] MenuFiles =
        {
            "FolderMarker.Shell.dll", "FolderMarkerShell.msix", Path.Combine("resources", "RegisterMenu.ps1")
        };

        // PayloadCopy 抛错前已回滚文件。仅在本次确实注销过旧包时重新注册。
        internal static void CopyWithRecovery(Action copy, bool unregistered, Action restore)
        {
            try { copy(); }
            catch (Exception copyError) when (unregistered)
            {
                try { restore(); }
                catch (Exception menuError)
                {
                    throw new AggregateException("复制失败，旧版右键菜单也未能恢复，请重新运行安装程序。",
                        copyError, menuError);
                }
                throw;
            }
        }

        internal static void CheckRegistration(int code)
        {
            if (code == 0) return;
            throw new IOException(code switch
            {
                3 => "未能完成证书授权或证书仍不受信任。",
                -1 => "注册程序未启动或已超时。",
                _ => $"注册失败（代码 {code}），请检查 register_menu.log。"
            });
        }
    }
}

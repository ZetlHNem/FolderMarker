using System;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// 更新流程的 UI 状态。自动检查更新（MainWindow 启动弹窗）和
    /// 手动检查（GeneralPage「立即检查」）两条路径都会写这里，
    /// GeneralPage 每次 Loaded 时读回来，保证控件和正在进行的更新同步。
    /// </summary>
    internal static class UpdateUiState
    {
        /// <summary>0=空闲 1=检查中 2=下载中 3=已启动安装（即将退出）</summary>
        public static int Stage { get; private set; }

        public static int Progress { get; private set; }

        public static bool IsBusy { get { return Stage >= 1 && Stage <= 3; } }

        public static void Set(int stage, int progress = 0)
        {
            Stage = stage;
            Progress = progress;
        }
    }
}

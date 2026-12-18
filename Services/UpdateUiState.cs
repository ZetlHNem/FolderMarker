using System;
using System.Threading.Tasks;

namespace FolderMarker.WinUI3.Services
{
    internal enum UpdateResult { Busy, Cancelled, Current, CheckFailed, InstallFailed, Started }

    /// <summary>启动检查和手动检查共用一个流程；仅在 UI 线程发布状态，后台只运行引擎。</summary>
    internal static class UpdateUiState
    {
        /// <summary>0=空闲 1=检查中 2=下载中 3=已启动安装（即将退出）</summary>
        public static int Stage { get; private set; }
        public static int Progress { get; private set; }
        public static string AvailableVersion { get; private set; } = "";
        public static event Action Changed;

        private static void SetAvailableVersion(string version)
        {
            version ??= "";
            if (string.Equals(AvailableVersion, version, StringComparison.OrdinalIgnoreCase)) return;
            AvailableVersion = version;
            Changed?.Invoke();
        }

        internal static void DismissAvailableVersion() => SetAvailableVersion("");

        private static void Set(int stage, int progress = 0)
        {
            Stage = stage;
            Progress = progress;
            Changed?.Invoke();
        }

        internal static int ReadProgress(string log)
        {
            int last = -1;
            foreach (string line in log.Split('\n'))
            {
                int start = line.IndexOf("进度:", StringComparison.Ordinal);
                if (start < 0) continue;
                start += 3;
                int end = line.IndexOf('%', start);
                if (end > start && int.TryParse(line.AsSpan(start, end - start), out int value)
                    && value >= 0 && value <= 100) last = value;
            }
            return last;
        }

        internal static async Task<(UpdateResult Result, string Detail)> RunAsync(
            Func<global::Program.UpdateInfo> check, Func<bool> install,
            Func<string> readLog, Func<string, Task<bool>> confirm)
        {
            if (Stage != 0) return (UpdateResult.Busy, "");
            try
            {
                Set(1);
                // 检查在本进程完成，直接用本次结果。共享日志只用于安装进度和错误详情。
                var info = await Task.Run(check);
                // 保留上次已确认的新版本提示在短暂网络错误期间；一次成功检查会更新或清除它。
                if (!info.Ok) return (UpdateResult.CheckFailed, info.Error);
                SetAvailableVersion(info.HasUpdate ? info.Version : "");
                if (!info.HasUpdate) return (UpdateResult.Current, "");
                if (!await confirm(info.Version)) return (UpdateResult.Cancelled, "");

                Set(2);
                var installing = Task.Run(install);
                while (await Task.WhenAny(installing, Task.Delay(300)) != installing)
                {
                    // 下载到 100% 后还要校验文件和启动安装器。日志不是成功凭据。
                    int pct = Math.Min(99, ReadProgress(readLog()));
                    if (pct > Progress) Set(2, pct);
                }
                if (!await installing) return (UpdateResult.InstallFailed, readLog());
                Set(3, 100);
                return (UpdateResult.Started, "");
            }
            catch (Exception ex)
            {
                return (Stage == 2 ? UpdateResult.InstallFailed : UpdateResult.CheckFailed, ex.Message);
            }
            finally
            {
                if (Stage != 3) Set(0);
            }
        }
    }
}

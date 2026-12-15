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
        public static event Action Changed;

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
            Func<string, bool> run, Func<string> readLog, Func<string, Task<bool>> confirm)
        {
            if (Stage != 0) return (UpdateResult.Busy, "");
            try
            {
                Set(1);
                bool ok = await Task.Run(() => run("update"));
                string log = readLog();
                int i = log.LastIndexOf("最新版本:", StringComparison.Ordinal);
                if (!ok || i < 0) return (UpdateResult.CheckFailed, log);
                string latest = log.Substring(i + 5).Split('\n')[0].Trim();
                if (!latest.Contains("（有更新）")) return (UpdateResult.Current, "");
                if (!await confirm(latest)) return (UpdateResult.Cancelled, "");

                Set(2);
                var install = Task.Run(() => run("update install"));
                while (await Task.WhenAny(install, Task.Delay(300)) != install)
                {
                    // 下载到 100% 后还要校验文件和启动安装器。日志不是成功凭据。
                    int pct = Math.Min(99, ReadProgress(readLog()));
                    if (pct > Progress) Set(2, pct);
                }
                if (!await install) return (UpdateResult.InstallFailed, readLog());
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

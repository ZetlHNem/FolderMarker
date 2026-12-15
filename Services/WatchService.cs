using System;
using System.Threading;
using System.Threading.Tasks;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// 状态只在 UI 线程变更。停止不 Join UI；取消期间又请求启动，等上一轮释放监听器后再开。
    /// </summary>
    internal sealed class WatchService
    {
        private readonly Action<int, CancellationToken, WaitHandle> _run;
        private readonly Action<Action> _post;
        private readonly Action _changed;
        private CancellationTokenSource _stop;
        private AutoResetEvent _reload;
        private Thread _thread;
        private int _seconds;

        public WatchService(Action<int, CancellationToken, WaitHandle> run, Action<Action> post, Action changed)
        {
            _run = run;
            _post = post;
            _changed = changed;
        }

        internal bool Running { get; private set; }
        internal bool Busy => _stop != null;

        internal void Start(int seconds = 60)
        {
            if (Running) return;
            _seconds = seconds;
            Running = true;
            if (!Busy) Launch();
            _changed();
        }

        internal void Stop()
        {
            if (!Running) return;
            Running = false;
            _stop.Cancel();
            _changed();
        }

        internal void ReloadInterval() => _reload?.Set();

        internal Task WaitForStopAsync(TimeSpan timeout)
        {
            var thread = _thread;
            return thread == null ? Task.CompletedTask : Task.Run(() => thread.Join(timeout));
        }

        private void Launch()
        {
            var stop = _stop = new CancellationTokenSource();
            var reload = _reload = new AutoResetEvent(false);
            int seconds = _seconds;
            _thread = new Thread(() =>
            {
                try { _run(seconds, stop.Token, reload); }
                finally { _post(Finished); }
            }) { IsBackground = true, Name = "FolderMarker.Watch" };
            // 与原 watch 入口一致，缩略图 Shell 接口在自己的 STA 上执行。
            try
            {
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
            }
            catch
            {
                Finished();
                throw;
            }
        }

        private void Finished()
        {
            bool restart = Running && _stop.IsCancellationRequested;
            _stop.Dispose();
            _reload.Dispose();
            _thread = null;
            _stop = null;
            _reload = null;
            Running = restart;
            if (restart) Launch();
            _changed();
        }
    }
}

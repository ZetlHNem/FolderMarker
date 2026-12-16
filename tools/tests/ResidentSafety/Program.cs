using System;
using System.Collections.Concurrent;
using System.Threading;
using FolderMarker.WinUI3.Services;

// 使用真实的调度/取消代码，工作负载不读写用户目录、不创建产品互斥体，也不接触真实托盘。
internal static class Program
{
    private static int passed;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        passed++;
    }

    private static void Main()
    {
        int ui = Environment.CurrentManagedThreadId;
        using var callbacks = new BlockingCollection<Action>();
        using var started = new AutoResetEvent(false);
        using var reloaded = new AutoResetEvent(false);
        using var finishing = new AutoResetEvent(false);
        using var release = new ManualResetEvent(false);
        int starts = 0, active = 0, interval = 0;
        bool wrongThread = false, overlapping = false;
        void Run(int seconds, CancellationToken stop, WaitHandle reload)
        {
            if (Environment.CurrentManagedThreadId == ui || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                wrongThread = true;
            if (Interlocked.Increment(ref active) != 1) overlapping = true;
            interval = seconds;
            Interlocked.Increment(ref starts);
            started.Set();
            while (WaitHandle.WaitAny(new[] { stop.WaitHandle, reload }) == 1) reloaded.Set();
            finishing.Set();
            release.WaitOne(5000);
            Interlocked.Decrement(ref active);
        }
        void Dispatch()
        {
            if (!callbacks.TryTake(out var callback, 4000)) throw new TimeoutException("worker did not finish");
            callback();
        }
        var worker = new WatchService(Run, callbacks.Add, () =>
        {
            if (Environment.CurrentManagedThreadId != ui) wrongThread = true;
        });
        worker.Stop();
        worker.ReloadInterval();
        Check(!worker.Busy && !worker.Running, "stop and edit interval while idle");
        worker.Start(3600);
        worker.Start(30);
        Check(started.WaitOne(3000) && starts == 1 && interval == 3600 && worker.Running, "start is idempotent");
        worker.ReloadInterval();
        Check(reloaded.WaitOne(2000) && starts == 1, "interval edit wakes worker without restarting");
        worker.Stop();
        Check(finishing.WaitOne(2000) && worker.Busy && !worker.Running, "stop cancels without waiting on UI");
        worker.Start(45);
        worker.Start(60);
        Check(active == 1 && starts == 1 && worker.Running, "restart queued until previous cleanup");
        release.Set();
        Dispatch();
        Check(started.WaitOne(3000) && starts == 2 && interval == 45, "queued restart runs once");
        worker.Stop();
        worker.Start();
        worker.Stop();
        worker.WaitForStopAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
        Dispatch();
        Check(!worker.Running && !worker.Busy && active == 0 && starts == 2, "last stop cancels queued restart");
        for (int i = 0; i < 30; i++)
        {
            worker.Start();
            worker.Stop();
            Dispatch();
        }
        Check(!wrongThread && !overlapping && !worker.Busy && active == 0 && starts == 32,
            "30 rapid cycles: background STA, UI callbacks and no overlap");
        var shortRun = new WatchService((_, _, _) => { }, callbacks.Add, () => { });
        shortRun.Start();
        Dispatch();
        Check(!shortRun.Busy && !shortRun.Running, "worker early return leaves no phantom role");
        Check(ManagerWindowPolicy.ShouldHideOnClose(true, false, false), "tray keeps manager resident when closed");
        Check(ManagerWindowPolicy.ShouldHideOnClose(false, true, false), "watch role keeps manager resident when closed");
        Check(!ManagerWindowPolicy.ShouldHideOnClose(false, false, false), "close without background role destroys manager");
        Check(!ManagerWindowPolicy.ShouldHideOnClose(true, true, true), "application shutdown always permits close");
        Check(!ManagerWindowPolicy.ShouldShutdown(true, false, false, false), "visible manager prevents idle shutdown");
        Check(!ManagerWindowPolicy.ShouldShutdown(false, true, false, false), "tray prevents idle shutdown while manager hidden");
        Check(!ManagerWindowPolicy.ShouldShutdown(false, false, true, false), "watch prevents idle shutdown while manager hidden");
        Check(ManagerWindowPolicy.ShouldShutdown(false, false, false, false), "hidden manager exits when background roles stop");
        Check(!ManagerWindowPolicy.ShouldShutdown(false, false, false, true), "shutdown state is idempotent");
        foreach (string page in new[] { "general", "marks", "daemon", "roots", "log", "appearance", "settings", "about" })
            Check(ManagerInstance.PageName(ManagerInstance.PageId(page.ToUpperInvariant())) == page, "page " + page);
        Check(ManagerInstance.PageName(ManagerInstance.PageId("other")) == null &&
            ManagerInstance.PageName(int.MaxValue) == null && ManagerInstance.PageName(-1) == null,
            "invalid navigation falls back to default");
        Console.WriteLine($"RESULT: {passed} passed");
    }
}

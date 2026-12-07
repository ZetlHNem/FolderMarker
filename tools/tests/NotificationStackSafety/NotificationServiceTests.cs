using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Services;

internal static class NotificationServiceTests
{
    internal static void Run(Action<string, Action> test)
    {
        void Check(bool ok) { if (!ok) throw new Exception("assertion failed"); }
        test("notifications without a host are ignored, not replayed later", () =>
        {
            AppNotifications.Show("no window");
            var received = new List<string>();
            using var host = AppNotifications.Attach(action => { action(); return true; }, received.Add);
            Check(received.Count == 0);
            AppNotifications.Show("ready");
            Check(received.SequenceEqual(new[] { "ready" }));
        });
        test("blank notifications are ignored", () =>
        {
            int calls = 0;
            using var host = AppNotifications.Attach(action => { action(); return true; }, _ => calls++);
            AppNotifications.Show(null);
            AppNotifications.Show("");
            AppNotifications.Show(" \r\n ");
            Check(calls == 0);
        });
        test("worker calls are delivered only by the registered UI dispatcher", () =>
        {
            var queued = new ConcurrentQueue<Action>();
            var received = new List<string>();
            using var host = AppNotifications.Attach(action => { queued.Enqueue(action); return true; }, received.Add);
            Task.Run(() => AppNotifications.Show("worker")).GetAwaiter().GetResult();
            Check(received.Count == 0);
            Check(queued.TryDequeue(out var deliver));
            deliver();
            Check(received.SequenceEqual(new[] { "worker" }));
        });
        test("detaching a host invalidates already queued requests", () =>
        {
            var queued = new Queue<Action>();
            int calls = 0;
            var host = AppNotifications.Attach(action => { queued.Enqueue(action); return true; }, _ => calls++);
            AppNotifications.Show("closing");
            host.Dispose();
            host.Dispose();
            queued.Dequeue()();
            AppNotifications.Show("closed");
            Check(calls == 0 && queued.Count == 0);
        });
        test("a previous window cannot detach or deliver into its replacement", () =>
        {
            var queued = new Queue<Action>();
            var received = new List<string>();
            var old = AppNotifications.Attach(action => { queued.Enqueue(action); return true; }, _ => throw new Exception("old host"));
            AppNotifications.Show("stale");
            using var current = AppNotifications.Attach(action => { action(); return true; }, received.Add);
            old.Dispose();
            queued.Dequeue()();
            AppNotifications.Show("new host");
            Check(received.SequenceEqual(new[] { "new host" }));
        });
        test("dispatcher rejection and shutdown exceptions never escape Show", () =>
        {
            using (AppNotifications.Attach(_ => false, _ => throw new Exception("not dispatched")))
                AppNotifications.Show("rejected");
            int errors = 0;
            using (AppNotifications.Attach(_ => throw new InvalidOperationException("shutdown"), _ => { }, _ => errors++))
                AppNotifications.Show("shutdown");
            Check(errors == 1);
        });
        test("display and error-reporting failures cannot break business operations", () =>
        {
            int errors = 0;
            using (AppNotifications.Attach(action => { action(); return true; }, _ => throw new Exception("display"), _ => errors++))
                AppNotifications.Show("display failed");
            Check(errors == 1);
            using (AppNotifications.Attach(action => { action(); return true; }, _ => throw new Exception("display"), _ => throw new Exception("log")))
                AppNotifications.Show("report failed");
        });
        test("concurrent callers preserve all explicit notifications for UI delivery", () =>
        {
            var queued = new ConcurrentQueue<Action>();
            var received = new List<string>();
            using var host = AppNotifications.Attach(action => { queued.Enqueue(action); return true; }, received.Add);
            Parallel.For(0, 200, i => AppNotifications.Show(i.ToString()));
            Check(received.Count == 0 && queued.Count == 200);
            while (queued.TryDequeue(out var deliver)) deliver();
            Check(received.Count == 200 && received.Distinct().Count() == 200);
        });
    }
}

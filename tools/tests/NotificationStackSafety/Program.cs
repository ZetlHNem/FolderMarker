using System;
using System.Linq;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int passed, failed;
    private static void Test(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static void Check(bool ok) { if (!ok) throw new Exception("assertion failed"); }

    private static int Main()
    {
        NotificationServiceTests.Run(Test);
        Test("newest is last; each message keeps its own identity", () =>
        {
            var q = new NotificationStackModel();
            var a = q.Push("same", 0, out _);
            var b = q.Push("same", 1, out _);
            Check(q.Items.Count == 2 && q.Items[0] == a && q.Items[1] == b && a != b);
        });
        Test("sixth message evicts only the oldest and retains latest five", () =>
        {
            var q = new NotificationStackModel();
            var first = q.Push("0", 0, out _);
            for (int i = 1; i < 5; i++) q.Push(i.ToString(), i, out _);
            q.Push("5", 5, out var evicted);
            Check(evicted == first && string.Join(",", q.Items.Select(n => n.Message)) == "1,2,3,4,5");
        });
        Test("rapid bursts remain bounded even before fade completions", () =>
        {
            var q = new NotificationStackModel();
            for (int i = 0; i < 1000; i++)
            {
                var n = q.Push(i.ToString(), i, out _);
                if (i % 2 == 0) q.BeginClose(n);
                Check(q.Items.Count <= 5);
            }
            Check(q.Items.Count == 5 && q.Items[^1].Message == "999");
        });
        Test("independent 2500ms lifetimes are not renewed by later messages", () =>
        {
            var q = new NotificationStackModel();
            var a = q.Push("old", 0, out _);
            var b = q.Push("new", 1000, out _);
            Check(q.Expired(2499).Length == 0);
            Check(q.Expired(2500).SequenceEqual(new[] { a }));
            Check(b.ExpiresAt == 3500);
        });
        Test("expiration and close callbacks are idempotent", () =>
        {
            var q = new NotificationStackModel();
            var a = q.Push("old", 0, out _);
            Check(q.BeginClose(a) && !q.BeginClose(a));
            Check(q.Expired(10000).Length == 0);
            Check(q.Remove(a) && !q.Remove(a));
        });
        Test("stale callbacks for an evicted card cannot affect replacements", () =>
        {
            var q = new NotificationStackModel();
            var old = q.Push("old", 0, out _);
            q.BeginClose(old);
            for (int i = 1; i <= 5; i++) q.Push(i.ToString(), i, out _);
            Check(!q.Remove(old) && !q.BeginClose(old) && q.Items.Count == 5);
        });
        Test("removal preserves chronological order for smooth reflow", () =>
        {
            var q = new NotificationStackModel();
            var a = q.Push("a", 0, out _);
            var b = q.Push("b", 1, out _);
            var c = q.Push("c", 2, out _);
            q.Remove(b);
            Check(q.Items.SequenceEqual(new[] { a, c }));
        });
        Test("clear invalidates old callbacks and allows page reuse", () =>
        {
            var q = new NotificationStackModel();
            var old = q.Push("before unload", 0, out _);
            q.Clear();
            Check(!q.Remove(old) && q.Expired(9999).Length == 0);
            var current = q.Push("after reload", 10000, out _);
            Check(q.Items.Count == 1 && q.Items[0] == current && current.ExpiresAt == 12500);
        });
        Test("newest is full size; older cards move up and shrink monotonically", () =>
        {
            Check(NotificationStackModel.Layout(0) == (0d, 1d, 1d));
            for (int depth = 1; depth < 5; depth++)
            {
                var front = NotificationStackModel.Layout(depth - 1);
                var back = NotificationStackModel.Layout(depth);
                Check(back.Y == front.Y - 14 && Math.Abs(back.Scale - (front.Scale - 0.05)) < 0.0001
                    && back.Opacity == 1 && back.Scale > 0);
            }
        });
        Test("collapsed cards keep opaque surfaces rather than translucent overlapping text", () =>
        {
            for (int depth = 0; depth < 5; depth++) Check(NotificationStackModel.Layout(depth).Opacity == 1);
        });
        Test("expiration snapshots remain safe while completed cards are removed", () =>
        {
            var q = new NotificationStackModel();
            for (int i = 0; i < 5; i++) q.Push("n", 0, out _);
            foreach (var n in q.Expired(2500)) { Check(q.BeginClose(n)); q.Remove(n); }
            Check(q.Items.Count == 0);
        });
        Console.WriteLine($"RESULT: {passed} passed / {failed} failed (no settings, registry or UI changes)");
        return failed == 0 ? 0 : 1;
    }
}

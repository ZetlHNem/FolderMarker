using System;
using System.IO;
using System.Text;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int Passed;
    private static int Failed;
    private static void Test(string name, Action action)
    {
        try { action(); Passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { Failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
    private static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "FM-LogSafety-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(root, "program");
        string legacy = Path.Combine(root, "data");
        Directory.CreateDirectory(runtime);
        Directory.CreateDirectory(legacy);
        string primary = Path.Combine(runtime, "refresh.log");
        string old = Path.Combine(legacy, "refresh.log");
        try
        {
            Test("missing log resolves to writer path and shows placeholder", () =>
            {
                Require(LogFiles.Resolve("refresh.log", runtime, legacy) == primary, "wrong missing-file path");
                Require(LogFiles.ReadTail(primary, 500) == "（暂无日志）", "wrong missing-file message");
            });
            File.WriteAllText(primary, "12:00:00.001 内容变化重画\n12:00:01.002 已更新\n", Encoding.UTF8);
            Test("program-directory log is visible without a data-directory copy", () =>
            {
                string resolved = LogFiles.Resolve("refresh.log", runtime, legacy);
                Require(resolved == primary && LogFiles.ReadTail(resolved, 500).Contains("内容变化重画"), "actual writer log invisible");
            });
            File.WriteAllText(old, "stale legacy log");
            Test("writer directory wins when both logs exist", () =>
                Require(LogFiles.Resolve("refresh.log", runtime, legacy) == primary, "stale legacy log selected"));
            Test("UTF-8 tail preserves only the requested last lines", () =>
                Require(LogFiles.ReadTail(primary, 1) == "12:00:01.002 已更新" + Environment.NewLine, "tail/encoding wrong"));
            Test("read coexists with an active writer", () =>
            {
                using var writer = File.Open(primary, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                Require(LogFiles.ReadTail(primary, 500).Contains("已更新"), "shared writer prevented reading");
            });
            Test("locked primary reports an error instead of stale legacy contents", () =>
            {
                using var locked = File.Open(primary, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                string resolved = LogFiles.Resolve("refresh.log", runtime, legacy);
                Require(resolved == primary && LogFiles.ReadTail(resolved, 500).StartsWith("读取失败："), "primary read failure hidden");
            });
            File.Delete(primary);
            Test("legacy data-directory log remains readable", () =>
            {
                string resolved = LogFiles.Resolve("refresh.log", runtime, legacy);
                Require(resolved == old && LogFiles.ReadTail(resolved, 500).Contains("stale legacy log"), "fallback missing");
            });
            File.WriteAllText(primary, "");
            Test("empty current log and zero-line requests are handled", () =>
            {
                Require(LogFiles.ReadTail(LogFiles.Resolve("refresh.log", runtime, legacy), 500) == "", "empty log used stale fallback");
                Require(LogFiles.ReadTail(old, 0) == "", "zero-line request wrong");
            });
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine($"RESULT: {Passed} passed / {Failed} failed");
        return Failed == 0 ? 0 : 1;
    }
}

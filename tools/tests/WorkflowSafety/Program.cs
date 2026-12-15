using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Services;

// Production update flow with fake commands; installation tests never invoke the installer or registry.
internal static class Program
{
    private static int passed;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    private static void CheckInstall()
    {
        Check(InstallPolicy.Startup(false, false, false, false).Enabled, "fresh install enables startup");
        Check(!InstallPolicy.Startup(true, false, false, false).Enabled, "upgrade respects disabled startup");
        Check(InstallPolicy.Startup(true, true, false, false) == (true, (bool?)null), "upgrade updates enabled startup without changing tray setting");
        Check(InstallPolicy.Startup(true, false, true, false) == (true, false), "legacy watcher only");
        Check(InstallPolicy.Startup(true, false, false, true) == (true, true), "legacy tray only");
        InstallPolicy.CheckRegistration(0);
        foreach (int code in new[] { -1, 2, 3 })
        {
            bool failed = false;
            try { InstallPolicy.CheckRegistration(code); } catch (IOException) { failed = true; }
            Check(failed, "registration error reported: " + code);
        }

        string root = Directory.CreateTempSubdirectory("FM-workflow-").FullName;
        try
        {
            string file = Path.Combine(root, "menu.msix"), update = Path.Combine(root, "new.msix");
            File.WriteAllText(file, "old"); File.WriteAllText(update, "new");
            int restored = 0;
            void Copy() => PayloadCopy.Copy(new[] { (update, file), (Path.Combine(root, "absent"), file) }, CancellationToken.None);
            void Restore() { if (File.ReadAllText(file) != "old") throw new Exception("restored before rollback"); restored++; }
            bool failed = false;
            try { InstallPolicy.CopyWithRecovery(Copy, true, Restore); } catch (IOException) { failed = true; }
            Check(failed && restored == 1, "copy failure restores old menu after file rollback");
            try { InstallPolicy.CopyWithRecovery(Copy, false, Restore); } catch (IOException) { }
            InstallPolicy.CopyWithRecovery(() => { }, true, Restore);
            Check(restored == 1, "no recovery for a missing registration or successful copy");
            bool both = false;
            try { InstallPolicy.CopyWithRecovery(Copy, true, () => throw new IOException("menu failure")); }
            catch (AggregateException ex) { both = ex.InnerExceptions.Count == 2 && ex.Message.Contains("menu failure"); }
            Check(both, "copy and recovery failures both reported");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task Main()
    {
        CheckInstall();
        const string newer = "最新版本: 3.1（有更新）\n下载: test";
        var states = new List<int>();
        UpdateUiState.Changed += () => states.Add(UpdateUiState.Stage);
        bool Idle() => UpdateUiState.Stage == 0 && UpdateUiState.Progress == 0 && !states.Contains(3);
        Task<bool> Accept(string version) => Task.FromResult(true);
        var check = await UpdateUiState.RunAsync(_ => false, () => "offline", Accept);
        Check(check.Result == UpdateResult.CheckFailed && Idle(), "failed check returns to idle");
        check = await UpdateUiState.RunAsync(_ => true, () => "最新版本: 3.0（已是最新）", Accept);
        Check(check.Result == UpdateResult.Current && Idle(), "no update does not launch setup");
        int calls = 0;
        check = await UpdateUiState.RunAsync(_ => { calls++; return true; }, () => newer, _ => Task.FromResult(false));
        Check(check.Result == UpdateResult.Cancelled && calls == 1 && Idle(), "cancel does not install or exit");
        check = await UpdateUiState.RunAsync(cmd => cmd == "update", () => newer, Accept);
        Check(check.Result == UpdateResult.InstallFailed && Idle() && states.Contains(2), "download failure does not exit or show installed");
        check = await UpdateUiState.RunAsync(cmd => cmd == "update" || throwError(), () => newer, Accept);
        static bool throwError() => throw new IOException("simulated error");
        Check(check.Result == UpdateResult.InstallFailed && check.Detail == "simulated error" && Idle(), "installer exception is recoverable");
        Check(UpdateUiState.ReadProgress("进度: 12%\n进度: 88%\n进度: 101%\n进度: ?") == 88, "last valid progress only");
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = UpdateUiState.RunAsync(cmd => cmd is "update" or "update install", () => newer, _ => gate.Task);
        var busy = await UpdateUiState.RunAsync(_ => throw new Exception(), () => newer, Accept);
        Check(busy.Result == UpdateResult.Busy, "startup and manual checks cannot run concurrently");
        gate.SetResult(true);
        check = await pending;
        Check(check.Result == UpdateResult.Started && UpdateUiState.Stage == 3 && UpdateUiState.Progress == 100,
            "only a confirmed installer launch reaches 100 percent");
        Console.WriteLine("RESULT: " + passed + " passed");
    }
}

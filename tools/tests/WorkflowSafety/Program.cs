using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Services;

// Production update flow with fake commands; installation tests never invoke the installer or registry.
internal static partial class Program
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

    // Simulate an upgrade to 3.0.9 without ever touching the installed profile.
    private const string AppVersion = "3.0.9";
    private static string updateRoot;
    private static string DataDirPath() => updateRoot;
    private static void TryLog(Exception ex) => throw new Exception("Unexpected update cache error", ex);
    private static UpdateInfo Release(string tag) => new() { Version = tag, DownloadUrl = "https://example.invalid/setup.exe" };

    private static void CheckVersions()
    {
        Check(!IsNewerVersion("v3.0.8", "3.0.9.0"), "older GitHub release cannot downgrade the installed version");
        Check(!IsNewerVersion("v3.0.9", "3.0.9.0") && !IsNewerVersion("V3.0.9.0", "3.0.9"), "missing revision equals zero");
        Check(IsNewerVersion("v3.0.10", "3.0.9") && !IsNewerVersion("3.0.9", "v3.0.10"), "compare numeric fields, not strings");
        Check(IsNewerVersion("V3.0.9.1", "3.0.9") && IsNewerVersion("4.0.0", "3.99.99"), "revision and major release advances");
        Check(!IsNewerVersion("v3.0.10", "bad"), "invalid local version cannot authorize an update");
        const string url = "https://github.com/ZetlHNem/FolderMarker/releases/tag/";
        Check(TagFromLocation(url + "v3.0.10?test") == "v3.0.10" && TagFromLocation(url + "V3.0.9.1") == "V3.0.9.1", "redirect preserves exact release tag");
        Check(TagFromLocation(url + "v3.0.10-beta") == null && TagFromLocation(url + "v3.0.10.0.1") == null, "redirect never truncates invalid tags");

        updateRoot = Directory.CreateTempSubdirectory("FM-update-").FullName;
        string path = Path.Combine(updateRoot, "update_available.txt");
        try
        {
            Check(TrayUpdateVersion() == "", "missing cache is not an update");
            foreach (string tag in new[] { "v3.0.8", "3.0.9", "V3.0.9.0" })
            {
                File.WriteAllText(path, tag, Encoding.UTF8);
                Check(TrayUpdateVersion() == "" && !Release(tag).HasUpdate, "offline first open after upgrade hides " + tag);
            }
            foreach (string tag in new[] { "", "   ", "garbage", "v3.1", "v3.0.10-beta", "x3.0.10", "v3.0.10\nv3.0.8", "v3.0.10.0.1", "v9999999999.1.2" })
            {
                File.WriteAllText(path, tag, Encoding.UTF8);
                Check(TrayUpdateVersion() == "" && !Release(tag).Ok, "invalid cache and release rejected: '" + tag.Replace("\n", "\\n") + "'");
            }
            File.WriteAllText(path, "  v3.0.10\r\n", Encoding.UTF8);
            Check(TrayUpdateVersion() == "v3.0.10", "newer cached release survives offline with BOM and whitespace");
            foreach (var info in new[] { Release("v3.0.8"), Release("v3.0.9"), Release("bad"), new UpdateInfo { Error = "offline" } })
            {
                SaveTrayUpdate(Release("v3.0.10"));
                Check(TrayUpdateVersion() == "v3.0.10", "newer check populates tray");
                SaveTrayUpdate(info);
                Check(TrayUpdateVersion() == "" && !File.Exists(path), "check clears obsolete hint: " + (info.Version ?? info.Error));
            }
        }
        finally { File.Delete(path); Directory.Delete(updateRoot); }
    }

    private static async Task Main()
    {
        CheckInstall();
        CheckVersions();
        Check(UpdateUiState.AvailableVersion == "", "new version notice starts hidden");
        var states = new List<int>();
        UpdateUiState.Changed += () => states.Add(UpdateUiState.Stage);
        bool Idle() => UpdateUiState.Stage == 0 && UpdateUiState.Progress == 0 && !states.Contains(3);
        Task<bool> Accept(string version) => Task.FromResult(true);
        UpdateInfo Newer() => Release("v3.0.10");
        string StaleLog() => "最新版本: v3.0.8（有更新）";
        int installs = 0, prompts = 0;
        bool Install() { installs++; return true; }
        Task<bool> Decline(string version) { prompts++; return Task.FromResult(false); }
        var check = await UpdateUiState.RunAsync(() => new UpdateInfo { Error = "offline" }, Install, StaleLog, Decline);
        Check(check.Result == UpdateResult.CheckFailed && check.Detail == "offline" && Idle(), "failed check reports its own error");
        foreach (string tag in new[] { "v3.0.8", "v3.0.9.0" })
        {
            check = await UpdateUiState.RunAsync(() => Release(tag), Install, StaleLog, Decline);
            Check(check.Result == UpdateResult.Current && prompts == 0 && installs == 0 && Idle()
                && UpdateUiState.AvailableVersion == "", "older/equal release clears the notice: " + tag);
        }
        string offered = null;
        check = await UpdateUiState.RunAsync(Newer, Install, StaleLog, version => { offered = version; return Task.FromResult(false); });
        Check(check.Result == UpdateResult.Cancelled && offered == "v3.0.10" && installs == 0 && Idle()
            && UpdateUiState.AvailableVersion == "v3.0.10", "startup detection persists the new version notice without auto-install");
        check = await UpdateUiState.RunAsync(() => { throw new IOException("offline"); }, Install, StaleLog, Decline);
        Check(check.Result == UpdateResult.CheckFailed && UpdateUiState.AvailableVersion == "v3.0.10",
            "temporary network failure preserves an already confirmed notice");
        check = await UpdateUiState.RunAsync(Newer, () => false, () => "download failed", Accept);
        Check(check.Result == UpdateResult.InstallFailed && check.Detail == "download failed" && Idle() && states.Contains(2)
            && UpdateUiState.AvailableVersion == "v3.0.10", "failed install preserves the notice for retry");
        UpdateUiState.DismissAvailableVersion();
        Check(UpdateUiState.AvailableVersion == "", "closing the notice dismisses it");
        check = await UpdateUiState.RunAsync(Newer, () => { installs++; return false; }, () => "download failed", Accept);
        Check(check.Result == UpdateResult.InstallFailed && installs == 1 && UpdateUiState.AvailableVersion == "v3.0.10" && Idle(),
            "explicit update action starts installation without losing its retry notice");
        check = await UpdateUiState.RunAsync(Newer, () => throw new IOException("simulated error"), StaleLog, Accept);
        Check(check.Result == UpdateResult.InstallFailed && check.Detail == "simulated error" && Idle(), "installer exception is recoverable");
        Check(UpdateUiState.ReadProgress("进度: 12%\n进度: 88%\n进度: 101%\n进度: ?") == 88, "last valid progress only");
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = UpdateUiState.RunAsync(Newer, Install, StaleLog, _ => gate.Task);
        var busy = await UpdateUiState.RunAsync(() => throw new Exception(), Install, StaleLog, Accept);
        Check(busy.Result == UpdateResult.Busy, "startup and manual checks cannot run concurrently");
        gate.SetResult(true);
        check = await pending;
        Check(check.Result == UpdateResult.Started && installs == 2 && UpdateUiState.Stage == 3 && UpdateUiState.Progress == 100
            && UpdateUiState.AvailableVersion == "v3.0.10",
            "only an explicitly accepted installer launch reaches 100 percent");
        Console.WriteLine("RESULT: " + passed + " passed");
    }
}

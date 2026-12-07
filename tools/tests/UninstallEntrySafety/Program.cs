using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int passed;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    private static int Run(string exe, string argument, string cwd, int childExit = 0)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = cwd };
        if (argument != null) start.ArgumentList.Add(argument);
        start.Environment["FM_UNINSTALL_TEST_EXIT"] = childExit.ToString();
        using var process = Process.Start(start);
        if (!process.WaitForExit(10000))
        {
            process.Kill(true);
            throw new Exception("Isolated launcher did not exit");
        }
        return process.ExitCode;
    }

    private static int Main(string[] args)
    {
        // Never point at a real app. Copy the native launcher next to a fake peer.
        string root = Path.Combine(Path.GetTempPath(), "FM-UninstallTest-" + Guid.NewGuid().ToString("N"));
        string keyPath = @"Software\FolderMarker.Tests\Uninstall-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(root);
        try
        {
            string target = Path.Combine(root, "中文 安装目录");
            string other = Path.Combine(root, "unrelated cwd");
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(other);
            string launcher = Path.Combine(target, UninstallEntry.FileName);
            string peer = Path.Combine(target, "FolderMarker.exe");
            string capture = Path.Combine(target, "capture.txt");
            Check(AppIdentity.ExecutableName == "FolderMarker.exe", "canonical executable name has no version suffix");
            Check(AppIdentity.IsProcessName("FolderMarker") && AppIdentity.IsProcessName("foldermarker3"), "watcher identity supports current and previous installed versions");
            Check(!AppIdentity.IsProcessName("FolderMarkerShell") && !AppIdentity.IsProcessName("notepad") && !AppIdentity.IsProcessName(null), "unrelated processes are not accepted as watchers");
            File.Copy(args[0], launcher);
            File.Copy(args[1], peer);
            File.Copy(args[1], Path.Combine(other, "FolderMarker.exe"));

            byte[] bytes = File.ReadAllBytes(launcher);
            int pe = BitConverter.ToInt32(bytes, 0x3c);
            Check(BitConverter.ToUInt16(bytes, pe + 24 + 68) == 2, "native launcher uses GUI subsystem without a console");
            Check(FileVersionInfo.GetVersionInfo(launcher).FileDescription == "文件夹标记 卸载程序", "launcher has Chinese product metadata");
            Check(Run(launcher, null, other) == 0, "normal entry launches the fake uninstall component");
            string[] lines = File.ReadAllLines(capture, Encoding.Unicode);
            Check(lines[0] == "\"" + peer + "\" uninstall", "normal entry passes only the confirmation command with quoted Unicode path");
            Check(lines[1] == target && !File.Exists(Path.Combine(other, "capture.txt")), "entry resolves sibling component and sets working directory independently of caller");
            Check(Run(launcher, "--quiet", other, 37) == 37, "quiet entry waits and propagates child failure code");
            lines = File.ReadAllLines(capture, Encoding.Unicode);
            Check(lines[0] == "\"" + peer + "\" uninstall --quiet", "quiet entry forwards the explicit quiet option");
            Check(Run(launcher, "/quiet", other) == 0, "legacy slash quiet option remains supported");

            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                UninstallEntry.WriteCommands(key, target);
                Check((string)key.GetValue("UninstallString") == "\"" + launcher + "\"", "Windows uninstall entry uses independent executable");
                Check((string)key.GetValue("QuietUninstallString") == "\"" + launcher + "\" --quiet", "Windows quiet uninstall entry uses independent executable");
                File.Move(launcher, launcher + ".held");
                bool rejected = false;
                try { UninstallEntry.WriteCommands(key, target); } catch (FileNotFoundException) { rejected = true; }
                Check(rejected, "missing standalone entry is rejected before command registration");
                File.Move(launcher + ".held", launcher);
            }

            foreach (string name in new[] { "unins000.exe", "unins000.dat", "UNINS001.MSG", "unins12.exe", "unins-custom.exe", "unins000.exe.bak", "uninstall-notes.txt" })
                File.WriteAllText(Path.Combine(target, name), "test");
            UninstallEntry.RemoveLegacyFiles(target);
            Check(!File.Exists(Path.Combine(target, "unins000.exe")) && !File.Exists(Path.Combine(target, "unins000.dat"))
                && !File.Exists(Path.Combine(target, "UNINS001.MSG")) && !File.Exists(Path.Combine(target, "unins12.exe")), "cleanup removes only numbered legacy Inno files");
            Check(File.Exists(launcher) && File.Exists(peer)
                && File.Exists(Path.Combine(target, "unins-custom.exe")) && File.Exists(Path.Combine(target, "unins000.exe.bak"))
                && File.Exists(Path.Combine(target, "uninstall-notes.txt")), "legacy cleanup preserves Uninstall.exe and unrelated files");

            foreach (string suffix in new[] { ".exe", ".dll", ".deps.json", ".runtimeconfig.json", ".pdb" })
                File.WriteAllText(Path.Combine(target, AppIdentity.LegacyProcessName + suffix), "old component");
            File.WriteAllText(Path.Combine(target, "FolderMarker3-user-notes.txt"), "keep");
            AppIdentity.RemoveLegacyProgramFiles(target);
            Check(!File.Exists(Path.Combine(target, "FolderMarker3.exe")) && !File.Exists(Path.Combine(target, "FolderMarker3.deps.json")), "upgrade retires only known renamed program components");
            Check(File.Exists(peer) && File.Exists(launcher) && File.Exists(Path.Combine(target, "FolderMarker3-user-notes.txt")), "renamed component cleanup preserves new binaries and unrelated data");

            File.Delete(peer);
            Check(Run(launcher, "--quiet", other) == 2, "missing sibling fails quietly without using another installation");
            File.WriteAllText(peer, "invalid executable");
            Check(Run(launcher, "--quiet", other) != 0, "damaged component reports failure without deleting data");
            Console.WriteLine("PASS " + passed + " isolated uninstall entry checks");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, false);
            Directory.Delete(root, true);
        }
    }
}

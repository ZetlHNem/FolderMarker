using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int passed;
    private static void Check(bool value) { if (!value) throw new Exception("assertion failed"); }
    private static void Test(string name, Action action) { action(); passed++; Console.WriteLine("PASS " + name); }
    private static void Rejected(string path, string text)
    {
        File.WriteAllText(path, text);
        try { TrayMenuResult.Read(path); }
        catch (InvalidDataException) { return; }
        throw new Exception("invalid result accepted");
    }
    private static int Main()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "cases-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try
        {
            string path = null;
            Test("result path uses application data rather than launcher TEMP", () =>
            {
                path = TrayMenuResult.CreatePath(root);
                Check(Path.GetDirectoryName(path) == Path.Combine(root, "runtime", "tray-menu"));
            });
            Test("every menu request gets an independent result path", () =>
            {
                var paths = new HashSet<string>(Enumerable.Range(0, 100).Select(_ => TrayMenuResult.CreatePath(root)));
                Check(paths.Count == 100 && paths.All(p => !File.Exists(p)));
            });
            Test("missing launcher-style result directory is recreated before writing", () =>
            {
                string missing = Path.Combine(root, "removed-launcher-temp", "nested", "result.txt");
                Check(!Directory.Exists(Path.GetDirectoryName(missing)));
                TrayMenuResult.Write(missing, 1);
                Check(TrayMenuResult.Read(missing) == 1);
            });
            Test("live list reorder cannot redirect an open menu to a different folder", () =>
            {
                var folders = new List<string> { @"C:\甲\same", @"C:\乙\same" };
                TrayMenuResult.WriteFolders(path, folders);
                folders.Reverse();
                TrayMenuResult.Write(path, 1001);
                Check(TrayMenuResult.ReadFolders(path)[TrayMenuResult.Read(path) - 1000] == @"C:\乙\same");
                TrayMenuResult.Cleanup(path);
                Check(!File.Exists(path) && !File.Exists(path + ".folders"));
            });
            Test("a lost snapshot does not return the latest list", () =>
            {
                try { TrayMenuResult.ReadFolders(path); }
                catch (FileNotFoundException) { return; }
                throw new Exception("missing snapshot accepted");
            });
            Test("all root commands and folder selection IDs round-trip", () =>
            {
                foreach (int command in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 1000, 1050 })
                { TrayMenuResult.Write(path, command); Check(TrayMenuResult.Read(path) == command); }
            });
            Test("dismissed menus preserve cancellation instead of invoking a command", () =>
            { TrayMenuResult.Write(path, 0); Check(TrayMenuResult.Read(path) == 0); });
            Test("UI failure marker cannot dispatch a tray command", () => Rejected(path, "-1"));
            Test("empty malformed and overflowing results are rejected", () =>
            { foreach (string value in new[] { "", "bad", "2147483648", "1\n7" }) Rejected(path, value); });
            Test("missing result reports a read failure", () =>
            {
                try { TrayMenuResult.Read(Path.Combine(root, "absent.txt")); }
                catch (FileNotFoundException) { return; }
                throw new Exception("missing file accepted");
            });
            Test("write failures propagate so the menu host can log them", () =>
            {
                string file = Path.Combine(root, "blocked"); File.WriteAllText(file, "not a directory");
                try { TrayMenuResult.Write(Path.Combine(file, "result.txt"), 1); }
                catch (IOException) { return; }
                throw new Exception("write failure swallowed");
            });
            Console.WriteLine("RESULT: " + passed + " passed; installed data and processes untouched");
            return 0;
        }
        finally
        {
            string allowed = Path.GetFullPath(AppContext.BaseDirectory) + "cases-";
            if (!root.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new Exception("unsafe cleanup");
            Directory.Delete(root, true);
        }
    }
}

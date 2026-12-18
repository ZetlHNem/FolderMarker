using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Services;

internal static partial class Program
{
    // Compile the real cache and signature against isolated folders; only Shell capture/classification is stubbed.
    private static int _nativeCaptures;
    private static string NativeCachePath(string folder) => Path.Combine(CacheIconDir(), "native", PathHash(folder) + ".png");
    private static bool IsPlausibleSandwichNative(Bitmap image, Bitmap shell) => image.Size == shell.Size;
    private static Bitmap GrabNativeSandwich(string folder)
    {
        Interlocked.Increment(ref _nativeCaptures);
        Thread.Sleep(10); // allow the other test threads to contend on the real cache mutex
        return new Bitmap(32, 32);
    }

    private static void CheckNativePreviewStyleSwitches()
    {
        using var shell = new Bitmap(32, 32);
        string[] folders = Enumerable.Range(1, 6).Select(n => NewFolder("preview-" + n)).ToArray();
        _nativeCaptures = 0;
        foreach (string folder in folders)
        {
            File.WriteAllText(Path.Combine(folder, "cover.png"), "cover");
            using Bitmap preview = LoadNativePreview(folder, shell);
            string cache = NativeCachePath(folder);
            Require(preview != null && File.Exists(cache) && File.Exists(SigPath(cache)), "initial cache incomplete");
            NudgeWriteTime(folder, 1);
        }
        Require(_nativeCaptures == folders.Length, "unexpected cold captures");

        string[] cacheFiles = folders.SelectMany(folder =>
        {
            string cache = NativeCachePath(folder);
            return new[] { cache, SigPath(cache) };
        }).ToArray();
        DateTime[] timestamps = cacheFiles.Select(File.GetLastWriteTimeUtc).ToArray();
        _nativeCaptures = 0;
        for (int round = 0; round < 10; round++)
        foreach (int style in new[] { FolderIconStylePolicy.Win10, FolderIconStylePolicy.MacOS, FolderIconStylePolicy.Win11 })
        {
            FolderIconStyle = style;
            foreach (string folder in folders)
            {
                if (style == FolderIconStylePolicy.Win11)
                {
                    using Bitmap preview = LoadNativePreview(folder, shell);
                    Require(preview != null, "lost preview on return to Win11");
                }
                NudgeWriteTime(folder, 1);
            }
        }
        Console.WriteLine($"6 folders, 10 returns to Win11: {_nativeCaptures} extra native captures");
        Require(_nativeCaptures == 0, "style-only timestamp nudges invalidated native previews");
        Require(timestamps.SequenceEqual(cacheFiles.Select(File.GetLastWriteTimeUtc)), "style-only switches rewrote native cache files");

        string folderToEdit = folders[0];
        string second = Path.Combine(folderToEdit, "second.png");
        string renamed = Path.Combine(folderToEdit, "renamed.png");
        File.WriteAllText(Path.Combine(folderToEdit, "desktop.ini"), "[.ShellClassInfo]");
        using (Bitmap hit = LoadNativePreview(folderToEdit, shell))
            Require(hit != null && _nativeCaptures == 0, "desktop.ini invalidated native preview");
        foreach (Action edit in new Action[] {
            () => File.WriteAllText(second, "photo"),
            () => File.SetLastWriteTimeUtc(second, DateTime.UtcNow.AddMinutes(-5)),
            () => File.Move(second, renamed),
            () => File.Delete(renamed),
            () => File.AppendAllText(Path.Combine(folderToEdit, "cover.png"), " changed") })
        {
            int before = _nativeCaptures;
            edit();
            using (Bitmap fresh = LoadNativePreview(folderToEdit, shell))
                Require(fresh != null && _nativeCaptures == before + 1, "content change did not refresh preview");
            using (Bitmap hit = LoadNativePreview(folderToEdit, shell))
                Require(hit != null && _nativeCaptures == before + 1, "fresh preview was not reusable");
        }

        string concurrentFolder = folders[1];
        File.WriteAllText(Path.Combine(concurrentFolder, "concurrent.png"), "concurrent");
        _nativeCaptures = 0;
        Parallel.For(0, 12, _ =>
        {
            using Bitmap preview = LoadNativePreview(concurrentFolder, shell);
            if (preview == null) throw new Exception("concurrent preview returned null");
        });
        Require(_nativeCaptures == 1, "parallel callers published duplicate native previews");
    }
}
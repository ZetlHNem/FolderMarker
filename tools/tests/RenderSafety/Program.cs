using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private static string TestRoot;
    private static int ExtractCalls;
    private static string Io(string p) => p;
    private static string CacheIconDir() => TestRoot;
    private static void TryLog(Exception e) => throw new Exception("Unexpected render failure", e);
    private static void DebugLog(string text) { }
    // Actual cache/clone/reset implementation, deterministic icon source. No Shell API.
    private static Bitmap ExtractIconBitmap(string path, int index, int size)
    {
        Interlocked.Increment(ref ExtractCalls);
        return TestBitmap(size);
    }
    private static Bitmap TestBitmap(int size)
    {
        var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.Clear(Color.Gold);
        return image;
    }
    private static int CaptureCalls;
    private static bool CaptureFails;
    private static bool CaptureInvalid;
    private static Color CaptureColor = Color.Blue;
    private static string CurrentSignature = "v2\t1\tcover.png\t100\t1";
    private static string NativeCachePath(string folder) => Path.Combine(TestRoot, "native", "preview.png");
    private static string ComputeSignature(string folder, string cached) => CurrentSignature;
    private static string ReadCacheSig(string path)
    {
        try { return File.ReadAllText(path + ".sig"); } catch { return null; }
    }
    private static void WriteCacheSig(string path, string sig) => File.WriteAllText(path + ".sig", sig);
    private static bool IsPlausibleSandwichNative(Bitmap image, Bitmap shell) => image.Width == 256 && image.Height == 256;
    private static Bitmap GrabNativeSandwich(string folder)
    {
        Interlocked.Increment(ref CaptureCalls);
        if (CaptureFails) return null;
        Bitmap image = TestBitmap(CaptureInvalid ? 32 : 256);
        using var g = Graphics.FromImage(image);
        g.Clear(CaptureColor);
        return image;
    }

    private static void SeedNative(string sig, bool corrupt = false)
    {
        string path = NativeCachePath("folder");
        if (corrupt) File.WriteAllText(path, "not a PNG");
        else { using Bitmap image = TestBitmap(256); image.Save(path, ImageFormat.Png); }
        if (sig == null) File.Delete(path + ".sig");
        else WriteCacheSig(path, sig);
        CaptureCalls = 0;
        CaptureFails = false;
        CaptureInvalid = false;
    }

    private static void NativePreviewTests()
    {
        using Bitmap shell = TestBitmap(256);
        SeedNative(CurrentSignature);
        using (Bitmap hit = LoadNativePreview("folder", shell))
        {
            Require(CaptureCalls == 0 && hit.GetPixel(0, 0).ToArgb() == Color.Gold.ToArgb(), "matching signature must reuse cache");
            // The returned image must not keep the PNG locked or share its ownership.
            using var exclusive = File.Open(NativeCachePath("folder"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        Console.WriteLine("PASS matching native signature reuses an independently owned image");

        foreach (string saved in new[] { "v2\t1\tcover.png\t100\t0", "broken signature", null })
        {
            SeedNative(saved);
            using Bitmap fresh = LoadNativePreview("folder", shell);
            Require(CaptureCalls == 1 && fresh.GetPixel(0, 0).ToArgb() == CaptureColor.ToArgb(), "stale/missing signature reused old native preview");
            Require(ReadCacheSig(NativeCachePath("folder")) == CurrentSignature, "new capture signature not saved");
        }
        Console.WriteLine("PASS changed, malformed and missing native signatures trigger capture");

        SeedNative(CurrentSignature, corrupt: true);
        using (Bitmap recovered = LoadNativePreview("folder", shell))
            Require(CaptureCalls == 1 && recovered != null, "corrupt native PNG was not recaptured");
        Console.WriteLine("PASS corrupt native PNG triggers capture");

        SeedNative("old signature");
        CaptureFails = true;
        using (Bitmap failed = LoadNativePreview("folder", shell))
            Require(failed == null && ReadCacheSig(NativeCachePath("folder")) == "old signature", "failed capture accepted/tagged stale cache as fresh");
        Console.WriteLine("PASS failed capture does not reuse or retag stale cache");

        CaptureFails = false;
        using (Bitmap retry = LoadNativePreview("folder", shell))
            Require(retry != null && CaptureCalls == 2, "failed capture did not retry");
        Console.WriteLine("PASS failed capture retries successfully");

        SeedNative("old signature");
        CaptureInvalid = true;
        using (Bitmap invalid = LoadNativePreview("folder", shell))
            Require(invalid == null && ReadCacheSig(NativeCachePath("folder")) == "old signature", "invalid capture accepted or committed");
        Console.WriteLine("PASS implausible new captures are rejected");
        CaptureInvalid = false;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static int Main()
    {
        TestRoot = Path.Combine(Path.GetTempPath(), "FM-RenderSafety-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(TestRoot, "native"));
        try
        {
            using (Bitmap first = LoadShell())
            using (Bitmap second = LoadShell())
            {
                Require(!ReferenceEquals(first, second), "callers share a Bitmap");
                first.SetPixel(0, 0, Color.Red);
                Require(second.GetPixel(0, 0).ToArgb() == Color.Gold.ToArgb(), "clone mutation leaked into cache");
                ResetShell();
                Require(first.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb(), "reset disposed caller image");
            }
            Console.WriteLine("PASS reset and mutation do not affect owned snapshots");

            ResetShell(); ExtractCalls = 0;
            var errors = new ConcurrentQueue<Exception>();
            Parallel.For(0, 8, worker =>
            {
                try
                {
                    for (int i = 0; i < 40; i++)
                    {
                        using Bitmap image = LoadShell();
                        Require(image != null, "cache returned null");
                        if ((i + worker) % 13 == 0) ResetShell();
                        using var output = new Bitmap(32, 32);
                        using var g = Graphics.FromImage(output);
                        g.DrawImage(image, new Rectangle(0, 0, 32, 32));
                        Require(output.GetPixel(16, 16).A == 255, "rendered snapshot corrupt");
                    }
                }
                catch (Exception e) { errors.Enqueue(e); }
            });
            Require(errors.IsEmpty, errors.TryPeek(out Exception error) ? error.ToString() : "render error");
            Console.WriteLine("PASS 320 concurrent loads/renders with cache resets");
            NativePreviewTests();
            Console.WriteLine("RESULT: 8 passed / 0 failed");
            return 0;
        }
        catch (Exception e) { Console.WriteLine("FAIL " + e); return 1; }
        finally
        {
            ResetShell();
            Directory.Delete(TestRoot, true);
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

internal static partial class Program
{
    // Return an owned bitmap. Content freshness and bitmap validity are separate checks.
    private static Bitmap LoadNativePreview(string folder, Bitmap shell)
    {
        string path = NativeCachePath(folder);
        string sig = ComputeSignature(folder, null);
        try
        {
            if (!string.IsNullOrEmpty(sig)
                && string.Equals(ReadCacheSig(path), sig, StringComparison.Ordinal)
                && File.Exists(Io(path)))
            {
                using (Bitmap cached = new Bitmap(Io(path)))
                {
                    if (IsPlausibleSandwichNative(cached, shell))
                        return new Bitmap(cached);
                }
                DebugLog("native cache: 校验失败，重新抓取 " + folder);
            }
        }
        catch { }

        Bitmap native = GrabNativeSandwich(folder);
        if (native == null) return null;
        if (!IsPlausibleSandwichNative(native, shell))
        {
            native.Dispose();
            return null;
        }
        try
        {
            Directory.CreateDirectory(Io(Path.GetDirectoryName(path)));
            // Invalidate before replacing the PNG: a failed write must not leave a valid old signature.
            File.Delete(Io(path + ".sig"));
            native.Save(Io(path), ImageFormat.Png);
            WriteCacheSig(path, sig);
        }
        catch { }
        return native;
    }
}

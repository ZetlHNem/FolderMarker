using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal static partial class Program
{
    // A stable content signature for the Explorer-generated folder preview.
    // Folder mtime is intentionally excluded: FolderMarker nudges it to invalidate
    // Explorer's thumbnail cache after a style-only change.
    private static string ComputeNativePreviewSignature(string folder)
    {
        try
        {
            var entries = new List<string>();
            foreach (string entry in Directory.EnumerateFileSystemEntries(Io(folder)))
            {
                string name = Path.GetFileName(entry);
                if (string.IsNullOrWhiteSpace(name)
                    || string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "thumbs.db", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "ehthumbs.db", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".fm_tmp", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".fm_write_tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (Directory.Exists(Io(entry)))
                {
                    var directory = new DirectoryInfo(Io(entry));
                    if (directory.Exists)
                    {
                        entries.Add("D\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name))
                            + "\t" + directory.LastWriteTimeUtc.Ticks);
                    }
                }
                else
                {
                    var file = new FileInfo(Io(entry));
                    if (file.Exists)
                    {
                        entries.Add("F\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name))
                            + "\t" + file.Length + "\t" + file.LastWriteTimeUtc.Ticks);
                    }
                }
            }

            entries.Sort(StringComparer.Ordinal);
            string fingerprint = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(string.Join("\n", entries))));
            return "native-v1\t" + fingerprint;
        }
        catch { return ""; }
    }

    // The app and the background watcher may both need the same folder preview.
    // Serialize by cache path and re-check after acquiring the cross-process lock.
    private static Bitmap LoadNativePreview(string folder, Bitmap shell)
    {
        string path = NativeCachePath(folder);
        try
        {
            using (PathLock(path))
            {
                string sig = ComputeNativePreviewSignature(folder);
                if (string.IsNullOrEmpty(sig)) return null;

                try
                {
                    if (string.Equals(ReadCacheSig(path), sig, StringComparison.Ordinal)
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

                try { SaveNativePreviewCache(path, native, sig); }
                catch { }
                return native;
            }
        }
        catch (Exception ex)
        {
            TryLog(ex);
            return null;
        }
    }

    private static void SaveNativePreviewCache(string path, Bitmap native, string sig)
    {
        string directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(Io(directory));
        string nonce = Guid.NewGuid().ToString("N");
        string imageTemp = path + "." + nonce + ".tmp";
        string signaturePath = path + ".sig";
        string signatureTemp = signaturePath + "." + nonce + ".tmp";
        try
        {
            // Publish complete files atomically so parallel readers/scanners never see a partial PNG or signature.
            native.Save(Io(imageTemp), ImageFormat.Png);
            File.Move(Io(imageTemp), Io(path), true);
            File.WriteAllText(Io(signatureTemp), sig, new UTF8Encoding(false));
            File.Move(Io(signatureTemp), Io(signaturePath), true);
        }
        finally
        {
            try { if (File.Exists(Io(imageTemp))) File.Delete(Io(imageTemp)); } catch { }
            try { if (File.Exists(Io(signatureTemp))) File.Delete(Io(signatureTemp)); } catch { }
        }
    }
}

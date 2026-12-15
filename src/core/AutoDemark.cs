using System;
using System.IO;

internal static partial class Program
{
    private const int AutoDemarkMaxDirs = 200000;

    // Kept separate so regressions can scan an isolated tree, never a user's drive.
    private static void DemarkWalk(string dir, int depth, int maxDepth,
        ref int scanned, ref int reverted, ref int failed, System.Threading.CancellationToken stop = default)
    {
        if (stop.IsCancellationRequested || depth > maxDepth || scanned >= AutoDemarkMaxDirs) { return; }
        try
        {
            if ((File.GetAttributes(Io(dir)) & FileAttributes.ReparsePoint) != 0) { return; }
            scanned++;
            string ini = Path.Combine(Io(dir), "desktop.ini");
            // A parent's mtime says nothing about changes in its descendants.
            // Always descend, and serialize classification with clear/set/parking.
            if (File.Exists(ini))
            {
                using (PathLock(ini))
                {
                    if (HasMarkerIcon(ini) && IsForeignMark(dir, ini, out string owner))
                    {
                        if (!File.Exists(ini + ".fm_tmp") && EngineMain(new string[] { "clear", "none", dir, "quiet" }) == 0)
                        {
                            reverted++;
                            DebugLog("auto demark: " + dir + " <- " + owner);
                        }
                        else
                        {
                            failed++;
                            DebugLog("auto demark: 未能还原 " + dir);
                        }
                    }
                }
            }
            foreach (string sub in Directory.EnumerateDirectories(Io(dir)))
            {
                if (stop.IsCancellationRequested) return;
                if (SkipAutoDemarkDir(Path.GetFileName(sub))) { continue; }
                DemarkWalk(sub, depth + 1, maxDepth, ref scanned, ref reverted, ref failed, stop);
            }
        }
        catch (Exception ex) { TryLog(ex); }
    }

    private static bool SkipAutoDemarkDir(string name)
    {
        if (string.IsNullOrEmpty(name) || name[0] == '.') { return true; }
        switch (name.ToLowerInvariant())
        {
            case "$recycle.bin":
            case "system volume information":
            case "windows":
            case "program files":
            case "program files (x86)":
            case "programdata":
            case "appdata":
            case "recovery":
            case "perflogs":
            case "msocache":
            case "config.msi":
            case "node_modules":
            case "$windows.~bt":
            case "$windows.~ws":
                return true;
        }
        return false;
    }
}

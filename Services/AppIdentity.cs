using System;
using System.IO;

namespace FolderMarker.WinUI3.Services
{
    internal static class AppIdentity
    {
        internal const string ExecutableName = "FolderMarker.exe";
        internal const string ProcessName = "FolderMarker";
        internal const string LegacyProcessName = "FolderMarker3";

        // Persisted watch.pid can still belong to the previous installed build.
        internal static bool IsProcessName(string name) =>
            string.Equals(name, ProcessName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, LegacyProcessName, StringComparison.OrdinalIgnoreCase);

        internal static void RemoveLegacyProgramFiles(string directory)
        {
            foreach (string suffix in new[] { ".exe", ".dll", ".deps.json", ".runtimeconfig.json", ".pdb" })
            {
                string file = Path.Combine(directory, LegacyProcessName + suffix);
                // Called only after the new payload and registration have succeeded.
                // A locked old file can safely remain until the next installation.
                try { File.Delete(file); } catch { }
            }
        }
    }
}

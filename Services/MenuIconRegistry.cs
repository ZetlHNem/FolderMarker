using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>Classic-menu icon mappings, including the note action and theme updates.</summary>
    internal static class MenuIconRegistry
    {
        private const string Root = @"Software\Classes\Directory\shell\FolderMarker";
        private static readonly string[] Colors = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };

        // Pure path mapping: safe to exercise without the installed menu/registry.
        // Keep these key names in sync with Installer.RegisterMenu.

        internal static Dictionary<string, string> Entries(string icons, int choice, Func<string, bool> exists, bool dark = false)
        {
            choice = IconStylePolicy.Validate(choice);
            int style = IconStylePolicy.Resolve(choice, dark);
            string suffix = style == 1 ? "white" : style == 2 ? "black" : null;
            string Select(string name, bool parent = false)
            {
                if (suffix != null)
                {
                    string candidate = parent ? Path.Combine(icons, name + "-" + suffix + ".ico")
                        : Path.Combine(icons, "submenu", name + "-" + suffix + ".ico");
                    if (exists(candidate)) return candidate;
                }
                return Path.Combine(icons, name + ".ico");
            }
            string palette = Select("palette");
            if (choice == 0 || choice == IconStylePolicy.FollowSystem)
            {
                string candidate = Path.Combine(icons, "submenu", "palette-color-" + (dark ? "dark" : "light") + ".ico");
                palette = exists(candidate) ? candidate : Path.Combine(icons, "palette.ico");
            }
            var entries = new Dictionary<string, string>
            {
                [""] = Select("menu", parent: true),
                [@"shell\1_colors"] = palette,
                [@"shell\1_icon"] = Select("custom"),
                [@"shell\1_colors\shell\8_pick"] = Select("pick"),
                [@"shell\1_colors\shell\9_undo"] = Select("undo"),
                [@"shell\2_note"] = Select("note"),
                [@"shell\3_clear"] = Select("clear"),
                [@"shell\4_manage"] = Select("manage"),
            };
            for (int i = 0; i < Colors.Length; i++)
                entries[@"shell\1_colors\shell\" + (i + 1) + "_" + Colors[i]] = Path.Combine(icons, Colors[i] + ".ico");
            return entries;
        }

        internal static void Apply(string icons, int choice)
        {
            bool changed = false;
            // Never install a partial menu just because a theme changed.
            using (var root = Registry.CurrentUser.OpenSubKey(Root, writable: true))
            {
                if (root == null) return;
                foreach (var entry in Entries(icons, choice, File.Exists, IconStylePolicy.ReadDark(taskbar: false)))
                {
                    if (entry.Key.Length == 0) { changed |= SetIcon(root, entry.Value); continue; }
                    using (var key = root.OpenSubKey(entry.Key, writable: true))
                        if (key != null) changed |= SetIcon(key, entry.Value);
                }
            }
            if (changed) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        private static bool SetIcon(RegistryKey key, string path)
        {
            if (string.Equals(key.GetValue("Icon") as string, path, StringComparison.OrdinalIgnoreCase)) return false;
            key.SetValue("Icon", path, RegistryValueKind.String);
            return true;
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}

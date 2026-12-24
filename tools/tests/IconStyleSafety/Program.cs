using System;
using System.IO;
using System.Linq;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int passed, failed;
    private static void Test(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static int Main()
    {
        Test("system is last and persisted legacy indices remain unchanged", () =>
            Require(string.Join("/", IconStylePolicy.Titles) == "彩色/白色/黑色/跟随系统"
                && IconStylePolicy.FollowSystem == 3, "option ordering changed"));
        Test("all four choices are accepted without resolving the saved choice", () =>
        {
            for (int choice = 0; choice <= 3; choice++)
                Require(IconStylePolicy.Validate(choice) == choice, "saved choice lost");
        });
        Test("invalid persisted values fall back to color", () =>
        {
            foreach (int value in new[] { int.MinValue, -1, 4, 999, int.MaxValue })
                Require(IconStylePolicy.Validate(value) == 0 && IconStylePolicy.Resolve(value, true) == 0, "invalid value accepted");
        });
        Test("manual choices are unaffected by light or dark themes", () =>
        {
            for (int choice = 0; choice < 3; choice++)
                foreach (bool dark in new[] { false, true })
                    Require(IconStylePolicy.Resolve(choice, dark) == choice, "manual choice overridden");
        });
        Test("system mode resolves dark to white and light to black", () =>
            Require(IconStylePolicy.Resolve(3, true) == 1 && IconStylePolicy.Resolve(3, false) == 2, "system mapping wrong"));
        Test("separate taskbar/menu themes support Windows custom mode", () =>
        {
            Require(IconStylePolicy.Resolve(3, true) == 1 && IconStylePolicy.Resolve(3, false) == 2, "mixed themes coupled");
            Require(IconStylePolicy.Validate(3) == 3, "resolution overwrote saved choice");
        });
        string icons = Path.GetFullPath("isolated-icon-mapping");
        Test("color mapping uses original parent and detailed item colors", () =>
        {
            var entries = MenuIconRegistry.Entries(icons, 0, _ => true);
            Require(entries.Count == 15, "missing menu items");
            Require(entries[@"shell\1_icon"] == Path.Combine(icons, "custom.ico"), "wrong custom icon action");
            Require(entries[""] == Path.Combine(icons, "menu.ico"), "wrong parent");
            Require(entries[@"shell\1_colors"] == Path.Combine(icons, "submenu", "palette-color-light.ico"), "wrong palette");
            Require(entries[@"shell\2_note"] == Path.Combine(icons, "note.ico"), "wrong note");
            Require(entries[@"shell\3_clear"] == Path.Combine(icons, "clear.ico"), "wrong clear");
        });
        Test("both neutral modes cover parent and every non-color command", () =>
        {
            foreach (bool dark in new[] { false, true })
            {
                string suffix = dark ? "white" : "black";
                var entries = MenuIconRegistry.Entries(icons, IconStylePolicy.Resolve(3, dark), _ => true);
                Require(entries[""] == Path.Combine(icons, "menu-" + suffix + ".ico"), "wrong parent");
                foreach (string name in new[] { "palette", "custom", "note", "clear", "manage", "pick", "undo" })
                    Require(entries.Values.Contains(Path.Combine(icons, "submenu", name + "-" + suffix + ".ico")), "missing " + name);
            }
        });
        Test("H on dark and L on light for color and system choices", () =>
        {
            foreach (int choice in new[] { 0, 3, -1, 4, int.MaxValue })
                foreach (bool dark in new[] { false, true })
                {
                    var entries = MenuIconRegistry.Entries(icons, choice, _ => true, dark);
                    Require(entries[@"shell\1_colors"] == Path.Combine(icons, "submenu", "palette-color-" + (dark ? "dark" : "light") + ".ico"), "wrong theme variant");
                    string suffix = choice == 3 ? (dark ? "white" : "black") : null;
                    Require(entries[@"shell\1_icon"] == (suffix == null ? Path.Combine(icons, "custom.ico") : Path.Combine(icons, "submenu", "custom-" + suffix + ".ico")), "wrong custom variant");
                }
        });
        Test("explicit neutral choices override palette theme", () =>
        {
            foreach (int choice in new[] { 1, 2 })
                foreach (bool dark in new[] { false, true })
                {
                    var entries = MenuIconRegistry.Entries(icons, choice, _ => true, dark);
                    Require(entries[@"shell\1_colors"] == Path.Combine(icons, "submenu", "palette-" + (choice == 1 ? "white" : "black") + ".ico"), "manual neutral overridden");
                }
        });
        Test("seven color dots stay colored in every choice and theme", () =>
        {
            foreach (int style in new[] { 0, 1, 2, 3 })
            foreach (bool dark in new[] { false, true })
            {
                var entries = MenuIconRegistry.Entries(icons, style, _ => true, dark);
                string[] colors = { "red", "orange", "yellow", "green", "blue", "purple", "gray" };
                for (int i = 0; i < colors.Length; i++)
                    Require(entries[@"shell\1_colors\shell\" + (i + 1) + "_" + colors[i]] == Path.Combine(icons, colors[i] + ".ico"), "dot changed");
            }
        });
        Test("missing neutral assets fall back individually to original colors", () =>
        {
            var entries = MenuIconRegistry.Entries(icons, 1, _ => false);
            Require(entries[""] == Path.Combine(icons, "menu.ico") && entries[@"shell\1_colors"] == Path.Combine(icons, "palette.ico"), "fallback wrong");
            entries = MenuIconRegistry.Entries(icons, 2, p => p.EndsWith("palette-black.ico"));
            Require(entries[@"shell\1_colors"].EndsWith("palette-black.ico") && entries[@"shell\2_note"].EndsWith("note.ico") && entries[@"shell\3_clear"].EndsWith("clear.ico"), "fallback not per-item");
        });
        Test("missing themed and custom assets fall back independently", () =>
        {
            foreach (int choice in new[] { 0, 1, 2, 3 })
            foreach (bool dark in new[] { false, true })
            {
                var entries = MenuIconRegistry.Entries(icons, choice, _ => false, dark);
                Require(entries[@"shell\1_colors"] == Path.Combine(icons, "palette.ico"), "palette fallback wrong");
                Require(entries[@"shell\1_icon"] == Path.Combine(icons, "custom.ico"), "custom fallback wrong");
            }
            var partial = MenuIconRegistry.Entries(icons, 3, p => p.EndsWith("custom-white.ico"), true);
            Require(partial[@"shell\1_colors"] == Path.Combine(icons, "palette.ico") && partial[@"shell\1_icon"].EndsWith("custom-white.ico"), "fallback coupled");
        });
        Console.WriteLine($"RESULT: {passed} passed / {failed} failed (no settings or registry writes)");
        return failed == 0 ? 0 : 1;
    }
}

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using FolderMarker.Core;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static int passed;
    private static int failed;

    private static void Test(string name, Action check)
    {
        try { check(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static bool SamePixels(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
            if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) return false;
        return true;
    }

    private static Bitmap ComposeWin10Preview(Bitmap[] items, bool[] folders)
    {
        using Bitmap back = FolderStyleRenderer.RenderBack(FolderIconStylePolicy.Win10);
        using Bitmap front = FolderStyleRenderer.RenderFront(FolderIconStylePolicy.Win10, closed: false);
        Bitmap result = FolderStyleRenderer.NewCanvas(256);
        try
        {
            using (Graphics g = Graphics.FromImage(result))
            {
                FolderStyleRenderer.Configure(g);
                g.DrawImage(back, 0, 0);
                FolderStyleRenderer.DrawContent(g, items, folders, FolderIconStylePolicy.Win10);
                g.DrawImage(front, 0, 0);
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    private static int CountPixels(Bitmap image, Func<Color, bool> predicate)
    {
        int count = 0;
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
            if (predicate(image.GetPixel(x, y))) count++;
        return count;
    }

    private static int DifferencePixels(Bitmap a, Bitmap b, Rectangle area)
    {
        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
            if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) count++;
        return count;
    }

    private static int Main()
    {
        Test("stable Win10 / Win11 / macOS values and fallback", () =>
        {
            Require(FolderIconStylePolicy.Validate(0) == 0, "Win10 id changed");
            Require(FolderIconStylePolicy.Validate(1) == 1, "Win11 id changed");
            Require(FolderIconStylePolicy.Validate(2) == 2, "macOS id changed");
            Require(FolderIconStylePolicy.Validate(-1) == 1 && FolderIconStylePolicy.Validate(3) == 1,
                "invalid choice must keep the bundled Win11 assets");
            Require(FolderIconStylePolicy.DirectoryName(0) == "win10"
                && FolderIconStylePolicy.DirectoryName(1) == "win11"
                && FolderIconStylePolicy.DirectoryName(2) == "macos", "style cache directory mapping changed");
            Require(FolderIconStylePolicy.AssetDirectoryName(FolderIconStylePolicy.Win10) == "win10-v7"
                && FolderIconStylePolicy.AssetDirectoryName(FolderIconStylePolicy.Win11) == "win11"
                && FolderIconStylePolicy.AssetDirectoryName(FolderIconStylePolicy.MacOS) == "macos-v2",
                "versioned assets do not have an isolated cache path");
            Require(FolderIconStylePolicy.CacheStamp(FolderIconStylePolicy.Win10) == "0@7"
                && FolderIconStylePolicy.RequiresRenderRebuild("0", FolderIconStylePolicy.Win10)
                && !FolderIconStylePolicy.RequiresRenderRebuild("0@7", FolderIconStylePolicy.Win10),
                "legacy Win10 state did not upgrade exactly once");
            Require(FolderIconStylePolicy.CacheStamp(FolderIconStylePolicy.MacOS) == "2@2"
                && FolderIconStylePolicy.RequiresRenderRebuild("2", FolderIconStylePolicy.MacOS)
                && !FolderIconStylePolicy.RequiresRenderRebuild("2@2", FolderIconStylePolicy.MacOS),
                "legacy macOS state did not upgrade exactly once");
            Require(!FolderIconStylePolicy.RequiresRebuild(null, FolderIconStylePolicy.Win11), "preference-free Win11 state should not be rewritten");
            Require(!FolderIconStylePolicy.RequiresRebuild(0, FolderIconStylePolicy.Win10), "same style rebuilt");
            Require(FolderIconStylePolicy.RequiresRebuild(null, FolderIconStylePolicy.Win10), "missing style state did not rebuild classic style");
            Require(FolderIconStylePolicy.RequiresRebuild(2, FolderIconStylePolicy.Win10), "switching back to Win10 was missed");
            Require(!FolderIconStylePolicy.RequiresRebuild(2, FolderIconStylePolicy.MacOS), "same macOS style rebuilt");
        });

        Test("macOS folders have a wide, high cover with only a narrow paper rim when full", () =>
        {
            using Bitmap empty = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.MacOS, 256);
            using Bitmap full = FolderStyleRenderer.RenderMacFolder(256, hasContents: true);
            static bool Paper(Color c) => c.A > 220 && c.R > 224 && c.G > 224 && c.B > 224;
            Require(CountPixels(empty, Paper) == 0, "empty folder shows paper");
            int white = CountPixels(full, Paper);
            Require(white > 1100 && white < 2300 && Paper(full.GetPixel(128, 69)), "incorrect paper position or thickness");
            Require(DifferencePixels(empty, full, new Rectangle(0, 80, 256, 176)) == 0,
                "full folder has a badge or image on the cover");
            Require(full.GetPixel(16, 95).A > 240 && full.GetPixel(239, 95).A > 240
                && full.GetPixel(128, 76).R > full.GetPixel(128, 55).R + 50
                && full.GetPixel(128, 220).A > 240, "cover lost its Finder proportions");
            Require(full.GetPixel(128, 225).A is > 0 and < 100 && full.GetPixel(128, 240).A == 0,
                "expected a short soft shadow");
        });

        Test("macOS renders two states at every icon size without drawing a media preview", () =>
        {
            using Bitmap media = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(media)) g.Clear(Color.Red);
            foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 })
            {
                using Bitmap empty = FolderStyleRenderer.RenderMacFolder(size, false);
                using Bitmap full = FolderStyleRenderer.RenderMacFolder(size, true);
                using Bitmap original = (Bitmap)full.Clone();
                Require(!SamePixels(empty, full), $"{size}px paper rim disappeared");
                Require(full.GetPixel(0, 0).A == 0 && full.GetPixel(size / 2, size / 2).A == 255,
                    $"{size}px silhouette is not intact");
                using (var g = Graphics.FromImage(full))
                    FolderStyleRenderer.DrawContent(g, media, FolderIconStylePolicy.MacOS);
                Require(SamePixels(full, original), $"{size}px folder shows an actual thumbnail");
            }
        });

        Test("Win10 tiny closed icons use native 22H2 artwork", () =>
        {
            foreach (int size in new[] { 16, 20, 24, 32 })
            {
                string path = Path.Combine(AppContext.BaseDirectory, "icons", "folder-styles", "win10-native", "win10-folder-" + size + ".png");
                Require(File.Exists(path), $"missing native {size}px Win10 folder source");
                using Bitmap expected = new Bitmap(path);
                using Bitmap actual = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, size);
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    Require(expected.GetPixel(x, y).ToArgb() == actual.GetPixel(x, y).ToArgb(), $"{size}px icon diverged from native artwork at ({x},{y})");
            }
        });

        Test("Win10 large shells load the real split back and front layers", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "icons", "folder-styles", "win10-native");
            foreach (string layer in new[] { "back", "front" })
            {
                string path = Path.Combine(dir, "win10-" + layer + ".png");
                Require(File.Exists(path), $"missing Win10 {layer} layer");
                using Bitmap expected = new Bitmap(path);
                using Bitmap actual = layer == "back"
                    ? FolderStyleRenderer.RenderBack(FolderIconStylePolicy.Win10)
                    : FolderStyleRenderer.RenderFront(FolderIconStylePolicy.Win10, closed: false);
                Require(SamePixels(expected, actual), $"Win10 {layer} layer is not the extracted 22H2 resource");
            }
        });

        Bitmap[] closed = new Bitmap[3];
        try
        {
            foreach (int style in new[] { FolderIconStylePolicy.Win10, FolderIconStylePolicy.MacOS })
            {
                int selected = style;
                Test(FolderIconStylePolicy.Titles[style] + " closed shell is transparent and visible", () =>
                {
                    closed[selected] = FolderStyleRenderer.RenderClosed(selected, 128);
                    Require(closed[selected].GetPixel(0, 0).A == 0, "corner lost transparency");
                    int visible = 0;
                    for (int y = 0; y < 128; y += 2)
                    for (int x = 0; x < 128; x += 2)
                        if (closed[selected].GetPixel(x, y).A > 0) visible++;
                    Require(visible > 500, "folder drawing is empty");
                });
            }

            Test("Win10 folders use a tall cover with no paper sheets", () =>
            {
                using Bitmap full = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, 256);
                int left = full.Width, top = full.Height, right = -1, bottom = -1;
                for (int y = 0; y < full.Height; y++)
                for (int x = 0; x < full.Width; x++)
                    if (full.GetPixel(x, y).A > 0)
                    {
                        left = Math.Min(left, x); top = Math.Min(top, y);
                        right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                    }
                Require(bottom - top > right - left, "Win10 silhouette is still horizontal");
                Color face = full.GetPixel(100, 125);
                Require(face.R > face.B + 35, "Win10 face looks like a white paper sheet");
                using Bitmap back = FolderStyleRenderer.RenderBack(FolderIconStylePolicy.Win10);
                Color interior = back.GetPixel(150, 128);
                Require(interior.A > 0 && interior.R > interior.B + 25, "Win10 rear panel is transparent or still contains white paper");
            });

            Test("Win10 small icon has a narrow vertical body and bottom-right lip", () =>
            {
                foreach (int size in new[] { 16, 20, 24, 32 })
                using (Bitmap icon = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, size))
                {
                    int minX = size, minY = size, maxX = -1, maxY = -1;
                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        if (icon.GetPixel(x, y).A > 0)
                        {
                            minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                        }
                    Require(maxY - minY >= maxX - minX, $"{size}px folder lost its upright silhouette");
                    bool lip = false;
                    for (int y = size / 2; y < size; y++)
                    for (int x = size * 11 / 16; x < size; x++)
                        if (icon.GetPixel(x, y).A > 0) lip = true;
                    Require(lip, $"{size}px folder's lower-right lip is missing");
                }
            });

            Test("Win10 and macOS render distinct folder silhouettes", () =>
            {
                Require(!SamePixels(closed[0], closed[2]), "Win10 and macOS look identical");
            });

            Test("Win10 thumbnails use slanted parallelogram planes instead of flat rotation", () =>
            {
                using Bitmap red = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
                using Bitmap blue = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
                using Bitmap childFolder = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, 128);
                using (Graphics g = Graphics.FromImage(red)) g.Clear(Color.Red);
                using (Graphics g = Graphics.FromImage(blue)) g.Clear(Color.Blue);

                using Bitmap oneLayer = FolderStyleRenderer.NewCanvas(256);
                using (Graphics g = Graphics.FromImage(oneLayer))
                {
                    g.Clear(Color.Transparent);
                    FolderStyleRenderer.Configure(g);
                    FolderStyleRenderer.DrawContent(g, new[] { red }, new[] { false }, FolderIconStylePolicy.Win10);
                }
                using Bitmap twoLayers = FolderStyleRenderer.NewCanvas(256);
                using (Graphics g = Graphics.FromImage(twoLayers))
                {
                    g.Clear(Color.Transparent);
                    FolderStyleRenderer.Configure(g);
                    FolderStyleRenderer.DrawContent(g, new[] { red, blue }, new[] { false, false }, FolderIconStylePolicy.Win10);
                }
                using Bitmap nested = ComposeWin10Preview(new[] { red, childFolder }, new[] { false, true });

                Require(CountPixels(oneLayer, c => c.R > 200 && c.G < 90 && c.B < 90) > 8000,
                    "single thumbnail plane was not rendered as a large preview");
                Require(oneLayer.GetPixel(79, 150).R > 200 && oneLayer.GetPixel(79, 150).G < 90,
                    "thumbnail left edge was rotated instead of remaining upright in the skewed plane");
                Require(oneLayer.GetPixel(200, 45).A < 20
                    && oneLayer.GetPixel(200, 60).R > 200 && oneLayer.GetPixel(200, 60).G < 90,
                    "thumbnail top edge did not lean diagonally across the folder");
                Require(CountPixels(oneLayer, c => Math.Abs(c.R - c.G) < 8 && c.R > 150 && c.R < 225) > 100,
                    "Win10 thumbnail sheet border was not rendered");
                Require(CountPixels(twoLayers, c => c.R > 200 && c.G < 90 && c.B < 90) > 5000
                    && CountPixels(twoLayers, c => c.B > 200 && c.R < 90 && c.G < 90) > 3000,
                    "both thumbnails were not visible in the slanted stack");
                Require(twoLayers.GetPixel(70, 120).B > 200 && twoLayers.GetPixel(70, 120).R < 90
                    && twoLayers.GetPixel(170, 120).R > 200 && twoLayers.GetPixel(170, 120).B < 90,
                    "two thumbnail planes did not overlap diagonally in the expected order");
                Color unshadowed = oneLayer.GetPixel(165, 160);
                Color withShadow = twoLayers.GetPixel(165, 160);
                Require(unshadowed.R > 200 && withShadow.R < unshadowed.R,
                    "the secondary slanted thumbnail is missing its soft right-edge shadow");
                Require(DifferencePixels(oneLayer, twoLayers, new Rectangle(50, 30, 170, 210)) > 700,
                    "adding a second file did not create a distinct skewed preview layer");
                Color covered = nested.GetPixel(70, 130);
                Require(covered.R > covered.B + 25, "the real outer folder front no longer covers the child preview");
            });
        }
        finally { foreach (Bitmap image in closed) image?.Dispose(); }

        string previewDir = Environment.GetEnvironmentVariable("FM_RENDER_PREVIEW_DIR");
        if (!string.IsNullOrWhiteSpace(previewDir))
        {
            Directory.CreateDirectory(previewDir);
            using (Bitmap full = FolderStyleRenderer.RenderMacFolder(256, true))
                full.Save(Path.Combine(previewDir, "macos-full.png"), ImageFormat.Png);
            foreach (int style in new[] { FolderIconStylePolicy.Win10, FolderIconStylePolicy.MacOS })
                using (Bitmap preview = FolderStyleRenderer.RenderClosed(style, 256))
                    preview.Save(Path.Combine(previewDir, FolderIconStylePolicy.DirectoryName(style) + ".png"), ImageFormat.Png);
            foreach (int size in new[] { 16, 20, 24, 32 })
                using (Bitmap preview = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, size))
                    preview.Save(Path.Combine(previewDir, "win10-small-" + size + ".png"), ImageFormat.Png);

            using (Bitmap first = new Bitmap(96, 96, PixelFormat.Format32bppArgb))
            using (Bitmap second = new Bitmap(96, 96, PixelFormat.Format32bppArgb))
            using (Bitmap childFolder = FolderStyleRenderer.RenderClosed(FolderIconStylePolicy.Win10, 128))
            using (Graphics g1 = Graphics.FromImage(first))
            using (Graphics g2 = Graphics.FromImage(second))
            {
                g1.Clear(Color.FromArgb(37, 166, 194));
                using (Brush patch = new SolidBrush(Color.FromArgb(241, 207, 111))) g1.FillEllipse(patch, 16, 12, 57, 57);
                using (Brush patch = new SolidBrush(Color.FromArgb(26, 77, 109))) g1.FillRectangle(patch, 0, 69, 96, 27);
                g2.Clear(Color.FromArgb(231, 157, 88));
                using (Brush patch = new SolidBrush(Color.FromArgb(244, 225, 169))) g2.FillRectangle(patch, 10, 9, 76, 34);
                using (Brush patch = new SolidBrush(Color.FromArgb(78, 135, 96))) g2.FillEllipse(patch, 23, 47, 57, 43);
                using (Bitmap one = ComposeWin10Preview(new[] { first }, new[] { false }))
                    one.Save(Path.Combine(previewDir, "win10-one-file.png"), ImageFormat.Png);
                using (Bitmap two = ComposeWin10Preview(new[] { first, second }, new[] { false, false }))
                    two.Save(Path.Combine(previewDir, "win10-two-files.png"), ImageFormat.Png);
                using (Bitmap nested = ComposeWin10Preview(new[] { first, second, childFolder }, new[] { false, false, true }))
                    nested.Save(Path.Combine(previewDir, "win10-child-folder.png"), ImageFormat.Png);
            }

            Console.WriteLine("PREVIEWS: " + previewDir);
        }
        Console.WriteLine($"RESULT: {passed} passed / {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}

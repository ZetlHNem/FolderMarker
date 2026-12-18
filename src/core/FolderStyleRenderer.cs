using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.Core
{
    // Win11 uses its bundled Windows asset. Win10 uses the actual split folder
    // layers from the supplied 22H2 image resources for large icons and thumbnails;
    // the complete native small icon is clearer at 16-32px.
    internal static class FolderStyleRenderer
    {
        private const int Canvas = 256;
        private static readonly int[] Win10SmallSizes = { 16, 20, 24, 32 };
        private static readonly Bitmap Win10ThumbnailShadow = LoadWin10Layer("win10-thumbnail-shadow.png");
        internal static Bitmap NewCanvas(int size) => new Bitmap(size, size, PixelFormat.Format32bppArgb);

        internal static void Configure(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
        }

        internal static Bitmap RenderClosed(int style, int size)
        {
            if (style == FolderIconStylePolicy.MacOS) return RenderMacFolder(size, hasContents: false);
            if (style == FolderIconStylePolicy.Win10 && size <= 32)
            {
                Bitmap nativeSmall = TryRenderWin10NativeSmall(size);
                return nativeSmall ?? RenderWin10Small(size);
            }

            using var back = RenderBack(style);
            using var front = RenderFront(style, closed: true);
            var result = NewCanvas(size);
            using var g = Graphics.FromImage(result);
            Configure(g);
            g.DrawImage(back, new Rectangle(0, 0, size, size));
            g.DrawImage(front, new Rectangle(0, 0, size, size));
            return result;
        }

        private static Bitmap TryRenderWin10NativeSmall(int size)
        {
            string assetDir = Path.Combine(AppContext.BaseDirectory, "icons", "folder-styles", "win10-native");
            int sourceSize = Win10SmallSizes[Win10SmallSizes.Length - 1];
            foreach (int candidate in Win10SmallSizes)
            {
                if (candidate >= size) { sourceSize = candidate; break; }
            }

            string path = Path.Combine(assetDir, "win10-folder-" + sourceSize + ".png");
            if (!File.Exists(path)) return null;
            Bitmap source = new Bitmap(path);
            if (source.Width == size && source.Height == size) return source;

            using (source)
            {
                Bitmap result = NewCanvas(size);
                try
                {
                    using (Graphics g = Graphics.FromImage(result))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        Configure(g);
                        g.DrawImage(source, new Rectangle(0, 0, size, size));
                    }
                    return result;
                }
                catch { result.Dispose(); throw; }
            }
        }

        // Finder uses the same high cover for both states. Draw at the target DPI so
        // that the lip stays visible even in Explorer's 16px list and details views.
        internal static Bitmap RenderMacFolder(int size, bool hasContents)
        {
            var image = NewCanvas(size);
            using var g = Graphics.FromImage(image);
            Configure(g);
            g.ScaleTransform(size / (float)Canvas, size / (float)Canvas);
            DrawMacBack(g);
            DrawMacFront(g, size, hasContents);
            return image;
        }

        private static void DrawMacBack(Graphics g)
        {
            for (int i = 0; i < 5; i++)
            {
                using var shadow = RoundedRectangle(new Rectangle(15 - i, 84 + i, 226 + 2 * i, 140), 19 + i);
                using var shade = new SolidBrush(Color.FromArgb(14 - 2 * i, 16, 29, 43));
                g.FillPath(shade, shadow);
            }
            using var back = new GraphicsPath();
            back.AddLine(13, 196, 13, 53);
            back.AddBezier(13, 53, 13, 40, 20, 33, 33, 33);
            back.AddLine(33, 33, 82, 33);
            back.AddBezier(82, 33, 98, 33, 100, 50, 117, 50);
            back.AddLine(117, 50, 223, 50);
            back.AddBezier(223, 50, 236, 50, 243, 57, 243, 70);
            back.AddLine(243, 70, 243, 196);
            back.CloseFigure();
            using var fill = new LinearGradientBrush(new Rectangle(0, 32, Canvas, 54),
                Color.FromArgb(75, 182, 249), Color.FromArgb(18, 123, 194), LinearGradientMode.Vertical);
            g.FillPath(fill, back);
        }

        private static void DrawMacFront(Graphics g, int size, bool hasContents)
        {
            const int top = 74;
            if (hasContents)
            {
                int lip = Math.Max(9, (int)Math.Ceiling(Canvas / (double)size));
                using var paper = RoundedRectangle(new Rectangle(21, top - lip, 214, 45), 12);
                using var paperFill = new LinearGradientBrush(new Rectangle(0, top - lip - 1, Canvas, lip + 1),
                    Color.White, Color.FromArgb(234, 237, 241), LinearGradientMode.Vertical);
                g.FillPath(paperFill, paper);
            }
            using var front = RoundedRectangle(new Rectangle(11, top, 234, 148), 19);
            using var face = new LinearGradientBrush(new Rectangle(0, top - 1, Canvas, 150),
                Color.FromArgb(142, 219, 255), Color.FromArgb(77, 181, 249), LinearGradientMode.Vertical);
            using var highlight = new Pen(Color.FromArgb(114, Color.White), 1.6f);
            using var edge = new Pen(Color.FromArgb(76, 35, 136, 203), 1.2f);
            g.FillPath(face, front);
            g.DrawPath(edge, front);
            g.DrawLine(highlight, 30, top + 1, 226, top + 1);
        }

        internal static Bitmap RenderBack(int style)
        {
            if (style == FolderIconStylePolicy.Win10) return LoadWin10Layer("win10-back.png") ?? RenderWin10Back();
            var image = NewCanvas(Canvas);
            using var g = Graphics.FromImage(image);
            Configure(g);
            DrawMacBack(g);
            return image;
        }

        private static Bitmap LoadWin10Layer(string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "icons", "folder-styles", "win10-native", fileName);
            if (!File.Exists(path)) return null;
            return new Bitmap(path);
        }

        private static Bitmap RenderWin10Back()
        {
            var image = NewCanvas(Canvas);
            using var g = Graphics.FromImage(image);
            Configure(g);
            using var body = new GraphicsPath();
            body.StartFigure();
            body.AddLine(36, 216, 36, 49);
            body.AddBezier(36, 49, 36, 37, 44, 29, 57, 29);
            body.AddLine(57, 29, 100, 29);
            body.AddBezier(100, 29, 116, 29, 120, 46, 136, 46);
            body.AddLine(136, 46, 192, 46);
            body.AddBezier(192, 46, 215, 46, 228, 60, 228, 81);
            body.AddLine(228, 81, 228, 202);
            body.AddBezier(228, 202, 228, 217, 219, 225, 204, 225);
            body.AddLine(204, 225, 55, 225);
            body.AddBezier(55, 225, 42, 225, 36, 222, 36, 216);
            body.CloseFigure();

            using var fill = new LinearGradientBrush(new Rectangle(35, 27, 194, 200),
                Color.FromArgb(255, 239, 165), Color.FromArgb(216, 157, 42), LinearGradientMode.Vertical);
            using var edge = new Pen(Color.FromArgb(183, 145, 57), 2f);
            g.FillPath(fill, body);
            g.DrawPath(edge, body);

            // A softly lit inside edge and warm right-hand bevel give the icon depth
            // without the old, conspicuous stack of white paper sheets.
            using var bevel = new GraphicsPath();
            bevel.AddPolygon(new[] { new Point(199, 55), new Point(218, 72), new Point(218, 202),
                new Point(207, 214), new Point(190, 214), new Point(190, 61) });
            using var bevelFill = new LinearGradientBrush(new Rectangle(188, 52, 32, 165),
                Color.FromArgb(255, 224, 124), Color.FromArgb(232, 184, 75), LinearGradientMode.Horizontal);
            g.FillPath(bevelFill, bevel);
            using var seam = new Pen(Color.FromArgb(115, 178, 129, 47), 2f);
            g.DrawLine(seam, 190, 62, 190, 212);
            return image;
        }

        internal static Bitmap RenderFront(int style, bool closed)
        {
            if (style == FolderIconStylePolicy.Win10) return LoadWin10Layer("win10-front.png") ?? RenderWin10Front(closed);

            var image = NewCanvas(Canvas);
            using var g = Graphics.FromImage(image);
            Configure(g);
            DrawMacFront(g, Canvas, hasContents: !closed);
            return image;
        }

        private static Bitmap RenderWin10Front(bool closed)
        {
            var image = NewCanvas(Canvas);
            using var g = Graphics.FromImage(image);
            Configure(g);
            float top = closed ? 51f : 38f;
            using var face = new GraphicsPath();
            face.StartFigure();
            face.AddBezier(43, top + 1, 35, top + 3, 31, top + 12, 32, top + 24);
            face.AddLine(32, top + 24, 40, 191);
            face.AddBezier(40, 191, 42, 203, 49, 210, 62, 212);
            face.AddLine(62, 212, 151, 227);
            face.AddBezier(151, 227, 164, 224, 171, 215, 171, 201);
            face.AddLine(171, 201, 171, top + 28);
            face.AddLine(171, top + 28, 43, top + 1);
            face.CloseFigure();

            using var fill = new LinearGradientBrush(new Rectangle(32, (int)top, 140, 174),
                Color.FromArgb(255, 242, 180), Color.FromArgb(255, 213, 99), LinearGradientMode.Horizontal);
            using var edge = new Pen(Color.FromArgb(205, 160, 54), 2.2f);
            using var highlight = new Pen(Color.FromArgb(205, 255, 249, 199), 2f);
            using var rightShade = new Pen(Color.FromArgb(130, 181, 133, 56), 2f);
            g.FillPath(fill, face);
            g.DrawPath(edge, face);
            g.DrawBezier(highlight, 43, top + 3, 76, top + 10, 119, top + 20, 163, top + 29);
            g.DrawLine(rightShade, 163, (int)top + 30, 163, 212);
            return image;
        }

        private static Bitmap RenderWin10Small(int size)
        {
            var image = NewCanvas(size);
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceOver;

            int left = Math.Max(1, size * 2 / 16);
            int top = Math.Max(1, size * 2 / 16);
            int faceRight = Math.Max(left + 3, size * 10 / 16);
            int bumpRight = Math.Max(faceRight + 2, size * 13 / 16);
            int bottom = size - Math.Max(1, size / 16);
            int tabRight = left + Math.Max(3, size * 4 / 16);
            int bumpTop = top + size * 6 / 16;

            using var silhouette = new GraphicsPath();
            silhouette.AddPolygon(new[] {
                new Point(left, top + Math.Max(1, size / 16)), new Point(left, top),
                new Point(tabRight, top), new Point(tabRight + Math.Max(1, size / 16), top + Math.Max(1, size / 16)),
                new Point(faceRight, top + Math.Max(1, size / 16)), new Point(faceRight, bumpTop),
                new Point(bumpRight, bumpTop + Math.Max(1, size / 16)), new Point(bumpRight, bottom),
                new Point(left, bottom)
            });
            using var fill = new LinearGradientBrush(new Rectangle(left, top, bumpRight - left + 1, bottom - top + 1),
                Color.FromArgb(255, 237, 154), Color.FromArgb(247, 211, 91), LinearGradientMode.Vertical);
            using var edge = new Pen(Color.FromArgb(157, 139, 61), Math.Max(1, size / 18));
            g.FillPath(fill, silhouette);
            g.DrawPath(edge, silhouette);
            using var face = new SolidBrush(Color.FromArgb(255, 234, 151));
            g.FillRectangle(face, left + 1, top + Math.Max(2, size / 8),
                Math.Max(1, faceRight - left - 2), Math.Max(1, bottom - top - Math.Max(3, size / 5)));
            using var fold = new Pen(Color.FromArgb(180, 168, 82), Math.Max(1, size / 18));
            g.DrawLine(fold, faceRight - 1, bumpTop, faceRight - 1, bottom - 1);
            return image;
        }

        internal static void DrawContent(Graphics g, Bitmap media, int style)
        {
            DrawContent(g, media == null ? Array.Empty<Bitmap>() : new[] { media },
                media == null ? Array.Empty<bool>() : new[] { false }, style);
        }

        internal static void DrawContent(Graphics g, IList<Bitmap> previews, IList<bool> isFolder, int style)
        {
            if (style != FolderIconStylePolicy.Win10 || previews == null || previews.Count == 0) return;

            var files = new List<Bitmap>();
            var folders = new List<Bitmap>();
            for (int i = 0; i < previews.Count; i++)
            {
                Bitmap item = previews[i];
                if (item == null) continue;
                bool folder = isFolder != null && i < isFolder.Count && isFolder[i];
                (folder ? folders : files).Add(item);
            }

            // Win10 maps each preview sheet to a slanted parallelogram (PlgBlt-style),
            // not a rectangle rotated in the image plane. The second sheet is drawn
            // afterward, matching Explorer's overlap order.
            if (files.Count == 1)
                DrawWin10Thumbnail(g, files[0], secondary: false);
            else if (files.Count >= 2)
            {
                DrawWin10Thumbnail(g, files[0], secondary: false);
                DrawWin10Thumbnail(g, files[1], secondary: true);
            }

            if (folders.Count > 0)
            {
                Rectangle nestedBounds = files.Count == 0
                    ? new Rectangle(105, 49, 104, 144)
                    : new Rectangle(137, 105, 78, 101);
                DrawWin10NestedFolder(g, folders[0], nestedBounds, files.Count == 0 ? 1f : 5f);
            }
        }

        private static void DrawWin10Thumbnail(Graphics g, Bitmap item, bool secondary)
        {
            if (item == null) return;
            using Bitmap plate = CreateWin10ThumbnailPlate(item);
            PointF[] destinationPoints = secondary
                ? new[] { new PointF(60, 38), new PointF(161, 74), new PointF(60, 213) }
                : new[] { new PointF(76, 38), new PointF(207, 56), new PointF(76, 216) };

            // Three destination points apply the same affine skew as Win32 PlgBlt:
            // the left and right edges remain upright while the sheet leans back.
            g.DrawImage(plate, destinationPoints, new RectangleF(0, 0, Canvas, Canvas), GraphicsUnit.Pixel);
            // Windows 10 adds Shell32 bitmap 311 as a soft edge shadow only on the
            // second preview sheet, aligned to its upper-right point.
            if (secondary && Win10ThumbnailShadow != null)
            {
                int shadowHeight = (int)(destinationPoints[2].Y - destinationPoints[0].Y);
                var shadowBounds = new Rectangle((int)destinationPoints[1].X,
                    (int)destinationPoints[1].Y, Win10ThumbnailShadow.Width, shadowHeight);
                g.DrawImage(Win10ThumbnailShadow, shadowBounds);
            }
        }

        private static Bitmap CreateWin10ThumbnailPlate(Bitmap item)
        {
            var plate = NewCanvas(Canvas);
            try
            {
                using (Graphics g = Graphics.FromImage(plate))
                {
                    Configure(g);
                    g.Clear(Color.FromArgb(247, 247, 247));
                    DrawContained(g, item, new Rectangle(2, 2, Canvas - 4, Canvas - 4));
                    using var border = new Pen(Color.FromArgb(183, 183, 183), 2f);
                    g.DrawRectangle(border, 1, 1, Canvas - 3, Canvas - 3);
                }
                return plate;
            }
            catch { plate.Dispose(); throw; }
        }

        private static void DrawWin10NestedFolder(Graphics g, Bitmap folder, Rectangle bounds, float angle)
        {
            var state = g.Save();
            try
            {
                g.TranslateTransform(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f);
                g.RotateTransform(angle);
                DrawContained(g, folder, new Rectangle(-bounds.Width / 2, -bounds.Height / 2,
                    bounds.Width, bounds.Height));
            }
            finally { g.Restore(state); }
        }

        private static void DrawContained(Graphics g, Bitmap image, Rectangle bounds)
        {
            if (image == null || bounds.Width <= 0 || bounds.Height <= 0) return;
            float scale = Math.Min(bounds.Width / (float)image.Width, bounds.Height / (float)image.Height);
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            var destination = new Rectangle(bounds.Left + (bounds.Width - width) / 2,
                bounds.Top + (bounds.Height - height) / 2, width, height);
            g.DrawImage(image, destination);
        }
        private static GraphicsPath RoundedRectangle(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}

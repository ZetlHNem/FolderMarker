# -*- coding: utf-8 -*-
"""Tray icons drawn as true vector line art.

Previous attempts derived strokes from the 595px artwork's alpha and shrank it:
horizontal strokes landed on whole pixel rows while vertical ones straddled two
columns, so top/bottom looked 3x heavier than left/right.

Here the folder is drawn from scratch on a 16x16 grid, once per size, at 8x
supersampling, with ONE stroke width for every edge. Each size is rendered
independently and packed into the ICO by hand (PIL's multi-size save kept
collapsing to a single frame). Small sizes stay pure outline; from 24px up a
single flap line is added, the usual icon-design split (detail scales with size).

  menu.ico        - colorful icon (untouched)
  menu-white.ico  - white line art, for dark taskbars
  menu-black.ico  - black line art, for light taskbars

Run: python tools/make_tray_icons.py
"""
import os
import struct
import sys
import math
from io import BytesIO
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
ICONS = os.path.join(ROOT, "icons")
SHOTS = os.path.join(ROOT, "verify_shots")

SIZES = [16, 20, 24, 32, 40, 48]
SS = 8                      # supersampling factor


def stroke_for(size):
    """Stroke width per size. Small sizes need >=1px to stay solid black after
    anti-aliasing; large sizes can stay hairline and crisp."""
    if size <= 16:
        return 1.0
    if size <= 20:
        return 0.95
    return 0.82

# ---------------------------------------------------------------------------
# Geometry, measured from the real brand icon (icons/app-1024.png master, 595px
# content, y=35..559). Converted to a 16x16 grid so the outline is the SAME
# folder: rounded top-left, tab across the top, gentle diagonal down-right
# (not a steep step), a short shallow run, then a rounded turn into the right
# edge. The gray tab / white body seam sits at ~30% height. The label block
# (colorful square) is at x 8.95..13.93, y 8.22..13.01.
# ---------------------------------------------------------------------------

# Outer silhouette, clockwise from the left edge above the top-left corner.
# Expanded to fill the 16px canvas (was 1px smaller than the colorful icon).
OUTER = [
    (0.5, 2.2),     # left edge, above TL corner
    (1.2, 1.5),     # TL corner -> top edge
    (8.5, 1.5),     # tab top end
    (11.2, 4.5),    # gentle diagonal end (meets the seam)
    (15.0, 4.5),    # shallow run end (body top-right)
    (15.5, 5.2),    # rounded turn into right edge
    (15.5, 13.3),   # right edge bottom
    (14.6, 14.5),   # BR corner
    (1.4, 14.5),    # bottom edge left
    (0.5, 13.7),    # BL corner
]
# Seam between the gray tab and the white body: horizontal at y=4.5,
# from the left edge to where it meets the diagonal at x=11.2.
FLAP = [(0.5, 4.5), (11.2, 4.5)]
# Label block: open L-shape (top + left edges only) whose endpoints land ON the
# outer frame's right and bottom edges, so the square visually overlaps the
# frame instead of floating inside it.
LABEL_LINE = [(15.5, 8.2), (9.1, 8.2), (9.1, 14.5)]


def rounded_path(pts, r):
    """Insert quadratic-bezier arc points at each vertex to round the corners."""
    n = len(pts)
    out = []
    for i in range(n):
        p_prev = pts[(i - 1) % n]
        p = pts[i]
        p_next = pts[(i + 1) % n]
        v1 = (p_prev[0] - p[0], p_prev[1] - p[1])
        v2 = (p_next[0] - p[0], p_next[1] - p[1])
        l1 = math.hypot(*v1) or 1
        l2 = math.hypot(*v2) or 1
        r1 = min(r, l1 * 0.5)
        r2 = min(r, l2 * 0.5)
        a = (p[0] + v1[0] / l1 * r1, p[1] + v1[1] / l1 * r1)
        b = (p[0] + v2[0] / l2 * r2, p[1] + v2[1] / l2 * r2)
        out.append(a)
        for t in range(1, 5):
            f = t / 5.0
            x = (1 - f) ** 2 * a[0] + 2 * (1 - f) * f * p[0] + f * f * b[0]
            y = (1 - f) ** 2 * a[1] + 2 * (1 - f) * f * p[1] + f * f * b[1]
            out.append((x, y))
        out.append(b)
    return out


def render(size, tint, with_flap):
    """Draw the glyph at `size` px via SSx supersampling; one stroke width."""
    scale = size / 16.0
    c = size * SS
    k = scale * SS

    def P(p):
        return (p[0] * k, p[1] * k)

    mask = Image.new("L", (c, c), 0)
    d = ImageDraw.Draw(mask)
    w = max(1, round(stroke_for(size) * k))

    # Rounded outer silhouette (measured from the brand icon).
    outer = [P(p) for p in rounded_path(OUTER, 0.25)]
    d.line(outer + [outer[0]], fill=255, width=w, joint="curve")

    if with_flap:
        fp = [P(p) for p in FLAP]
        d.line(fp, fill=255, width=w, joint="curve")

    # Label block: open L-shape (top + left edges) connecting to the outer
    # frame, with a LARGE rounded corner at the inner angle.
    lx1, ly0 = LABEL_LINE[0]
    cx, cy = LABEL_LINE[1]
    ly1 = LABEL_LINE[2][1]
    R = 1.2  # grid units -> big visible curve even at 16px
    # Arc center at (cx+R, cy+R); arc runs from (cx+R, cy) to (cx, cy+R).
    import math as _m
    arc_pts = []
    steps = 10
    for i in range(steps + 1):
        a = _m.pi * (-0.5 - 0.5 * i / steps)   # -90° → -180°
        ax = (cx + R) + R * _m.cos(a)
        ay = (cy + R) + R * _m.sin(a)
        arc_pts.append(P((ax, ay)))

    d.line([P((lx1, ly0)), arc_pts[0]], fill=255, width=w)   # top edge
    d.line(arc_pts, fill=255, width=w, joint="curve")         # rounded corner
    d.line([arc_pts[-1], P((cx, ly1))], fill=255, width=w)   # left edge
    # round caps at the two endpoints so they merge cleanly into the frame
    r = w / 2.0
    for x, y in (P((lx1, ly0)), P((cx, ly1))):
        d.ellipse((x - r, y - r, x + r, y + r), fill=255)

    # BOX (area average) keeps a pixel-aligned 1px stroke at full opacity;
    # LANCZOS rings and dulls it to ~215/255, which read as gray.
    mask = mask.resize((size, size), Image.Resampling.BOX)
    layer = Image.new("RGBA", (size, size), tint)
    layer.putalpha(mask)
    return layer


def write_ico(path, frames):
    """Pack PNG-compressed frames into an .ico (Windows Vista+ format)."""
    png = []
    for im in frames:
        buf = BytesIO()
        im.save(buf, format="PNG")
        png.append(buf.getvalue())

    n = len(frames)
    header = struct.pack("<HHH", 0, 1, n)
    offset = 6 + 16 * n
    entries, blobs = b"", b""
    for im, data in zip(frames, png):
        w = 0 if im.width >= 256 else im.width
        h = 0 if im.height >= 256 else im.height
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
        blobs += data
    with open(path, "wb") as f:
        f.write(header + entries + blobs)


def build(name, tint):
    frames = [render(s, tint, with_flap=True) for s in SIZES]
    path = os.path.join(ICONS, name)
    write_ico(path, frames)

    # previews: 16px zoom on a contrasting background + the 48px frame
    bg = (45, 45, 48, 255) if name == "menu-white.ico" else (243, 244, 247, 255)
    tile = Image.new("RGBA", (200, 200), bg)
    shot = frames[0].resize((160, 160), Image.Resampling.NEAREST)
    tile.paste(shot, (20, 20), shot)
    tile.convert("RGB").save(os.path.join(SHOTS, name.replace(".ico", "-linear.png")))

    frames[-1].save(os.path.join(SHOTS, name.replace(".ico", "-48.png")))
    print("wrote", path, os.path.getsize(path), "bytes", SIZES)


if __name__ == "__main__":
    build("menu-white.ico", (255, 255, 255, 255))
    build("menu-black.ico", (20, 22, 26, 255))

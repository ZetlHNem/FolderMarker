# -*- coding: utf-8 -*-
"""Make 7 glossy 3D color dots (spheres) matching the reference screenshot.

Each dot: radial gradient sphere with a soft top-left highlight and a darker
bottom rim, mimicking Microsoft's Fluent color swatches. Used by the 3rd-level
context menu (color choices). Kept colorful in every menu style.
Run: python tools/make_color_dots.py
"""
import os
import struct
from io import BytesIO
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICONS = os.path.join(ROOT, "icons")
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

# (name, base RGB, light RGB, dark RGB)
COLORS = [
    ("red",    (233, 62, 78),   (255, 140, 150), (168, 30, 48)),
    ("orange", (244, 132, 45),  (255, 184, 110), (183, 78, 18)),
    ("yellow", (247, 191, 43),  (255, 229, 130), (190, 137, 12)),
    ("green",  (60, 191, 113),  (135, 235, 170), (24, 133, 70)),
    ("blue",   (63, 125, 226),  (135, 180, 245), (26, 72, 165)),
    ("purple", (146, 99, 224),  (190, 150, 245), (95, 55, 175)),
    ("gray",   (110, 110, 122), (170, 170, 182), (62, 62, 74)),
]


def write_ico(path, frames):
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


def make_sphere(size, base, light, dark):
    """Render a glossy sphere via a radial gradient + specular highlight."""
    S = size
    # work at higher res then downsample for smooth edges
    hi = max(S, 256)
    img = Image.new("RGBA", (hi, hi), (0, 0, 0, 0))
    px = img.load()
    cx = cy = hi / 2.0
    r = hi * 0.44
    # light comes from upper-left
    lx, ly = cx - r * 0.35, cy - r * 0.40
    for y in range(hi):
        for x in range(hi):
            dx, dy = x - cx, y - cy
            d2 = dx * dx + dy * dy
            if d2 > r * r:
                continue
            # sphere normal
            nx, ny = dx / r, dy / r
            nz = (1 - nx * nx - ny * ny) ** 0.5
            # diffuse from upper-left light
            lxv, lyv, lzv = -0.45, -0.5, 0.74
            diff = max(0.0, nx * lxv + ny * lyv + nz * lzv)
            # specular highlight (tight, near top-left)
            hx, hy, hz = -0.35, -0.42, 0.84
            spec = max(0.0, nx * hx + ny * hy + nz * hz) ** 22
            # rim darkening at bottom edge
            rim = max(0.0, -ny) ** 3 * 0.35
            shade = 0.32 + 0.68 * diff - rim
            shade = max(0.0, min(1.25, shade))
            def mix(a, b, t):
                return a + (b - a) * t
            if shade <= 1.0:
                cr = mix(dark[0], base[0], shade)
                cg = mix(dark[1], base[1], shade)
                cb = mix(dark[2], base[2], shade)
            else:
                t = shade - 1.0
                cr = mix(base[0], light[0], t)
                cg = mix(base[1], light[1], t)
                cb = mix(base[2], light[2], t)
            # add white specular
            sr = int(min(255, cr + (255 - cr) * spec * 0.85))
            sg = int(min(255, cg + (255 - cg) * spec * 0.85))
            sb = int(min(255, cb + (255 - cb) * spec * 0.85))
            # antialias edge alpha
            dist = (d2 ** 0.5)
            alpha = int(max(0, min(1, (r - dist) / 1.5)) * 255)
            px[x, y] = (int(sr), int(sg), int(sb), alpha)
    if hi != S:
        img = img.resize((S, S), Image.LANCZOS)
    return img


def main():
    for name, base, light, dark in COLORS:
        frames = [make_sphere(s, base, light, dark) for s in SIZES]
        path = os.path.join(ICONS, name + ".ico")
        write_ico(path, frames)
        print("  %-8s %s" % (name, os.path.getsize(path)))

    # preview
    prev = Image.new("RGB", (len(COLORS) * 110, 120), (243, 244, 247))
    d = ImageDraw.Draw(prev)
    for i, (name, base, light, dark) in enumerate(COLORS):
        im = Image.open(os.path.join(ICONS, name + ".ico"))
        im.size = (48, 48)
        big = im.convert("RGBA").resize((96, 96), Image.NEAREST)
        prev.paste(big, (i * 110 + 7, 20), big)
        d.text((i * 110 + 5, 4), name, fill=(30, 30, 30))
    prev.save(os.path.join(ROOT, "verify_shots", "color-dots-3d.png"))
    print("preview: verify_shots/color-dots-3d.png")


if __name__ == "__main__":
    main()

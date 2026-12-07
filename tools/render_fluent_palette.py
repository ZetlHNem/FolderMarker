# -*- coding: utf-8 -*-
"""Render the official Microsoft Fluent Emoji 'Artist palette' SVG with PIL.

The SVG uses only M/C/L/Z path commands and linear gradients, so a small
parser + polygon fill (with a per-pixel gradient) reproduces it faithfully
without needing cairosvg (whose cairo DLL is unavailable here).
Outputs a 256x256 RGBA PNG to icons/src/artist_palette_render.png.
"""
import re
import os
import math
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SVG = os.path.join(ROOT, "icons", "src", "artist_palette_color.svg")
OUT = os.path.join(ROOT, "icons", "src", "artist_palette_render.png")
VB = 32.0
S = 512                      # render resolution, downsample later
K = S / VB


def hexrgb(s):
    s = s.strip().lstrip("#")
    return (int(s[0:2], 16), int(s[2:4], 16), int(s[4:6], 16))


def parse_svg(path):
    text = open(path, encoding="utf-8").read()
    # gradients: id -> (x1,y1,x2,y2, stop0, stop1)
    grads = {}
    for m in re.finditer(r'<linearGradient id="([^"]+)"[^>]*x1="([\d.\-]+)" y1="([\d.\-]+)" '
                         r'x2="([\d.\-]+)" y2="([\d.\-]+)"[^>]*>(.*?)</linearGradient>',
                         text, re.S):
        gid, x1, y1, x2, y2, body = m.groups()
        stops = re.findall(r'stop-color="(#[0-9A-Fa-f]{6})"', body)
        if len(stops) >= 2:
            grads[gid] = (float(x1), float(y1), float(x2), float(y2),
                          hexrgb(stops[0]), hexrgb(stops[-1]))
    # paths in document order with their fill
    paths = []
    for m in re.finditer(r'<path d="([^"]+)" fill="([^"]+)"', text):
        d, fill = m.groups()
        paths.append((d, fill))
    return grads, paths


TOKEN = re.compile(r'([MLCZmlcz])|(-?\d*\.?\d+)')


def parse_path(d):
    """Return a list of subpaths; each subpath is a list of (x,y) sampled points."""
    toks = TOKEN.findall(d)
    seq = [(t[0] if t[0] else None, t[1] if t[1] else None) for t in toks]
    subpaths = []
    cur = []
    i = 0
    x = y = 0.0
    start = None
    while i < len(seq):
        cmd, num = seq[i]
        if cmd in ('M', 'm'):
            if cur:
                subpaths.append(cur)
            x = float(seq[i + 1][1]); y = float(seq[i + 2][1])
            i += 3
            # implicit subsequent pairs are absolute line-to in path data here
            cur = [(x, y)]
            start = (x, y)
        elif cmd in ('L', 'l'):
            x = float(seq[i + 1][1]); y = float(seq[i + 2][1])
            i += 3
            cur.append((x, y))
        elif cmd in ('C', 'c'):
            # 3 control points = 6 numbers
            x1 = float(seq[i + 1][1]); y1 = float(seq[i + 2][1])
            x2 = float(seq[i + 3][1]); y2 = float(seq[i + 4][1])
            x3 = float(seq[i + 5][1]); y3 = float(seq[i + 6][1])
            i += 7
            p0 = (x, y)
            for t in [k / 12.0 for k in range(1, 13)]:
                mt = 1 - t
                px = mt**3 * p0[0] + 3 * mt*mt*t * x1 + 3 * mt*t*t * x2 + t**3 * x3
                py = mt**3 * p0[1] + 3 * mt*mt*t * y1 + 3 * mt*t*t * y2 + t**3 * y3
                cur.append((px, py))
            x, y = x3, y3
        elif cmd in ('Z', 'z'):
            if cur:
                subpaths.append(cur)
                cur = []
            i += 1
        else:
            i += 1
    if cur:
        subpaths.append(cur)
    return subpaths


def fill_color(fill, grads):
    if fill.startswith("#"):
        c = hexrgb(fill)
        return lambda x, y: c + (255,)
    m = re.match(r'url\(#([^)]+)\)', fill)
    if m and m.group(1) in grads:
        x1, y1, x2, y2, c0, c1 = grads[m.group(1)]
        dx, dy = x2 - x1, y2 - y1
        d2 = dx*dx + dy*dy or 1.0
        def g(x, y):
            t = ((x - x1) * dx + (y - y1) * dy) / d2
            t = 0.0 if t < 0 else (1.0 if t > 1 else t)
            return (int(c0[0] + (c1[0]-c0[0])*t),
                    int(c0[1] + (c1[1]-c0[1])*t),
                    int(c0[2] + (c1[2]-c0[2])*t), 255)
        return g
    return lambda x, y: (0, 0, 0, 255)


def main():
    grads, paths = parse_svg(SVG)
    print("gradients:", len(grads), "paths:", len(paths))
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    for d, fill in paths:
        color = fill_color(fill, grads)
        mask = Image.new("L", (S, S), 0)
        md = ImageDraw.Draw(mask)
        winding = None
        for sub in parse_path(d):
            pts = [(int(px * K), int(py * K)) for px, py in sub]
            if len(pts) < 3:
                continue
            # Opposite-winding subpaths in this source are holes, not paint.
            area = sum(a[0] * b[1] - b[0] * a[1]
                       for a, b in zip(pts, pts[1:] + pts[:1]))
            if winding is None:
                winding = area
            md.polygon(pts, fill=255 if area * winding >= 0 else 0)
        bounds = mask.getbbox()
        if not bounds:
            continue
        x0, y0, x1, y1 = bounds
        layer = Image.new("RGBA", (x1 - x0, y1 - y0))
        lp = layer.load()
        for yy in range(layer.height):
            for xx in range(layer.width):
                lp[xx, yy] = color((x0 + xx) / K, (y0 + yy) / K)
        img.paste(layer, (x0, y0), mask.crop(bounds))
    out = img.resize((256, 256), Image.LANCZOS)
    out.save(OUT)
    print("wrote", OUT)


if __name__ == "__main__":
    main()

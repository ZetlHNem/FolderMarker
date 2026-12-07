"""Review-only color adaptation of official Fluent Filled paths.

Not official Microsoft Color artwork. Keeps original exterior paths; the five
palette wells are filled at the user's request. No live installed assets change.
Prepare SVGs, render via resvg, then compose the review sheet with --compose.
"""
import os
import sys
import math
import xml.etree.ElementTree as ET
from PIL import Image, ImageDraw, ImageFont, ImageChops

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ORIGINAL = os.path.join(ROOT, "verify_shots", "official-fluent-icons")
OUTPUT = os.path.join(ROOT, "verify_shots", "fluent-color-adaptation-spaced")
SIZES = [16, 20, 24, 128, 256]
PAINT_RADIUS = 1.28
PAINT_DOTS = [
    (10.80, 5.65, "#FF92B4", "#ED5C8C"),
    (14.75, 6.25, "#C9A7FF", "#8E6BE8"),
    (17.60, 9.10, "#80C8FF", "#4287DE"),
    (18.05, 13.10, "#83E1C5", "#31AF92"),
    (15.65, 16.35, "#FFE27D", "#EDAC38"),
]


def original_path(name):
    root = ET.parse(os.path.join(ORIGINAL, name + ".svg")).getroot()
    paths = root.findall("{http://www.w3.org/2000/svg}path")
    if len(paths) != 1:
        raise ValueError("Expected the single original Fluent Filled path")
    return paths[0].attrib["d"]


def svg(name, definitions, layers):
    d = original_path(name)
    if name == "palette":
        # The first closed subpath is the exact official exterior. The remaining
        # five subpaths are the wells, now intentionally filled with paint.
        d = d.split("Z", 1)[0] + "Z"
    # Compose opaque paint first, apply the original silhouette ONCE. This keeps
    # antialiasing/holes from accumulating coverage at overlapping layer edges.
    return ('<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">'
            '<defs><clipPath id="silhouette"><path d="' + d + '"/></clipPath>'
            + definitions + '</defs><g clip-path="url(#silhouette)">' + layers + '</g></svg>')


def prepare():
    os.makedirs(OUTPUT, exist_ok=True)
    palette_defs = '''
<linearGradient id="board" x1="6" y1="3" x2="20" y2="21" gradientUnits="userSpaceOnUse">
  <stop stop-color="#FFEAC7"/><stop offset=".5" stop-color="#FFCF94"/><stop offset="1" stop-color="#EBA168"/>
</linearGradient>
<radialGradient id="light" cx="6" cy="5" r="16" gradientUnits="userSpaceOnUse">
  <stop stop-color="#FFFFFF" stop-opacity=".5"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/>
</radialGradient>'''
    palette_layers = '<rect width="24" height="24" fill="url(#board)"/><rect width="24" height="24" fill="url(#light)"/>'
    # Spread solid paint dots over a longer arc with near-uniform clear gaps.
    for i, (x, y, top, bottom) in enumerate(PAINT_DOTS):
        palette_defs += ('<linearGradient id="paint' + str(i) + '" x1="0" y1="0" x2="1" y2="1">'
                         '<stop stop-color="' + top + '"/><stop offset="1" stop-color="' + bottom + '"/></linearGradient>')
        palette_layers += '<circle cx="' + str(x) + '" cy="' + str(y) + '" r="' + str(PAINT_RADIUS) + '" fill="url(#paint' + str(i) + ')"/>'

    eraser_defs = '''
<linearGradient id="body" x1="10" y1="3" x2="18" y2="17" gradientUnits="userSpaceOnUse">
  <stop stop-color="#C4A3FF"/><stop offset=".45" stop-color="#9D79F0"/><stop offset="1" stop-color="#6254D7"/>
</linearGradient>
<radialGradient id="softLight" cx="13" cy="4" r="14" gradientUnits="userSpaceOnUse">
  <stop stop-color="#FFFFFF" stop-opacity=".26"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/>
</radialGradient>
<linearGradient id="tip" x1="4" y1="12" x2="12" y2="21" gradientUnits="userSpaceOnUse">
  <stop stop-color="#EDF8FF"/><stop offset=".45" stop-color="#D2E5F5"/><stop offset="1" stop-color="#9BBBD8"/>
</linearGradient>
<linearGradient id="line" x1="11" y1="20" x2="19" y2="20" gradientUnits="userSpaceOnUse">
  <stop stop-color="#929BA7"/><stop offset="1" stop-color="#626E7B"/>
</linearGradient>'''
    eraser_layers = '''
<rect width="24" height="24" fill="url(#body)"/>
<rect width="24" height="24" fill="url(#softLight)"/>
<path d="M0 10L4.9 10L13.5 18.6L10.5 23H0Z" fill="url(#tip)"/>
<path d="M12.16 19.4998L18.2543 19.5C18.634 19.5 18.9478 19.7821 18.9975 20.1482L19.0043 20.25C19.0043 20.6297 18.7222 20.9435 18.3561 20.9931L18.2543 21H10.65Z" fill="url(#line)"/>'''
    for name, definitions, layers in [
        ("palette", palette_defs, palette_layers), ("eraser", eraser_defs, eraser_layers)
    ]:
        with open(os.path.join(OUTPUT, name + "-color.svg"), "w", encoding="utf-8") as target:
            target.write(svg(name, definitions, layers))
    with open(os.path.join(OUTPUT, "palette-silhouette.svg"), "w", encoding="utf-8") as target:
        target.write(svg("palette", "", '<rect width="24" height="24" fill="white"/>'))
    print("Prepared review SVGs: " + OUTPUT)


def load(name, kind, size):
    with Image.open(os.path.join(OUTPUT, name + "-" + kind + "-" + str(size) + ".png")) as source:
        return source.convert("RGBA")


def compose():
    # Palette must match the official exterior without wells; eraser unchanged.
    for name in ["palette", "eraser"]:
        for size in SIZES:
            original = load(name, "silhouette" if name == "palette" else "original", size)
            adapted = load(name, "color", size)
            a, b = original.getchannel("A"), adapted.getchannel("A")
            if ImageChops.difference(a, b).getbbox():
                raise AssertionError("Alpha changed: " + name + " " + str(size))
    palette = load("palette", "color", 256)
    for x, y, _, _ in PAINT_DOTS:
        if palette.getpixel((round(x * 256 / 24), round(y * 256 / 24)))[3] != 255:
            raise AssertionError("Paint well is not filled")
    gaps = [math.dist(a[:2], b[:2]) - 2 * PAINT_RADIUS
            for a, b in zip(PAINT_DOTS, PAINT_DOTS[1:])]
    assert min(gaps) > 1.4 and max(gaps) - min(gaps) < 0.1, gaps
    for size in SIZES:
        previous = os.path.join(ROOT, "verify_shots", "fluent-color-adaptation-filled",
                                "eraser-color-" + str(size) + ".png")
        with Image.open(previous) as image:
            assert image.convert("RGBA").tobytes() == load("eraser", "color", size).tobytes(), "Eraser changed"
    sheet = Image.new("RGB", (960, 558), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 20)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 14)
    draw.text((24, 16), "C / D 彩色适配预览 · 调色板疏朗排列版", font=font, fill="#263344")
    draw.text((24, 50), "彩点缩小 20% · 沿弧线均匀排开 · 底板与橡皮擦不变 · 尚未替换", font=small, fill="#637184")
    for index, (name, title) in enumerate([("palette", "C  调色盘"), ("eraser", "D  橡皮擦")]):
        x = 18 + index * 474
        y = 86
        draw.rounded_rectangle((x, y, x + 450, y + 446), radius=15, fill="white")
        draw.text((x + 20, y + 16), title, font=font, fill="#263344")
        for col, kind in enumerate(["original", "color"]):
            large = load(name, kind, 128)
            xx = x + 44 + col * 218
            sheet.paste(large, (xx, y + 61), large)
            draw.text((xx + 22, y + 196), "官方单色" if col == 0 else "彩色适配", font=small, fill="#637184")
        draw.text((x + 20, y + 238), "实际菜单尺寸", font=small, fill="#637184")
        for j, size in enumerate([16, 20, 24]):
            tiny = load(name, "color", size)
            xx = x + 170 + j * 88
            sheet.paste(tiny, (xx, y + 236 + (24 - size) // 2), tiny)
            draw.text((xx - 5, y + 270), str(size) + " px", font=small, fill="#637184")
        # Same artwork on light/dark backgrounds at a realistic menu size.
        for row, (background, foreground) in enumerate([("#f4f4f4", "#263344"), ("#2c2d32", "#eeeeef")]):
            yy = y + 312 + row * 58
            draw.rounded_rectangle((x + 18, yy, x + 432, yy + 47), radius=8, fill=background)
            tiny = load(name, "color", 20)
            sheet.paste(tiny, (x + 34, yy + 13), tiny)
            draw.text((x + 72, yy + 10), "颜色" if name == "palette" else "清除标记", font=font, fill=foreground)
    path = os.path.join(ROOT, "verify_shots", "fluent-cd-color-adaptation-spaced.png")
    sheet.save(path)
    print("PASS: 10 alpha masks match expected silhouettes; all five paint wells are opaque")
    print("PASS: dot gaps exceed 1.4 SVG units and are uniform; eraser unchanged at all 5 sizes")
    print(path)


if __name__ == "__main__":
    compose() if "--compose" in sys.argv else prepare()

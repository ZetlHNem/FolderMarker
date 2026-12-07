# -*- coding: utf-8 -*-
"""把 Material Symbols 的实心 palette 图标转成应用用的 palette.ico。

来源：Material Symbols（Google），Apache License 2.0
  https://fonts.gstatic.com/s/i/short-term/release/materialsymbolsrounded/palette/fill1/24px.svg
源文件存档在 icons/src/palette-material-symbols.svg。

做法：用本机 Chrome 无头模式把 SVG 渲染成 1024 透明 PNG（不依赖 cairo/
ImageMagick 之类的外部库），裁到内容边界后按 ~87% 视觉占比居中补边，
再缩成 16/20/24/32/48 五帧写入 icons/palette.ico。

颜色统一成单色灰 78 —— 与应用里 palette/clear/manage 一致，方便
 make_submenu_icons.py 再派生亮/暗两版。
"""
import os
import struct
import subprocess
import sys
import tempfile
import zlib

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SVG = os.path.join(ROOT, "icons", "src", "palette-material-symbols.svg")
OUT = os.path.join(ROOT, "icons", "palette.ico")

SIZES = [16, 20, 24, 32, 48]
RENDER = 1024
GRAY = 78
CONTENT_RATIO = 0.87     # 字形占画布比例，与同组图标视觉重量对齐

CHROME_CANDIDATES = [
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
]


def find_browser():
    for p in CHROME_CANDIDATES:
        if os.path.exists(p):
            return p
    raise SystemExit("找不到 Chrome/Edge，无法渲染 SVG")


def render_svg(svg_path, out_png):
    svg = open(svg_path, encoding="utf-8").read()
    if 'fill="#000"' not in svg:
        svg = svg.replace("<path", '<path fill="#000"', 1)
    html = (
        "<!doctype html><meta charset=utf-8>"
        "<style>html,body{margin:0;padding:0;background:transparent}"
        "svg{width:%dpx;height:%dpx;display:block}</style>" % (RENDER, RENDER)
    ) + svg
    tmp_html = out_png + ".html"
    with open(tmp_html, "w", encoding="utf-8") as f:
        f.write(html)
    browser = find_browser()
    subprocess.run([
        browser, "--headless=new", "--no-sandbox", "--disable-gpu",
        "--hide-scrollbars", "--force-device-scale-factor=1",
        "--window-size=%d,%d" % (RENDER, RENDER),
        "--default-background-color=00000000",
        "--screenshot=" + out_png,
        "file:///" + tmp_html.replace("\\", "/"),
    ], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    os.remove(tmp_html)
    return out_png


def png_bytes(im):
    w, h = im.size
    raw = bytearray()
    data = list(im.getdata())
    for y in range(h):
        raw.append(0)
        for x in range(w):
            r, g, b, a = data[y * w + x]
            raw += bytes((r, g, b, a))

    def chunk(tag, body):
        return (struct.pack(">I", len(body)) + tag + body
                + struct.pack(">I", zlib.crc32(tag + body) & 0xFFFFFFFF))

    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9))
            + chunk(b"IEND", b""))


def write_ico(path, frames):
    n = len(frames)
    hdr = struct.pack("<HHH", 0, 1, n)
    entries = b""
    body = b""
    off = 6 + 16 * n
    for size, data in frames:
        w = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", w, w, 0, 0, 1, 32, len(data), off)
        off += len(data)
        body += data
    with open(path, "wb") as f:
        f.write(hdr + entries + body)


def main():
    tmp_png = os.path.join(tempfile.gettempdir(), "fm_palette_render.png")
    render_svg(SVG, tmp_png)
    im = Image.open(tmp_png).convert("RGBA")
    alpha = im.split()[3]
    bbox = alpha.getbbox()
    if not bbox:
        raise SystemExit("渲染结果为空")
    glyph = im.crop(bbox)

    # 居中补边，使字形占 CONTENT_RATIO
    side = int(max(glyph.size) / CONTENT_RATIO)
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    canvas.paste(glyph, ((side - glyph.width) // 2, (side - glyph.height) // 2))

    frames = []
    for s in SIZES:
        a = canvas.resize((s, s), Image.LANCZOS).split()[3]
        f = Image.new("RGBA", (s, s), (GRAY, GRAY, GRAY, 0))
        f.putalpha(a)
        frames.append((s, png_bytes(f)))
    write_ico(OUT, frames)
    print("来源:", os.path.basename(SVG))
    print("字形占比: %d%%  画布: %dpx" % (CONTENT_RATIO * 100, side))
    print("输出:", OUT, "帧:", SIZES)
    return 0


if __name__ == "__main__":
    sys.exit(main())

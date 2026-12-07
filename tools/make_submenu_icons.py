# -*- coding: utf-8 -*-
"""从现有 palette/clear/manage 三个单色图标生成明暗两套配色。

三个图标本质是「单色形状 + alpha 轮廓」（palette 灰 ~73、clear ~90、
manage ~85），没有内部彩色层次，所以只需把 RGB 整体换成目标灰阶、原样
保留 alpha，即得清晰亮/暗两版：

  * bright（亮版）近白 ~#F0F0F0 —— 深色主题菜单用
  * dark  （暗版）深灰 ~#3E3E3E —— 浅色主题菜单用

两套相互反转：经典菜单由托盘切注册表 Icon 指向，新版 flyout 由 COM
GetIcon 按当前主题动态返回。输出 icons/submenu/<name>-{bright,dark}.ico，
帧尺寸沿用源 ico。
"""
import io
import os
import struct
import sys
import zlib

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SRC = os.path.join(ROOT, "icons")
OUT = os.path.join(SRC, "submenu")
NAMES = ["palette", "clear", "manage"]

BRIGHT = 240
DARK = 62
SRC_LO, SRC_HI = 60.0, 95.0


def read_ico(path):
    d = open(path, "rb").read()
    n = struct.unpack("<H", d[4:6])[0]
    frames = []
    for i in range(n):
        w, h, cc, rsv, planes, bpp, size, off = struct.unpack(
            "<BBBBHHII", d[6 + 16 * i:22 + 16 * i])
        im = Image.open(io.BytesIO(d[off:off + size])).convert("RGBA")
        frames.append(((w or 256, h or 256), im))
    return frames


def recolor(im, base):
    src = list(im.getdata())
    out = []
    for (r, g, b, a) in src:
        if a == 0:
            out.append((0, 0, 0, 0))
            continue
        lum = 0.299 * r + 0.587 * g + 0.114 * b
        t = (lum - SRC_LO) / (SRC_HI - SRC_LO)
        t = max(0.0, min(1.0, t))
        v = int(base + (t - 0.5) * 24 + 0.5)
        v = max(0, min(255, v))
        out.append((v, v, v, a))
    ni = Image.new("RGBA", im.size)
    ni.putdata(out)
    return ni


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
    os.makedirs(OUT, exist_ok=True)
    for name in NAMES:
        frames = read_ico(os.path.join(SRC, name + ".ico"))
        bright = []
        dark = []
        for (w, h), im in frames:
            bright.append((w, png_bytes(recolor(im, BRIGHT))))
            dark.append((w, png_bytes(recolor(im, DARK))))
        write_ico(os.path.join(OUT, name + "-bright.ico"), bright)
        write_ico(os.path.join(OUT, name + "-dark.ico"), dark)
        print("%-8s %d 帧  亮=%d 暗=%d" % (name, len(frames), BRIGHT, DARK))
    print("输出:", OUT)
    return 0


if __name__ == "__main__":
    sys.exit(main())

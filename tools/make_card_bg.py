"""
生成启动卡的「材质」底图（浅色 / 深色各 1x、2x）。

WinUI 安装窗口的 Mica 由 DWM 画在窗口底层，前提是窗口自己不刷客户区；
Inno 的向导窗体一定会刷（试过 Color := clNone，整块变黑，材质也透不出来），
所以真 Mica 拿不到，只能把它的表面烘成位图。

浅色基准 #F9F0F2、深色基准 #251D1F —— 都是真 Mica 生效后从卡片上实测的
从真的 WinUI 安装窗口上采的（跟系统主题走，深浅两套都采过）。
每张图：竖向渐变 ±4 级 + 中上方柔光 + σ≈1 细颗粒噪点 + 四角暗角。
少了噪点，整块看起来就是塑料。

注意：必须用 windowless 的 TBitmapImage 铺（Inno 的 TPanel 是窗口控件，
会把 TLabel 整个盖掉）。运行时按 DPI 与 AppsUseLightTheme 选一张。
"""
import os
import random

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "packaging"))

W, H = 460, 180

# 从真窗口采到的 Mica 底色：(顶部 RGB, 底部 RGB)
PALETTES = {
    "": ((250, 241, 243), (246, 237, 239)),       # 浅色真 Mica #F9F0F2
    "dark-": ((39, 31, 33), (35, 27, 29)),        # 深色真 Mica #251D1F
}


def build(scale: int, top, bottom) -> Image.Image:
    w, h = W * scale, H * scale
    rng = random.Random(20261124)
    buf = bytearray(w * h * 3)

    for y in range(h):
        ny = y / (h - 1)
        for x in range(w):
            nx = x / (w - 1)
            dx = nx - 0.32
            dy = (ny - 0.12) * 1.7
            d = (dx * dx + dy * dy) ** 0.5
            glow = 0.0
            t = 1.0 - d / 0.95
            if t > 0.0:
                glow = 1.6 * t * t

            ax = abs(nx - 0.5) * 2
            ay = abs(ny - 0.5) * 2
            vig = 1.0 * (ax ** 3 + ay ** 3)

            n = rng.gauss(0.0, 1.0)
            i = (y * w + x) * 3
            for k in range(3):
                v = top[k] + (bottom[k] - top[k]) * ny + glow - vig + n
                if v < 0:
                    v = 0
                elif v > 255:
                    v = 255
                buf[i + k] = int(v)

    return Image.frombytes("RGB", (w, h), bytes(buf))


def main() -> None:
    os.makedirs(OUT, exist_ok=True)
    for prefix, (top, bottom) in PALETTES.items():
        for scale, tag in ((1, "1x"), (2, "2x")):
            img = build(scale, top, bottom)
            name = "card-bg-%s%s.png" % (prefix, tag)
            path = os.path.join(OUT, name)
            img.save(path, optimize=True)
            print("%-24s %dx%d  %d bytes  %s" % (
                name, img.width, img.height, os.path.getsize(path), img.getpixel((0, 0))))


if __name__ == "__main__":
    main()

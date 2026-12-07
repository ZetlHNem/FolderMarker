# -*- coding: utf-8 -*-
"""生成启动卡上的应用图标 PNG。

Inno 的 TBitmapImage 画 PNG 时不做 alpha 混合，透明区会变成白块，
所以图标必须预先合成到一个实色底上。这里出两类：

* 普通版：底色取实测 Mica 色，给「不支持真 Mica」的降级路径用（配材质位图）。
* key 版：给真 Mica 路径用。合成规则是关键，要同时满足三件事：
    1. 完全透明区（a=0）填 LWA_COLORKEY 的色键色（浅=纯白 / 深=纯黑），
       抠掉后图标四周直接透出 DWM 的 Mica，不会随壁纸变色露方形；
    2. 半透明边缘（0<a<255）混合到 **Mica 近似色**而不是色键色 ——
       混到色键色上会产生 #020303 这类抠不掉的过渡像素（黑描边），
       直接二值化又会把抗锯齿磨掉（边缘发锐）；
    3. 主体（a=255）保持图标原色。
  边缘渐变的尾色 ≈ Mica 近似色 ≈ 周围真 Mica，所以既平滑又没有描边。

尺寸按 DPI 预生成 56/70/84/112/168，1:1 绘制（Stretch=False）：
只要缩放，插值就会重新造出抠不掉的过渡色。

色键安全：app.ico 没有纯黑像素；有 20 个纯白，浅色 key 版统一挪到 #FFFFFE。
"""
import os
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICO = os.path.join(ROOT, "icons", "app.ico")
OUT = os.path.join(ROOT, "packaging")

# (文件名前缀, 色键/底色, 主体需避开的精确色, 替代色, 是否色键版, 边缘混合底色)
VARIANTS = (
    ("",           (249, 240, 242), None,          None,            False, None),
    ("dark-",      (37, 29, 31),    None,          None,            False, None),
    ("key-",       (255, 255, 255), (255, 255, 255), (255, 255, 254), True, (241, 244, 246)),
    ("key-dark-",  (0, 0, 0),       (0, 0, 0),      (0, 0, 1),       True, (31, 32, 33)),
)
# 覆盖 100% / 125% / 150% / 200% / 300% DPI 下的 ScaleX(56)
SIZES = (56, 70, 84, 112, 168)


def build(icon, bg, avoid, replace, is_key, edge_bg):
    size = icon.width
    out = Image.new("RGB", (size, size), bg)
    src = icon.load()
    dst = out.load()
    for y in range(size):
        for x in range(size):
            r, g, b, a = src[x, y]
            if is_key:
                if a == 0:
                    dst[x, y] = bg                     # 色键色，运行时被抠掉
                    continue
                c = (r, g, b)
                if avoid is not None and c == avoid:
                    c = replace
                if a >= 255 or edge_bg is None:
                    dst[x, y] = c                      # 主体：图标原色
                else:
                    t = a / 255.0                      # 边缘：混到 Mica 近似色
                    dst[x, y] = (
                        int(c[0] * t + edge_bg[0] * (1 - t)),
                        int(c[1] * t + edge_bg[1] * (1 - t)),
                        int(c[2] * t + edge_bg[2] * (1 - t)),
                    )
            elif a > 0:                                # 降级版：正常 alpha 混合
                t = a / 255.0
                dst[x, y] = (
                    int(r * t + bg[0] * (1 - t)),
                    int(g * t + bg[1] * (1 - t)),
                    int(b * t + bg[2] * (1 - t)),
                )
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    base = Image.open(ICO).convert("RGBA").resize((256, 256), Image.LANCZOS)
    for prefix, bg, avoid, replace, is_key, edge_bg in VARIANTS:
        for size in SIZES:
            icon = base.resize((size, size), Image.LANCZOS)
            img = build(icon, bg, avoid, replace, is_key, edge_bg)
            path = os.path.join(OUT, "card-logo-%s%d.png" % (prefix, size))
            img.save(path, optimized=True)
            print("%-32s %d bytes" % (os.path.basename(path), os.path.getsize(path)))


if __name__ == "__main__":
    main()

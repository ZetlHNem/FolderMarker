#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
FolderMarker 3.0 应用图标生成器

设计意图：
  深色圆角底板（Windows 11 squircle）上放一个浅色文件夹，
  文件夹前盖上一条蓝紫渐变的"标签条"——一眼就是"被标记过的文件夹"。

  为什么不用透明背景：托盘图标只有 16px，透明背景 + 白文件夹在浅色任务栏上会糊掉；
  深色底板在任何主题下都有稳定对比，形状边界清楚。

产出：
  icons/app.ico            10 个尺寸，全部 PNG 压缩帧（和项目 Ico.cs 的写法一致）
  icons/app-1024.png       master，供文档/商店用
  verify_shots/icon-preview.png  多尺寸对照图（含 4x 放大的 16/32）
"""

import math
import os
import struct
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageOps

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICON_DIR = os.path.join(ROOT, "icons")
SHOT_DIR = os.path.join(ROOT, "verify_shots")

SS = 4              # supersample：先按 4 倍画再缩，Pillow 的 ImageDraw 没有抗锯齿
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]


# ---------------------------------------------------------------- 几何工具

def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1])


def _add(a, b):
    return (a[0] + b[0], a[1] + b[1])


def _mul(a, k):
    return (a[0] * k, a[1] * k)


def _len(a):
    return math.hypot(a[0], a[1])


def _unit(a):
    l = _len(a)
    return (a[0] / l, a[1] / l) if l > 1e-9 else (0.0, 0.0)


def rounded_poly(pts, radii, seg=20):
    """把带圆角的封闭多边形采样成点列。radii 可以是标量或与 pts 等长的列表。"""
    n = len(pts)
    if not isinstance(radii, (list, tuple)):
        radii = [radii] * n
    out = []
    for i in range(n):
        p1 = pts[i]
        r = radii[i]
        p0 = pts[(i - 1) % n]
        p2 = pts[(i + 1) % n]
        if r <= 0:
            out.append(p1)
            continue
        u = _unit(_sub(p0, p1))
        v = _unit(_sub(p2, p1))
        cosang = max(-1.0, min(1.0, u[0] * v[0] + u[1] * v[1]))
        ang = math.acos(cosang)
        if ang < 1e-4 or ang > math.pi - 1e-4:
            out.append(p1)
            continue
        # 切线长度，且不能超过相邻边长的一半
        d = r / math.tan(ang / 2)
        d = min(d, _len(_sub(p0, p1)) * 0.5, _len(_sub(p2, p1)) * 0.5)
        r_eff = d * math.tan(ang / 2)
        a = _add(p1, _mul(u, d))
        b = _add(p1, _mul(v, d))
        bis = _unit(_add(u, v))
        c = _add(p1, _mul(bis, r_eff / math.sin(ang / 2)))
        a0 = math.atan2(a[1] - c[1], a[0] - c[0])
        a1 = math.atan2(b[1] - c[1], b[0] - c[0])
        da = a1 - a0
        while da > math.pi:
            da -= 2 * math.pi
        while da < -math.pi:
            da += 2 * math.pi
        for k in range(seg + 1):
            t = a0 + da * k / seg
            out.append((c[0] + r_eff * math.cos(t), c[1] + r_eff * math.sin(t)))
    return out


# ---------------------------------------------------------------- 渐变工具

def vgrad(size, top, bottom):
    """垂直渐变（上 → 下）"""
    w, h = size
    g = Image.linear_gradient("L").resize((w, h), Image.Resampling.BILINEAR)
    return ImageOps.colorize(g, black=top, white=bottom).convert("RGBA")


def hgrad(size, left, right):
    """水平渐变（左 → 右）"""
    return hgrad_stops(size, [(0.0, left), (1.0, right)])


def hgrad_stops(size, stops):
    """多段水平渐变。stops: [(位置 0..1, (r,g,b)), ...]"""
    w, h = size
    strip = Image.new("RGBA", (w, 1))
    px = strip.load()
    for x in range(w):
        t = x / max(1, w - 1)
        col = stops[-1][1]
        for i in range(len(stops) - 1):
            t0, c0 = stops[i]
            t1, c1 = stops[i + 1]
            if t0 <= t <= t1:
                k = (t - t0) / max(1e-6, t1 - t0)
                col = tuple(int(round(c0[j] + (c1[j] - c0[j]) * k)) for j in range(3))
                break
        px[x, 0] = (col[0], col[1], col[2], 255)
    return strip.resize((w, h), Image.Resampling.BILINEAR)


def shape_mask(size, pts):
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).polygon(pts, fill=255)
    return m


def paste_shape(canvas, fill_img, mask):
    """用 mask 把 fill_img 贴到 canvas 上（保留 alpha）"""
    canvas.alpha_composite(Image.composite(fill_img, Image.new("RGBA", canvas.size, (0, 0, 0, 0)), mask))


def fade_overlay(size, box, color, a_from, a_to):
    """在 box 范围内生成一条垂直 alpha 渐变的纯色条，用于折痕/高光"""
    x1, y1, x2, y2 = box
    layer = Image.new("RGBA", size, (0, 0, 0, 0))
    h = max(1, y2 - y1)
    strip = Image.new("RGBA", (1, h))
    px = strip.load()
    for y in range(h):
        t = y / max(1, h - 1)
        a = int(round(a_from + (a_to - a_from) * t))
        px[0, y] = (color[0], color[1], color[2], a)
    strip = strip.resize((max(1, x2 - x1), h), Image.Resampling.NEAREST)
    layer.paste(strip, (x1, y1))
    return layer


# ---------------------------------------------------------------- 主绘制

def draw_icon(px, small=False):
    """
    返回 px 见方的 RGBA 图标。
    small=True 时用"小尺寸特化"参数：底板铺满、文件夹更大、标签条更粗。
    """
    W = px
    s = W / 1024.0          # 以 1024 为设计基准

    def P(x, y):
        return (x * s, y * s)

    def L(v):
        return v * s

    canvas = Image.new("RGBA", (W, W), (0, 0, 0, 0))

    # ---- 1. 底板 ----------------------------------------------------
    # 小尺寸时几乎铺满，避免 16px 下黑块太小看不清
    inset = 26 if small else 40
    radius = 250 if small else 214
    plate = rounded_poly(
        [P(inset, inset), P(1024 - inset, inset), P(1024 - inset, 1024 - inset), P(inset, 1024 - inset)],
        L(radius), seg=28,
    )
    plate_mask = shape_mask((W, W), plate)

    # 底板投影：把底板形状模糊后压暗，略微下移，让图标"浮"一点
    shadow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    shadow.paste((0, 0, 0, 255), (0, 0), plate_mask)
    shadow = shadow.filter(ImageFilter.GaussianBlur(L(16)))
    shadow.putalpha(shadow.getchannel("A").point(lambda a: int(a * 0.45)))
    canvas.alpha_composite(shadow, (0, int(L(14))))

    # 底板本体：石墨蓝黑渐变
    top_c = (60, 71, 88)
    bot_c = (22, 26, 34)
    if small:
        top_c, bot_c = (66, 78, 96), (26, 30, 39)
    plate_img = vgrad((W, W), top_c, bot_c)
    paste_shape(canvas, plate_img, plate_mask)

    # 顶部柔光：一个大椭圆模糊后压在底板上沿
    glow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse(
        [P(150, -260), P(874, 470)],
        fill=(255, 255, 255, 30),
    )
    glow = glow.filter(ImageFilter.GaussianBlur(L(90)))
    glow_masked = Image.composite(glow, Image.new("RGBA", (W, W), (0, 0, 0, 0)), plate_mask)
    canvas.alpha_composite(glow_masked)

    # 内描边：一圈很淡的白线，Fluent 图标都有这层
    edge = plate_mask.filter(ImageFilter.FIND_EDGES)
    edge = edge.point(lambda a: 255 if a > 24 else 0)
    edge = edge.filter(ImageFilter.GaussianBlur(L(0.9)))
    edge_layer = Image.new("RGBA", (W, W), (255, 255, 255, 0))
    edge_layer.putalpha(edge.point(lambda a: int(a * 0.16)))
    canvas.alpha_composite(edge_layer)

    # ---- 2. 文件夹 --------------------------------------------------
    if small:
        # 小尺寸：文件夹放大、tab 简化，保证 16px 还剩一个清楚的浅色块
        fl, fr = 176, 848
        f_top_tab = 232
        f_top = 348
        f_bot = 782
        tab_r = 660
        r_out = 34
        r_tab = 44
    else:
        fl, fr = 216, 808
        f_top_tab = 242
        f_top = 364
        f_bot = 768
        tab_r = 566
        r_out = 34
        r_tab = 45

    # 后片（tab + 主体轮廓）
    back_pts = [
        P(fl, f_top + 46),          # 左上
        P(fl, f_top_tab),           # 上到 tab 顶
        P(tab_r - 40, f_top_tab),   # tab 顶边
        P(tab_r + 58, f_top - 6),   # 斜切到前片顶
        P(fr, f_top),               # 到右边
        P(fr, f_bot),               # 右下
        P(fl, f_bot),               # 左下
    ]
    back_radii = [L(r_tab), L(r_tab), L(16), L(64), L(r_out), L(r_out), L(r_out)]
    back = rounded_poly(back_pts, back_radii, seg=22)
    back_mask = shape_mask((W, W), back)

    # 后片颜色：比前片深一档的蓝灰
    back_img = vgrad((W, W), (222, 232, 244), (176, 192, 212))
    paste_shape(canvas, back_img, back_mask)

    # 前片
    front = rounded_poly(
        [P(fl, f_top), P(fr, f_top), P(fr, f_bot), P(fl, f_bot)],
        [L(r_out), L(r_out), L(r_out), L(r_out)], seg=22,
    )
    front_mask = shape_mask((W, W), front)
    front_img = vgrad((W, W), (255, 255, 255), (223, 232, 244))
    paste_shape(canvas, front_img, front_mask)

    # 前片顶部折痕：一条从上往下淡出的白，模拟纸盒翻盖
    if not small:
        fold = fade_overlay((W, W), (int(L(fl)), int(L(f_top)), int(L(fr)), int(L(f_top + 52))),
                            (255, 255, 255), 150, 0)
        fold = Image.composite(fold, Image.new("RGBA", (W, W), (0, 0, 0, 0)), front_mask)
        canvas.alpha_composite(fold)

        # 前片下沿一圈极淡的内阴影，让它从后片上"立"起来
        lip = fade_overlay((W, W), (int(L(fl)), int(L(f_bot - 34)), int(L(fr)), int(L(f_bot))),
                           (92, 112, 138), 0, 34)
        lip = Image.composite(lip, Image.new("RGBA", (W, W), (0, 0, 0, 0)), front_mask)
        canvas.alpha_composite(lip)

    # ---- 3. 彩色标签贴纸（右下角）-----------------------------------
    # 居中长条看起来像按钮/进度条；挪到右下角、加白描边、轻微倾斜，
    # 才读得出"这是一张贴在文件夹上的彩色标签"。
    if small:
        ck, ck_cx, ck_cy, ck_r = 296, 692, 648, 64
        ck_ang, ck_border = 0, 22
    else:
        ck, ck_cx, ck_cy, ck_r = 212, 670, 630, 46
        ck_ang, ck_border = -8, 11

    half = ck / 2.0
    ck_box = [L(ck_cx - half), L(ck_cy - half), L(ck_cx + half), L(ck_cy + half)]

    layer = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    # 白色描边底：让贴纸跟文件夹之间有清晰的一道白缝
    ld.rounded_rectangle(ck_box, radius=L(ck_r) + L(ck_border), fill=(255, 255, 255, 255))
    # 内部挖成透明，再用渐变填
    inner = Image.new("L", (W, W), 0)
    ImageDraw.Draw(inner).rounded_rectangle(ck_box, radius=L(ck_r), fill=255)
    cut = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    cut.paste(layer, (0, 0), ImageOps.invert(inner))
    layer.paste(cut, (0, 0))

    # 渐变必须按贴纸自身尺寸生成：直接铺满画布的话，贴纸只取到渐变的后段，
    # 蓝色根本进不来，整块会发紫。三色而不是两色——两色的蓝紫拉不开差距，
    # 加一段品红才看得出"这里有不止一种颜色"。
    ck_img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ck_img.paste(hgrad_stops((max(1, int(L(ck))), max(1, int(L(ck)))),
                             [(0.0, (64, 132, 255)), (0.52, (139, 92, 246)), (1.0, (236, 72, 153))]),
                 (int(ck_box[0]), int(ck_box[1])))
    paste_shape(layer, ck_img, inner)

    if ck_ang:
        layer = layer.rotate(ck_ang, center=(L(ck_cx), L(ck_cy)),
                             resample=Image.Resampling.BICUBIC)

    # 贴纸投影
    if not small:
        sh = layer.filter(ImageFilter.GaussianBlur(L(10)))
        sh.putalpha(sh.getchannel("A").point(lambda a: int(a * 0.30)))
        canvas.alpha_composite(sh, (0, int(L(7))))

    canvas.alpha_composite(layer)

    # 贴纸左上角的一点柔光，避免纯平
    if not small:
        hi = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        ImageDraw.Draw(hi).ellipse(
            [L(ck_cx - 78), L(ck_cy - 86), L(ck_cx + 24), L(ck_cy + 6)],
            fill=(255, 255, 255, 62),
        )
        hi = hi.filter(ImageFilter.GaussianBlur(L(16)))
        hi.putalpha(Image.composite(hi.getchannel("A"),
                                    Image.new("L", (W, W), 0),
                                    layer.getchannel("A")))
        canvas.alpha_composite(hi)

    return canvas


# ---------------------------------------------------------------- 输出

def write_ico(frames, path):
    """frames: [(size, png_bytes)]，写 PNG 帧的 ICO"""
    n = len(frames)
    header = struct.pack("<HHH", 0, 1, n)
    entries = b""
    data = b""
    offset = 6 + 16 * n
    for size, png in frames:
        w = 0 if size >= 256 else size
        h = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(png), offset)
        offset += len(png)
        data += png
    with open(path, "wb") as f:
        f.write(header + entries + data)


def render(size):
    """按 size 渲染；小尺寸走特化参数，画完再 LANCZOS 缩到目标大小"""
    work = size * SS if size <= 64 else 1024
    small = size <= 24
    img = draw_icon(work, small=small)
    if work != size:
        img = img.resize((size, size), Image.Resampling.LANCZOS)
    return img


def main():
    os.makedirs(ICON_DIR, exist_ok=True)
    os.makedirs(SHOT_DIR, exist_ok=True)

    frames = []
    rendered = {}
    for size in SIZES:
        img = render(size)
        rendered[size] = img
        tmp = os.path.join(ICON_DIR, "_tmp_%d.png" % size)
        img.save(tmp, "PNG")
        with open(tmp, "rb") as f:
            frames.append((size, f.read()))
        os.remove(tmp)
        print("  %3d x %3d  ok" % (size, size))

    ico_path = os.path.join(ICON_DIR, "app.ico")
    write_ico(frames, ico_path)
    print("写出 %s  (%.1f KB)" % (ico_path, os.path.getsize(ico_path) / 1024.0))

    master = rendered[256].resize((1024, 1024), Image.Resampling.LANCZOS)
    master.save(os.path.join(ICON_DIR, "app-1024.png"), "PNG")

    # 参照图：真实尺寸 + 4x 放大的 16/32
    pad = 24
    cells = [(256, 1), (128, 1), (64, 1), (48, 1), (32, 1), (16, 1)]
    big = [(32, 4), (16, 4)]
    sheet_w = pad
    for s, k in cells:
        sheet_w += s * k + pad
    for s, k in big:
        sheet_w += s * k + pad
    sheet_h = 256 + pad * 2 + 40
    sheet = Image.new("RGBA", (sheet_w, sheet_h), (245, 246, 248, 255))
    x = pad
    for s, k in cells:
        im = rendered[s].resize((s * k, s * k), Image.Resampling.NEAREST)
        sheet.alpha_composite(im, (x, pad))
        x += s * k + pad
    for s, k in big:
        im = rendered[s].resize((s * k, s * k), Image.Resampling.NEAREST)
        sheet.alpha_composite(im, (x, pad))
        x += s * k + pad
    sheet.convert("RGB").save(os.path.join(SHOT_DIR, "icon-preview.png"), "PNG")
    print("写出 verify_shots/icon-preview.png")


if __name__ == "__main__":
    main()

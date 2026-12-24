# -*- coding: utf-8 -*-
"""Build the FolderMarker 3.0 intro video from real UI screenshots.

Uses PIL to render frames, ffmpeg (imageio-ffmpeg) to encode MP4.
Run: python tools/make_intro_video.py
"""
import os
import sys
import subprocess
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHOTS = os.path.join(ROOT, "verify_shots")
ICONS = os.path.join(ROOT, "icons")
OUT_DIR = os.path.join(ROOT, "dist")
FPS = 15
W, H = 1280, 720

# ---------- fonts ----------
def font(size, bold=False):
    names = ["msyhbd.ttc", "msyh.ttc"] if bold else ["msyh.ttc", "msyhbd.ttc"]
    for n in names:
        p = os.path.join("C:/Windows/Fonts", n)
        if os.path.exists(p):
            try:
                return ImageFont.truetype(p, size)
            except Exception:
                pass
    return ImageFont.load_default()

F_TITLE = font(44, True)
F_SUB = font(24)
F_CAP = font(28, True)
F_SMALL = font(18)

# ---------- palette ----------
BG = (243, 244, 247)
INK = (28, 30, 34)
SUB = (96, 100, 108)
ACCENT = (0, 120, 212)
WHITE = (255, 255, 255)
CARD = (255, 255, 255)

COLOR_NAMES = ["red", "orange", "yellow", "green", "blue", "purple", "gray"]
COLOR_LABEL = ["红", "橙", "黄", "绿", "蓝", "紫", "灰"]


def ease_out(t):
    return 1 - (1 - t) ** 3


def ease_in_out(t):
    return 3 * t * t - 2 * t * t * t


def new_frame(bg=BG):
    return Image.new("RGB", (W, H), bg)


_SHADOW_CACHE = {}


def shadow_for(nw, nh, radius):
    key = (nw, nh, radius)
    if key in _SHADOW_CACHE:
        return _SHADOW_CACHE[key]
    from PIL import ImageFilter
    sh = Image.new("RGBA", (nw + 60, nh + 60), (0, 0, 0, 0))
    sd = ImageDraw.Draw(sh)
    sd.rounded_rectangle((30, 36, nw + 30, nh + 36), radius=radius, fill=(20, 30, 50, 60))
    sh = sh.filter(ImageFilter.GaussianBlur(18))
    _SHADOW_CACHE[key] = sh
    return sh


def paste_fit(canvas, img, box, radius=18, shadow=True):
    """Paste img scaled to fit box (x0,y0,x1,y1), with rounded corners + shadow."""
    x0, y0, x1, y1 = box
    bw, bh = x1 - x0, y1 - y0
    iw, ih = img.size
    s = min(bw / iw, bh / ih)
    nw, nh = int(iw * s), int(ih * s)
    im = img.resize((nw, nh), Image.LANCZOS)
    px = x0 + (bw - nw) // 2
    py = y0 + (bh - nh) // 2
    if shadow:
        sh = shadow_for(nw, nh, radius)
        canvas.paste(sh, (px - 30, py - 30), sh)
    mask = Image.new("L", (nw, nh), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, nw, nh), radius=radius, fill=255)
    canvas.paste(im, (px, py), mask)


def caption(canvas, text, y=None, color=INK, size=None, bold=True):
    f = font(size or 40, bold)
    d = ImageDraw.Draw(canvas)
    tw = d.textlength(text, font=f)
    yy = y if y is not None else H - 150
    d.text(((W - tw) / 2, yy), text, font=f, fill=color)


def kicker(canvas, text, y=52, color=ACCENT):
    f = F_SMALL
    d = ImageDraw.Draw(canvas)
    tw = d.textlength(text, font=f)
    d.text(((W - tw) / 2, y), text, font=f, fill=color)


def fade(img_a, img_b, t):
    return Image.blend(img_a, img_b, max(0.0, min(1.0, t)))


# ---------- scenes ----------
def scene_title(shot_banner):
    """0: banner hero"""
    frames = []
    dur = 5.0
    n = int(dur * FPS)
    base = new_frame((255, 255, 255))
    for i in range(n):
        t = i / n
        f = base.copy()
        # banner fades in
        a = ease_out(min(1.0, t / 0.25))
        if a < 1.0:
            f = Image.blend(new_frame(WHITE), base, a)
        paste_fit(f, shot_banner, (80, 80, W - 80, H - 175), radius=0, shadow=False)
        cap = "文件夹标记 · FolderMarker 3.0"
        d = ImageDraw.Draw(f)
        d.text(((W - d.textlength(cap, font=F_TITLE)) / 2, H - 135), cap,
               font=F_TITLE, fill=INK)
        sub = "让文件夹，一眼有别"
        d.text(((W - d.textlength(sub, font=F_SUB)) / 2, H - 75), sub,
               font=F_SUB, fill=SUB)
        frames.append(f)
    return frames


def scene_colors():
    """1: 7 colored folders"""
    frames = []
    dur = 8.0
    n = int(dur * FPS)
    icons = []
    for nm in COLOR_NAMES:
        im = Image.open(os.path.join(ICONS, nm + ".ico"))
        im.size = (256, 256)
        icons.append(im.convert("RGBA").resize((146, 146), Image.LANCZOS))
    base = new_frame()
    for i in range(n):
        t = i / n
        f = base.copy()
        d = ImageDraw.Draw(f)
        kicker(f, "7 种预设颜色")
        cap = "右键一次，颜色立现"
        d.text(((W - d.textlength(cap, font=F_CAP)) / 2, 86), cap, font=F_CAP, fill=INK)
        total_w = 7 * 146 + 6 * 40
        start_x = (W - total_w) // 2
        for k, ic in enumerate(icons):
            appear = ease_out(max(0.0, min(1.0, (t - 0.06 * k) / 0.22)))
            if appear <= 0:
                continue
            cx = start_x + k * 186
            cy = int(286 + (1 - appear) * 40)
            f.paste(ic, (cx, cy), ic)
            lab = COLOR_LABEL[k]
            lw = d.textlength(lab, font=F_SUB)
            d.text((cx + 73 - lw / 2, 460), lab, font=F_SUB, fill=SUB)
        tip = "还支持取色面板 · RGB · HEX 自定义颜色"
        d.text(((W - d.textlength(tip, font=F_SUB)) / 2, 560), tip, font=F_SUB, fill=SUB)
        frames.append(f)
    return frames


def scene_page(shot, title, desc, idx, total, dur=7.0, kicker_text=None):
    """A UI page with caption bar. Pre-scales the screenshot once."""
    frames = []
    n = int(dur * FPS)
    base = new_frame()
    # pre-render the static plate once (screenshot + shadow), then only slide it
    box = (110, 96, W - 110, H - 172)
    x0, y0, x1, y1 = box
    bw, bh = x1 - x0, y1 - y0
    iw, ih = shot.size
    s = min(bw / iw, bh / ih)
    nw, nh = int(iw * s), int(ih * s)
    shot_r = shot.resize((nw, nh), Image.LANCZOS)
    mask = Image.new("L", (nw, nh), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, nw, nh), radius=18, fill=255)
    sh = shadow_for(nw, nh, 18)
    px = x0 + (bw - nw) // 2
    py = y0 + (bh - nh) // 2
    plate = base.copy()
    plate.paste(sh, (px - 30, py - 30), sh)
    plate.paste(shot_r, (px, py), mask)
    # static caption layer
    d0 = ImageDraw.Draw(plate)
    kicker(plate, kicker_text or "管理窗口")
    d0.text(((W - d0.textlength(title, font=F_CAP)) / 2, H - 143), title,
            font=F_CAP, fill=INK)
    d0.text(((W - d0.textlength(desc, font=F_SUB)) / 2, H - 103), desc,
            font=F_SUB, fill=SUB)
    for k in range(total):
        cx = W // 2 - (total * 20) // 2 + k * 20
        col = ACCENT if k == idx else (205, 210, 218)
        d0.ellipse((cx, H - 55, cx + 8, H - 47), fill=col)

    for i in range(n):
        t = i / n
        off = int((1 - ease_out(min(1.0, t / 0.3))) * 26)
        if off == 0:
            frames.append(plate.copy())
        else:
            f = base.copy()
            f.paste(plate, (0, off))
            frames.append(f)
    return frames


def scene_outro():
    frames = []
    dur = 5.0
    n = int(dur * FPS)
    base = new_frame((28, 30, 34))
    for i in range(n):
        t = i / n
        f = base.copy()
        d = ImageDraw.Draw(f)
        a = ease_out(min(1.0, t / 0.3))
        t1 = "文件夹标记 · FolderMarker"
        d.text(((W - d.textlength(t1, font=F_TITLE)) / 2, 280), t1, font=F_TITLE, fill=WHITE)
        t2 = "v3.0.0 · WinUI 3 · 免费开源（MIT）"
        d.text(((W - d.textlength(t2, font=F_SUB)) / 2, 346), t2, font=F_SUB,
               fill=(190, 196, 206))
        t3 = "github.com/ZetlHNem/FolderMarker"
        d.text(((W - d.textlength(t3, font=F_SUB)) / 2, 426), t3, font=F_SUB,
               fill=(120, 170, 230))
        frames.append(f)
    return frames


# ---------- crossfade helper ----------
def crossfade(frames_a, frames_b, dur=0.5):
    n = int(dur * FPS)
    out = []
    for i in range(n):
        t = ease_in_out(i / max(1, n - 1))
        out.append(Image.blend(frames_a[-1], frames_b[0], t))
    return out


def main():
    sys.path.insert(0, os.path.join(ROOT, "tools"))
    from avi_writer import AviWriter
    from io import BytesIO

    def load(name):
        return Image.open(os.path.join(SHOTS, name)).convert("RGB")

    banner = Image.open(os.path.join(ROOT, "docs", "banner.png")).convert("RGB")

    scenes = []
    scenes.append(scene_title(banner))
    scenes.append(scene_colors())

    pages = [
        ("vid-01-general.png",    "常规",       "开机启动 · 静默启动 · 托盘常驻 · 巡检与更新", 2),
        ("vid-02-marks.png",      "标记清单",   "搜索 · 分组 · 批量改色 · 单行预览 · 拖入即标", 3),
        ("vid-03-daemon.png",     "守护进程",   "后台巡检 · 缓存恢复 · 副本清理", 4),
        ("vid-04-roots.png",      "共享盘同步", "跨电脑 / NAS 同步标记与自定义图标", 5),
        ("vid-05-log.png",        "日志",       "来源筛选 · 只看异常 · 跳到最新", 6),
        ("vid-06-appearance.png", "外观",       "主题 · 材质 · 托盘与菜单图标三套样式", 7),
        ("vid-07-settings.png",   "设置",       "巡检间隔 · 自动规则 · 危险操作", 8),
        ("vid-08-about.png",      "关于",       "版本 · 统计 · 目录入口", 9),
    ]
    total_pages = len(pages) + 2
    for name, title, desc, idx in pages:
        scenes.append(scene_page(load(name), title, desc, idx, total_pages,
                                 dur=7.0 if title in ("标记清单", "外观") else 6.0))

    scenes.append(scene_outro())

    # concatenate with crossfades, streaming frames straight into the writer
    os.makedirs(OUT_DIR, exist_ok=True)
    out = os.path.join(OUT_DIR, "FolderMarker-intro.avi")
    w = AviWriter(out, W, H, FPS)
    count = 0

    def emit(fr):
        nonlocal count
        buf = BytesIO()
        fr.save(buf, format="JPEG", quality=80, subsampling=2)
        w.add(buf.getvalue())
        count += 1

    prev_last = None
    for i, sc in enumerate(scenes):
        if prev_last is not None:
            for k in range(int(0.45 * FPS)):
                t = ease_in_out(k / max(1, int(0.45 * FPS) - 1))
                emit(Image.blend(prev_last, sc[0], t))
        for fr in sc:
            emit(fr)
        prev_last = sc[-1]
    print("frames:", count, "duration: %.1fs" % (count / FPS))
    size = w.close()
    print("wrote", out, "%.1f MB" % (size / 1048576))


if __name__ == "__main__":
    main()

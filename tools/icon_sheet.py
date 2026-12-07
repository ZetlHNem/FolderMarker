"""生成一张任务栏/开始菜单的效果模拟图，检查图标在浅色和深色背景下的对比度。"""

import os

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICON = os.path.join(ROOT, "icons", "app-1024.png")
OUT = os.path.join(ROOT, "verify_shots", "icon-tray-preview.png")

master = Image.open(ICON).convert("RGBA")


def at(size):
    return master.resize((size, size), Image.Resampling.LANCZOS)


PAD = 28
rows = [
    ("浅色任务栏", (243, 243, 243), (24, 24, 27)),
    ("深色任务栏", (32, 32, 32), (243, 243, 243)),
]
sizes = [16, 20, 24, 32, 48]

row_h = 84
W = PAD * 2 + 5 * (48 + 26) + 150
H = 40 + row_h * len(rows) + 210

sheet = Image.new("RGBA", (W, H), (250, 250, 251, 255))

from PIL import ImageDraw, ImageFont

d = ImageDraw.Draw(sheet)
try:
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 15)
    font_s = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 12)
except Exception:
    font = ImageFont.load_default()
    font_s = font

d.text((PAD, 12), "托盘 / 任务栏实际尺寸对照", font=font, fill=(40, 42, 48))

y = 46
for label, bg, fg in rows:
    d.rounded_rectangle([PAD, y, W - PAD, y + row_h - 12], radius=10, fill=bg)
    d.text((PAD + 16, y + 10), label, font=font_s, fill=fg)
    x = PAD + 150
    for s in sizes:
        im = at(s)
        sheet.alpha_composite(im, (x, y + (row_h - 12 - s) // 2))
        d.text((x, y + row_h - 26), "%d" % s, font=font_s, fill=fg)
        x += 48 + 26
    y += row_h

# 底部：实际像素放大 8 倍，看 16px 的像素级形态
y2 = y + 8
d.text((PAD, y2), "16px 放大 8 倍（浅 / 深）", font=font_s, fill=(90, 94, 102))
big = at(16).resize((128, 128), Image.Resampling.NEAREST)
sheet.alpha_composite(big, (PAD, y2 + 22))
bg2 = Image.new("RGBA", (128, 128), (32, 32, 32, 255))
bg2.alpha_composite(big)
sheet.alpha_composite(bg2, (PAD + 148, y2 + 22))

sheet.convert("RGB").save(OUT, "PNG")
print("saved", OUT, sheet.size)

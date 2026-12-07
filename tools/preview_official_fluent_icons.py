"""Official Fluent originals only. Research preview; no application writes."""
import os
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIRECTORY = os.path.join(ROOT, "verify_shots", "official-fluent-icons")


def main():
    sheet = Image.new("RGB", (1040, 420), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 18)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 13)
    draw.text((22, 15), "仅微软官方 Fluent UI System Icons · 原图，不混用其他图标库", font=font, fill="#263344")
    draw.text((22, 51), "左侧：官方 Color 原生彩色资源    右侧：官方 Filled 造型底稿（单色，尚未上色）", font=small, fill="#637184")
    items = [
        ("A  画笔", "paint-brush", "Fluent Color"),
        ("B  清除 / 关闭", "dismiss-circle", "Fluent Color"),
        ("C  调色盘", "palette", "Fluent Filled"),
        ("D  橡皮擦", "eraser", "Fluent Filled"),
    ]
    for index, (label, name, family) in enumerate(items):
        x = 14 + 258 * index
        y = 88
        draw.rounded_rectangle((x, y, x + 238, y + 290), radius=13, fill="white")
        draw.text((x + 15, y + 16), label, font=font, fill="#263344")
        draw.text((x + 15, y + 47), family, font=small, fill="#637184")
        with Image.open(os.path.join(DIRECTORY, name + ".png")) as source:
            image = source.convert("RGBA")
        large = image.resize((112, 112), Image.Resampling.LANCZOS)
        sheet.paste(large, (x + 63, y + 80), large)
        for j, size in enumerate([16, 20, 24]):
            tiny = image.resize((size, size), Image.Resampling.LANCZOS)
            xx = x + 28 + j * 72
            sheet.paste(tiny, (xx + (24 - size) // 2, y + 213 + (24 - size) // 2), tiny)
            draw.text((xx - 2, y + 252), str(size) + " px", font=small, fill="#637184")
    draw.text((22, 392), "Microsoft / MIT · 仅选型预览，尚未替换资源。", font=small, fill="#637184")
    path = os.path.join(ROOT, "verify_shots", "official-fluent-menu-icons.png")
    sheet.save(path)
    print(path)


if __name__ == "__main__":
    main()

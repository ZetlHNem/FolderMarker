"""Research contact sheet only. No recoloring, ICO writes or deployment."""
import os
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIRECTORY = os.path.join(ROOT, "verify_shots", "online-icons")
ITEMS = [
    ("A", "微软 · 3D 调色盘", "ms-palette.png", "Microsoft Fluent Emoji"),
    ("B", "微软 · 3D 画笔", "ms-paintbrush.png", "Microsoft Fluent Emoji"),
    ("C", "Icons8 · 彩色调色盘", "icons8-palette.png", "Icons8 Fluent / Fluency"),
    ("D", "Icons8 · 橡皮擦", "icons8-eraser.png", "Icons8 Fluent / Fluency"),
    ("E", "Icons8 · 彩色扫帚", "icons8-broom.png", "Icons8 Fluent / Fluency"),
    ("F", "微软 · 3D 扫帚", "ms-broom.png", "Microsoft Fluent Emoji"),
]


def main():
    sheet = Image.new("RGB", (1080, 722), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    title = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 23)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 17)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 13)
    draw.text((24, 17), "网上图标候选 · 原图展示，未替换程序资源", font=title, fill="#263344")
    draw.text((24, 54), "上排：颜色菜单候选    下排：清除标记候选    每格附 16 / 20 / 24 px 预览", font=small, fill="#647083")
    for index, (letter, label, filename, attribution) in enumerate(ITEMS):
        col, row = index % 3, index // 3
        x, y = 20 + 356 * col, 92 + 310 * row
        draw.rounded_rectangle((x, y, x + 328, y + 288), radius=14, fill="#ffffff")
        draw.text((x + 16, y + 14), letter + "  " + label, font=font, fill="#283548")
        with Image.open(os.path.join(DIRECTORY, filename)) as raw:
            image = raw.convert("RGBA")
        # Preserve source aspect, colors, holes, and transparent canvas.
        big = image.copy()
        big.thumbnail((128, 128), Image.Resampling.LANCZOS)
        sheet.paste(big, (x + (328 - big.width) // 2, y + 54 + (128 - big.height) // 2), big)
        draw.text((x + 16, y + 190), attribution, font=small, fill="#647083")
        for j, size in enumerate([16, 20, 24]):
            tiny = image.copy()
            tiny.thumbnail((size, size), Image.Resampling.LANCZOS)
            xx = x + 56 + j * 82
            sheet.paste(tiny, (xx + (24 - tiny.width) // 2, y + 221 + (24 - tiny.height) // 2), tiny)
            draw.text((xx - 2, y + 252), str(size) + " px", font=small, fill="#647083")
    draw.text((24, 715 - 24), "微软图源：MIT；Icons8 图源：另行适用 Icons8 授权。这里只供外观选择。", font=small, fill="#647083")
    path = os.path.join(ROOT, "verify_shots", "online-menu-icon-candidates.png")
    sheet.save(path)
    print(path)


if __name__ == "__main__":
    main()

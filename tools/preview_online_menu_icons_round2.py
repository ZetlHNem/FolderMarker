"""Second research sheet: unchanged online artwork, no live icon changes."""
import os
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIRECTORY = os.path.join(ROOT, "verify_shots", "online-icons-round2")
FAMILIES = [
    ("1  柔和描边", "Icons8 · Dusk", "dusk-paint-palette.png", "dusk-eraser.png"),
    ("2  经典彩色", "Icons8 · Color", "color-paint-palette.png", "color-eraser.png"),
    ("3  轻量扁平", "Icons8 · Office", "office-paint-palette.png", "office-eraser.png"),
    ("4  双色几何", "字节跳动 · IconPark", "platte.png", "erase.png"),
]


def main():
    sheet = Image.new("RGB", (1120, 688), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    title = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 23)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 18)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 13)
    draw.text((22, 16), "第二轮候选 · 同一列为同套风格", font=title, fill="#263344")
    draw.text((22, 52), "上排 palette / 下排 clear    原始配色，未重画；每格下方为 16 / 20 / 24 px    尚未替换", font=small, fill="#637184")
    for index, (label, author, palette, eraser) in enumerate(FAMILIES):
        x = 16 + index * 276
        draw.text((x + 10, 88), label, font=font, fill="#263344")
        draw.text((x + 10, 119), author, font=small, fill="#637184")
        for row, filename in enumerate([palette, eraser]):
            y = 150 + row * 252
            draw.rounded_rectangle((x, y, x + 260, y + 236), radius=13, fill="white")
            draw.text((x + 15, y + 12), "palette" if row == 0 else "clear", font=small, fill="#637184")
            with Image.open(os.path.join(DIRECTORY, filename)) as source:
                image = source.convert("RGBA")
            big = image.copy()
            big.thumbnail((112, 112), Image.Resampling.LANCZOS)
            sheet.paste(big, (x + (260 - big.width) // 2, y + 42 + (112 - big.height) // 2), big)
            for j, size in enumerate([16, 20, 24]):
                tiny = image.copy()
                tiny.thumbnail((size, size), Image.Resampling.LANCZOS)
                xx = x + 37 + j * 75
                sheet.paste(tiny, (xx + (24 - tiny.width) // 2, y + 174 + (24 - tiny.height) // 2), tiny)
                draw.text((xx - 2, y + 205), str(size) + " px", font=small, fill="#637184")
    draw.text((22, 660), "Icons8：适用其单独授权；IconPark：Apache-2.0。仅作选型预览。", font=small, fill="#637184")
    path = os.path.join(ROOT, "verify_shots", "online-menu-icon-candidates-round2.png")
    sheet.save(path)
    print(path)


if __name__ == "__main__":
    main()

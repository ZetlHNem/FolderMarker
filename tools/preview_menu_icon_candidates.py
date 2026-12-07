"""Review-only icon draft. Writes verify_shots PNGs, never live ICO resources."""
import os
from PIL import Image, ImageDraw, ImageFont
from make_menu_icons import ROOT, load_square, fit_square, mix


def eraser_draft():
    size = 512
    image = Image.new("RGBA", (size, size))
    # Wide eraser with a thin, distinct side face, rather than a capsule.
    a, b, c, d = (52, 278), (308, 72), (438, 178), (182, 384)
    lower = [(52, 278), (182, 384), (438, 178), (438, 215), (182, 421), (52, 315)]
    side_mask = Image.new("L", image.size)
    ImageDraw.Draw(side_mask).polygon(lower, fill=255)
    side = Image.new("RGBA", image.size)
    pixels = side.load()
    for y in range(size):
        for x in range(size):
            t = max(0, min(1, (x - 52) / 386))
            color = mix((182, 70, 133), (78, 57, 185), t)
            pixels[x, y] = color + (255,)
    image.paste(side, (0, 0), side_mask)

    mask = Image.new("L", image.size)
    ImageDraw.Draw(mask).polygon([a, b, c, d], fill=255)
    face = Image.new("RGBA", image.size)
    pixels = face.load()
    # Project onto the long axis for two cleanly separated materials.
    dx, dy = b[0] - a[0], b[1] - a[1]
    denominator = dx * dx + dy * dy
    for y in range(size):
        for x in range(size):
            t = ((x - a[0]) * dx + (y - a[1]) * dy) / denominator
            light = max(0, min(1, (y - 72) / 312))
            if t < .63:
                color = mix((255, 207, 230), (230, 115, 180), light)
            else:
                color = mix((157, 140, 255), (105, 81, 228), light)
            pixels[x, y] = color + (255,)
    image.paste(face, (0, 0), mask)
    return fit_square(image)


def main():
    brush = load_square(os.path.join(ROOT, "icons", "sidebar-fluent", "appearance.png"))
    eraser = eraser_draft()
    sheet = Image.new("RGB", (820, 438), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 20)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 14)
    draw.text((26, 17), "图标候选预览 · 尚未替换", font=font, fill="#263344")
    for col, (label, base, menu_text) in enumerate([
        ("palette → 画笔", brush, "颜色"),
        ("clear → 斜切橡皮擦", eraser, "清除标记"),
    ]):
        x = 20 + col * 400
        draw.rounded_rectangle((x, 62, x + 380, 416), radius=16, fill="#ffffff")
        draw.text((x + 20, 79), label, font=font, fill="#283548")
        large = base.resize((128, 128), Image.Resampling.LANCZOS)
        sheet.paste(large, (x + 124, 124), large)
        draw.text((x + 20, 262), "实际尺寸", font=small, fill="#647083")
        for index, size in enumerate([16, 20, 24]):
            image = base.resize((size, size), Image.Resampling.LANCZOS)
            xx = x + 130 + index * 74
            sheet.paste(image, (xx, 263 + (24 - size) // 2), image)
            draw.text((xx - 3, 296), str(size) + " px", font=small, fill="#647083")
        draw.rounded_rectangle((x + 18, 342, x + 362, 396), radius=8, fill="#f5f5f5")
        image = base.resize((20, 20), Image.Resampling.LANCZOS)
        sheet.paste(image, (x + 34, 359), image)
        draw.text((x + 70, 354), menu_text, font=font, fill="#253041")
    directory = os.path.join(ROOT, "verify_shots")
    os.makedirs(directory, exist_ok=True)
    path = os.path.join(directory, "menu-icon-candidates-brush-eraser.png")
    sheet.save(path)
    print(path)


if __name__ == "__main__":
    main()

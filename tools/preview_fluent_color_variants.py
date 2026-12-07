"""Create review-only Fluent palette/eraser color variants.

The official Filled paths remain the clipping silhouettes. This script only
changes the soft material gradients and generates a comparison sheet; it does
not touch ICOs, the build output, or the installed app.
"""
import os
import xml.etree.ElementTree as ET
from PIL import Image, ImageDraw, ImageFont, ImageChops

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ORIGINAL = os.path.join(ROOT, "verify_shots", "official-fluent-icons")
ROOT_OUT = os.path.join(ROOT, "verify_shots", "fluent-color-variants")
SIZES = [16, 20, 24, 128]
DOTS = [
    (10.80, 5.65), (14.75, 6.25), (17.60, 9.10),
    (18.05, 13.10), (15.65, 16.35),
]

VARIANTS = [
    ("A 海盐青", "清爽青蓝 + 珊瑚点", {
        "board": ("#E4F4F2", "#A8DCD5", "#5AA9AE"),
        "dots": [("#FFB0A6", "#E66D72"), ("#9FBFFF", "#557FE3"),
                 ("#80D9DE", "#2D9FA7"), ("#FFE092", "#D69A2D"),
                 ("#C8B4FF", "#8064D2")],
        "body": ("#B5E3E0", "#62BFC1", "#277F91"),
        "tip": ("#F0FBF8", "#BFE5E3", "#80BFC7"),
        "line": ("#718E95", "#506C76"),
    }),
    ("B 蜜桃珊瑚", "暖杏橙 + 紫罗兰点", {
        "board": ("#FFE8D8", "#FFC294", "#E8836F"),
        "dots": [("#FF9FAD", "#D9506D"), ("#C6A9FF", "#7E5CD0"),
                 ("#8FC8F5", "#477BC8"), ("#82D7BE", "#299C7C"),
                 ("#FFE17F", "#D49229")],
        "body": ("#FFC0AD", "#EF8E91", "#C65373"),
        "tip": ("#FFF5ED", "#F1D0C6", "#CDA3AC"),
        "line": ("#9B8990", "#6F6871"),
    }),
    ("C 柠檬蓝莓", "明亮蓝黄 + 紫色主体", {
        "board": ("#E7F1FF", "#BBD5F6", "#719AD1"),
        "dots": [("#FFAF9E", "#DC665C"), ("#BFA9FF", "#7558D0"),
                 ("#86D2F5", "#3384C2"), ("#8BDCB8", "#2C9A70"),
                 ("#FFE579", "#D89D24")],
        "body": ("#B4C6FF", "#7F93EC", "#4A59B7"),
        "tip": ("#F1F8FF", "#C8DCF2", "#8BA8C8"),
        "line": ("#7C879C", "#59667C"),
    }),
    ("D 薄荷紫", "薄荷绿 + 深紫主体", {
        "board": ("#E6F7EA", "#B5DFBF", "#6FAF90"),
        "dots": [("#FFAEA7", "#D85D68"), ("#C8A7FF", "#7A58D3"),
                 ("#8FCAF5", "#4186C7"), ("#7DDFC3", "#24986F"),
                 ("#FFE27F", "#D49A27")],
        "body": ("#C3A9F8", "#9874DE", "#6042A7"),
        "tip": ("#F0FBF5", "#C8E5D6", "#83BCA4"),
        "line": ("#758B80", "#536A5E"),
    }),
]


def path(name):
    root = ET.parse(os.path.join(ORIGINAL, name + ".svg")).getroot()
    return root.findall("{http://www.w3.org/2000/svg}path")[0].attrib["d"]


def gradient(identifier, colors, x1, y1, x2, y2):
    if len(colors) == 2:
        colors = (colors[0], colors[0], colors[1])
    return (f'<linearGradient id="{identifier}" x1="{x1}" y1="{y1}" '
            f'x2="{x2}" y2="{y2}" gradientUnits="userSpaceOnUse">'
            f'<stop stop-color="{colors[0]}"/><stop offset=".52" stop-color="{colors[1]}"/>'
            f'<stop offset="1" stop-color="{colors[2]}"/></linearGradient>')


def make_svg(name, palette):
    silhouette = path(name)
    if name == "palette":
        silhouette = silhouette.split("Z", 1)[0] + "Z"
    defs = []
    layers = []
    if name == "palette":
        defs.append(gradient("board", palette["board"], 6, 3, 20, 21))
        defs.append('<radialGradient id="light" cx="6" cy="5" r="16" gradientUnits="userSpaceOnUse">'
                    '<stop stop-color="#FFFFFF" stop-opacity=".22"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/></radialGradient>')
        layers.extend(['<rect width="24" height="24" fill="url(#board)"/>',
                       '<rect width="24" height="24" fill="url(#light)"/>'])
        for i, ((x, y), colors) in enumerate(zip(DOTS, palette["dots"])):
            defs.append(gradient("dot" + str(i), (colors[0], colors[0], colors[1]), x - 1.28, y - 1.28, x + 1.28, y + 1.28))
            layers.append(f'<circle cx="{x}" cy="{y}" r="1.28" fill="url(#dot{i})"/>')
    else:
        defs.extend([gradient("body", palette["body"], 10, 3, 18, 17),
                     '<radialGradient id="softLight" cx="13" cy="4" r="14" gradientUnits="userSpaceOnUse">'
                     '<stop stop-color="#FFFFFF" stop-opacity=".18"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/></radialGradient>',
                     gradient("tip", palette["tip"], 4, 12, 12, 21),
                     gradient("line", palette["line"], 11, 20, 19, 20)])
        layers.extend(['<rect width="24" height="24" fill="url(#body)"/>',
                       '<rect width="24" height="24" fill="url(#softLight)"/>',
                       '<path d="M0 10L4.9 10L13.5 18.6L10.5 23H0Z" fill="url(#tip)"/>',
                       '<path d="M12.16 19.4998L18.2543 19.5C18.634 19.5 18.9478 19.7821 18.9975 20.1482L19.0043 20.25C19.0043 20.6297 18.7222 20.9435 18.3561 20.9931L18.2543 21H10.65Z" fill="url(#line)"/>'])
    return ('<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">'
            '<defs><clipPath id="silhouette"><path d="' + silhouette + '"/></clipPath>'
            + ''.join(defs) + '</defs><g clip-path="url(#silhouette)">' + ''.join(layers) + '</g></svg>')


def prepare():
    os.makedirs(ROOT_OUT, exist_ok=True)
    for key, _, palette in VARIANTS:
        folder = os.path.join(ROOT_OUT, key[0])
        os.makedirs(folder, exist_ok=True)
        for name in ("palette", "eraser"):
            with open(os.path.join(folder, name + ".svg"), "w", encoding="utf-8") as target:
                target.write(make_svg(name, palette))


def render_path(key, name, size):
    return os.path.join(ROOT_OUT, key[0], f"{name}-{size}.png")


def compose():
    for key, _, _ in VARIANTS:
        for name in ("palette", "eraser"):
            for size in SIZES:
                reference = os.path.join(ROOT, "verify_shots", "fluent-color-adaptation-spaced",
                                         f"{name}-color-{size}.png")
                with Image.open(reference) as before, Image.open(render_path(key, name, size)) as after:
                    assert not ImageChops.difference(before.getchannel("A"), after.getchannel("A")).getbbox(), (key, name, size)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 22)
    small = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 15)
    sheet = Image.new("RGB", (1200, 820), "#edf0f5")
    draw = ImageDraw.Draw(sheet)
    draw.text((28, 18), "Fluent C / D 配色候选", font=font, fill="#263344")
    draw.text((28, 52), "保留官方 Fluent Filled 轮廓 · 柔和渐变 · 针对白色背景提高可见度 · 仅供预览", font=small, fill="#637184")
    for index, (key, subtitle, _) in enumerate(VARIANTS):
        x = 24 + (index % 2) * 588
        y = 92 + (index // 2) * 350
        draw.rounded_rectangle((x, y, x + 564, y + 320), radius=15, fill="white")
        draw.text((x + 20, y + 16), key, font=font, fill="#263344")
        draw.text((x + 20, y + 50), subtitle, font=small, fill="#637184")
        for col, name in enumerate(("palette", "eraser")):
            with Image.open(render_path(key, name, 128)) as icon:
                icon = icon.convert("RGBA")
                xx = x + 72 + col * 220
                sheet.paste(icon, (xx, y + 80), icon)
            draw.text((x + 108 + col * 220, y + 218), "调色盘" if name == "palette" else "橡皮擦", font=small, fill="#637184")
            with Image.open(render_path(key, name, 20)) as icon:
                icon = icon.convert("RGBA")
                sheet.paste(icon, (x + 48 + col * 220, y + 256), icon)
            draw.rounded_rectangle((x + 80 + col * 220, y + 250, x + 260 + col * 220, y + 283), radius=6, outline="#d7dde6", width=1)
            draw.text((x + 108 + col * 220, y + 254), "白底 20 px", font=small, fill="#637184")
    out = os.path.join(ROOT, "verify_shots", "fluent-cd-color-variants.png")
    sheet.save(out)
    print("PASS: 32 variant alpha masks match the approved spaced shapes")
    print(out)


if __name__ == "__main__":
    prepare()
    if "--compose" in __import__("sys").argv:
        compose()

# -*- coding: utf-8 -*-
"""生成右键菜单统一图标：白文件夹 + 品牌彩色标签，透明底，细描边。

用于两个地方，保证经典菜单与 Win11 新版菜单图标一致：
  * icons/menu.ico      —— 经典菜单（注册表 Icon 指向）
  * Assets/logo.png     —— 新版菜单 flyout 父项（sparse 包 VisualElements Logo）

要点：
  * 去掉 app-1024.png 的深色圆角底板，只留白色文件夹 + 右下角彩色标签；
  * 给图形加一圈细的中性描边，否则白色文件夹在浅色菜单底上会隐形；
  * 描边不是整块黑底，所以在深色/浅色菜单上都自然。
"""
from PIL import Image, ImageFilter, ImageDraw

SRC = "icons/app-1024.png"
FRAMES = [16, 20, 24, 32, 40, 48]
OUT = "verify_shots/menuicon/user-report"

# 描边颜色：品牌深蓝（非中性色）。
# 关键：Win11 新版右键菜单父项图标走 Explorer 的实时镀色（plating），
# 图标里的中性灰像素会被替换成系统强调色（换主题就跟着变：青/红…）。
# 用明确的蓝色彩描边后没有中性像素可镀，描边颜色就不会再随主题乱变。
# 同时满足浅底勾出白文件夹轮廓、深底不显黑框。
STROKE = (37, 74, 125, 255)


def extract_folder():
    """从品牌图标里剥掉深色圆角底，只留白文件夹 + 彩色标签。"""
    im = Image.open(SRC).convert("RGBA")
    px = im.load()
    w, h = im.size
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            L = max(r, g, b)
            sat = max(r, g, b) - min(r, g, b)
            if L < 110 and sat < 60:      # 深色圆角底 + 它的抗锯齿
                px[x, y] = (0, 0, 0, 0)
    # 只清背板最顶上那条悬空高光线；文件夹标签页从 y≈250 开始，必须保留
    for y in range(245):
        for x in range(w):
            px[x, y] = (0, 0, 0, 0)

    crop = im.crop(im.getbbox())
    side = max(crop.size)
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    canvas.paste(crop, ((side - crop.width) // 2, (side - crop.height) // 2), crop)
    return canvas


def add_stroke(img, width_px):
    """沿 alpha 轮廓向外扩一圈描边（不填内部）。"""
    a = img.getchannel("A")
    grown = a.filter(ImageFilter.MaxFilter(width_px * 2 + 1))
    ring = Image.new("L", img.size, 0)
    ring.putdata([max(0, g - o) for g, o in zip(grown.getdata(), a.getdata())])
    layer = Image.new("RGBA", img.size, STROKE)
    layer.putalpha(ring)
    return Image.alpha_composite(layer, img)


def render(master, size, ratio, stroke):
    target = int(size * ratio)
    small = master.resize((target, target), Image.LANCZOS)
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    canvas.paste(small, ((size - target) // 2, (size - target) // 2), small)
    return add_stroke(canvas, stroke)


def simulate(ico, name, bg):
    f16 = ico.ico.getimage((16, 16)).convert("RGBA")
    tile = Image.new("RGB", (48, 48), bg)
    tile.paste(f16, (16, 16), f16)
    tile.resize((384, 384), Image.NEAREST).save("%s/%s.png" % (OUT, name))


def main():
    master = extract_folder()
    master.save(OUT + "/master-nobg.png")

    # menu.ico：图形略缩留白，给描边留位置
    frames = []
    for s in FRAMES:
        frames.append(render(master, s, ratio=0.90, stroke=1 if s >= 24 else 1))
    frames[-1].save(
        "icons/menu.ico",
        format="ICO",
        sizes=[(s, s) for s in FRAMES],
        images=frames,
    )
    print("menu.ico frames:", FRAMES)

    # logo.png：新版菜单 flyout 父项，透明底 + 相对更细的描边
    logo = render(master, 256, ratio=0.86, stroke=4)
    logo.save(OUT + "/logo-new.png")
    # 同步到打包资源：plated 与 unplated 用同一份（描边已是彩色，不受镀色影响）
    logo.save("packaging/Assets/logo.png")
    logo.save("packaging/Assets/logo.altform-unplated.png")
    print("logo.png + logo.altform-unplated.png -> packaging/Assets")

    # 深浅底模拟
    ico = Image.open("icons/menu.ico")
    simulate(ico, "new16-light", (249, 249, 249))
    simulate(ico, "new16-dark", (43, 43, 43))
    a = Image.open(OUT + "/new16-light.png")
    b = Image.open(OUT + "/new16-dark.png")
    sheet = Image.new("RGB", (a.width + b.width + 30, a.height), (128, 128, 128))
    sheet.paste(a, (10, 0))
    sheet.paste(b, (a.width + 20, 0))
    sheet.save(OUT + "/new16-both.png")
    print("saved simulations")


if __name__ == "__main__":
    main()

"""Six preview-only color adaptations inspired by published theme palettes."""
import os
from PIL import Image, ImageDraw, ImageFont, ImageChops, ImageColor
import preview_fluent_color_variants as base

OUT = os.path.join(base.ROOT, 'verify_shots', 'fluent-curated-colors')
SIZES = (16, 20, 24, 128)


def paint(colors):
    result = []
    for color in colors:
        rgb = ImageColor.getrgb(color)
        lighter = '#%02x%02x%02x' % tuple(round(c * .82 + 255 * .18) for c in rgb)
        result.append((lighter, color))
    return result


ROSE_DOTS = paint(['#b4637a', '#907aa9', '#56949f', '#ea9d34', '#286983'])
LATTE_DOTS = paint(['#dd7878', '#8839ef', '#209fb5', '#40a02b', '#df8e1d'])
FRAPPE_DOTS = paint(['#e78284', '#ca9ee6', '#85c1dc', '#a6d189', '#e5c890'])
VARIANTS = [
    ('E', '燕麦松蓝', 'Rosé Pine Dawn · 暖灰与松蓝', {
        'board': ('#DDCFC6', '#B9A397', '#88756D'), 'dots': ROSE_DOTS,
        'body': ('#8AB9C1', '#56949F', '#286983'),
        'tip': ('#D7CBC5', '#BDA8A3', '#8D7D84'), 'line': ('#8C858C', '#5D5968')}),
    ('F', '烟紫玫瑰', 'Rosé Pine · 灰紫与干燥玫瑰', {
        'board': ('#B9ADC9', '#908CAA', '#625775'), 'dots': paint(['#EBBCBA', '#C4A7E7', '#9CCFD8', '#F6C177', '#EB6F92']),
        'body': ('#E7B6B4', '#C68A94', '#995C78'),
        'tip': ('#C9CCD9', '#A6A9C2', '#7B7C9E'), 'line': ('#908CAA', '#625775')}),
    ('G', '孔雀青紫', 'Catppuccin Latte · 青绿与柔紫', {
        'board': ('#AED5D1', '#68AAA9', '#217D83'), 'dots': LATTE_DOTS,
        'body': ('#C3A5E1', '#A17BC9', '#735296'),
        'tip': ('#CBDAD9', '#A3BCBB', '#718F96'), 'line': ('#8C8FA1', '#5C5F77')}),
    ('H', '香槟靛蓝', 'Catppuccin Latte · 金棕与靛蓝', {
        'board': ('#E7CAA3', '#CCA473', '#9B744B'), 'dots': LATTE_DOTS,
        'body': ('#A5B6E9', '#788DD0', '#4C60A0'),
        'tip': ('#DFD3C0', '#C5B393', '#9A896D'), 'line': ('#8C8FA1', '#5C5F77')}),
    ('I', '雾蓝杏铜', 'Catppuccin Frappé · 蓝灰与杏铜', {
        'board': ('#A5ADCE', '#838BA7', '#51576D'), 'dots': FRAPPE_DOTS,
        'body': ('#E8BD9F', '#CF9673', '#A56D56'),
        'tip': ('#C7CEDD', '#A0ABC3', '#75829C'), 'line': ('#838BA7', '#51576D')}),
    ('J', '鼠尾草暮蓝', 'Catppuccin Frappé · 灰绿与暮蓝', {
        'board': ('#B7CCAA', '#91AA83', '#607D6A'), 'dots': paint(['#C8787C', '#AA8DC3', '#709FC1', '#D3B77F', '#E0A888']),
        'body': ('#B0C4D9', '#849EBB', '#536D8C'),
        'tip': ('#D7D5BC', '#BDBB9C', '#979D7F'), 'line': ('#87968B', '#5D7068')}),
]


def prepare():
    for key, _, _, palette in VARIANTS:
        folder = os.path.join(OUT, key)
        os.makedirs(folder, exist_ok=True)
        for name in ('palette', 'eraser'):
            with open(os.path.join(folder, name + '.svg'), 'w', encoding='utf-8') as target:
                target.write(base.make_svg(name, palette))


def load(key, name, size):
    with Image.open(os.path.join(OUT, key, f'{name}-{size}.png')) as image:
        return image.convert('RGBA')


def compose():
    for key, _, _, _ in VARIANTS:
        for name in ('palette', 'eraser'):
            for size in SIZES:
                reference = os.path.join(base.ROOT, 'verify_shots', 'fluent-color-adaptation-spaced', f'{name}-color-{size}.png')
                with Image.open(reference) as before:
                    assert not ImageChops.difference(before.getchannel('A'), load(key, name, size).getchannel('A')).getbbox(), (key, name, size)
    sheet = Image.new('RGB', (1200, 1320), '#EDF0F5')
    draw = ImageDraw.Draw(sheet)
    title = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 26)
    label = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 22)
    small = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 15)
    draw.text((28, 18), 'Fluent 配色第二轮 · E—J', font=title, fill='#263344')
    draw.text((28, 59), '参考 Rosé Pine / Catppuccin 色板重新适配 · 柔和渐变 · 轮廓及圆点间距不变 · 未替换', font=small, fill='#637184')
    for i, (key, name, subtitle, colors) in enumerate(VARIANTS):
        x, y = 24 + i % 2 * 588, 102 + i // 2 * 398
        draw.rounded_rectangle((x, y, x + 564, y + 374), radius=16, fill='white')
        draw.text((x + 20, y + 14), f'{key}  {name}', font=label, fill='#263344')
        draw.text((x + 20, y + 48), subtitle, font=small, fill='#637184')
        for j, icon_name in enumerate(('palette', 'eraser')):
            icon = load(key, icon_name, 128)
            sheet.paste(icon, (x + 82 + j * 236, y + 80), icon)
            draw.text((x + 118 + j * 236, y + 214), '调色盘' if j == 0 else '橡皮擦', font=small, fill='#637184')
        for row, (bg, fg) in enumerate((('#FFFFFF', '#637184'), ('#292C34', '#DCE0E8'))):
            yy = y + 250 + row * 52
            draw.rounded_rectangle((x + 18, yy, x + 546, yy + 43), radius=7, fill=bg, outline='#DDE2E9' if row == 0 else bg)
            draw.text((x + 29, yy + 11), '白底' if row == 0 else '深底', font=small, fill=fg)
            for k, size in enumerate((16, 20, 24)):
                xx = x + 102 + k * 146
                for j, icon_name in enumerate(('palette', 'eraser')):
                    icon = load(key, icon_name, size)
                    sheet.paste(icon, (xx + j * 32, yy + (43 - size) // 2), icon)
                draw.text((xx + 65, yy + 11), str(size), font=small, fill=fg)
    output = os.path.join(base.ROOT, 'verify_shots', 'fluent-cd-curated-colors.png')
    sheet.save(output)
    print('PASS: 48 alpha masks match approved shapes at 16/20/24/128 px')
    print(output)


if __name__ == '__main__':
    import sys
    compose() if '--compose' in sys.argv else prepare()

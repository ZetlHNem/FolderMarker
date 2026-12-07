"""Derive clear neutral SVGs from the approved E color SVG.

Palette H/L and custom A use build_selected_menu_icons.cjs instead.

Run before render_menu_sources.cjs only when editing source artwork. Normal
ICO generation uses the checked-in 256px renders and requires only Pillow.
"""
import os
import xml.etree.ElementTree as ET
from PIL import ImageColor

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'icons', 'src', 'fluent-menu')
NS = '{http://www.w3.org/2000/svg}'
ET.register_namespace('', 'http://www.w3.org/2000/svg')


def neutral(name, style):
    tree = ET.parse(os.path.join(SOURCE, name + '-color.svg'))
    for gradient in tree.getroot().find(NS + 'defs'):
        identifier = gradient.attrib.get('id', '')
        if gradient.tag not in (NS + 'linearGradient', NS + 'radialGradient'):
            continue
        for stop in gradient:
            r, g, b = ImageColor.getrgb(stop.attrib['stop-color'])
            lum = (.299 * r + .587 * g + .114 * b) / 255
            if identifier in ('light', 'softLight'):
                # Retain highlights but prevent black styles from washing out.
                if style == 'black':
                    stop.set('stop-opacity', str(float(stop.attrib.get('stop-opacity', '1')) * .25))
                continue
            if name == 'palette':
                if identifier.startswith('dot'):
                    value = 80 + 98 * lum if style == 'white' else 87 + 96 * lum
                else:
                    value = 201 + 49 * lum if style == 'white' else 20 + 53 * lum
            elif identifier in ('tip', 'line'):
                value = 113 + 88 * lum if style == 'white' else 88 + 100 * lum
            else:
                value = 191 + 60 * lum if style == 'white' else 20 + 62 * lum
            tone = max(0, min(255, round(value)))
            stop.set('stop-color', '#%02x%02x%02x' % (tone, tone, tone))
    tree.write(os.path.join(SOURCE, name + '-' + style + '.svg'), encoding='utf-8', xml_declaration=True)


if __name__ == '__main__':
    for name in ('clear',):
        for style in ('white', 'black'):
            neutral(name, style)
    print('Prepared two clear neutral SVGs; palette/custom unchanged')

"""Read the actual ICO payloads, not just in-memory generator previews.

Run from repo root: python -m unittest discover -s tools/tests -p test_menu_icons.py -v
Requires Pillow. No installed settings, menu registry or user marks are modified.
"""
import os
import hashlib
import struct
import sys
import unittest
import xml.etree.ElementTree as ET
from io import BytesIO
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import make_menu_icons as menu


def read_frames(path):
    with open(path, "rb") as source:
        data = source.read()
    reserved, kind, count = struct.unpack_from("<HHH", data)
    assert (reserved, kind) == (0, 1) and count in (6, 9)
    frames = {}
    for index in range(count):
        w, h, colors, reserved, planes, bpp, length, offset = struct.unpack_from(
            "<BBBBHHII", data, 6 + 16 * index)
        w, h = w or 256, h or 256
        assert w == h and planes == 1 and bpp == 32
        assert offset + length <= len(data)
        with Image.open(BytesIO(data[offset:offset + length])) as image:
            assert image.size == (w, h)
            frames[w] = image.convert("RGBA")
    return frames


class MenuIconTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.frames = {}
        for name in menu.NAMES:
            cls.frames[name] = {}
            for style in menu.STYLES:
                path = (os.path.join(menu.ICONS, name + ".ico") if style == "color"
                        else os.path.join(menu.SUB, name + "-" + style + ".ico"))
                cls.frames[name][style] = read_frames(path)

    def test_all_icons_have_valid_rgba_sizes(self):
        for name, styles in self.frames.items():
            for frames in styles.values():
                self.assertEqual(sorted(frames), menu.SIZES + ([64, 128, 256] if name == "palette" else []))

    def test_same_silhouette_and_antialiasing_in_every_style(self):
        for name, styles in self.frames.items():
            for size in menu.SIZES:
                expected = styles["color"][size].getchannel("A").tobytes()
                for style in ["white", "black"]:
                    with self.subTest(name=name, size=size, style=style):
                        self.assertEqual(styles[style][size].getchannel("A").tobytes(), expected)

    def test_neutral_versions_keep_tonal_detail_at_menu_sizes(self):
        for name, styles in self.frames.items():
            for style in ["white", "black"]:
                for size in [16, 20, 24]:
                    with self.subTest(name=name, style=style, size=size):
                        opaque = [(r, g, b) for r, g, b, a in styles[style][size].getdata() if a >= 230]
                        self.assertTrue(opaque)
                        self.assertTrue(all(max(r, g, b) - min(r, g, b) <= 45 for r, g, b in opaque))
                        tones = [r for r, _, _ in opaque]
                        self.assertGreaterEqual(max(tones) - min(tones), 24)
                        self.assertGreaterEqual(len(set(tones)), 8)

    def test_white_and_black_are_visibly_distinct(self):
        for name, styles in self.frames.items():
            for size in menu.SIZES:
                white = [r for r, _, _, a in styles["white"][size].getdata() if a >= 230]
                black = [r for r, _, _, a in styles["black"][size].getdata() if a >= 230]
                with self.subTest(name=name, size=size):
                    self.assertGreater(sum(white) / len(white) - sum(black) / len(black), 70)

    def test_consistent_extent_and_centering(self):
        for name, styles in self.frames.items():
            for size in menu.SIZES:
                alpha = styles["color"][size].getchannel("A")
                x0, y0, x1, y1 = alpha.point(lambda a: 255 if a >= 100 else 0).getbbox()
                with self.subTest(name=name, size=size):
                    self.assertGreaterEqual(max(x1 - x0, y1 - y0) / size, .78)
                    self.assertLessEqual(max(x1 - x0, y1 - y0) / size, .94)
                    self.assertLessEqual(abs((x0 + x1) / 2 - size / 2), 1)
                    self.assertLessEqual(abs((y0 + y1) / 2 - size / 2), 1)

    def test_selected_sources_and_spaced_solid_dots(self):
        ns = {"svg": "http://www.w3.org/2000/svg"}
        folder = os.path.join(menu.ICONS, "src", "fluent-menu")
        # Pin approved E artwork without requiring disposable review sheets.
        approved = {
            "clear": "6e62f4f0ba3e5bc5f4cf8509d4c747223e8361d6368738778d713b7f046234a1",
        }
        for name, digest in approved.items():
            with open(os.path.join(folder, name + "-color.svg"), "rb") as actual:
                self.assertEqual(hashlib.sha256(actual.read()).hexdigest(), digest)
        root = ET.parse(os.path.join(folder, "palette-color.svg")).getroot()
        circles = [node for node in root.findall(".//svg:circle", ns) if node.attrib.get("fill", "").startswith("url(#dot")]
        self.assertEqual(len(circles), 5)
        for node in circles:
            self.assertEqual(float(node.attrib["r"]), 1.37)
        with Image.open(os.path.join(folder, "palette-color.png")) as source:
            for node in circles:
                xy = tuple(round(float(node.attrib[k]) * source.width / 24) for k in ("cx", "cy"))
                self.assertEqual(source.getpixel(xy)[3], 255)

    def test_icons_match_selected_sources_not_legacy_shapes(self):
        for name in ("palette", "clear"):
            for style in menu.STYLES:
                if name == "palette":
                    with Image.open(os.path.join(menu.SOURCE, name + "-" + style + ".png")) as source:
                        self.assertEqual(self.frames[name][style][256].tobytes(), source.convert("RGBA").tobytes())
                    continue  # Palette frames are directly rasterized, not PNG-resized.
                source = menu.load_square(os.path.join(menu.ICONS, "src", "fluent-menu", name + "-" + style + ".png"))
                for size in menu.SIZES:
                    expected = source.resize((size, size), Image.Resampling.LANCZOS)
                    self.assertEqual(self.frames[name][style][size].tobytes(), expected.tobytes())

    def test_palette_spots_and_eraser_tip_keep_material_contrast(self):
        # Normalization uses the color silhouette bounds, not detail bounds.
        for name, point, nearby in [("palette", (10.5, 5.8), (8.0, 7.0)),
                                     ("clear", (4.1, 14.9), (11.5, 9.5))]:
            folder = os.path.join(menu.ICONS, "src", "fluent-menu")
            for style in ("white", "black"):
                with Image.open(os.path.join(folder, name + "-" + style + ".png")) as source:
                    def sample(xy):
                        x, y = [round(v * source.width / 24) for v in xy]
                        return source.getpixel((x, y))
                    detail, body = sample(point), sample(nearby)
                    self.assertEqual(detail[3], 255)
                    self.assertEqual(body[3], 255)
                    self.assertGreater(abs(detail[0] - body[0]), 35)


if __name__ == "__main__":
    unittest.main()

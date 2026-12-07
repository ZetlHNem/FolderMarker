"""测量图标主体的构图重心：把"浅色文件夹"和"高饱和色卡"分开统计，
给出各自的包围盒和质心，跟画布中心对比。"""

import os
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
p = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "icons", "app-1024.png")

im = Image.open(p).convert("RGBA")
W, H = im.size
px = im.load()
cx, cy = W / 2.0, H / 2.0

light = []      # 文件夹（浅色、低饱和）
color = []      # 色卡（高饱和）
for y in range(H):
    for x in range(W):
        r, g, b, a = px[x, y]
        if a < 128:
            continue
        mx, mn = max(r, g, b), min(r, g, b)
        sat = 0 if mx == 0 else (mx - mn) / mx
        lum = 0.299 * r + 0.587 * g + 0.114 * b
        if lum > 150 and sat < 0.22:
            light.append((x, y))
        elif sat > 0.38 and lum > 60:
            color.append((x, y))


def report(name, pts):
    if not pts:
        print("%s: 空" % name)
        return
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    n = float(len(pts))
    gx = sum(xs) / n
    gy = sum(ys) / n
    print("%-6s 数量=%7d  bbox x[%d..%d] y[%d..%d]  bbox中心=(%.1f, %.1f)  质心=(%.1f, %.1f)"
          % (name, len(pts), min(xs), max(xs), min(ys), max(ys),
             (min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, gx, gy))
    print("        相对画布中心 (%0.f,%0.f)：bbox偏移=(%+.1f, %+.1f)  质心偏移=(%+.1f, %+.1f)"
          % (cx, cy, (min(xs) + max(xs)) / 2.0 - cx, (min(ys) + max(ys)) / 2.0 - cy, gx - cx, gy - cy))


print("画布 %dx%d，中心 (%.0f, %.0f)" % (W, H, cx, cy))
report("文件夹", light)
report("色卡", color)

allpts = light + color
if allpts:
    xs = [p[0] for p in allpts]
    ys = [p[1] for p in allpts]
    print("合计 bbox x[%d..%d] y[%d..%d] → 中心 (%.1f, %.1f)，偏移 (%+.1f, %+.1f)"
          % (min(xs), max(xs), min(ys), max(ys),
             (min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0,
             (min(xs) + max(xs)) / 2.0 - cx, (min(ys) + max(ys)) / 2.0 - cy))

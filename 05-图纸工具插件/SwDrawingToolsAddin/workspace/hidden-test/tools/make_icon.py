# -*- coding: utf-8 -*-
"""
Generate the SwDrawingToolsAddin icon set.
Design: blue rounded tile + folded engineering sheet + orange dimension arrows + alignment lines.
The two ideas encoded: dimension layout optimization and engineering drawing / DWG export.
Outputs all sizes consumed by the add-in plus BMP/ICO variants.
"""
import os
from PIL import Image, ImageDraw

ICONS_DIR = os.path.join(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "icons"
)

BLUE_TOP = (59, 130, 246)    # #3B82F6
BLUE_BOT = (29, 78, 216)     # #1D4ED8
BLUE_DARK = (30, 58, 138)    # #1E3A8A
PAPER = (255, 255, 255)
PAPER_FOLD = (219, 234, 254)
INK = (37, 99, 235)          # #2563EB
ORANGE = (245, 158, 11)      # #F59E0B
CENTER = (148, 163, 184)
ALIGN = (147, 197, 253)


def blend(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def make(size):
    ss = 4
    n = size * ss
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))

    # rounded gradient background
    mask = Image.new("L", (n, n), 0)
    md = ImageDraw.Draw(mask)
    radius = int(round(n * 26 / 128.0))
    pad = int(round(n * 5 / 128.0))
    md.rounded_rectangle([pad, pad, n - 1 - pad, n - 1 - pad], radius=radius, fill=255)
    grad = Image.new("RGBA", (n, n))
    gd = ImageDraw.Draw(grad)
    for y in range(n):
        c = blend(BLUE_TOP, BLUE_BOT, y / max(1, n - 1))
        gd.line([(0, y), (n, y)], fill=c + (255,))
    img.paste(grad, (0, 0), mask)

    d = ImageDraw.Draw(img)

    def p(v):
        return int(round(n * v / 128.0))

    def w(v):
        return max(1, int(round(n * v / 128.0)))

    # sheet with a folded top-right corner
    sheet = [(p(29), p(25)), (p(79), p(25)), (p(99), p(45)),
             (p(99), p(103)), (p(29), p(103))]
    d.polygon(sheet, fill=PAPER + (255,))
    d.polygon([(p(79), p(25)), (p(79), p(45)), (p(99), p(45))], fill=PAPER_FOLD + (255,))
    d.line(sheet + [sheet[0]], fill=BLUE_DARK + (255,), width=w(1.5), joint="curve")
    d.line([(p(79), p(25)), (p(79), p(45)), (p(99), p(45))], fill=BLUE_DARK + (255,), width=w(1.2))

    # drawing view outline + center line
    d.rectangle([p(43), p(60), p(85), p(90)], outline=INK + (255,), width=w(2))
    for x in range(p(38), p(91), w(7)):
        d.line([(x, p(75)), (min(x + w(4), p(90)), p(75))], fill=CENTER + (255,), width=w(1))

    # dimension line with arrow heads above the view
    y = p(48)
    x1, x2 = p(43), p(85)
    d.line([(x1, p(56)), (x1, p(44))], fill=ORANGE + (255,), width=w(1.3))
    d.line([(x2, p(56)), (x2, p(44))], fill=ORANGE + (255,), width=w(1.3))
    d.line([(x1, y), (x2, y)], fill=ORANGE + (255,), width=w(2))
    ah = w(5)
    d.polygon([(x1, y), (x1 + ah, y - ah * 0.6), (x1 + ah, y + ah * 0.6)], fill=ORANGE + (255,))
    d.polygon([(x2, y), (x2 - ah, y - ah * 0.6), (x2 - ah, y + ah * 0.6)], fill=ORANGE + (255,))

    # alignment lines: the "tidy layout" hint
    for i, xb in enumerate((60, 70, 85)):
        d.line([(p(43), p(96 + i * 3)), (p(xb), p(96 + i * 3))], fill=ALIGN + (255,), width=w(1.6))

    return img.resize((size, size), Image.LANCZOS)


def to_bmp(img, size):
    bg = Image.new("RGB", size, (255, 255, 255))
    im = img.convert("RGBA")
    if im.size != size:
        im = im.resize(size, Image.LANCZOS)
    bg.paste(im, mask=im.split()[3])
    return bg


def main():
    os.makedirs(ICONS_DIR, exist_ok=True)
    sizes = [16, 20, 32, 40, 48, 64, 96, 128]
    cache = {}
    for s in sizes:
        im = make(s)
        cache[s] = im
        im.save(os.path.join(ICONS_DIR, "plugin_%d.png" % s))
    cache[48].save(os.path.join(ICONS_DIR, "plugin.png"))

    # multi-resolution ICO
    ico_sizes = [16, 20, 32, 48, 64, 128]
    cache[128].save(
        os.path.join(ICONS_DIR, "plugin.ico"),
        format="ICO",
        sizes=[(s, s) for s in ico_sizes],
    )

    # BMP variants used by menus / taskpane tab
    to_bmp(cache[32], (32, 32)).save(os.path.join(ICONS_DIR, "plugin.bmp"))
    to_bmp(cache[16], (16, 16)).save(os.path.join(ICONS_DIR, "plugin_menu.bmp"))
    to_bmp(cache[16], (16, 18)).save(os.path.join(ICONS_DIR, "plugin_tab.bmp"))

    print("Icon set written to", ICONS_DIR)
    for s in sizes:
        print("  plugin_%d.png  %dx%d" % (s, s, s))


if __name__ == "__main__":
    main()

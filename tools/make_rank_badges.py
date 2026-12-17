#!/usr/bin/env python3
"""Draws the veterancy badges (mods/rapx/bits/hd/ui/rank.png): 4 frames of 48x48,
gunmetal plate + gold chevrons for veteran 1-3, crimson plate + gold star for elite."""
import math
from PIL import Image, ImageDraw, ImageFilter, PngImagePlugin

SS = 8          # supersample
F = 48          # frame size
OUT = "mods/rapx/bits/hd/ui/rank.png"

def gold_gradient(size, top=(255, 236, 150), mid=(232, 176, 52), bot=(150, 96, 18)):
    g = Image.new("RGBA", size)
    w, h = size
    px = g.load()
    for y in range(h):
        t = y / (h - 1)
        a, b, u = (top, mid, t / 0.5) if t < 0.5 else (mid, bot, (t - 0.5) / 0.5)
        c = tuple(int(a[i] + (b[i] - a[i]) * u) for i in range(3)) + (255,)
        for x in range(w):
            px[x, y] = c
    return g

def plate(d, s, fill_top, fill_bot, border):
    # shield: flat top, angled lower sides, point at bottom
    m = 3 * s
    w = h = F * s
    poly = [(m, m), (w - m, m), (w - m, h * 0.62), (w / 2, h - m), (m, h * 0.62)]
    return poly

def frame(kind):
    s = SS
    W = F * s
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    elite = kind == "elite"
    poly = plate(None, s, None, None, None)

    # drop shadow
    sh = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ImageDraw.Draw(sh).polygon([(x + 2 * s, y + 2 * s) for x, y in poly], fill=(0, 0, 0, 170))
    sh = sh.filter(ImageFilter.GaussianBlur(2 * s))
    img.alpha_composite(sh)

    # gold rim
    mask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(mask).polygon(poly, fill=255)
    img.paste(gold_gradient((W, W)), (0, 0), mask)

    # inner plate
    cx = W / 2
    inset = 3.2 * s
    inner = [(poly[0][0] + inset, poly[0][1] + inset), (poly[1][0] - inset, poly[1][1] + inset),
             (poly[2][0] - inset, poly[2][1] - inset * 0.3), (cx, poly[3][1] - inset * 1.45),
             (poly[4][0] + inset, poly[4][1] - inset * 0.3)]
    imask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(imask).polygon(inner, fill=255)
    if elite:
        fill = gold_gradient((W, W), (196, 40, 40), (140, 18, 22), (70, 6, 10))
    else:
        fill = gold_gradient((W, W), (78, 88, 84), (44, 50, 50), (22, 26, 28))
    img.paste(fill, (0, 0), imask)

    # emblem
    emask = Image.new("L", (W, W), 0)
    ed = ImageDraw.Draw(emask)
    if elite:
        r1, r2 = 13 * s, 5.4 * s
        cy = 21 * s
        pts = []
        for i in range(10):
            r = r1 if i % 2 == 0 else r2
            a = -math.pi / 2 + i * math.pi / 5
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
        ed.polygon(pts, fill=255)
    else:
        n = {"v1": 1, "v2": 2, "v3": 3}[kind]
        half = 14 * s     # chevron half-width
        rise = 8 * s      # chevron height
        thick = 5.6 * s
        gap = 8.2 * s
        total = rise + thick + (n - 1) * gap
        top = 21.5 * s - total / 2
        for i in range(n):
            y = top + i * gap
            ed.polygon([(cx - half, y + rise), (cx, y), (cx + half, y + rise),
                        (cx + half, y + rise + thick), (cx, y + thick), (cx - half, y + rise + thick)], fill=255)

    # emblem dark outline then gold fill
    outline = emask.filter(ImageFilter.MaxFilter(3 * s + 1))
    img.paste((12, 10, 6, 255), (0, 0), Image.composite(outline, Image.new("L", (W, W), 0), imask))
    img.paste(gold_gradient((W, W), (255, 244, 180), (240, 188, 60), (176, 112, 22)), (0, 0), emask)

    # glossy highlight on upper half of plate
    gl = Image.new("RGBA", (W, W), (255, 255, 255, 0))
    gmask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(gmask).rectangle([0, 0, W, int(W * 0.36)], fill=38)
    gl.putalpha(Image.composite(gmask, Image.new("L", (W, W), 0), mask))
    img.alpha_composite(gl)

    return img.resize((F, F), Image.LANCZOS)

sheet = Image.new("RGBA", (F * 4, F), (0, 0, 0, 0))
for i, k in enumerate(["v1", "v2", "v3", "elite"]):
    sheet.paste(frame(k), (i * F, 0))
# OpenRA splits the strip into frames from these text chunks
meta = PngImagePlugin.PngInfo()
for i in range(4):
    meta.add_text(f"Frame[{i}]", f"{i * F},0,{F},{F};0,0")
sheet.save(OUT, pnginfo=meta)
print("wrote", OUT)

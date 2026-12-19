#!/usr/bin/env python3
"""
Formation spacing for one unit from its HD facing sheet (PxGroupFormation ForwardSpacing / SideSpacing).

In a formation every unit faces the formation heading (one of 8), so neighbours show the same sprite frame. For each
heading this finds the smallest step along the heading (forward) and across it (side), in world units, at which two
copies of that frame no longer touch on screen, keeping GAP screen pixels between them. It then checks the other
neighbours the shapes use (wedge: half a side step + one forward; box: one of each) and widens both steps until none
touch. Long units (the Zeppelin) get short side steps and long forward steps, so a formation stays tight without
hulls crossing.

Run: python3 artsrc/formations/measure_spacing.py mods/rapx/bits/hd/units/zeppelin.png --cols 8 --scale 0.3333
Prints the two YAML lines for the actor's PxGroupFormation.
"""

import argparse
import math

import numpy as np
from PIL import Image

# Engine projection (rapx-isometric mod.yaml MapGrid: TileSize 60,30 on a RectangularIsometric grid, 1448 world
# units per tile; --grid rect for RedAlertProjectX)
PX_PER_WORLD = (60 / 1448, 30 / 1448)
GAP = 12  # screen pixels between neighbours at zoom 1

# Heading index 0 = north, clockwise; facings go counter-clockwise from north, so heading h shows frame (32 - 4h) % 32
DIRS = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)]


def frame_mask(alpha, index, cols, fw, fh, scale):
    r, c = divmod(index, cols)
    f = Image.fromarray(alpha[r * fh:(r + 1) * fh, c * fw:(c + 1) * fw])
    f = f.resize((max(1, round(fw * scale)), max(1, round(fh * scale))), Image.BILINEAR)
    return np.array(f) > 40


def touches(mask, dx, dy, gap):
    """Does mask shifted by (dx, dy) screen pixels come within gap pixels of itself?"""
    h, w = mask.shape
    dx, dy = int(round(dx)), int(round(dy))
    if abs(dx) >= w + gap or abs(dy) >= h + gap:
        return False

    ys, xs = np.nonzero(mask)
    pad = gap + 1
    grow = np.zeros((h + 2 * pad, w + 2 * pad), bool)
    for oy in range(-gap, gap + 1):
        for ox in range(-gap, gap + 1):
            if ox * ox + oy * oy <= gap * gap:
                grow[ys + pad + oy, xs + pad + ox] = True

    tx, ty = xs + dx + pad, ys + dy + pad
    ok = (tx >= 0) & (ty >= 0) & (tx < grow.shape[1]) & (ty < grow.shape[0])
    return bool(grow[ty[ok], tx[ok]].any())


def screen(vec, k):
    """Screen offset of k world units along unit vector vec."""
    return vec[0] * k * PX_PER_WORLD[0], vec[1] * k * PX_PER_WORLD[1]


def min_step(mask, vec, gap):
    k = 128
    while touches(mask, *screen(vec, k), gap):
        k += 64
    return k


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("sheet")
    ap.add_argument("--cols", type=int, default=8)
    ap.add_argument("--facings", type=int, default=32)
    ap.add_argument("--scale", type=float, default=1.0)
    ap.add_argument("--gap", type=int, default=GAP)
    ap.add_argument("--grid", choices=("iso", "rect"), default="iso",
                    help="iso: rapx-isometric (TileSize 60,30); rect: RedAlertProjectX (TileSize 24,24, 1024 per tile)")
    args = ap.parse_args()
    global PX_PER_WORLD
    if args.grid == "rect":
        PX_PER_WORLD = (24 / 1024, 24 / 1024)

    alpha = np.array(Image.open(args.sheet).getchannel("A"))
    rows = args.facings // args.cols
    fw, fh = alpha.shape[1] // args.cols, alpha.shape[0] // rows

    forward, side = [], []
    for h, (x, y) in enumerate(DIRS):
        n = math.hypot(x, y)
        f = (x / n, y / n)
        r = (-f[1], f[0])
        mask = frame_mask(alpha, (args.facings - h * args.facings // 8) % args.facings, args.cols, fw, fh, args.scale)
        kf, kr = min_step(mask, f, args.gap), min_step(mask, r, args.gap)

        # The other neighbours the shapes use, in (forward, side) steps
        def bad(kf, kr):
            for a, b in ((1, 0.5), (1, -0.5), (1, 1), (1, -1)):
                v = (f[0] * a * kf + r[0] * b * kr, f[1] * a * kf + r[1] * b * kr)
                if touches(mask, v[0] * PX_PER_WORLD[0], v[1] * PX_PER_WORLD[1], args.gap):
                    return True
            return False

        while bad(kf, kr):
            kf, kr = kf * 21 // 20, kr * 21 // 20

        forward.append(kf)
        side.append(kr)
        print(f"heading {h}: forward {kf}, side {kr}")

    print("\t\tForwardSpacing: " + ", ".join(str(v) for v in forward))
    print("\t\tSideSpacing: " + ", ".join(str(v) for v in side))


if __name__ == "__main__":
    main()

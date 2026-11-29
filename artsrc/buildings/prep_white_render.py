#!/usr/bin/env python3
"""
Converts a Gemini building render on a plain white background (with red team paint) into the layout
build_all.py expects: solid magenta background, darker magenta cast shadow, pure green team colour.

  python3 artsrc/buildings/prep_white_render.py in.jpeg assets/styles/<nation>/<id>.png

- Background = off-white/blue-grey pixels flood-filled from the image border (the cool grey cast shadow is
  included, the warm concrete pad is not); its darkness becomes the shadow strength.
- Saturated red paint (roof stripes, doors, flag, star) is swapped to green so PlayerColorShift recolours it.
"""
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import binary_dilation, binary_opening, gaussian_filter, label

MAGENTA = np.array([250, 1, 251], np.float32) / 255


def main(src, dst):
    img = np.asarray(Image.open(src).convert("RGB"), np.float32) / 255
    r, g, b = img[..., 0], img[..., 1], img[..., 2]
    mx, mn = img.max(-1), img.min(-1)

    bg_colour = np.median(np.concatenate([img[:8].reshape(-1, 3), img[-8:].reshape(-1, 3)]), 0)
    bg_lum = bg_colour.mean()

    # Background-ish (judged white-balanced to the paper colour): low chroma and not warmer than the paper;
    # the cast shadow leans blue. Dark blue-grey concrete stays building (lum floor).
    wb = img / bg_colour
    wr, wbl = wb[..., 0], wb[..., 2]
    lum = img.mean(-1)
    paper = (lum > bg_lum - 0.06) & ((b - r) > -0.06)
    shadow = ((wbl - wr) > -0.02) & (lum > 0.6)
    candidate = ((wb.max(-1) - wb.min(-1)) < 0.16) & (paper | shadow)
    candidate = binary_opening(candidate, iterations=2)
    lab, _ = label(candidate)
    border = np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))
    background = np.isin(lab, border[border > 0])
    background |= binary_dilation(background, iterations=1) & candidate

    shade = np.clip(1 - img.mean(-1) / bg_lum, 0, 1)
    shade = gaussian_filter(shade, 1.5)
    out = img.copy()
    out[background] = (MAGENTA * (1 - np.clip(shade[background] * 2.2, 0, 0.75))[:, None])

    # Team paint: saturated red -> green (swap R and G, weighted by how "team red" a pixel is)
    hue_red = (r - np.maximum(g, b)) / (mx + 1e-3)
    team = np.clip((hue_red - 0.30) / 0.25, 0, 1) * np.clip((r - 0.18) / 0.12, 0, 1)
    team *= np.clip(1 - np.abs(g - b) / (r + 1e-3) / 0.35, 0, 1)  # skip orange rust (g >> b)
    team = gaussian_filter(team, 0.7) * ~background
    swapped = np.stack([g, r, b], -1)
    out = out * (1 - team[..., None]) + swapped * team[..., None]

    Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8)).save(dst)
    print(f"{dst}: background {background.mean():.0%}, team paint {(team > 0.5).mean():.1%}")


if __name__ == "__main__":
    main(*sys.argv[1:3])

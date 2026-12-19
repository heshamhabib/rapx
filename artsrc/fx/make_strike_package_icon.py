#!/usr/bin/env python3
"""
Support power icon for the strike package (IDEA-61): three jets in a V on a dashed route that runs to a target
reticle, as an amber glow on the shared HD icon frame (bits/hd/ui/icon-*.png).

  python3 artsrc/fx/make_strike_package_icon.py

The frame and grid come from the other power icons: their per-pixel minimum drops each icon's own (bright) glyph.
"""
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
UI = os.path.normpath(os.path.join(HERE, "..", "..", "mods", "rapx", "bits", "hd", "ui"))
OUT = os.path.join(UI, "icon-strikepackage.png")
GLOW = (255, 212, 140)
CORE = (255, 246, 222)


def jet(d, cx, cy, s):
	"""Top-down jet pointing up-right (the route's direction), s = size in pixels."""
	pts = [(0, -1.0), (0.13, -0.55), (0.16, -0.1), (0.75, 0.25), (0.75, 0.38), (0.16, 0.22), (0.12, 0.62),
		(0.36, 0.82), (0.36, 0.92), (0, 0.84), (-0.36, 0.92), (-0.36, 0.82), (-0.12, 0.62), (-0.16, 0.22),
		(-0.75, 0.38), (-0.75, 0.25), (-0.16, -0.1), (-0.13, -0.55)]
	a = np.radians(40)
	rot = [(x * np.cos(a) - y * np.sin(a), x * np.sin(a) + y * np.cos(a)) for x, y in pts]
	d.polygon([(cx + x * s, cy + y * s) for x, y in rot], fill=255)


def main():
	# The amber icons only (the coloured ones leave a tint behind)
	frames = [np.array(Image.open(os.path.join(UI, f"icon-{n}.png")).convert("RGBA"))
		for n in ("parabombs", "fatman", "paratroopers", "spyplane", "abomb", "rds37")]
	base = np.min(np.stack(frames), axis=0)
	h, w = base.shape[:2]

	# The middle still holds traces of the glyphs: rebuild it from clean pixels at the same phase of the 16 px grid
	yy, xx = np.mgrid[0:h, 0:w]
	clean = ((xx - w / 2) / (w * 0.36)) ** 2 + ((yy - h / 2) / (h * 0.36)) ** 2 > 1
	inner = (xx >= 8) & (xx < w - 8) & (yy >= 8) & (yy < h - 8)
	for py in range(16):
		for px in range(16):
			phase = (yy % 16 == py) & (xx % 16 == px) & inner
			if (phase & clean).any():
				base[phase & ~clean] = np.median(base[phase & clean], axis=0)

	glyph = Image.new("L", (w, h), 0)
	d = ImageDraw.Draw(glyph)
	# Dashed route from bottom-left to the target, top-right
	x0, y0, x1, y1 = 58, 150, 190, 52
	for t in np.arange(0, 0.78, 0.09):
		a, b = t, min(t + 0.05, 0.78)
		d.line([(x0 + (x1 - x0) * a, y0 + (y1 - y0) * a), (x0 + (x1 - x0) * b, y0 + (y1 - y0) * b)], fill=150, width=5)
	# Target reticle
	d.ellipse([x1 - 20, y1 - 20, x1 + 20, y1 + 20], outline=255, width=5)
	for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
		d.line([(x1 + dx * 12, y1 + dy * 12), (x1 + dx * 30, y1 + dy * 30)], fill=255, width=5)
	# Three jets in a V along the route
	jet(d, 124, 102, 28)
	jet(d, 82, 106, 21)
	jet(d, 124, 146, 21)

	g = np.asarray(glyph, np.float32) / 255
	halo = np.asarray(glyph.filter(ImageFilter.GaussianBlur(9)), np.float32) / 255
	out = base[..., :3].astype(np.float32)
	glow = np.array(GLOW, np.float32)
	core = np.array(CORE, np.float32)
	out = out * (1 - np.clip(halo * 2.4, 0, 0.9)[..., None]) + glow * np.clip(halo * 2.4, 0, 0.9)[..., None]
	out = out * (1 - g[..., None]) + (glow * 0.4 + core * 0.6) * g[..., None]
	img = np.dstack([np.clip(out, 0, 255).astype(np.uint8), base[..., 3]])
	Image.fromarray(img).save(OUT, optimize=True)
	print("wrote", os.path.relpath(OUT, os.getcwd()))


if __name__ == "__main__":
	main()

#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RAPX.Graphics
{
	/// <summary>
	/// An area drawn as a tactical hologram lying on the ground, in the HUD's gold-and-bracket style. The middle stays
	/// clear so the ground shows through: only a faint dot at every hex centre hints at the grid. The hexagon cells
	/// appear in a band along the edge, fading in towards it over a soft glow; the exact radius is a radar-scope double
	/// ring (a bold glowing outer ring, a dashed inner ring, tick marks between them, chevrons at the four points) with
	/// highlights running round it. A thin scan ring rolls outwards and lights the cells it crosses, and the odd edge
	/// cell twinkles. Drawn in view space during the annotation pass (alpha blending only). Lite = quieter version for
	/// showing several areas at once (no scan, twinkle or running highlights). The hex pattern is squashed vertically by
	/// <c>tilt</c> (sin of the camera elevation) so the cells lie on the ground as the HD art camera sees it; the ring
	/// stays a true circle because that is the real radius in cells.
	/// </summary>
	public class PxHexGridRenderable : IRenderable, IFinalizedRenderable
	{
		const int RimSegments = 120;
		const float Band = 2.6f;          // hex rings along the edge that show as cells
		static readonly Color Shadow = Color.FromArgb(110, 0, 0, 0);

		// Axial hex neighbours in edge order: edge e joins corners e and e + 1 and faces neighbour e.
		static readonly int2[] Neighbours = { new(1, 0), new(0, 1), new(-1, 1), new(-1, 0), new(0, -1), new(1, -1) };

		readonly WDist radius;
		readonly WDist hexSize;
		readonly Color color;
		readonly float opacity;
		readonly bool lite;
		readonly float tilt;
		readonly float cellOpacity;
		readonly float rimWidth;
		readonly float scanPeriod;
		readonly bool scanInward;
		readonly float hotMix;

		// cellOpacity multiplies the cells, dots and glow only (lower = more see-through grid);
		// rimWidth thickens the ring at the exact radius (bold outline); scanPeriod is seconds per sweep, and an inward
		// scan closes in on the centre instead of rolling out (strike zones); hotMix is how much white the bright lines get.
		public PxHexGridRenderable(WPos centerPosition, WDist radius, WDist hexSize, Color color, float opacity, bool lite, float tilt = 1f,
			float cellOpacity = 1f, float rimWidth = 1f, float scanPeriod = 3.2f, bool scanInward = false, float hotMix = 0.55f)
		{
			this.hotMix = hotMix;
			this.scanPeriod = scanPeriod;
			this.scanInward = scanInward;
			Pos = centerPosition;
			this.radius = radius;
			this.hexSize = hexSize;
			this.color = color;
			this.opacity = opacity;
			this.lite = lite;
			this.tilt = tilt;
			this.cellOpacity = cellOpacity;
			this.rimWidth = rimWidth;
		}

		public WPos Pos { get; }
		public int ZOffset => 0;
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset) { return this; }
		public IRenderable OffsetBy(in WVec vec) { return new PxHexGridRenderable(Pos + vec, radius, hexSize, color, opacity, lite, tilt, cellOpacity, rimWidth, scanPeriod, scanInward, hotMix); }
		public IRenderable AsDecoration() { return this; }
		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }
		public void RenderDebugGeometry(WorldRenderer wr) { }
		public Rectangle ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }

		public void Render(WorldRenderer wr)
		{
			// Isometric maps already draw the ground at half height, so the camera tilt would squash the hexes twice
			var tilt = wr.World.Map.Grid.Type == MapGridType.RectangularIsometric ? 1f : this.tilt;

			// Linear world -> view mapping (see PxRangeDomeRenderable): per-vertex int projection would jitter.
			var scale = wr.Viewport.Zoom / Game.Settings.Graphics.UIScale;
			var o = wr.Viewport.WorldToViewPx(wr.ScreenPosition(Pos));
			var centre = new float2(o.X, o.Y);
			var ux = scale * wr.ScreenVectorComponents(new WVec(1024, 0, 0)) / 1024f;
			var uy = scale * wr.ScreenVectorComponents(new WVec(0, 1024, 0)) / 1024f;
			if (ux.X * radius.Length < 4)
				return;

			float3 Ground(float x, float y) => new(centre.X + x * ux.X + y * uy.X, centre.Y + x * ux.Y + y * uy.Y, 0);

			var time = Game.RunTime / 1000f;
			var cr = Game.Renderer.RgbaColorRenderer;
			var hot = Lerp(color, Color.White, hotMix);
			var outline = Lerp(color, Color.Black, 0.7f);
			var a = opacity;
			var ca = a * cellOpacity;
			var r = (float)radius.Length;
			var s = (float)hexSize.Length;
			var band = MathF.Min(Band * s * 1.5f, r * 0.45f);   // width of the cell band, world units
			var inner = r - band;

			// Flat-topped hexes in axial coordinates; keep the ones whose centre lies inside the radius
			// (minus a little so no hex pokes far past the ring).
			var reach = (int)MathF.Ceiling(r / (MathF.Min(1.5f, tilt) * s)) + 2;
			var limit = r - 0.35f * s;
			var cells = new HashSet<int2>();
			for (var q = -reach; q <= reach; q++)
				for (var rr = -reach; rr <= reach; rr++)
					if (Length(HexCentre(q, rr, s, tilt)) <= limit)
						cells.Add(new int2(q, rr));

			var scan = Frac(time / scanPeriod);
			var scanRadius = (scanInward ? 1 - 0.88f * scan : 0.12f + 0.88f * scan) * r;
			var scanFade = MathF.Sin(MathF.PI * scan);

			// Soft glow just inside the ring, fading to nothing at the band's inner edge
			var glowIn = r - band * 1.15f;
			for (var i = 0; i < RimSegments; i++)
			{
				float t0 = MathF.PI * 2 * i / RimSegments, t1 = MathF.PI * 2 * (i + 1) / RimSegments;
				var p0 = Ground(r * MathF.Cos(t0), r * MathF.Sin(t0));
				var p1 = Ground(r * MathF.Cos(t1), r * MathF.Sin(t1));
				var q0 = Ground(glowIn * MathF.Cos(t0), glowIn * MathF.Sin(t0));
				var q1 = Ground(glowIn * MathF.Cos(t1), glowIn * MathF.Sin(t1));
				var edge = WithAlpha(color, 30 * ca);
				var clear = WithAlpha(color, 0);
				cr.FillRect(p0, p1, q1, q0, edge, edge, clear, clear);
			}

			var corners = new float3[6];
			foreach (var cell in cells)
			{
				var c = HexCentre(cell.X, cell.Y, s, tilt);
				var dist = Length(c);

				// The clear middle: a faint dot at the hex centre, none near the building, fading up towards the band
				if (dist < inner)
				{
					var k = Math.Clamp((dist / r - 0.18f) / 0.5f, 0, 1);
					if (k <= 0)
						continue;

					var front = lite ? 0 : MathF.Max(0, 1 - MathF.Abs(dist - scanRadius) / (1.4f * s)) * scanFade;
					var dot = Ground(c.X, c.Y);
					var dr = 1.7f + 1.1f * front;
					var dc = WithAlpha(Lerp(color, Color.White, 0.3f + 0.5f * front), (34 + 76 * k + 140 * front) * ca);
					cr.FillRect(new float3(dot.X - dr, dot.Y, 0), new float3(dot.X, dot.Y - dr * 0.6f, 0),
						new float3(dot.X + dr, dot.Y, 0), new float3(dot.X, dot.Y + dr * 0.6f, 0), dc, dc, dc, dc);
					continue;
				}

				// The band: cells fade in towards the ring
				var e = Math.Clamp((dist - inner) / band, 0, 1);
				for (var i = 0; i < 6; i++)
				{
					var angle = MathF.PI / 3 * i;
					corners[i] = Ground(c.X + 0.9f * s * MathF.Cos(angle), c.Y + 0.9f * s * tilt * MathF.Sin(angle));
				}

				var lit = 0f;
				if (!lite)
				{
					lit = MathF.Max(0, 1 - MathF.Abs(dist - scanRadius) / (1.2f * s)) * scanFade;
					var seed = Hash(cell.X, cell.Y);
					var twinkle = MathF.Sin(time * (0.7f + seed * 0.6f) + seed * 40);
					if (seed > 0.75f && twinkle > 0.94f)
						lit = MathF.Max(lit, (twinkle - 0.94f) / 0.06f);
				}

				if (lit > 0.02f)
				{
					var fc = WithAlpha(color, 46 * lit * ca);
					cr.FillRect(corners[0], corners[1], corners[2], corners[3], fc, fc, fc, fc);
					cr.FillRect(corners[3], corners[4], corners[5], corners[0], fc, fc, fc, fc);
				}

				var edgeAlpha = (25 + 150 * e * e + 80 * lit) * ca;
				for (var k = 0; k < 6; k++)
				{
					if (cells.Contains(cell + Neighbours[k]) || dist > limit - s)
					{
						cr.DrawLine(corners[k], corners[(k + 1) % 6], 2.4f, WithAlpha(outline, edgeAlpha * 0.4f));
						cr.DrawLine(corners[k], corners[(k + 1) % 6], 1f, WithAlpha(hot, edgeAlpha));
					}
				}
			}

			// The scan ring itself: a thin bright line rolling outwards through the clear middle
			if (!lite && scanFade > 0.05f)
				DrawRing(cr, Ground, scanRadius, 1.2f, WithAlpha(hot, 70 * scanFade * ca), 0);

			// Radar-scope rim: bold outer ring, dashed inner ring, ticks between, chevrons at the four points
			var ringIn = r - 0.55f * s;
			DrawRing(cr, Ground, r, 7f * rimWidth, WithAlpha(color, 30 * a * MathF.Min(2, rimWidth)), 0);
			DrawRing(cr, Ground, r, 3f * rimWidth, WithAlpha(Shadow, Shadow.A * a), 0);
			DrawRing(cr, Ground, r, 1.5f * rimWidth, WithAlpha(hot, 220 * a), 0);
			DrawRing(cr, Ground, ringIn, 1.1f, WithAlpha(hot, 120 * a), 3);

			const int Ticks = 72;
			for (var i = 0; i < Ticks; i++)
			{
				var t = MathF.PI * 2 * i / Ticks;
				var major = i % 9 == 0;
				var t0 = major ? r - 1.1f * s : ringIn;
				var from = Ground(t0 * MathF.Cos(t), t0 * MathF.Sin(t));
				var to = Ground(r * MathF.Cos(t), r * MathF.Sin(t));
				cr.DrawLine(from, to, major ? 2f : 1f, WithAlpha(hot, (major ? 200 : 90) * a));
			}

			// Ground x runs down-right on isometric maps, right on square ones
			var turn = wr.World.Map.Grid.Type == MapGridType.RectangularIsometric ? MathF.PI / 4 : 0;
			for (var k = 0; k < 4; k++)
			{
				// A chevron on the ring pointing outwards, at the screen's top, right, bottom and left
				var t = turn + k * MathF.PI / 2;
				var w = 0.05f;
				var tip = Ground((r + 0.9f * s) * MathF.Cos(t), (r + 0.9f * s) * MathF.Sin(t));
				var l = Ground((r + 0.2f * s) * MathF.Cos(t - w), (r + 0.2f * s) * MathF.Sin(t - w));
				var rt = Ground((r + 0.2f * s) * MathF.Cos(t + w), (r + 0.2f * s) * MathF.Sin(t + w));
				cr.DrawLine(l, tip, 4f, WithAlpha(Shadow, Shadow.A * a));
				cr.DrawLine(tip, rt, 4f, WithAlpha(Shadow, Shadow.A * a));
				cr.DrawLine(l, tip, 2f, WithAlpha(hot, 235 * a));
				cr.DrawLine(tip, rt, 2f, WithAlpha(hot, 235 * a));
			}

			if (lite)
				return;

			for (var k = 0; k < 3; k++)
			{
				var t = -time * 0.4f + k * MathF.PI * 2 / 3;
				const int Arc = 12;
				for (var i = 0; i < Arc; i++)
				{
					var f = MathF.Sin(MathF.PI * (i + 0.5f) / Arc);
					var t0 = t + i * 0.035f;
					var t1 = t0 + 0.035f;
					cr.DrawLine(Ground(r * MathF.Cos(t0), r * MathF.Sin(t0)), Ground(r * MathF.Cos(t1), r * MathF.Sin(t1)),
						2.4f * rimWidth, WithAlpha(Color.White, 230 * a * f));
				}
			}
		}

		// A ring at radius rr on the ground; dash > 0 draws it as dashes of that many segments with equal gaps
		static void DrawRing(RgbaColorRenderer cr, Func<float, float, float3> ground, float rr, float width, Color c, int dash)
		{
			var pts = new float3[RimSegments];
			for (var i = 0; i < RimSegments; i++)
			{
				var t = MathF.PI * 2 * i / RimSegments;
				pts[i] = ground(rr * MathF.Cos(t), rr * MathF.Sin(t));
			}

			if (dash <= 0)
			{
				cr.DrawPolygon(pts, width, c);
				return;
			}

			for (var i = 0; i < RimSegments; i++)
				if (i / dash % 2 == 0)
					cr.DrawLine(pts[i], pts[(i + 1) % RimSegments], width, c);
		}

		static float2 HexCentre(int q, int r, float size, float tilt)
		{
			return new float2(size * 1.5f * q, tilt * size * MathF.Sqrt(3) * (r + q / 2f));
		}

		static float Hash(int x, int y)
		{
			var h = (uint)(x * 374761393 + y * 668265263);
			h = (h ^ (h >> 13)) * 1274126177;
			return (h ^ (h >> 16)) / (float)uint.MaxValue;
		}

		static float Length(in float2 v) { return MathF.Sqrt(v.X * v.X + v.Y * v.Y); }
		static float Frac(float v) { return v - MathF.Floor(v); }
		static Color WithAlpha(Color c, float alpha) { return Color.FromArgb((int)Math.Clamp(alpha, 0, 255), c.R, c.G, c.B); }

		static Color Lerp(Color a, Color b, float t)
		{
			return Color.FromArgb(a.A, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
		}
	}
}

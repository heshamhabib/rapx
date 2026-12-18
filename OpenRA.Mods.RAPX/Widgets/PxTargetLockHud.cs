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
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// Drawing kit of the crimson fire-control HUD (enemy locate lock, strike planning, incoming strikes): screen-space
	/// lines and arcs with a dark under-stroke so they read on bright ground, rings laid flat on the ground (ellipses
	/// on the isometric maps), corner brackets and spaced titles.
	/// </summary>
	public static class PxTargetLockHud
	{
		public static readonly Color Lock = Color.FromArgb(255, 36, 72);
		public static readonly Color LockShade = Color.FromArgb(150, 0, 0, 0);

		// Damaged but standing, and our own side caught in a blast
		public static readonly Color Hit = Color.FromArgb(255, 150, 60);
		public static readonly Color Friendly = Color.FromArgb(120, 200, 255);

		public static float Ease(float k) => 1 - (1 - k) * (1 - k) * (1 - k);

		public static float3 P(float2 p) => new(p.X, p.Y, 0);

		public static float2 ToScreen(WorldRenderer wr, WPos pos)
		{
			var p = wr.Viewport.WorldToViewPx(wr.ScreenPxPosition(pos));
			return new float2(p.X, p.Y);
		}

		// A line with a dark under-stroke so it reads on bright ground
		public static void Line(float2 a, float2 b, float width, Color color)
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			cr.DrawLine(P(a + new float2(1, 1)), P(b + new float2(1, 1)), width + 1, Color.FromArgb(color.A * 3 / 5, 0, 0, 0));
			cr.DrawLine(P(a), P(b), width, color);
		}

		public static void Arc(float2 c, float radius, float from, float to, float width, Color color)
		{
			var steps = Math.Max(2, (int)((to - from) * radius / 6));
			var points = new float2[steps + 1];
			for (var i = 0; i <= steps; i++)
			{
				var t = from + (to - from) * i / steps;
				points[i] = new float2(c.X + (float)Math.Cos(t) * radius, c.Y + (float)Math.Sin(t) * radius);
			}

			Polyline(points, width, color);
		}

		/// <summary>An arc of a circle lying on the ground around a world position (an ellipse on isometric maps).</summary>
		public static void GroundArc(WorldRenderer wr, WPos c, int radius, float from, float to, float width, Color color)
		{
			var steps = Math.Max(4, (int)((to - from) * 24));
			var points = new float2[steps + 1];
			for (var i = 0; i <= steps; i++)
			{
				var t = from + (to - from) * i / steps;
				points[i] = ToScreen(wr, c + new WVec((int)(Math.Cos(t) * radius), (int)(Math.Sin(t) * radius), 0));
			}

			Polyline(points, width, color);
		}

		/// <summary>Dark fill of a ground circle, as a triangle fan.</summary>
		public static void FillGroundDisc(WorldRenderer wr, WPos c, int radius, Color color)
		{
			if (color.A == 0)
				return;

			var cr = Game.Renderer.RgbaColorRenderer;
			var centre = P(ToScreen(wr, c));
			const int Segments = 48;
			var prev = P(ToScreen(wr, c + new WVec(radius, 0, 0)));
			for (var i = 1; i <= Segments; i++)
			{
				var t = i * 2 * Math.PI / Segments;
				var next = P(ToScreen(wr, c + new WVec((int)(Math.Cos(t) * radius), (int)(Math.Sin(t) * radius), 0)));
				cr.FillRect(centre, prev, next, centre, color);
				prev = next;
			}
		}

		static void Polyline(float2[] points, float width, Color color)
		{
			var shade = new float3[points.Length];
			var line = new float3[points.Length];
			for (var i = 0; i < points.Length; i++)
			{
				line[i] = P(points[i]);
				shade[i] = P(points[i] + new float2(1, 1));
			}

			var cr = Game.Renderer.RgbaColorRenderer;
			cr.DrawLine(shade, width + 1, Color.FromArgb(color.A * 3 / 5, 0, 0, 0), true);
			cr.DrawLine(line, width, color, true);
		}

		public static void FillEllipseFan(float2 c, float rx, float ry, float from, float to, Color color, int segments)
		{
			if (color.A == 0)
				return;

			var cr = Game.Renderer.RgbaColorRenderer;
			var centre = P(c);
			for (var i = 0; i < segments; i++)
			{
				var a0 = from + (to - from) * i / segments;
				var a1 = from + (to - from) * (i + 1) / segments;
				var p0 = new float3(c.X + (float)Math.Cos(a0) * rx, c.Y + (float)Math.Sin(a0) * ry, 0);
				var p1 = new float3(c.X + (float)Math.Cos(a1) * rx, c.Y + (float)Math.Sin(a1) * ry, 0);
				cr.FillRect(centre, p0, p1, centre, color);
			}
		}

		public static void DrawBrackets(Rectangle r, Color color)
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			var arm = Math.Max(8, Math.Min(r.Width, r.Height) / 4);
			var shadow = Color.FromArgb(160 * color.A / 255, 0, 0, 0);
			foreach (var (c, w) in new[] { (shadow, 4f), (color, 2f) })
			{
				cr.DrawLine(new float3(r.Left, r.Top + arm, 0), new float3(r.Left, r.Top, 0), w, c);
				cr.DrawLine(new float3(r.Left, r.Top, 0), new float3(r.Left + arm, r.Top, 0), w, c);
				cr.DrawLine(new float3(r.Right - arm, r.Top, 0), new float3(r.Right, r.Top, 0), w, c);
				cr.DrawLine(new float3(r.Right, r.Top, 0), new float3(r.Right, r.Top + arm, 0), w, c);
				cr.DrawLine(new float3(r.Left, r.Bottom - arm, 0), new float3(r.Left, r.Bottom, 0), w, c);
				cr.DrawLine(new float3(r.Left, r.Bottom, 0), new float3(r.Left + arm, r.Bottom, 0), w, c);
				cr.DrawLine(new float3(r.Right - arm, r.Bottom, 0), new float3(r.Right, r.Bottom, 0), w, c);
				cr.DrawLine(new float3(r.Right, r.Bottom, 0), new float3(r.Right, r.Bottom - arm, 0), w, c);
			}
		}

		/// <summary>Screen box of an actor for its brackets: its decoration bounds, or a small square at its centre.</summary>
		public static Rectangle ScreenBox(WorldRenderer wr, Actor a, WPos fallback)
		{
			var bounds = a != null && !a.IsDead ? a.TraitOrDefault<Interactable>()?.DecorationBounds(a, wr) ?? Rectangle.Empty
				: Rectangle.Empty;

			if (bounds.IsEmpty)
			{
				var p = wr.ScreenPxPosition(fallback);
				bounds = new Rectangle(p.X - 16, p.Y - 16, 32, 32);
			}

			var tl = wr.Viewport.WorldToViewPx(bounds.TopLeft);
			var br = wr.Viewport.WorldToViewPx(bounds.BottomRight);
			return Rectangle.FromLTRB(tl.X, tl.Y, br.X, br.Y);
		}

		/// <summary>A spaced stencil title centred on x, typed out over time when <paramref name="chars"/> is short of the text.</summary>
		public static void DrawTitle(SpriteFont font, string text, float cx, float y, int spacing, Color color, int chars = int.MaxValue)
		{
			var tw = PxWarChrome.SpacedWidth(font, text, spacing);
			var typed = text[..Math.Clamp(chars, 0, text.Length)];
			PxWarChrome.DrawSpaced(font, typed, cx - tw / 2f + 1, y + 1, spacing, LockShade);
			PxWarChrome.DrawSpaced(font, typed, cx - tw / 2f, y, spacing, color);
		}

		public static void DrawCentred(SpriteFont font, string text, float cx, float y, Color color)
		{
			var size = font.Measure(text);
			font.DrawTextWithShadow(text, new float2(cx - size.X / 2f, y), color, Color.Black, 1);
		}
	}

	/// <summary>Annotation renderable that hands drawing to a callback, in UI pixels (after the world and the shroud).</summary>
	public sealed class PxHudRenderable : IRenderable, IFinalizedRenderable
	{
		readonly Action<WorldRenderer> draw;

		public PxHudRenderable(WPos pos, Action<WorldRenderer> draw)
		{
			Pos = pos;
			this.draw = draw;
		}

		public WPos Pos { get; }
		public int ZOffset => 0;
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset) { return this; }
		public IRenderable OffsetBy(in WVec vec) { return new PxHudRenderable(Pos + vec, draw); }
		public IRenderable AsDecoration() { return this; }
		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }
		public void Render(WorldRenderer wr) { draw(wr); }
		public void RenderDebugGeometry(WorldRenderer wr) { }
		public Rectangle ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }

		public static IEnumerable<IRenderable> One(WPos pos, Action<WorldRenderer> draw) { yield return new PxHudRenderable(pos, draw); }
	}
}

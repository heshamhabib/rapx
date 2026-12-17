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
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;

namespace OpenRA.Mods.RAPX.Graphics
{
	/// <summary>Developer counters (RAPX_PERFLOG): quads and on-screen pixels the effect layers draw, summed between two
	/// PxPerfLog samples. Pixels are the quads' full rectangles in screen pixels (what the GPU blends, transparent corners
	/// included), so pixels / screen size is the effects' overdraw.</summary>
	public static class PxFxStats
	{
		public static readonly bool Enabled = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RAPX_PERFLOG"));

		static readonly Dictionary<string, (long Quads, double Pixels)> Totals = new();

		/// <summary>A layer is switched off for an A/B measurement (RAPX_PERF_ABLATE names: PxTrails,
		/// PxFx, PxVideoFx).</summary>
		public static bool Skip(string layer) => WorldRenderer.DevSkip.Count > 0 && WorldRenderer.DevSkip.Contains(layer);

		public static void Add(string layer, int quads, double worldPixels)
		{
			if (!Enabled)
				return;

			Totals.TryGetValue(layer, out var t);
			Totals[layer] = (t.Quads + quads, t.Pixels + worldPixels);
		}

		/// <summary>Per-frame averages since the last call, as "layer=quads/overdraw" (overdraw in screens), then reset.</summary>
		public static string Report(int frames, WorldRenderer wr)
		{
			if (frames <= 0 || Totals.Count == 0)
				return "";

			// World pixels to screen pixels: the viewport shows Viewport size world px on the window
			var view = wr.Viewport.BottomRight - wr.Viewport.TopLeft;
			var screenArea = Math.Max(1.0, (double)view.X * view.Y);
			var s = string.Join(",", Totals.OrderBy(kv => kv.Key).Select(kv =>
				$"{kv.Key}={kv.Value.Quads / frames}/{(kv.Value.Pixels / frames / screenArea).ToString("0.00", CultureInfo.InvariantCulture)}"));
			Totals.Clear();
			return s;
		}
	}

	/// <summary>
	/// Overdraw governor for see-through smoke. A salvo landing at once puts thousands of large, soft, half-transparent
	/// puffs on screen; each one is cheap to simulate, but the GPU blends every pixel of every quad, so a wall of smoke
	/// ten layers deep costs ten full-screen passes (fill rate), however few particles the count governor lets in. This
	/// governs what actually costs: the blended area. Each frame the big alpha-blended quads report their area
	/// (Demand, in screens); when last frame's demand was over Budget, only a stable share Keep of them is drawn, each
	/// with its opacity raised to what Keep layers would have added up to (1 - (1 - a)^(1/Keep)), so a dense cloud stays
	/// as dense where puffs overlap and the overdraw falls to about Budget. Which puffs stay is a fixed hash of each one,
	/// so they never flicker, and puffs only grow see-through at a cloud's thin edges. Additive light, small quads and the
	/// cinematic one-shot sprites are never thinned. RAPX_FILL_BUDGET=screens sets the budget (0 = off).
	/// </summary>
	public static class PxFillGovernor
	{
		/// <summary>Blended screens of governed smoke allowed per frame. On the Neon District salvo benchmark
		/// (rapx-isometric tools/test-rocket-perf-iso.sh, M5 Air) 25-30 screens of smoke overdraw dropped the game to 25 fps, and 11 screens
		/// still sat on the 30 fps vsync step at the zoomed-out view, where the map's own passes already cost most of a
		/// frame; 5 leaves that headroom.</summary>
		public static readonly float Budget = float.TryParse(Environment.GetEnvironmentVariable("RAPX_FILL_BUDGET"),
			NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : 5f;

		/// <summary>Quads smaller than this share of the screen are cheap and always drawn.</summary>
		const float MinShare = 0.0003f;

		static int frame = -1;
		static double demand, lastDemand;
		static float keep = 1;
		static double viewArea = 1;

		/// <summary>Share of the governed quads drawn this frame (1 = all).</summary>
		public static float Keep => keep;

		/// <summary>Last frame's governed area, in screens.</summary>
		public static double LastDemand => lastDemand;

		/// <summary>Called once per particle batch before drawing: rolls the frame over.</summary>
		public static void BeginBatch(WorldRenderer wr)
		{
			if (frame == Game.RenderFrame)
				return;

			frame = Game.RenderFrame;
			lastDemand = demand;
			demand = 0;
			var view = wr.Viewport.BottomRight - wr.Viewport.TopLeft;
			viewArea = Math.Max(1.0, (double)view.X * view.Y);

			// Aim straight at the budget, but ease back up so a cloud does not pop back in all at once
			var target = Budget <= 0 || lastDemand <= Budget ? 1f : (float)(Budget / lastDemand);
			keep = target < keep ? target : Math.Min(target, keep + 0.04f);
		}

		/// <summary>Whether to draw a see-through quad of area (world pixels) and opacity alpha, and the opacity to draw it
		/// with. hash: a value fixed for the particle's whole life.</summary>
		public static bool Admit(double area, uint hash, ref float alpha)
		{
			var share = area / viewArea;
			if (share < MinShare)
				return true;

			demand += share;
			if (keep >= 1)
				return true;

			if ((hash & 0xFFFFFF) / (float)0x1000000 >= keep)
				return false;

			alpha = 1 - MathF.Pow(1 - Math.Min(alpha, 0.999f), 1 / keep);
			return true;
		}

		/// <summary>A well-mixed hash of a particle's fixed properties (set when it was born, never changed after).</summary>
		public static uint Hash(float life, float size, int variant)
		{
			unchecked
			{
				var h = (uint)BitConverter.SingleToInt32Bits(life) * 0x9E3779B1u ^ (uint)BitConverter.SingleToInt32Bits(size) * 0x85EBCA77u ^ (uint)variant * 0xC2B2AE3Du;
				h ^= h >> 15;
				h *= 0x2C1B3C6Du;
				h ^= h >> 12;
				return h;
			}
		}
	}
}

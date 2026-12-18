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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RAPX.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using static OpenRA.Mods.RAPX.Widgets.PxTargetLockHud;

namespace OpenRA.Mods.RAPX.Orders
{
	/// <summary>
	/// Strike planning (IDEA-60): takes over from the stock point-target picker of support powers (nuke, Fatman, smoke
	/// marker; PxWorldInteractionControllerWidget swaps it in). The fire-control HUD follows the mouse: the blast drawn
	/// on the ground, brackets on what it would destroy (red), damage (orange) or catch of our own (blue), range and a
	/// kill estimate. The first click locks the target, a second click on it fires, right-click lets go of the lock
	/// (a second right-click leaves the power).
	/// </summary>
	public class PxStrikePlanTarget : OrderGenerator
	{
		const string LabelFont = "PXSidebarSmall";

		// Cells a second click may stray from the locked one and still fire
		const int ConfirmSlack = 1;

		[FluentReference]
		const string Acquire = "label-px-strike-acquire";

		[FluentReference]
		const string Locked = "label-px-strike-lock";

		[FluentReference]
		const string Confirm = "label-px-strike-confirm";

		[FluentReference("buildings", "units")]
		const string Estimate = "label-px-strike-estimate";

		[FluentReference("count")]
		const string FriendlyLine = "label-px-strike-friendly";

		[FluentReference("time")]
		const string Eta = "label-px-strike-eta";

		[FluentReference("cells")]
		const string RangeLabel = "label-px-enemy-lock-range";

		[FluentReference("x", "y")]
		const string Grid = "label-px-enemy-lock-grid";

		readonly SupportPowerManager manager;
		readonly SupportPowerInfo info;
		readonly PxBlastModel blast;
		readonly int etaTicks;
		readonly string powerName;
		readonly List<PxBlastTarget> targets = new();
		readonly long opened = Game.RunTime;

		CPos? locked;
		long lockStart;
		bool lockSounded;
		CPos scanned = new(int.MinValue, int.MinValue);
		long nextScan;

		public string OrderKey { get; }

		public PxStrikePlanTarget(string order, SupportPowerManager manager, SupportPowerInfo info)
		{
			OrderKey = order;
			this.manager = manager;
			this.info = info;
			var rules = manager.Self.World.Map.Rules;
			blast = PxBlastModel.For(PxBlastModel.WeaponFor(info, rules));
			etaTicks = info is NukePowerInfo nuke ? nuke.MissileDelay + nuke.FlightDelay : 0;
			powerName = (info.Name != null ? FluentProvider.GetMessage(info.Name) : OrderKey).ToUpperInvariant();
		}

		protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (mi.Button == MouseButton.Right)
			{
				if (locked == null)
					world.CancelInputMode();

				locked = null;
				yield break;
			}

			if (mi.Button != MouseButton.Left || !world.Map.Contains(cell))
				yield break;

			if (locked is CPos l && Math.Abs(cell.X - l.X) <= ConfirmSlack && Math.Abs(cell.Y - l.Y) <= ConfirmSlack)
			{
				world.CancelInputMode();
				yield return new Order(OrderKey, manager.Self, Target.FromCell(world, l), false) { SuppressVisualFeedback = true };
				yield break;
			}

			locked = cell;
			lockStart = Game.RunTime;
			lockSounded = false;
		}

		protected override void Tick(World world)
		{
			if (!manager.Powers.TryGetValue(OrderKey, out var p) || !p.Active || !p.Ready)
				world.CancelInputMode();
		}

		protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world) { yield break; }
		protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }

		protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
		{
			return PxHudRenderable.One(WPos.Zero, r => Draw(r, world));
		}

		protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			return world.Map.Contains(cell) ? info.Cursor : info.BlockedCursor;
		}

		void Draw(WorldRenderer wr, World world)
		{
			var now = Game.RunTime;
			var mouse = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
			var cell = locked ?? mouse;

			// The map dims a little while a strike is planned (fades in)
			var res = Game.Renderer.Resolution;
			var dim = Math.Clamp((now - opened) / 250f, 0, 1);
			WidgetUtils.FillRectWithColor(new Rectangle(0, 0, res.Width, res.Height), Color.FromArgb((int)(55 * dim), 0, 0, 8));

			if (!world.Map.Contains(cell))
				return;

			var impact = world.Map.CenterOfCell(cell);
			var me = world.LocalPlayer;
			if (blast != null && me != null && (cell != scanned || now >= nextScan))
			{
				blast.Scan(world, me, impact, targets);
				scanned = cell;
				nextScan = now + 250;
			}

			// Lock-in timing as in the enemy-locate HUD: rings settle, brackets converge, the lock blinks, text types out
			var isLocked = locked != null;
			var e = isLocked ? (int)(now - lockStart) : 0;
			if (isLocked && e >= 550 && !lockSounded)
			{
				lockSounded = true;
				Game.Sound.PlayNotification(world.Map.Rules, null, "Sounds", "Beacon", null);
			}

			var settle = isLocked ? Ease(Math.Clamp(e / 400f, 0, 1)) : 1;
			var alpha = isLocked ? 255 : 170;
			var lethal = blast?.LethalRadius ?? 2048;
			var core = blast?.CoreRadius ?? 0;

			// Scorched-earth footprint on the ground: dark disc for the lethal area, a deeper one for the core
			FillGroundDisc(wr, impact, lethal, Color.FromArgb(isLocked ? 70 : 45, 30, 0, 6));
			if (core > 0)
				FillGroundDisc(wr, impact, core, Color.FromArgb(isLocked ? 60 : 35, 80, 0, 12));

			// Lethal edge: dashed, turning; zooms in on lock. Core: solid ring with two gaps turning the other way
			var spin = now / 9000f * 2 * (float)Math.PI;
			var ring = (int)(lethal * (1.25f - 0.25f * settle));
			float[] dashes = { 0.30f, 0.05f, 0.12f, 0.20f, 0.06f, 0.26f, 0.10f, 0.04f, 0.16f };
			var at = 0f;
			for (var i = 0; at < 2 * Math.PI - 0.05f; i++)
			{
				var len = dashes[i % dashes.Length];
				GroundArc(wr, impact, ring, spin + at, spin + at + len, 2, Color.FromArgb(alpha, Lock));
				at += len + 0.09f;
			}

			if (core > 0)
			{
				var counter = -now / 6000f * 2 * (float)Math.PI;
				GroundArc(wr, impact, core, counter + 0.2f, counter + 2.9f, 1.5f, Color.FromArgb(alpha * 3 / 4, Lock));
				GroundArc(wr, impact, core, counter + 3.3f, counter + 6.0f, 1.5f, Color.FromArgb(alpha * 3 / 4, Lock));
			}

			// Screen extents of the lethal ring, to hang the read-outs off
			float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
			for (var i = 0; i < 32; i++)
			{
				var t = i * Math.PI / 16;
				var p = ToScreen(wr, impact + new WVec((int)(Math.Cos(t) * lethal), (int)(Math.Sin(t) * lethal), 0));
				left = Math.Min(left, p.X);
				right = Math.Max(right, p.X);
				top = Math.Min(top, p.Y);
				bottom = Math.Max(bottom, p.Y);
			}

			var c = ToScreen(wr, impact);

			// What the strike would hit
			int buildings = 0, units = 0, friendly = 0;
			var pulse = PxWarChrome.Pulse(700);
			foreach (var t in targets)
			{
				var color = t.Fate switch
				{
					PxBlastFate.Destroyed => Lock,
					PxBlastFate.Damaged => Hit,
					_ => Friendly
				};

				if (t.Fate == PxBlastFate.Destroyed)
				{
					if (t.Building)
						buildings++;
					else
						units++;
				}
				else if (t.Fate == PxBlastFate.Friendly)
					friendly++;

				var grow = t.Fate == PxBlastFate.Friendly ? (int)(3 * pulse) : 2;
				DrawBrackets(ScreenBox(wr, t.Actor, t.Pos).InflateBy(grow, grow, grow, grow), Color.FromArgb(alpha * 4 / 5, color));
			}

			// Centre cross, and on lock the four brackets flying in and blinking
			Line(c - new float2(10, 0), c + new float2(10, 0), 1.5f, Color.FromArgb(alpha, Lock));
			Line(c - new float2(0, 10), c + new float2(0, 10), 1.5f, Color.FromArgb(alpha, Lock));
			if (isLocked && !(e > 550 && e < 950 && (e - 550) / 70 % 2 == 1))
			{
				var conv = Ease(Math.Clamp(e / 550f, 0, 1));
				var half = 34 + (1 - conv) * 90 + (e > 950 ? 2 * PxWarChrome.Pulse(1200) : 0);
				var arm = 12f;
				var bc = Color.FromArgb((int)(255 * conv), e < 550 ? Lock : PxWarChrome.Lerp(Lock, Color.White, 0.15f));
				foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
				{
					var corner = c + new float2(sx * half, sy * half);
					Line(corner, corner - new float2(sx * arm, 0), 3, bc);
					Line(corner, corner - new float2(0, sy * arm), 3, bc);
				}
			}

			var font = Game.Renderer.Fonts[LabelFont];

			// Title over the ring: ACQUIRED while aiming, LOCKED (typed, blinking) once locked, with the confirm hint
			var titleY = top - 34;
			if (!isLocked)
				DrawTitle(font, FluentProvider.GetMessage(Acquire), c.X, titleY, 4, Color.FromArgb(alpha, Lock));
			else if (e >= 550)
			{
				var title = FluentProvider.GetMessage(Locked);
				var t0 = e - 550;
				var typedOut = t0 / 35;
				var after = t0 - title.Length * 35;
				if (typedOut < title.Length || after > 900 || after / 150 % 2 == 0)
					DrawTitle(font, title, c.X, titleY, 4, Lock, typedOut);

				if (after > 0)
					DrawCentred(font, FluentProvider.GetMessage(Confirm), c.X, titleY + 17,
						Color.FromArgb((int)(150 + 105 * PxWarChrome.Pulse(1100)), Color.White));
			}

			// Range from the launcher on the left, kill estimate on the right
			var from = manager.Powers.TryGetValue(OrderKey, out var power)
				? power.Instances.Select(i => i.Self).Where(a => a != null && !a.IsDead && a.IsInWorld)
					.Select(a => (a.CenterPosition - impact).HorizontalLength).DefaultIfEmpty(0).Min()
				: 0;

			var leftText = FluentProvider.GetMessage(RangeLabel, "cells", from / 1024);
			var lsz = font.Measure(leftText);
			Line(new float2(left - 8, c.Y), new float2(left - 46, c.Y), 1, Color.FromArgb(alpha, Lock));
			font.DrawTextWithShadow(leftText, new float2(left - 54 - lsz.X, c.Y - lsz.Y / 2f - 1), Color.FromArgb(alpha, Lock), Color.Black, 1);

			if (blast != null)
			{
				var rightText = FluentProvider.GetMessage(Estimate, "buildings", buildings, "units", units);
				var rsz = font.Measure(rightText);
				Line(new float2(right + 8, c.Y), new float2(right + 46, c.Y), 1, Color.FromArgb(alpha, Lock));
				font.DrawTextWithShadow(rightText, new float2(right + 54, c.Y - rsz.Y / 2f - 1), Color.FromArgb(alpha, Lock), Color.Black, 1);

				if (friendly > 0 && (now / 400) % 2 == 0)
					font.DrawTextWithShadow(FluentProvider.GetMessage(FriendlyLine, "count", friendly),
						new float2(right + 54, c.Y + rsz.Y / 2f + 4), Friendly, Color.Black, 1);
			}

			// Name / grid / ETA card below-left of the ring
			var lines = new List<(string Text, Color Color)>
			{
				(powerName, Color.White),
				(FluentProvider.GetMessage(Grid, "x", cell.X, "y", cell.Y), Lock)
			};

			if (etaTicks > 0)
				lines.Add((FluentProvider.GetMessage(Eta, "time", WidgetUtils.FormatTime(etaTicks, world.Timestep)), Lock));

			var bw = lines.Max(l => font.Measure(l.Text).X) + 22;
			var box = new Rectangle((int)(c.X - (right - left) / 4 - bw), (int)bottom + 8, bw, 8 + 16 * lines.Count);
			WidgetUtils.FillRectWithColor(box, Color.FromArgb(alpha * 2 / 3, 40, 0, 8));
			WidgetUtils.FillRectWithColor(new Rectangle(box.X, box.Y, 3, box.Height), Color.FromArgb(alpha, Lock));
			Game.Renderer.RgbaColorRenderer.DrawRect(new float3(box.X, box.Y, 0), new float3(box.Right, box.Bottom, 0), 1,
				Color.FromArgb(alpha / 2, Lock));
			for (var i = 0; i < lines.Count; i++)
				font.DrawTextWithShadow(lines[i].Text, new float2(box.X + 11, box.Y + 5 + 16 * i),
					Color.FromArgb(alpha, lines[i].Color), Color.Black, 1);
		}
	}
}

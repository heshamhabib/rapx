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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;
using static OpenRA.Mods.RAPX.Widgets.PxTargetLockHud;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// "Enemy structures remaining" counter: counts what the enemy still has to lose before they are defeated,
	/// using the same rule as ConquestVictoryConditions (short game: MustBeDestroyed actors with RequiredForShortGame,
	/// i.e. buildings and MCVs, even inside transports; otherwise every MustBeDestroyed actor in the world).
	/// Glows amber when only a few stragglers are left. The locate button marks every counted enemy on the map
	/// (edge arrows for those off screen) and each click centres the camera on the next one.
	/// </summary>
	public class PxEnemyRemainingWidget : Widget
	{
		public readonly string LabelFont = "PXSidebarSmall";
		public readonly string DigitFont = "PXDigitsMedium";

		[Desc("At or below this count the plate glows amber.")]
		public readonly int StragglerCount = 3;

		[Desc("Milliseconds between recounts.")]
		public readonly int RefreshInterval = 500;

		[Desc("Milliseconds the map markers stay up after a click on the locate button.")]
		public readonly int HighlightDuration = 15000;

		[Desc("Insets (left, top, right, bottom) of the part of the window the world shows through, for the edge arrows.")]
		public readonly int[] ArrowInsets = { 40, 80, 360, 190 };

		[FluentReference]
		const string TitleStructures = "label-px-enemy-remaining-structures";

		[FluentReference]
		const string TitleForces = "label-px-enemy-remaining-forces";

		[FluentReference("buildings", "mobile")]
		const string DetailStructures = "label-px-enemy-remaining-detail-structures";

		[FluentReference("buildings", "defences", "mobile")]
		const string DetailForces = "label-px-enemy-remaining-detail-forces";

		[FluentReference]
		const string LockTitle = "label-px-enemy-lock-title";

		[FluentReference("x", "y")]
		const string LockGrid = "label-px-enemy-lock-grid";

		[FluentReference("cells")]
		const string LockRange = "label-px-enemy-lock-range";

		[FluentReference("hull")]
		const string LockHull = "label-px-enemy-lock-hull";

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly List<Actor> targets = new();
		readonly List<Actor> cycle = new();
		readonly Dictionary<ActorInfo, bool> isDefence = new();
		bool? shortGame;
		long nextCount;
		int buildings;
		int defences;
		int mobile;
		bool hasEnemies;
		long highlightUntil;
		int cycleIndex;

		// Target lock: the camera glides to the target, then a radar lock plays out on it
		const int PanTime = 450;
		Actor locked;
		long lockStart;
		bool lockSounded;
		WPos panFrom, panTo;
		long panStart = -1;

		[ObjectCreator.UseCtor]
		public PxEnemyRemainingWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
		}

		protected PxEnemyRemainingWidget(PxEnemyRemainingWidget other)
			: base(other)
		{
			world = other.world;
			worldRenderer = other.worldRenderer;
			LabelFont = other.LabelFont;
			DigitFont = other.DigitFont;
			StragglerCount = other.StragglerCount;
			RefreshInterval = other.RefreshInterval;
			HighlightDuration = other.HighlightDuration;
			ArrowInsets = other.ArrowInsets;
		}

		public override Widget Clone() { return new PxEnemyRemainingWidget(this); }

		bool Highlighting => Game.RunTime < highlightUntil && targets.Count > 0;

		// The crosshair button sits between the text and the count window
		Rectangle LocateButton
		{
			get
			{
				var rb = RenderBounds;
				var well = WellBounds(rb);
				return new Rectangle(well.X - 38, rb.Y + 7, 32, rb.Height - 14);
			}
		}

		Rectangle WellBounds(Rectangle rb)
		{
			var digitFont = Game.Renderer.Fonts[DigitFont];
			var size = digitFont.Measure((buildings + defences + mobile).ToString(NumberFormatInfo.CurrentInfo));
			var wellWidth = Math.Max(size.X + 16, 40);
			return new Rectangle(rb.Right - wellWidth - 8, rb.Y + 7, wellWidth, rb.Height - 14);
		}

		public override Rectangle EventBounds => hasEnemies ? LocateButton : Rectangle.Empty;

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (!hasEnemies || (mi.Button != MouseButton.Left && mi.Button != MouseButton.Right))
				return false;

			if (mi.Event == MouseInputEvent.Down)
				return TakeMouseFocus(mi);

			if (mi.Event != MouseInputEvent.Up || !HasMouseFocus)
				return false;

			YieldMouseFocus(mi);
			if (!LocateButton.Contains(mi.Location))
				return true;

			// Right click puts the markers away
			if (mi.Button == MouseButton.Right)
			{
				highlightUntil = 0;
				return true;
			}

			Recount();
			if (targets.Count == 0)
				return true;

			// A fresh round starts from the nearest one; further clicks step through the rest
			if (!Highlighting || cycle.All(a => a.IsDead || !a.IsInWorld))
			{
				var view = worldRenderer.Viewport.CenterPosition;
				cycle.Clear();
				cycle.AddRange(targets.Where(a => a.IsInWorld).OrderBy(a => (a.CenterPosition - view).HorizontalLengthSquared));
				cycleIndex = 0;
			}
			else
				cycleIndex++;

			highlightUntil = Game.RunTime + HighlightDuration;
			for (var i = 0; i < cycle.Count; i++)
			{
				var a = cycle[(cycleIndex + i) % cycle.Count];
				if (a.IsDead || !a.IsInWorld)
					continue;

				cycleIndex = (cycleIndex + i) % cycle.Count;
				panFrom = worldRenderer.Viewport.CenterPosition;
				panTo = a.CenterPosition;
				panStart = Game.RunTime;
				locked = a;
				lockStart = Game.RunTime;
				Log.Write("debug", $"PxEnemyRemaining: lock {a.Info.Name} at {a.Location} ({cycleIndex + 1}/{cycle.Count})");
				lockSounded = false;
				break;
			}

			Game.Sound.PlayNotification(Game.ModData.DefaultRules, null, "Sounds", ChromeMetrics.Get<string>("ClickSound"), null);
			return true;
		}

		public override void Tick()
		{
			var now = Game.RunTime;
			if (now < nextCount)
				return;

			nextCount = now + RefreshInterval;
			Recount();
		}

		bool IsDefence(Actor a)
		{
			if (!isDefence.TryGetValue(a.Info, out var defence))
			{
				defence = a.Info.TraitInfos<TargetableInfo>().Any(t => t.GetTargetTypes().Contains("Defense"));
				isDefence[a.Info] = defence;
			}

			return defence;
		}

		void Recount()
		{
			buildings = defences = mobile = 0;
			hasEnemies = false;
			targets.Clear();

			var me = world.LocalPlayer;
			if (me == null || me.WinState != WinState.Undefined)
				return;

			shortGame ??= world.WorldActor.TraitOrDefault<MapOptions>()?.ShortGame ?? true;

			foreach (var p in world.Players)
				if (!p.NonCombatant && p.Playable && p.WinState == WinState.Undefined && !p.IsAlliedWith(me))
					hasEnemies = true;

			if (!hasEnemies)
				return;

			foreach (var a in world.ActorsHavingTrait<MustBeDestroyed>(t => !shortGame.Value || t.Info.RequiredForShortGame))
			{
				var owner = a.Owner;
				if (a.IsDead || owner.NonCombatant || !owner.Playable || owner.IsAlliedWith(me) || owner.WinState != WinState.Undefined)
					continue;

				// Mirrors PlayerExtensions.HasNoRequiredUnits: the long game ignores actors that are not in the world
				if (!shortGame.Value && !a.IsInWorld)
					continue;

				targets.Add(a);
				if (!a.Info.HasTraitInfo<BuildingInfo>())
					mobile++;
				else if (IsDefence(a))
					defences++;
				else
					buildings++;
			}
		}

		public override void Draw()
		{
			if (!hasEnemies || shortGame == null)
				return;

			if (panStart >= 0)
				GlideCamera();

			if (Highlighting)
				DrawMarkers();

			var total = buildings + defences + mobile;
			var rb = RenderBounds;
			var straggler = total <= StragglerCount;
			var accent = straggler ? PxWarChrome.Amber : PxWarChrome.Hostile;
			var glow = straggler ? 0.35f + 0.65f * PxWarChrome.Pulse(1400) : 0;

			PxWarChrome.DrawSteelPlate(rb, 8, PxWarChrome.Darken(accent, 0.25f), glow, accent);

			// Count in a sunken LCD window on the right
			var digitFont = Game.Renderer.Fonts[DigitFont];
			var text = total.ToString(NumberFormatInfo.CurrentInfo);
			var size = digitFont.Measure(text);
			var well = WellBounds(rb);
			PxWarChrome.DrawWell(well);
			WidgetUtils.FillRectWithColor(well, Color.FromArgb(18, accent));
			digitFont.DrawTextWithContrast(text, new float2(well.X + (well.Width - size.X) / 2, well.Y + (well.Height - size.Y) / 2),
				PxWarChrome.Lerp(accent, Color.White, 0.2f), Color.FromArgb(90, accent), 1);

			DrawLocateButton(accent);

			// Stencilled title and the breakdown below it, kept clear of the button (long translations)
			Game.Renderer.EnableScissor(Rectangle.FromLTRB(rb.X, rb.Y, LocateButton.X - 4, rb.Bottom));
			var labelFont = Game.Renderer.Fonts[LabelFont];
			var title = FluentProvider.GetMessage(shortGame.Value ? TitleStructures : TitleForces);
			PxWarChrome.DrawSpaced(labelFont, title, rb.X + 12, rb.Y + 8, 1, PxWarChrome.Stencil);

			var detail = shortGame.Value
				? FluentProvider.GetMessage(DetailStructures, "buildings", buildings, "mobile", mobile)
				: FluentProvider.GetMessage(DetailForces, "buildings", buildings, "defences", defences, "mobile", mobile);
			labelFont.DrawTextWithShadow(detail, new float2(rb.X + 12, rb.Y + 25), straggler ? accent : Color.FromArgb(170, PxWarChrome.Stencil),
				Color.Black, 1);
			Game.Renderer.DisableScissor();
		}

		void DrawLocateButton(Color accent)
		{
			var r = LocateButton;
			var hover = Ui.MouseOverWidget == this;
			var active = Highlighting;
			var cr = Game.Renderer.RgbaColorRenderer;

			PxWarChrome.DrawWell(r);
			if (active || hover)
				WidgetUtils.FillRectWithColor(r, Color.FromArgb(active ? (int)(40 + 50 * PxWarChrome.Pulse(900)) : 30, accent));

			var color = active ? PxWarChrome.Lerp(accent, Color.White, 0.3f) : hover ? Color.White : PxWarChrome.Stencil;
			var c = new float3(r.X + r.Width / 2f, r.Y + r.Height / 2f, 0);
			const float Radius = 8;

			// Crosshair: ring of eight segments, four ticks pointing in, a centre dot
			for (var i = 0; i < 8; i++)
			{
				var a0 = i * Math.PI / 4;
				var a1 = a0 + Math.PI / 4;
				cr.DrawLine(c + new float3((float)Math.Cos(a0) * Radius, (float)Math.Sin(a0) * Radius, 0),
					c + new float3((float)Math.Cos(a1) * Radius, (float)Math.Sin(a1) * Radius, 0), 1.5f, color);
			}

			cr.DrawLine(c + new float3(0, -Radius - 4, 0), c + new float3(0, -Radius + 4, 0), 1.5f, color);
			cr.DrawLine(c + new float3(0, Radius - 4, 0), c + new float3(0, Radius + 4, 0), 1.5f, color);
			cr.DrawLine(c + new float3(-Radius - 4, 0, 0), c + new float3(-Radius + 4, 0, 0), 1.5f, color);
			cr.DrawLine(c + new float3(Radius - 4, 0, 0), c + new float3(Radius + 4, 0, 0), 1.5f, color);
			cr.FillRect(c - new float3(1.5f, 1.5f, 0), c + new float3(1.5f, 1.5f, 0), color);
		}

		// Pulsing brackets on every counted enemy in view, and an arrow on the screen edge for each group out of view
		void DrawMarkers()
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			var labelFont = Game.Renderer.Fonts[LabelFont];
			var pulse = PxWarChrome.Pulse(700);
			var color = PxWarChrome.Lerp(PxWarChrome.Hostile, Color.White, 0.25f * pulse);
			// The whole window, as WINDOW_WIDTH/HEIGHT in the chrome (Ui.Root is never sized: its bounds are empty)
			var screen = new Rectangle(0, 0, Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height);
			var area = Rectangle.FromLTRB(screen.Left + ArrowInsets[0], screen.Top + ArrowInsets[1],
				screen.Right - ArrowInsets[2], screen.Bottom - ArrowInsets[3]);
			var centre = new float2(area.X + area.Width / 2f, area.Y + area.Height / 2f);
			var viewCentre = worldRenderer.Viewport.CenterPosition;
			var arrows = new List<(float2 Tip, float2 Dir, int Count, int Cells)>();

			foreach (var a in targets)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				var bounds = a.TraitOrDefault<Interactable>()?.DecorationBounds(a, worldRenderer) ?? Rectangle.Empty;
				if (bounds.IsEmpty)
				{
					var p = worldRenderer.ScreenPxPosition(a.CenterPosition);
					bounds = new Rectangle(p.X - 24, p.Y - 24, 48, 48);
				}

				var tl = worldRenderer.Viewport.WorldToViewPx(bounds.TopLeft);
				var br = worldRenderer.Viewport.WorldToViewPx(bounds.BottomRight);
				var rect = Rectangle.FromLTRB(tl.X, tl.Y, br.X, br.Y);
				var mid = new float2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

				// The locked target gets the full HUD anywhere on screen (the camera may stop short at a map edge)
				if (a == locked && screen.Contains(mid.ToInt2()))
				{
					DrawLock(a, rect);
					continue;
				}

				if (area.Contains(mid.ToInt2()))
				{
					DrawBrackets(rect.InflateBy(4 + (int)(4 * pulse), 4 + (int)(4 * pulse), 4 + (int)(4 * pulse), 4 + (int)(4 * pulse)),
						Color.FromArgb(200, color));

					continue;
				}

				// Where the line from the view centre to the target leaves the view
				var d = mid - centre;
				var t = Math.Min(d.X != 0 ? Math.Abs(area.Width / 2f / d.X) : float.MaxValue,
					d.Y != 0 ? Math.Abs(area.Height / 2f / d.Y) : float.MaxValue);
				var tip = centre + d * t;
				var dir = d * (1 / d.Length);
				var cells = (a.CenterPosition - viewCentre).HorizontalLength / 1024;

				// Targets that land on the same spot of the edge share one arrow
				var merged = false;
				for (var i = 0; i < arrows.Count && !merged; i++)
				{
					if ((arrows[i].Tip - tip).Length >= 40)
						continue;

					arrows[i] = (arrows[i].Tip, arrows[i].Dir, arrows[i].Count + 1, Math.Min(arrows[i].Cells, cells));
					merged = true;
				}

				if (!merged)
					arrows.Add((tip, dir, 1, cells));
			}

			foreach (var (tip, dir, count, cells) in arrows)
			{
				var side = new float2(-dir.Y, dir.X);
				var bob = dir * (4 * pulse);
				var t = tip + bob;
				var back = t - dir * 22;
				cr.FillRect(new float3(t, 0), new float3(back + side * 11, 0), new float3(back - side * 11, 0), new float3(t, 0),
					Color.FromArgb(230, color));
				cr.DrawPolygon(new[] { t, back + side * 11, back - side * 11 }, 1.5f, Color.FromArgb(200, 0, 0, 0));

				var label = count > 1
					? $"{count}x  {cells.ToString(NumberFormatInfo.CurrentInfo)}"
					: cells.ToString(NumberFormatInfo.CurrentInfo);
				var size = labelFont.Measure(label);
				var at = back - dir * (12 + Math.Max(size.X, size.Y) / 2f) - new float2(size.X / 2f, size.Y / 2f);
				labelFont.DrawTextWithShadow(label, at, color, Color.Black, 1);
			}
		}

		void GlideCamera()
		{
			var k = Math.Clamp((Game.RunTime - panStart) / (float)PanTime, 0f, 1f);
			var ease = 1 - (1 - k) * (1 - k) * (1 - k);
			worldRenderer.Viewport.Center(WPos.Lerp(panFrom, panTo, (int)(ease * 1000), 1000));
			if (k >= 1)
				panStart = -1;
		}

		/// <summary>
		/// Fire-control lock on the focused target, in screen space over it: a dark scope disc (keeps the red readable on
		/// bright sand), a rotating dashed outer ring with cross ticks, a solid ring and a dotted ring turning the other
		/// way, brackets that fly in and blink the lock, a centre cross, "TARGET LOCKED" above, range and hull read-outs
		/// on leader lines either side and a grid/name box below-left. Every line gets a dark under-stroke.
		/// </summary>
		void DrawLock(Actor a, Rectangle rect)
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			var font = Game.Renderer.Fonts[LabelFont];
			var e = (int)(Game.RunTime - lockStart);
			var c = new float2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
			var r = Math.Clamp(Math.Max(rect.Width, rect.Height) * 0.75f, 70, 220);

			// Rings zoom in (0-400 ms), brackets converge (0-550 ms), lock blinks (550-950 ms), read-outs type after
			var ring = Ease(Math.Clamp(e / 400f, 0, 1));
			var conv = Ease(Math.Clamp(e / 550f, 0, 1));
			var fade = (int)(255 * ring);
			var scale = 1.6f - 0.6f * ring;
			if (e >= 550 && !lockSounded)
			{
				lockSounded = true;
				Game.Sound.PlayNotification(Game.ModData.DefaultRules, null, "Sounds", "Beacon", null);
			}

			FillEllipseFan(c, r * 1.32f * scale, r * 1.32f * scale, 0, 2 * (float)Math.PI, Color.FromArgb((int)(70 * ring), 0, 0, 0), 64);
			FillEllipseFan(c, r * 1.12f * scale, r * 1.12f * scale, 0, 2 * (float)Math.PI, Color.FromArgb((int)(45 * ring), 20, 0, 4), 64);

			// Outer dashed ring turning clockwise, irregular dashes, four cross ticks riding on it
			var spin = e / 9000f * 2 * (float)Math.PI;
			var ro = r * 1.25f * scale;
			float[] dashes = { 0.30f, 0.05f, 0.12f, 0.20f, 0.06f, 0.26f, 0.10f, 0.04f, 0.16f };
			var at = 0f;
			for (var i = 0; at < 2 * Math.PI - 0.05f; i++)
			{
				var len = dashes[i % dashes.Length];
				Arc(c, ro, spin + at, spin + at + len, 2, Color.FromArgb(fade, Lock));
				at += len + 0.09f;
			}

			foreach (var t in new[] { 0.25f, 1.55f, 3.45f, 5.0f })
			{
				var d = new float2((float)Math.Cos(spin + t), (float)Math.Sin(spin + t));
				var side = new float2(-d.Y, d.X);
				var p = c + d * ro;
				Line(p - side * 2 - d * 7, p - side * 2 + d * 7, 2.5f, Color.FromArgb(fade, Lock));
			}

			// Solid inner ring with two gaps, turning the other way; dotted ring inside it
			var counter = -e / 6000f * 2 * (float)Math.PI;
			var ri = r * 1.05f * scale;
			Arc(c, ri, counter + 0.2f, counter + 2.9f, 1.2f, Color.FromArgb(fade * 3 / 4, Lock));
			Arc(c, ri, counter + 3.3f, counter + 6.0f, 1.2f, Color.FromArgb(fade * 3 / 4, Lock));
			var rd = r * 0.95f * scale;
			for (var i = 0; i < 72; i++)
			{
				var t = i * Math.PI / 36 - counter * 0.5;
				var p = c + new float2((float)Math.Cos(t) * rd, (float)Math.Sin(t) * rd);
				cr.FillRect(new float3(p.X - 0.8f, p.Y - 0.8f, 0), new float3(p.X + 0.8f, p.Y + 0.8f, 0), Color.FromArgb(fade * 2 / 3, Lock));
			}

			// Brackets fly in from far out, then blink the lock and hold with a slow breathe
			var blinkOff = e > 550 && e < 950 && (e - 550) / 70 % 2 == 1;
			if (!blinkOff)
			{
				var half = r * 0.62f + (1 - conv) * r * 1.4f + (e > 950 ? 2 * PxWarChrome.Pulse(1200) : 0);
				var arm = r * 0.22f;
				var bc = Color.FromArgb((int)(255 * conv), e < 550 ? Lock : PxWarChrome.Lerp(Lock, Color.White, 0.15f));
				foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
				{
					var corner = c + new float2(sx * half, sy * half);
					Line(corner, corner - new float2(sx * arm, 0), 3, bc);
					Line(corner, corner - new float2(0, sy * arm), 3, bc);
				}
			}

			// Centre cross
			Line(c - new float2(9, 0), c + new float2(9, 0), 1.5f, Color.FromArgb(fade, Lock));
			Line(c - new float2(0, 9), c + new float2(0, 9), 1.5f, Color.FromArgb(fade, Lock));

			if (e < 550)
				return;

			// TARGET LOCKED: types out, then blinks three times, then holds
			var t0 = e - 550;
			var title = FluentProvider.GetMessage(LockTitle);
			var shown = Math.Clamp(t0 / 35, 0, title.Length);
			var typed = title[..shown];
			var titleOn = shown < title.Length || t0 - title.Length * 35 > 900 || (t0 - title.Length * 35) / 150 % 2 == 0;
			var spacing = 4;
			var tw = PxWarChrome.SpacedWidth(font, title, spacing);
			var ty = c.Y - ro - 30;
			if (titleOn)
			{
				PxWarChrome.DrawSpaced(font, typed, c.X - tw / 2f + 1, ty + 1, spacing, LockShade);
				PxWarChrome.DrawSpaced(font, typed, c.X - tw / 2f, ty, spacing, Lock);
			}

			// Leader lines and read-outs either side: range from the camera's last spot, and the hull
			var t1 = t0 - 250;
			if (t1 < 0)
				return;

			var reach = Ease(Math.Clamp(t1 / 250f, 0, 1));
			var cells = (a.CenterPosition - panFrom).HorizontalLength / 1024;
			var health = a.TraitOrDefault<IHealth>();
			var hull = health == null ? 100 : 100 * health.HP / Math.Max(1, health.MaxHP);
			var left = FluentProvider.GetMessage(LockRange, "cells", cells);
			var right = FluentProvider.GetMessage(LockHull, "hull", hull);
			var lineLen = 46 * reach;
			var ly = c.Y;
			Line(new float2(c.X - ro - 10, ly), new float2(c.X - ro - 10 - lineLen, ly), 1, Lock);
			Line(new float2(c.X + ro + 10, ly), new float2(c.X + ro + 10 + lineLen, ly), 1, Lock);
			if (reach >= 1)
			{
				var lsz = font.Measure(left);
				var lpos = new float2(c.X - ro - 64 - lsz.X, ly - lsz.Y / 2f - 1);
				font.DrawTextWithShadow(left[..Math.Clamp((t1 - 250) / 25, 0, left.Length)], lpos, Lock, Color.Black, 1);
				var rpos = new float2(c.X + ro + 64, ly - lsz.Y / 2f - 1);
				font.DrawTextWithShadow(right[..Math.Clamp((t1 - 250) / 25, 0, right.Length)], rpos, Lock, Color.Black, 1);
			}

			// Grid / name box below-left of the scope
			var t2 = t1 - 500;
			if (t2 < 0)
				return;

			var name = (a.TraitsImplementing<ITooltip>().FirstOrDefault(tt => tt.TooltipInfo != null)?.TooltipInfo
				.TooltipForPlayerStance(PlayerRelationship.Enemy) ?? a.Info.Name).ToUpperInvariant();
			var grid = FluentProvider.GetMessage(LockGrid, "x", a.Location.X, "y", a.Location.Y);
			var bw = Math.Max(font.Measure(name).X, font.Measure(grid).X) + 22;
			var open = Ease(Math.Clamp(t2 / 200f, 0, 1));
			var box = new Rectangle((int)(c.X - ro - 40 - bw / 2), (int)(c.Y + ro + 6), (int)(bw * open), 40);
			WidgetUtils.FillRectWithColor(box, Color.FromArgb(170, 40, 0, 8));
			WidgetUtils.FillRectWithColor(new Rectangle(box.X, box.Y, 3, box.Height), Lock);
			cr.DrawRect(new float3(box.X, box.Y, 0), new float3(box.Right, box.Bottom, 0), 1, Color.FromArgb(120, Lock));
			if (open >= 1)
			{
				var chars = Math.Clamp((t2 - 200) / 25, 0, 99);
				font.DrawTextWithShadow(name[..Math.Min(chars, name.Length)], new float2(box.X + 11, box.Y + 5), Color.White, Color.Black, 1);
				font.DrawTextWithShadow(grid[..Math.Min(Math.Max(0, chars - name.Length), grid.Length)], new float2(box.X + 11, box.Y + 21),
					Lock, Color.Black, 1);
			}
		}
	}
}

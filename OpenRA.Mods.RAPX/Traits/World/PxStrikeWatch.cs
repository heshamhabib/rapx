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
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RAPX.Graphics;
using OpenRA.Mods.RAPX.Orders;
using OpenRA.Mods.RAPX.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using static OpenRA.Mods.RAPX.Widgets.PxTargetLockHud;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Strike HUD for strikes on their way (IDEA-60): the fire-control reticle over the impact area with a countdown",
		"(STRIKE INBOUND for the launcher's side, INCOMING for the rest) and, for the launcher's side, a strike report",
		"card over the target once the dust has settled. Nuclear missiles are picked up by themselves; other powers",
		"(Fatman, artillery barrage) hand their strikes over with Track().")]
	public class PxStrikeWatchInfo : TraitInfo
	{
		[Desc("Players hostile to the launcher also see where the strike will land (stock beacons show it to allies only).")]
		public readonly bool RevealTargetToEnemies = true;

		[Desc("Ticks after the strike has landed before the report counts the dead (blast rings land over ~20 ticks).")]
		public readonly int ReportDelay = 50;

		[Desc("Milliseconds the strike report stays up.")]
		public readonly int ReportDuration = 8000;

		public override object Create(ActorInitializer init) { return new PxStrikeWatch(this); }
	}

	public class PxStrikeWatch : ITick, IRenderAnnotations
	{
		const string LabelFont = "PXSidebarSmall";
		const string TimeFont = "PXDeck";

		[FluentReference]
		const string Incoming = "label-px-strike-incoming";

		[FluentReference]
		const string Inbound = "label-px-strike-inbound";

		[FluentReference("time")]
		const string Impact = "label-px-strike-impact";

		[FluentReference]
		const string Report = "label-px-strike-report";

		[FluentReference("buildings", "units")]
		const string ReportKills = "label-px-strike-report-kills";

		[FluentReference("count")]
		const string ReportLosses = "label-px-strike-report-losses";

		sealed class Strike
		{
			public WPos Target;
			public Player FiredBy;
			public int Radius;

			// Half the walk line of a barrage (the area is then a capsule round it); zero for a round blast
			public WVec Half;
			public Func<int> TicksLeft;
			public int Total;
			public Func<bool> Landed;
			public Func<bool> Aborted;
			public bool Down;
			public long Seen;

			// Everything in reach while the strike was on its way, to count the dead afterwards
			public readonly List<(Actor Actor, bool Building)> Exposed = new();
			public int ReportIn = -1;
			public int Buildings, Units, Losses;
			public long ReportFrom, ReportUntil;
		}

		readonly PxStrikeWatchInfo info;
		readonly List<Strike> strikes = new();
		readonly HashSet<NukeLaunch> known = new();

		public PxStrikeWatch(PxStrikeWatchInfo info)
		{
			this.info = info;
		}

		/// <summary>
		/// Hand over a strike on its way. <paramref name="radius"/> is the lethal reach around the impact point (or
		/// around the walk line, <paramref name="half"/> either side of it); <paramref name="landed"/> turns true once
		/// all of it is down, <paramref name="aborted"/> if it never will be (the strike then goes without a report).
		/// </summary>
		public void Track(WPos target, Player firedBy, int radius, Func<int> ticksLeft, Func<bool> landed,
			Func<bool> aborted = null, WVec half = default)
		{
			strikes.Add(new Strike
			{
				Target = target,
				FiredBy = firedBy,
				Radius = Math.Max(radius, 1024),
				Half = half,
				TicksLeft = ticksLeft,
				Total = Math.Max(1, ticksLeft()),
				Landed = landed,
				Aborted = aborted,
				Seen = Game.RunTime
			});
		}

		/// <summary>Lethal reach of a weapon for <see cref="Track"/>, with a floor for weapons we cannot read.</summary>
		public static int LethalRadius(WeaponInfo weapon, int fallback = 2048)
		{
			return PxBlastModel.For(weapon)?.LethalRadius ?? fallback;
		}

		void ITick.Tick(Actor self)
		{
			var world = self.World;

			// New launches (a few ticks late is fine: the missile is still on its way up)
			if (world.WorldTick % 5 == 0)
			{
				foreach (var m in world.Effects.OfType<NukeLaunch>())
				{
					if (!known.Add(m))
						continue;

					var missile = m;
					Track(m.TargetPosition, m.FiredBy, LethalRadius(m.Weapon), () => missile.TicksToImpact, () => missile.Detonated);
				}
			}

			for (var i = strikes.Count - 1; i >= 0; i--)
			{
				var s = strikes[i];
				if (!s.Down)
				{
					if (s.Aborted != null && s.Aborted())
					{
						strikes.RemoveAt(i);
						continue;
					}

					// Keep adding who comes in reach while the strike lands too (a barrage takes a while)
					if (world.WorldTick % 5 == 0)
						Snapshot(world, s);

					if (!s.Landed())
						continue;

					s.Down = true;
					s.ReportIn = info.ReportDelay;
				}

				if (s.ReportIn > 0 && --s.ReportIn == 0)
				{
					foreach (var (a, building) in s.Exposed)
					{
						if (!a.IsDead)
							continue;

						if (a.Owner.IsAlliedWith(s.FiredBy))
							s.Losses++;
						else if (building)
							s.Buildings++;
						else
							s.Units++;
					}

					s.Exposed.Clear();
					s.ReportFrom = Game.RunTime;
					s.ReportUntil = Game.RunTime + info.ReportDuration;
				}

				if (s.ReportIn == 0 && Game.RunTime > s.ReportUntil)
					strikes.RemoveAt(i);
			}

			if (world.WorldTick % 250 == 0)
				known.RemoveWhere(m => m.Detonated);
		}

		void Snapshot(World world, Strike s)
		{
			var reach = s.Radius + 1024;
			var seen = new HashSet<Actor>(s.Exposed.Select(e => e.Actor));
			foreach (var a in world.FindActorsOnCircle(s.Target, new WDist(s.Half.HorizontalLength + reach)))
			{
				if (seen.Contains(a) || a.IsDead || !a.IsInWorld || !a.Owner.Playable || a.Owner.NonCombatant ||
					!a.Info.HasTraitInfo<IHealthInfo>() || a.Info.HasTraitInfo<HuskInfo>())
					continue;

				if (DistanceToLine(a.CenterPosition, s.Target, s.Half) <= reach)
					s.Exposed.Add((a, a.Info.HasTraitInfo<BuildingInfo>()));
			}
		}

		static int DistanceToLine(WPos p, WPos c, WVec half)
		{
			var d = new WVec(p.X - c.X, p.Y - c.Y, 0);
			var len2 = (long)half.X * half.X + (long)half.Y * half.Y;
			if (len2 == 0)
				return d.HorizontalLength;

			var t = Math.Clamp(((long)d.X * half.X + (long)d.Y * half.Y) / (double)len2, -1, 1);
			return new WVec((int)(d.X - half.X * t), (int)(d.Y - half.Y * t), 0).HorizontalLength;
		}

		bool IRenderAnnotations.SpatiallyPartitionable => false;

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (strikes.Count == 0)
				return Enumerable.Empty<IRenderable>();

			// Round strike zones lie on the ground as the same hex hologram as the construction yard's build radius,
			// in lock red, with the scan closing in on ground zero faster as the impact nears
			var viewer = self.World.RenderPlayer;
			var list = new List<IRenderable>();
			foreach (var s in strikes)
			{
				if (s.Down || s.Half != WVec.Zero || !(viewer == null || viewer.IsAlliedWith(s.FiredBy) || info.RevealTargetToEnemies))
					continue;

				var (settle, urgency, pulse, _) = Motion(s);
				var grow = 1.4f - 0.4f * settle;
				list.Add(new PxHexGridRenderable(s.Target, new WDist((int)(s.Radius * grow)), new WDist(HexSize(s)), StrikeRed,
					settle * (0.85f + 0.15f * pulse), false, HexTilt, 1.6f + 0.6f * urgency, 1.6f, 2.6f - 1.9f * urgency, true, 0.12f));
			}

			list.AddRange(PxHudRenderable.One(WPos.Zero, r => Draw(r, self.World)));
			return list;
		}

		// Deep red that stays red over snow; the bright lines only get a touch of white
		static readonly Color StrikeRed = Color.FromArgb(230, 18, 32);
		static readonly Color StrikeHot = Color.FromArgb(255, 64, 72);

		// Matches the build radius hologram (PxRenderBuildRadius CameraElevation 50)
		static readonly float HexTilt = MathF.Sin(50 * MathF.PI / 180);

		static int HexSize(Strike s) => Math.Clamp(s.Radius / 6, 512, 896);

		// Fade-in, closeness to impact (0..1 over the last ~12 s) and a pulse that quickens with it
		static (float Settle, float Urgency, float Pulse, int TicksLeft) Motion(Strike s)
		{
			var ticksLeft = Math.Max(0, s.TicksLeft());
			var urgency = Math.Clamp(1 - ticksLeft / 300f, 0, 1);
			return (Ease(Math.Clamp((Game.RunTime - s.Seen) / 500f, 0, 1)), urgency, PxWarChrome.Pulse((int)(900 - 600 * urgency)), ticksLeft);
		}

		void Draw(WorldRenderer wr, World world)
		{
			var viewer = world.RenderPlayer;
			foreach (var s in strikes)
			{
				var ally = viewer == null || viewer.IsAlliedWith(s.FiredBy);
				if (!s.Down)
				{
					if (ally || info.RevealTargetToEnemies)
						DrawInFlight(wr, world, s, ally);
				}
				else if (s.ReportIn == 0 && ally)
					DrawReport(wr, s);
			}
		}

		// The edge of the strike area on the ground: a circle, or a capsule round a barrage's walk line
		static WPos[] Outline(WPos c, WVec half, int r)
		{
			const int Arc = 24;
			var a = Math.Atan2(half.Y, half.X);
			var points = new WPos[2 * Arc];
			for (var i = 0; i < 2 * Arc; i++)
			{
				var front = i < Arc;
				var t = a - Math.PI / 2 + Math.PI * (front ? i / (double)(Arc - 1) : 1 + (i - Arc) / (double)(Arc - 1));
				points[i] = (front ? c + half : c - half) + new WVec((int)(Math.Cos(t) * r), (int)(Math.Sin(t) * r), 0);
			}

			return points;
		}

		void DrawInFlight(WorldRenderer wr, World world, Strike s, bool ally)
		{
			var now = Game.RunTime;
			var e = (int)(now - s.Seen);
			var (settle, urgency, pulse, ticksLeft) = Motion(s);
			var color = StrikeRed;
			var cr = Game.Renderer.RgbaColorRenderer;
			var c = ToScreen(wr, s.Target);

			float top;
			if (s.Half == WVec.Zero)
				top = DrawZone(wr, world, s, color, settle, urgency, pulse, ticksLeft);
			else
			{
				// Barrage: the capsule round the walk line, shrinking in from 1.4x as it appears
				var grow = 1.4f - 0.4f * settle;
				var outline = Outline(s.Target, s.Half * (int)(1000 * grow) / 1000, (int)(s.Radius * grow))
					.Select(p => ToScreen(wr, p)).ToArray();
				var fill = Color.FromArgb((int)((40 + 40 * pulse) * settle), 60, 0, 8);
				for (var i = 0; i < outline.Length; i++)
					cr.FillRect(P(c), P(outline[i]), P(outline[(i + 1) % outline.Length]), P(c), fill);

				// Marching dashes round the edge: every other segment, shifting along as time passes
				var march = (int)(now / (220 - 150 * urgency)) % 2;
				for (var i = march; i < outline.Length; i += 2)
					Line(outline[i], outline[(i + 1) % outline.Length], 2.5f, Color.FromArgb((int)(255 * settle), color));

				// The walk line with an arrowhead: the shells start at the back and creep forward
				var back = ToScreen(wr, s.Target - s.Half);
				var front = ToScreen(wr, s.Target + s.Half);
				Line(back, front, 1.5f, Color.FromArgb((int)(200 * settle), color));
				var dir = front - back;
				if (dir.Length > 1)
				{
					dir *= 1 / dir.Length;
					var side = new float2(-dir.Y, dir.X);
					Line(front, front - dir * 14 + side * 8, 2, color);
					Line(front, front - dir * 14 - side * 8, 2, color);
				}

				Line(c - new float2(12, 0), c + new float2(12, 0), 2, color);
				Line(c - new float2(0, 12), c + new float2(0, 12), 2, color);
				top = outline.Min(p => p.Y);
			}

			var font = Game.Renderer.Fonts[LabelFont];
			var title = FluentProvider.GetMessage(ally ? Inbound : Incoming);
			var time = FluentProvider.GetMessage(Impact, "time", WidgetUtils.FormatTime(ticksLeft, world.Timestep));
			DrawLabelPlate(font, Game.Renderer.Fonts[TimeFont], title, time, c.X, top, settle, ally, ticksLeft * world.Timestep / 1000f, e);

			// Off screen: an arrow on the window edge pointing at the impact, with the countdown
			var res = Game.Renderer.Resolution;
			var area = new Rectangle(60, 90, res.Width - 420, res.Height - 280);
			if (area.Contains(c.ToInt2()))
				return;

			var centre = new float2(area.X + area.Width / 2f, area.Y + area.Height / 2f);
			var d = c - centre;
			var k = Math.Min(d.X != 0 ? Math.Abs(area.Width / 2f / d.X) : float.MaxValue, d.Y != 0 ? Math.Abs(area.Height / 2f / d.Y) : float.MaxValue);
			var to = d * (1 / d.Length);
			var tip = centre + d * k + to * (4 * pulse);
			var across = new float2(-to.Y, to.X);
			var tail = tip - to * 24;
			cr.FillRect(P(tip), P(tail + across * 12), P(tail - across * 12), P(tip), color);
			var label = $"{title}  {time}";
			var size = font.Measure(label);
			var at = tail - to * (14 + Math.Max(size.X, size.Y) / 2f) - new float2(size.X / 2f, size.Y / 2f);
			font.DrawTextWithShadow(label, at, color, Color.Black, 1);
		}

		/// <summary>
		/// Overlay for a round strike on top of its hex hologram: a countdown ring outside the zone that drains
		/// clockwise from the top, a turning lock core over ground zero, and in the last ten seconds a ring beating out
		/// from the core every second. Returns the screen top of the countdown ring for the labels.
		/// </summary>
		static float DrawZone(WorldRenderer wr, World world, Strike s, Color color, float settle, float urgency, float pulse, int ticksLeft)
		{
			var now = Game.RunTime;
			var cr = Game.Renderer.RgbaColorRenderer;
			var hex = HexSize(s);
			var grow = 1.4f - 0.4f * settle;
			var r = (int)(s.Radius * grow);
			var hot = StrikeHot;
			var a = settle;
			var c = ToScreen(wr, s.Target);

			// A red wash over the zone that deepens as the impact nears
			FillGroundDisc(wr, s.Target, r, Color.FromArgb((int)((34 + 40 * urgency * pulse) * a), 150, 0, 12));

			// Countdown ring, starting at the top of the screen (ground x runs down-right on isometric maps)
			var iso = wr.World.Map.Grid.Type == MapGridType.RectangularIsometric;
			var start = iso ? -3 * MathF.PI / 4 : -MathF.PI / 2;
			var ring = r + (int)(1.6f * hex);
			var left = Math.Clamp(ticksLeft / (float)s.Total, 0, 1);
			var end = start + 2 * MathF.PI * left;
			GroundArc(wr, s.Target, ring, 0, 2 * MathF.PI, 1, Color.FromArgb((int)(70 * a), color));
			for (var i = 0; i < 60; i++)
			{
				var t = start + 2 * MathF.PI * i / 60;
				var major = i % 5 == 0;
				var p0 = ToScreen(wr, s.Target + Polar(t, ring - (major ? 260 : 140)));
				var p1 = ToScreen(wr, s.Target + Polar(t, ring));
				cr.DrawLine(P(p0), P(p1), major ? 2 : 1, Color.FromArgb((int)((t <= end ? (major ? 220 : 120) : 50) * a), hot));
			}

			if (left > 0)
			{
				GroundArc(wr, s.Target, ring, start, end, 7, Color.FromArgb((int)(55 * a), color));
				GroundArc(wr, s.Target, ring, start, end, 3, Color.FromArgb((int)(255 * a), hot));
				var head = ToScreen(wr, s.Target + Polar(end, ring));
				var d = 4 + 2 * pulse;
				cr.FillRect(P(head + new float2(0, -d - 3)), P(head + new float2(d + 3, 0)), P(head + new float2(0, d + 3)), P(head + new float2(-d - 3, 0)),
					Color.FromArgb((int)(90 * a), color));
				cr.FillRect(P(head + new float2(0, -d)), P(head + new float2(d, 0)), P(head + new float2(0, d)), P(head + new float2(-d, 0)),
					Color.FromArgb((int)(255 * a), Color.White));
			}

			// Lock core over ground zero: four brackets turning one way, a dashed ring the other
			var core = (int)(Math.Max(hex, s.Radius / 4) * grow);
			var spin = now / 3000f * 2 * MathF.PI;
			for (var k = 0; k < 4; k++)
			{
				var t = spin + k * MathF.PI / 2;
				GroundArc(wr, s.Target, core, t - 0.38f, t + 0.38f, 4, Color.FromArgb((int)(60 * a), color));
				GroundArc(wr, s.Target, core, t - 0.38f, t + 0.38f, 2, Color.FromArgb((int)(240 * a), hot));
			}

			var dash = (int)(core * 1.35f);
			for (var k = 0; k < 24; k++)
			{
				var t = -spin * 0.6f + k * MathF.PI / 12;
				GroundArc(wr, s.Target, dash, t, t + MathF.PI / 24, 1.5f, Color.FromArgb((int)(150 * a), color));
			}

			// Crosshair with a gap and a beating centre diamond
			for (var k = 0; k < 4; k++)
			{
				var dir = new float2(k == 0 ? 1 : k == 1 ? -1 : 0, k == 2 ? 1 : k == 3 ? -1 : 0);
				Line(c + dir * 7, c + dir * 20, 2, Color.FromArgb((int)(255 * a), hot));
			}

			var dm = 2.5f + 2.5f * pulse;
			cr.FillRect(P(c + new float2(0, -dm)), P(c + new float2(dm, 0)), P(c + new float2(0, dm)), P(c + new float2(-dm, 0)),
				Color.FromArgb((int)(255 * a), hot));

			// Final seconds: a ring beats out from the core to the edge on every second
			var seconds = ticksLeft * world.Timestep / 1000f;
			if (seconds <= 10 && ticksLeft > 0)
			{
				var phase = 1 - (seconds - MathF.Floor(seconds));
				var beat = core + (int)((r - core) * Ease(phase));
				GroundArc(wr, s.Target, beat, 0, 2 * MathF.PI, 5, Color.FromArgb((int)(50 * (1 - phase) * a), color));
				GroundArc(wr, s.Target, beat, 0, 2 * MathF.PI, 2, Color.FromArgb((int)(220 * (1 - phase) * a), hot));
			}

			return ToScreen(wr, s.Target + Polar(start, ring)).Y - 8;
		}

		static WVec Polar(float angle, int radius) => new((int)(MathF.Cos(angle) * radius), (int)(MathF.Sin(angle) * radius), 0);

		/// <summary>
		/// Title and countdown on a dark armoured plate floating above the zone, joined to the countdown ring by a
		/// leader line, so they read on any ground. The title types itself out; hostile viewers see it flash, and the
		/// countdown turns red and blinks in the last ten seconds.
		/// </summary>
		static void DrawLabelPlate(SpriteFont titleFont, SpriteFont timeFont, string title, string time, float cx, float ringTop,
			float settle, bool ally, float seconds, int age)
		{
			var now = Game.RunTime;
			var tw = PxWarChrome.SpacedWidth(titleFont, title, 4);
			var ts = timeFont.Measure(time);
			var w = Math.Max(tw, ts.X) + 34;
			const int H = 42;
			var bottom = (int)ringTop - 14;
			var box = new Rectangle((int)(cx - w / 2f), bottom - H, w, H);
			var a = settle;

			// Leader line down to the ring, with a dot where it meets it
			var cr = Game.Renderer.RgbaColorRenderer;
			cr.DrawLine(new float3(cx, box.Bottom, 0), new float3(cx, ringTop + 6, 0), 1.5f, Color.FromArgb((int)(220 * a), StrikeHot));
			cr.FillRect(new float3(cx - 2.5f, ringTop + 3.5f, 0), new float3(cx + 2.5f, ringTop + 8.5f, 0), Color.FromArgb((int)(255 * a), StrikeHot));

			PxWarChrome.FillPlate(new Rectangle(box.X + 2, box.Y + 3, box.Width, box.Height), 8, Color.FromArgb((int)(90 * a), 0, 0, 0), Color.FromArgb((int)(130 * a), 0, 0, 0));
			PxWarChrome.FillPlate(box, 8, Color.FromArgb((int)(255 * a), StrikeRed), Color.FromArgb((int)(255 * a), 110, 8, 16));
			PxWarChrome.FillPlate(box.InflateBy(-2, -2, -2, -2), 7, Color.FromArgb((int)(240 * a), 34, 6, 9), Color.FromArgb((int)(240 * a), 12, 2, 4));
			WidgetUtils.FillRectWithColor(new Rectangle(box.X + 10, box.Y + 2, box.Width - 20, 2), Color.FromArgb((int)(255 * a), StrikeHot));

			// Title: typed out, flashing for the side being hit
			var flash = ally || now / 300 % 2 == 0;
			var typed = title[..Math.Clamp(age / 35, 0, title.Length)];
			var titleColor = Color.FromArgb((int)(255 * a), flash ? StrikeHot : Color.FromArgb(150, 30, 36));
			PxWarChrome.DrawSpaced(titleFont, typed, cx - tw / 2f, box.Y + 6, 4, titleColor);

			// Countdown: white, then red and blinking in the final seconds
			var last = seconds <= 10;
			var timeColor = last ? (now / 250 % 2 == 0 ? Color.White : StrikeHot) : Color.White;
			timeFont.DrawTextWithShadow(time, new float2(cx - ts.X / 2f, box.Y + 19), Color.FromArgb((int)(255 * a), timeColor),
				Color.FromArgb((int)(200 * a), 0, 0, 0), 1);
		}

		void DrawReport(WorldRenderer wr, Strike s)
		{
			var now = Game.RunTime;
			var e = (int)(now - s.ReportFrom);
			var fade = Math.Clamp(Math.Min(e / 300f, (s.ReportUntil - now) / 600f), 0, 1);
			var open = Ease(Math.Clamp(e / 250f, 0, 1));
			var font = Game.Renderer.Fonts[LabelFont];

			var lines = new List<(string Text, Color Color)>
			{
				(FluentProvider.GetMessage(Report), Lock),
				(FluentProvider.GetMessage(ReportKills, "buildings", s.Buildings, "units", s.Units), Color.White)
			};

			if (s.Losses > 0)
				lines.Add((FluentProvider.GetMessage(ReportLosses, "count", s.Losses), Friendly));

			var c = ToScreen(wr, s.Target);
			var bw = lines.Max(l => font.Measure(l.Text).X) + 26;
			var box = new Rectangle((int)(c.X - bw / 2f), (int)c.Y - 70, (int)(bw * open), 10 + 17 * lines.Count);
			var a = (int)(255 * fade);
			WidgetUtils.FillRectWithColor(box, Color.FromArgb(a * 2 / 3, 40, 0, 8));
			WidgetUtils.FillRectWithColor(new Rectangle(box.X, box.Y, 3, box.Height), Color.FromArgb(a, Lock));
			Game.Renderer.RgbaColorRenderer.DrawRect(new float3(box.X, box.Y, 0), new float3(box.Right, box.Bottom, 0), 1, Color.FromArgb(a / 2, Lock));
			if (open < 1)
				return;

			var chars = Math.Max(0, (e - 250) / 20);
			for (var i = 0; i < lines.Count; i++)
			{
				var text = lines[i].Text;
				var shown = text[..Math.Min(text.Length, chars)];
				chars -= text.Length;
				if (i == 0)
					PxWarChrome.DrawSpaced(font, shown, box.X + 12, box.Y + 6, 3, Color.FromArgb(a, Lock));
				else
					font.DrawTextWithShadow(shown, new float2(box.X + 12, box.Y + 6 + 17 * i), Color.FromArgb(a, lines[i].Color), Color.Black, 1);

				if (chars <= 0)
					break;
			}
		}
	}
}

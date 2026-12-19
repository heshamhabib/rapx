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
using System.Reflection;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// Launch rail: the support power bin as one slim column. Own powers are tiles whose rim traces the charge;
	/// enemy and allied superweapons sit below a hazard line as smaller tiles. Name, owner and time open in a
	/// drawer on hover. The cap folds the rail into a spine of LED bars, and while folded a tile peeks out by
	/// itself when it comes online, turns ready, or an enemy launch gets close. Clicks, hotkeys and targeting are stock.
	/// </summary>
	public class PxSupportPowersWidget : SupportPowersWidget
	{
		static readonly FieldInfo IconsField = typeof(SupportPowersWidget).GetField("icons", BindingFlags.NonPublic | BindingFlags.Instance);

		// Folded state lasts for the session, like the other HUD toggles
		static bool sessionFolded;

		public readonly string LabelFont = "PXSidebarSmall";
		public readonly string NameFont = "PXHeader";
		public readonly string DigitFont = "PXDigitsSmall";
		public readonly string DrawerDigitFont = "PXDigitsMedium";
		public readonly Color SteelColor = Color.FromArgb(96, 100, 86);
		public readonly int Cut = 6;

		public readonly int SpineWidth = 12;
		public readonly int SpineGap = 2;
		public readonly int CapHeight = 14;

		[Desc("Height of the enemy and allied power tiles under the hazard line.")]
		public readonly int ThreatHeight = 32;

		public readonly int DrawerWidth = 184;
		public readonly int DrawerHeight = 40;

		[Desc("Drawers grow past DrawerWidth for long names, up to this.")]
		public readonly int MaxDrawerWidth = 280;

		[Desc("Seconds left at which a hostile power turns red and peeks out.")]
		public readonly int ImminentSeconds = 60;

		[Desc("How long (ms) a tile stays out with its drawer open after a state change.")]
		public readonly int AlertDuration = 4500;

		[FluentReference]
		const string CapLabel = "label-px-hud-powers";

		[FluentReference]
		const string TagOwn = "label-support-timer-own";

		[FluentReference]
		const string TagAlly = "label-support-timer-ally";

		[FluentReference]
		const string TagHostile = "label-support-timer-hostile";

		[FluentReference]
		const string FlagOnline = "label-px-rail-online";

		[FluentReference]
		const string FlagDetected = "label-px-rail-detected";

		[FluentReference]
		const string FlagIncoming = "label-px-rail-incoming";

		[FluentReference]
		const string FlagArmed = "label-px-rail-armed";

		enum RailState { Charging, Ready, Hold, Hostile, Imminent, Armed, Ally, AllyReady }

		sealed class Entry
		{
			public SupportPowerInstance Power;
			public SupportPowerIcon Icon;
			public Player Owner;
			public bool Own;
			public bool Hostile;
			public Rectangle Rect;
			public RailState State;

			// Animation: Enter slides a new tile in, Peek pulls it out of the spine, Drawer wipes the drawer open
			public float Enter = 1;
			public float Peek;
			public float Drawer;
			public float Offset;

			public long AlertUntil;
			public string AlertText;
			public long PingAt = -10000;
		}

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly Dictionary<SupportPowerInstance, Entry> entries = new();
		readonly List<Entry> order = new();
		readonly Dictionary<string, Sprite> threatIcons = new();

		bool folded = sessionFolded;
		bool hoverPeek;
		bool primed;
		float fold;
		long lastDraw;
		Entry hovered;
		Rectangle railBounds, capRect, spineRect;
		string capText;

		public override Rectangle EventBounds => railBounds;

		[ObjectCreator.UseCtor]
		public PxSupportPowersWidget(ModData modData, World world, WorldRenderer worldRenderer)
			: base(modData, world, worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
			fold = folded ? 1 : 0;
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			capText = FluentProvider.GetMessage(CapLabel);
		}

		public override void Tick()
		{
			base.Tick();
			if (IconsField.GetValue(this) is not Dictionary<Rectangle, SupportPowerIcon> icons)
				return;

			var now = Game.RunTime;
			var rb = RenderBounds;
			var viewer = world.LocalPlayer;
			var seen = new HashSet<SupportPowerInstance>();
			order.Clear();

			// Own powers keep the stock layout so clicks and hotkeys line up
			foreach (var (rect, icon) in icons.OrderBy(i => i.Key.Y))
			{
				var e = Track(icon.Power, viewer, true, now);
				e.Icon = icon;
				e.Rect = rect;
				order.Add(e);
				seen.Add(icon.Power);
			}

			var y = rb.Y + IconCount * (IconSize.Y + IconMargin) + (IconCount > 0 ? 4 + IconMargin : 0);
			foreach (var p in ThreatPowers(viewer))
			{
				var e = Track(p, viewer, false, now);
				e.Rect = new Rectangle(rb.X, y, IconSize.X, ThreatHeight);
				order.Add(e);
				seen.Add(p);
				y += ThreatHeight + IconMargin;
			}

			foreach (var gone in entries.Keys.Where(k => !seen.Contains(k)).ToList())
				entries.Remove(gone);

			primed = true;
		}

		IEnumerable<SupportPowerInstance> ThreatPowers(Player viewer)
		{
			return world.ActorsWithTrait<SupportPowerManager>()
				.Where(p => !p.Actor.IsDead && p.Actor.Owner != viewer && !p.Actor.Owner.NonCombatant)
				.SelectMany(s => s.Trait.Powers.Values)
				.Where(p => p.Instances.Count > 0 && !p.Disabled && p.Info.DisplayTimerRelationships != PlayerRelationship.None
					&& p.Info.DisplayTimerRelationships.HasRelationship(p.Instances[0].Self.Owner.RelationshipWith(viewer)));
		}

		Entry Track(SupportPowerInstance p, Player viewer, bool own, long now)
		{
			var isNew = !entries.TryGetValue(p, out var e);
			if (isNew)
			{
				var owner = own ? viewer : p.Instances[0].Self.Owner;
				e = entries[p] = new Entry
				{
					Power = p,
					Own = own,
					Owner = owner,
					Hostile = !own && owner.RelationshipWith(viewer) != PlayerRelationship.Ally,
					Enter = primed ? 1 : 0,
				};
			}

			var state = StateOf(e);
			if (isNew)
			{
				// Nothing to announce for the powers we start with
				if (primed)
					Alert(e, FluentProvider.GetMessage(own ? FlagOnline : e.Hostile ? FlagDetected : FlagOnline), now);
			}
			else if (state != e.State)
			{
				if (state == RailState.Ready || state == RailState.AllyReady)
					Alert(e, ReadyText, now);
				else if (state == RailState.Imminent)
					Alert(e, FluentProvider.GetMessage(FlagIncoming), now);
				else if (state == RailState.Armed)
					Alert(e, FluentProvider.GetMessage(FlagArmed), now);
			}

			e.State = state;
			return e;
		}

		RailState StateOf(Entry e)
		{
			var p = e.Power;
			if (e.Own)
				return !p.Active ? RailState.Hold : p.Ready ? RailState.Ready : RailState.Charging;

			if (!e.Hostile)
				return p.Ready ? RailState.AllyReady : RailState.Ally;

			if (p.Ready)
				return RailState.Armed;

			return p.RemainingTicks * world.Timestep / 1000 <= ImminentSeconds ? RailState.Imminent : RailState.Hostile;
		}

		void Alert(Entry e, string text, long now)
		{
			e.AlertText = text;
			e.AlertUntil = now + AlertDuration;
			e.PingAt = now;
		}

		static float Approach(float v, float target, float step) => v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);

		static float Ease(float t) => t * t * (3 - 2 * t);

		static Color Alpha(Color c, float a) => Color.FromArgb((int)(c.A * Math.Clamp(a, 0, 1)), c);

		public override void Draw()
		{
			var now = Game.RunTime;
			var dt = Math.Clamp(now - lastDraw, 0, 100) / 1000f;
			lastDraw = now;

			if (order.Count == 0)
			{
				railBounds = Rectangle.Empty;
				return;
			}

			var rb = RenderBounds;
			fold = Approach(fold, folded && !hoverPeek ? 1 : 0, dt / 0.32f);

			// Staggered fold: lower tiles follow the upper ones by a beat
			const float Stagger = 0.12f;
			var n = order.Count;
			for (var i = 0; i < n; i++)
			{
				var e = order[i];
				var alerting = e.AlertUntil > now;
				e.Enter = Approach(e.Enter, 0, dt / 0.4f);
				e.Peek = Approach(e.Peek, alerting ? 1 : 0, dt / (alerting ? 0.28f : 0.4f));
				e.Drawer = Approach(e.Drawer, alerting || (hovered == e && e.Offset < 0.3f) ? 1 : 0, dt / 0.18f);
				var f = Math.Clamp(fold * (1 + Stagger * (n - 1)) - Stagger * i, 0, 1);
				e.Offset = Math.Max(Math.Min(f, 1 - e.Peek), e.Enter);
			}

			var labelFont = Game.Renderer.Fonts[LabelFont];
			var nameFont = Game.Renderer.Fonts[NameFont];
			var digitFont = Game.Renderer.Fonts[DigitFont];
			var drawerDigits = Game.Renderer.Fonts[DrawerDigitFont];

			var bottom = order[^1].Rect.Bottom;
			spineRect = new Rectangle(rb.X - SpineGap - SpineWidth, rb.Y, SpineWidth, bottom - rb.Y);
			var ease = Ease(fold);
			// Open cap spans the rail, or more if the label needs it (translations run longer)
			var capOpen = Math.Max(SpineGap + IconSize.X, PxWarChrome.SpacedWidth(labelFont, capText, 2) + 10);
			var capWidth = (int)(SpineWidth + (1 - ease) * capOpen);
			capRect = new Rectangle(spineRect.X, rb.Y - CapHeight - 4, capWidth, CapHeight);

			DrawSpine(now);

			// Tiles slide in and out from behind the spine
			var slide = IconSize.X + 10;
			Game.Renderer.EnableScissor(new Rectangle(spineRect.Right, 0, Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height));

			var firstThreat = order.FirstOrDefault(e => !e.Own);
			if (firstThreat != null && order[0].Own)
			{
				var sx = rb.X - (int)(Ease(firstThreat.Offset) * slide);
				PxWarChrome.DrawHazard(new Rectangle(sx, firstThreat.Rect.Y - IconMargin - 4, IconSize.X, 4), (int)(now / 80), 190, PxWarChrome.Hostile);
			}

			foreach (var e in order)
			{
				if (e.Offset >= 1)
					continue;

				var r = new Rectangle(e.Rect.X - (int)(Ease(e.Offset) * slide), e.Rect.Y, e.Rect.Width, e.Rect.Height);
				if (e.Own)
					DrawOwnTile(r, e, labelFont, digitFont, now);
				else
					DrawThreatTile(r, e, labelFont, digitFont, now);
			}

			foreach (var e in order)
			{
				if (e.Drawer <= 0 || e.Offset >= 1)
					continue;

				var r = new Rectangle(e.Rect.X - (int)(Ease(e.Offset) * slide), e.Rect.Y, e.Rect.Width, e.Rect.Height);
				DrawDrawer(r, e, nameFont, labelFont, drawerDigits, now);
			}

			Game.Renderer.DisableScissor();

			DrawCap(labelFont, now);

			// Mouse area: the cap and spine always, tiles while they are out
			var bounds = Rectangle.Union(capRect, spineRect);
			foreach (var e in order)
				if (!folded || hoverPeek || e.Offset < 0.5f)
					bounds = Rectangle.Union(bounds, new Rectangle(spineRect.Right, e.Rect.Y, e.Rect.Right - spineRect.Right, e.Rect.Height));

			railBounds = bounds;
		}

		Color Accent(Entry e)
		{
			switch (e.State)
			{
				case RailState.Ready:
				case RailState.Ally:
				case RailState.AllyReady:
					return PxWarChrome.Friendly;
				case RailState.Hold:
					return PxWarChrome.Hazard;
				case RailState.Charging:
					return PxWarChrome.Amber;
				case RailState.Hostile:
					return Color.FromArgb(232, 110, 60);
				default:
					return PxWarChrome.Hostile;
			}
		}

		float Charge(SupportPowerInstance p) => p.TotalTicks == 0 ? 1 : 1 - p.RemainingTicks / (float)p.TotalTicks;

		void DrawSpine(long now)
		{
			var s = spineRect;
			var cr = Game.Renderer.RgbaColorRenderer;
			PxWarChrome.FillPlate(new Rectangle(s.X + 1, s.Y + 2, s.Width, s.Height), 0, Color.FromArgb(90, 0, 0, 0), Color.FromArgb(90, 0, 0, 0));
			WidgetUtils.FillRectWithColor(s, Color.FromArgb(235, 30, 32, 27), Color.FromArgb(235, 44, 47, 40), Color.FromArgb(235, 22, 24, 20), Color.FromArgb(235, 22, 24, 20));
			WidgetUtils.FillRectWithColor(new Rectangle(s.X, s.Y, 1, s.Height), Color.FromArgb(70, 255, 255, 255));
			WidgetUtils.FillRectWithColor(new Rectangle(s.Right - 1, s.Y, 1, s.Height), Color.FromArgb(160, 0, 0, 0));
			WidgetUtils.FillRectWithColor(new Rectangle(s.X + s.Width / 2 - 1, s.Y + 2, 2, s.Height - 4), Color.FromArgb(200, 8, 9, 7));
			cr.FillRect(new float3(s.X, s.Bottom, 0), new float3(s.Right, s.Bottom, 0), new float3(s.Right - 4, s.Bottom + 4, 0), new float3(s.X, s.Bottom + 4, 0),
				Color.FromArgb(235, 22, 24, 20));

			var dim = 0.55f + 0.45f * Ease(fold);
			foreach (var e in order)
			{
				var h = e.Own ? 24 : 16;
				var pip = new Rectangle(s.X + 3, e.Rect.Y + (e.Rect.Height - h) / 2, s.Width - 6, h);
				var accent = Accent(e);
				var lit = e.State is RailState.Ready or RailState.AllyReady or RailState.Armed or RailState.Imminent;
				var pulse = PxWarChrome.Pulse(e.State is RailState.Imminent or RailState.Armed ? 500 : 1100);

				if (lit)
					WidgetUtils.FillRectWithColor(pip.InflateBy(3, 3, 3, 3), Alpha(accent, (0.15f + 0.35f * pulse) * dim));

				WidgetUtils.FillRectWithColor(pip.InflateBy(1, 1, 1, 1), Alpha(lit ? accent : PxWarChrome.Darken(accent, 0.55f), dim));
				WidgetUtils.FillRectWithColor(pip, Color.FromArgb(255, 6, 7, 6));

				var frac = e.State == RailState.Hold ? (now / 400 % 2 == 0 ? 1f : 0.3f) : lit ? 1 : Charge(e.Power);
				var fill = (int)(pip.Height * frac);
				if (fill > 0)
				{
					var top = lit ? PxWarChrome.Lerp(accent, Color.White, 0.25f * pulse) : accent;
					WidgetUtils.FillRectWithColor(new Rectangle(pip.X, pip.Bottom - fill, pip.Width, fill),
						Alpha(top, dim), Alpha(top, dim), Alpha(PxWarChrome.Darken(accent, 0.4f), dim), Alpha(PxWarChrome.Darken(accent, 0.4f), dim));
				}

				for (var y = pip.Y + 2; y < pip.Bottom; y += 3)
					WidgetUtils.FillRectWithColor(new Rectangle(pip.X, y, pip.Width, 1), Color.FromArgb(70, 0, 0, 0));
			}
		}

		void DrawCap(SpriteFont font, long now)
		{
			var r = capRect;
			var hover = Ui.MouseOverWidget == this && r.Contains(Viewport.LastMousePos);
			var threat = order.Any(e => e.State is RailState.Imminent or RailState.Armed);
			var ready = order.Count(e => e.Own && e.State == RailState.Ready);
			var pulse = PxWarChrome.Pulse(threat ? 500 : 900);

			var rim = SteelColor;
			var glow = 0f;
			if (fold > 0.5f && threat)
			{
				rim = PxWarChrome.Lerp(PxWarChrome.Darken(PxWarChrome.Hostile, 0.4f), PxWarChrome.Hostile, pulse);
				glow = 0.3f + 0.5f * pulse;
			}
			else if (fold > 0.5f && ready > 0)
			{
				rim = PxWarChrome.Lerp(PxWarChrome.Darken(PxWarChrome.Friendly, 0.35f), PxWarChrome.Friendly, pulse);
				glow = 0.3f + 0.4f * pulse;
			}

			if (hover)
				rim = PxWarChrome.Lerp(rim, Color.White, 0.3f);

			if (glow > 0)
				PxWarChrome.FillPlate(r.InflateBy(2, 2, 2, 2), 5, Alpha(rim, glow * 0.5f), Alpha(rim, glow * 0.5f));

			PxWarChrome.FillPlate(r, 4, rim, PxWarChrome.Darken(rim, 0.45f));
			PxWarChrome.FillPlate(r.InflateBy(-1, -1, -1, -1), 3, Color.FromArgb(250, 54, 58, 49), Color.FromArgb(250, 26, 28, 23));

			// Chevron points the way the rail will move
			var color = hover ? Color.White : PxWarChrome.Stencil;
			var cx = r.X + SpineWidth / 2f;
			var cy = r.Y + r.Height / 2f;
			var dir = 1 - 2 * Ease(fold);
			Game.Renderer.RgbaColorRenderer.FillRect(new float3(cx - 2 * dir, cy, 0), new float3(cx + 2 * dir, cy - 3, 0),
				new float3(cx + 2 * dir, cy + 3, 0), new float3(cx - 2 * dir, cy, 0), color);

			var reveal = Math.Clamp((r.Width - 40) / 20f, 0, 1);
			if (reveal <= 0)
				return;

			Game.Renderer.EnableScissor(r);
			var h = font.Measure(capText).Y;
			PxWarChrome.DrawSpaced(font, capText, r.X + SpineWidth + 3, r.Y + (r.Height - h) / 2, 2, Alpha(color, reveal));
			Game.Renderer.DisableScissor();
		}

		void DrawIcon(Sprite sprite, PaletteReference palette, Rectangle screen)
		{
			Game.Renderer.EnableScissor(screen);
			var scale = Math.Max(screen.Width / sprite.Size.X, screen.Height / sprite.Size.Y);
			Game.Renderer.EnableAntialiasingFilter();
			WidgetUtils.DrawSpriteCentered(sprite, palette, new float2(screen.X + screen.Width / 2f, screen.Y + screen.Height / 2f), scale);
			Game.Renderer.DisableAntialiasingFilter();
			Game.Renderer.DisableScissor();
		}

		static void DrawScanlines(Rectangle screen, int alpha)
		{
			for (var y = screen.Y + 1; y < screen.Bottom; y += 3)
				WidgetUtils.FillRectWithColor(new Rectangle(screen.X, y, screen.Width, 1), Color.FromArgb(alpha, 0, 0, 0));
		}

		void DrawOwnTile(Rectangle r, Entry e, SpriteFont labelFont, SpriteFont digitFont, long now)
		{
			var p = e.Power;
			var icon = e.Icon;
			var hover = hovered == e;
			var readyPulse = PxWarChrome.Pulse(900);
			var custom = p.IconOverlayTextOverride();

			var rim = e.State switch
			{
				RailState.Ready => PxWarChrome.Lerp(PxWarChrome.Darken(PxWarChrome.Friendly, 0.35f), PxWarChrome.Friendly, readyPulse),
				RailState.Hold => PxWarChrome.Darken(PxWarChrome.Hazard, 0.35f),
				_ => SteelColor,
			};

			if (hover)
				rim = PxWarChrome.Lerp(rim, Color.White, 0.3f);

			DrawPing(r, e, now);
			PxWarChrome.DrawSteelPlate(r, Cut, rim, e.State == RailState.Ready ? 0.3f + 0.6f * readyPulse : 0, PxWarChrome.Friendly);

			var screen = r.InflateBy(-3, -3, -3, -3);
			PxWarChrome.DrawWell(screen);
			DrawIcon(icon.Sprite, icon.Palette, screen);

			Game.Renderer.EnableScissor(screen);
			if (e.State == RailState.Hold)
			{
				WidgetUtils.FillRectWithColor(screen, Color.FromArgb(150, 10, 10, 8));
				PxWarChrome.DrawHazard(new Rectangle(screen.X, screen.Y + screen.Height / 2 - 8, screen.Width, 10), (int)(now / 60), 150);
			}
			else if (e.State == RailState.Charging)
			{
				// Shutter closes from the top and opens as the charge builds up
				var h = (int)((screen.Height - 10) * (1 - Charge(p)));
				if (h > 0)
				{
					WidgetUtils.FillRectWithColor(new Rectangle(screen.X, screen.Y, screen.Width, h), Color.FromArgb(170, 6, 8, 6));
					WidgetUtils.FillRectWithColor(new Rectangle(screen.X, screen.Y + h - 1, screen.Width, 1), Color.FromArgb(210, PxWarChrome.Amber));
					WidgetUtils.FillRectWithColor(new Rectangle(screen.X, screen.Y + h, screen.Width, 3), Color.FromArgb(45, PxWarChrome.Amber));
				}
			}
			else if (e.State == RailState.Ready)
			{
				var sweep = now % 1800 / 1800f;
				var x = screen.X - 22 + (int)((screen.Width + 44) * sweep);
				Game.Renderer.RgbaColorRenderer.FillRect(new float3(x, screen.Bottom, 0), new float3(x + 8, screen.Bottom, 0),
					new float3(x + 20, screen.Y, 0), new float3(x + 12, screen.Y, 0), Color.FromArgb(55, 255, 255, 255));
			}

			DrawScanlines(screen, 18);
			Game.Renderer.DisableScissor();

			if (e.State == RailState.Ready)
				PxWarChrome.DrawBorder(screen, Color.FromArgb((int)(70 + 150 * readyPulse), PxWarChrome.Friendly), 1);

			// Hotkey tag
			var key = icon.Hotkey?.GetValue();
			if (key != null && key.Value.IsValid())
			{
				var text = key.Value.DisplayString();
				var size = labelFont.Measure(text);
				var tag = new Rectangle(screen.X, screen.Y, size.X + 4, size.Y);
				WidgetUtils.FillRectWithColor(tag, Color.FromArgb(210, 10, 11, 9));
				labelFont.DrawText(text, new float2(tag.X + 2, tag.Y), Color.FromArgb(210, PxWarChrome.Stencil));
			}

			// Status strip across the bottom of the screen
			var strip = new Rectangle(screen.X, screen.Bottom - 11, screen.Width, 11);
			WidgetUtils.FillRectWithColor(strip, Color.FromArgb(215, 7, 8, 6));
			if (custom != null)
				DrawCentered(labelFont, custom.ToUpperInvariant(), strip, PxWarChrome.Stencil, 1);
			else if (e.State == RailState.Ready)
				DrawCentered(labelFont, ReadyText, strip, now / 500 % 2 == 0 ? PxWarChrome.Friendly : Color.FromArgb(230, 255, 255, 255), 2);
			else if (e.State == RailState.Hold)
				DrawCentered(labelFont, HoldText, strip, now / 600 % 2 == 0 ? PxWarChrome.Hazard : PxWarChrome.Darken(PxWarChrome.Hazard, 0.4f), 1);
			else
			{
				var time = WidgetUtils.FormatTime(p.RemainingTicks, false, world.Timestep);
				var size = digitFont.Measure(time);
				digitFont.DrawTextWithContrast(time, new float2(strip.X + (strip.Width - size.X) / 2, strip.Y + (strip.Height - size.Y) / 2),
					PxWarChrome.Amber, Color.FromArgb(70, PxWarChrome.Amber), 1);
			}

			if (e.State == RailState.Charging)
				DrawTrace(r, Cut, Charge(p), PxWarChrome.Amber);
		}

		void DrawThreatTile(Rectangle r, Entry e, SpriteFont labelFont, SpriteFont digitFont, long now)
		{
			var p = e.Power;
			var accent = Accent(e);
			var hot = e.State is RailState.Imminent or RailState.Armed;
			var pulse = PxWarChrome.Pulse(hot ? 500 : 1100);

			var rim = e.Hostile ? PxWarChrome.Darken(PxWarChrome.Hostile, hot ? 0.1f + 0.35f * (1 - pulse) : 0.5f)
				: PxWarChrome.Darken(PxWarChrome.Friendly, e.State == RailState.AllyReady ? 0.2f : 0.45f);
			if (hovered == e)
				rim = PxWarChrome.Lerp(rim, Color.White, 0.3f);

			var glow = e.State == RailState.Armed ? (now / 250 % 2 == 0 ? 1f : 0.35f) : hot ? pulse : 0;

			DrawPing(r, e, now);
			PxWarChrome.DrawSteelPlate(r, Cut - 1, rim, glow, PxWarChrome.Hostile);

			var screen = r.InflateBy(-3, -3, -3, -3);
			PxWarChrome.DrawWell(screen);
			DrawIcon(ThreatIcon(p), worldRenderer.Palette(p.Info.IconPalette), screen);
			Game.Renderer.EnableScissor(screen);
			WidgetUtils.FillRectWithColor(screen, Color.FromArgb(hot ? 90 : 135, e.Hostile ? 28 : 6, 6, 4));
			DrawScanlines(screen, 22);
			Game.Renderer.DisableScissor();

			// Owner colour notch
			var oc = e.Owner.Color;
			WidgetUtils.FillRectWithColor(new Rectangle(screen.X, screen.Y + 3, 3, screen.Height - 3), oc, oc, PxWarChrome.Darken(oc, 0.5f), PxWarChrome.Darken(oc, 0.5f));

			var strip = new Rectangle(screen.X + 3, screen.Bottom - 12, screen.Width - 3, 12);
			WidgetUtils.FillRectWithColor(strip, hot ? Color.FromArgb(225, (int)(90 + 50 * pulse), 12, 8) : Color.FromArgb(215, 14, 7, 5));
			if (e.State is RailState.Armed or RailState.AllyReady)
				DrawCentered(labelFont, e.State == RailState.Armed ? FluentProvider.GetMessage(FlagArmed) : ReadyText, strip,
					now / 250 % 2 == 0 ? Color.White : accent, 2);
			else
			{
				var time = WidgetUtils.FormatTime(p.RemainingTicks, false, world.Timestep);
				var size = digitFont.Measure(time);
				var color = hot ? Color.White : e.Hostile ? Color.FromArgb(255, 200, 184) : Color.FromArgb(210, 255, 200);
				digitFont.DrawTextWithContrast(time, new float2(strip.X + (strip.Width - size.X) / 2, strip.Y + (strip.Height - size.Y) / 2),
					color, Color.FromArgb(80, accent), 1);
			}

			if (e.State is RailState.Hostile or RailState.Imminent or RailState.Ally)
				DrawTrace(r, Cut - 1, Charge(p), accent);
		}

		/// <summary>Charge drawn as a lit trace running clockwise around the plate rim from the top centre.</summary>
		static void DrawTrace(Rectangle r, int cut, float fraction, Color color)
		{
			if (fraction <= 0)
				return;

			var x0 = r.X + 0.5f;
			var y0 = r.Y + 0.5f;
			var x1 = r.Right - 0.5f;
			var y1 = r.Bottom - 0.5f;
			var pts = new[]
			{
				new float2((x0 + x1) / 2, y0), new float2(x1, y0), new float2(x1, y1 - cut), new float2(x1 - cut, y1),
				new float2(x0, y1), new float2(x0, y0 + cut), new float2(x0 + cut, y0), new float2((x0 + x1) / 2, y0),
			};

			var total = 0f;
			for (var i = 1; i < pts.Length; i++)
				total += (pts[i] - pts[i - 1]).Length;

			var cr = Game.Renderer.RgbaColorRenderer;
			var left = total * Math.Clamp(fraction, 0, 1);
			var head = pts[0];
			for (var i = 1; i < pts.Length && left > 0; i++)
			{
				var a = pts[i - 1];
				var b = pts[i];
				var len = (b - a).Length;
				var end = left >= len ? b : a + (b - a) * (left / len);
				cr.DrawLine(new float3(a, 0), new float3(end, 0), 2, color);
				head = end;
				left -= len;
			}

			// Glowing head on the trace
			var glow = PxWarChrome.Pulse(400);
			cr.FillRect(new float3(head.X - 3, head.Y - 3, 0), new float3(head.X + 3, head.Y + 3, 0), Color.FromArgb((int)(60 + 60 * glow), color), BlendMode.Additive);
			cr.FillRect(new float3(head.X - 1.5f, head.Y - 1.5f, 0), new float3(head.X + 1.5f, head.Y + 1.5f, 0), PxWarChrome.Lerp(color, Color.White, 0.6f));
		}

		/// <summary>Two outlines ripple out of a tile when its state changes.</summary>
		void DrawPing(Rectangle r, Entry e, long now)
		{
			var age = now - e.PingAt;
			if (age < 0 || age > 1100)
				return;

			var color = Accent(e);
			for (var k = 0; k < 2; k++)
			{
				var t = (age - k * 280) / 650f;
				if (t <= 0 || t >= 1)
					continue;

				var grow = (int)(2 + 12 * Ease(t));
				PxWarChrome.DrawBorder(r.InflateBy(grow, grow, grow, grow), Alpha(color, (1 - t) * 0.85f), 2);
			}
		}

		void DrawDrawer(Rectangle tile, Entry e, SpriteFont nameFont, SpriteFont smallFont, SpriteFont digitFont, long now)
		{
			var t = Ease(e.Drawer);
			var p = e.Power;
			var accent = Accent(e);
			var alerting = e.AlertUntil > now;
			// Wide enough for the whole (letter-spaced) name beside the widest readout, so a state change never
			// resizes it; very long names are cut to fit
			var fullName = p.Name.ToUpperInvariant();
			var readoutMax = Math.Max(Math.Max(PxWarChrome.SpacedWidth(smallFont, ReadyText, 2), PxWarChrome.SpacedWidth(smallFont, HoldText, 2)),
				digitFont.Measure("00:00").X);
			var width = Math.Clamp(PxWarChrome.SpacedWidth(nameFont, fullName, 1) + readoutMax + 30, DrawerWidth, MaxDrawerWidth);
			var d = new Rectangle(tile.Right + 6, tile.Y + (tile.Height - DrawerHeight) / 2, width, DrawerHeight);
			var cr = Game.Renderer.RgbaColorRenderer;

			// Wipe open from the tile edge, with a bright leading edge
			var wipe = (int)((width + 8) * t);
			Game.Renderer.EnableScissor(new Rectangle(d.X - 5, d.Y - 4, wipe, d.Height + 8));

			PxWarChrome.FillPlate(new Rectangle(d.X + 2, d.Y + 3, d.Width, d.Height), 7, Color.FromArgb(80, 0, 0, 0), Color.FromArgb(120, 0, 0, 0));
			if (alerting)
				PxWarChrome.FillPlate(d.InflateBy(2, 2, 2, 2), 8, Alpha(accent, 0.25f + 0.25f * PxWarChrome.Pulse(500)), Alpha(accent, 0.15f));

			PxWarChrome.FillPlate(d, 7, Alpha(accent, 0.8f), PxWarChrome.Darken(accent, 0.6f));
			PxWarChrome.FillPlate(d.InflateBy(-1, -1, -1, -1), 6, Color.FromArgb(248, 40, 43, 37), Color.FromArgb(248, 15, 16, 14));
			WidgetUtils.FillRectWithColor(new Rectangle(d.X + 1, d.Y + 7, 2, d.Height - 8), accent);
			cr.FillRect(new float3(d.X - 5, d.Y + d.Height / 2f, 0), new float3(d.X, d.Y + d.Height / 2f - 5, 0),
				new float3(d.X, d.Y + d.Height / 2f + 5, 0), new float3(d.X - 5, d.Y + d.Height / 2f, 0), accent);

			// Right-hand readout: time, or a state word
			var word = e.State switch
			{
				RailState.Ready or RailState.AllyReady => ReadyText,
				RailState.Hold => HoldText,
				RailState.Armed => FluentProvider.GetMessage(FlagArmed),
				_ => null,
			};

			int readoutW;
			if (word != null)
			{
				readoutW = PxWarChrome.SpacedWidth(smallFont, word, 2);
				var blink = now / 500 % 2 == 0;
				PxWarChrome.DrawSpaced(smallFont, word, d.Right - readoutW - 9, d.Y + 6, 2, blink ? accent : Color.FromArgb(230, 255, 255, 255));
			}
			else
			{
				var time = WidgetUtils.FormatTime(p.RemainingTicks, false, world.Timestep);
				readoutW = digitFont.Measure(time).X;
				digitFont.DrawTextWithContrast(time, new float2(d.Right - readoutW - 9, d.Y + 3),
					PxWarChrome.Lerp(accent, Color.White, 0.15f), Color.FromArgb(70, accent), 1);
			}

			var name = FitSpaced(fullName, d.Width - Math.Max(readoutW, readoutMax) - 28, nameFont, 1);
			PxWarChrome.DrawSpaced(nameFont, name, d.X + 9, d.Y + 5, 1, PxWarChrome.Stencil);

			// Owner line: tag chip, player name, and the alert flag or hotkey on the right
			var line2 = d.Y + 20;
			var tag = FluentProvider.GetMessage(e.Own ? TagOwn : e.Hostile ? TagHostile : TagAlly);
			var tagSize = smallFont.Measure(tag);
			var chip = new Rectangle(d.X + 9, line2, tagSize.X + 8, tagSize.Y + 1);
			WidgetUtils.FillRectWithColor(chip, PxWarChrome.Darken(e.Hostile ? PxWarChrome.Hostile : PxWarChrome.Friendly, 0.55f));
			smallFont.DrawText(tag, new float2(chip.X + 4, chip.Y), e.Hostile ? Color.FromArgb(255, 210, 200) : Color.FromArgb(220, 255, 210));

			var right = d.Right - 9;
			if (alerting && e.AlertText != null)
			{
				var w = PxWarChrome.SpacedWidth(smallFont, e.AlertText, 2);
				var flag = new Rectangle(right - w - 8, line2, w + 8, tagSize.Y + 1);
				var on = now / 300 % 2 == 0;
				WidgetUtils.FillRectWithColor(flag, on ? accent : PxWarChrome.Darken(accent, 0.5f));
				PxWarChrome.DrawSpaced(smallFont, e.AlertText, flag.X + 4, flag.Y, 2, on ? Color.FromArgb(255, 12, 13, 11) : accent);
				right = flag.X - 4;
			}
			else if (e.Own && e.Icon.Hotkey?.GetValue() is Hotkey key && key.IsValid())
			{
				var text = key.DisplayString();
				var w = smallFont.Measure(text).X;
				var box = new Rectangle(right - w - 6, line2, w + 6, tagSize.Y + 1);
				PxWarChrome.DrawBorder(box, Color.FromArgb(120, PxWarChrome.Stencil), 1);
				smallFont.DrawText(text, new float2(box.X + 3, box.Y), Color.FromArgb(200, PxWarChrome.Stencil));
				right = box.X - 4;
			}

			var playerName = WidgetUtils.TruncateText(e.Owner.ResolvedPlayerName, Math.Max(0, right - chip.Right - 5), smallFont);
			smallFont.DrawTextWithShadow(playerName, new float2(chip.Right + 5, line2), e.Owner.Color, Color.FromArgb(200, 0, 0, 0), 1);

			PxWarChrome.DrawSegments(new Rectangle(d.X + 9, d.Bottom - 6, d.Width - 20, 2), Charge(p), accent, 4);

			if (t < 1)
			{
				var edge = d.X - 5 + wipe;
				WidgetUtils.FillRectWithColor(new Rectangle(edge - 2, d.Y - 2, 2, d.Height + 4), Alpha(Color.White, 0.8f * (1 - t)));
				WidgetUtils.FillRectWithColor(new Rectangle(edge - 6, d.Y - 2, 4, d.Height + 4), Alpha(accent, 0.5f * (1 - t)));
			}

			Game.Renderer.DisableScissor();
		}

		// Letter-spaced text cut with an ellipsis to fit the width (TruncateText ignores the spacing)
		static string FitSpaced(string text, int width, SpriteFont font, int spacing)
		{
			if (PxWarChrome.SpacedWidth(font, text, spacing) <= width)
				return text;

			for (var n = text.Length - 1; n > 0; n--)
			{
				var cut = text[..n].TrimEnd() + "…";
				if (PxWarChrome.SpacedWidth(font, cut, spacing) <= width)
					return cut;
			}

			return "";
		}

		Sprite ThreatIcon(SupportPowerInstance p)
		{
			var key = p.Info.IconImage + "/" + p.Info.Icon;
			if (threatIcons.TryGetValue(key, out var sprite))
				return sprite;

			var anim = new Animation(world, p.Info.IconImage);
			anim.Play(p.Info.Icon);
			return threatIcons[key] = anim.Image;
		}

		static void DrawCentered(SpriteFont font, string text, Rectangle r, Color color, int spacing)
		{
			var w = PxWarChrome.SpacedWidth(font, text, spacing);
			var h = font.Measure(text).Y;
			PxWarChrome.DrawSpaced(font, text, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, spacing, color);
		}

		Entry HitTest(int2 pos)
		{
			foreach (var e in order)
				if (e.Offset < 0.35f && e.Rect.Contains(pos))
					return e;

			return null;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			hovered = HitTest(mi.Location);
			if (folded && spineRect.Contains(mi.Location))
				hoverPeek = true;

			if (mi.Event != MouseInputEvent.Down)
				return false;

			if (mi.Button == MouseButton.Left && capRect.Contains(mi.Location))
			{
				folded = sessionFolded = !folded;
				hoverPeek = false;
				Game.Sound.PlayNotification(Game.ModData.DefaultRules, null, "Sounds", ChromeMetrics.Get<string>("ClickSound"), null);
				return true;
			}

			if (mi.Button == MouseButton.Left && hovered != null && hovered.Own)
				ClickIcon(hovered.Icon);

			return true;
		}

		public override void MouseExited()
		{
			hovered = null;
			hoverPeek = false;
		}
	}
}

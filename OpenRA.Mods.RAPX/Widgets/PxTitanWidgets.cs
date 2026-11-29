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
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// The look of a titan choice (lobby TITAN column, art from artsrc/px-ui/make_titan_art.py): reads the titan id from
	/// a sibling ImageWidget (set by LobbyUtils) and draws its portrait or banner, its accent colour and its lines from
	/// PxTitanSpawner. Button: the row's dropdown. Card: picker entry (a tall character-select card for a titan, with
	/// stat bars and ability tags read from its actor rules; a slim portrait row for None and Random).
	/// </summary>
	public class PxTitanDecorWidget : Widget
	{
		public enum DecorMode { Button, Card }

		public readonly DecorMode Mode = DecorMode.Button;

		[Desc("Id of the sibling ImageWidget whose image name is the titan id (empty = none).")]
		public readonly string PortraitWidget = "PORTRAIT";

		public readonly int2 PortraitSize = new(48, 32);
		public readonly string SubtitleFont = "PXSidebarSmall";
		public readonly string SpecialFont = "PXSmall";
		public readonly string NameFont = "PXDisplay";
		public readonly string SlimNameFont = "PXButton";
		public readonly string StatFont = "PXSidebarSmall";
		public readonly string DigitFont = "PXDigitsSmall";

		static readonly Color Gold = Color.FromArgb(255, 209, 102);
		static readonly Color NoneColor = Color.FromArgb(110, 111, 120);
		static readonly Color RandomColor = Color.FromArgb(255, 140, 170);

		readonly ModData modData;
		PxTitanSpawnerInfo info;

		[ObjectCreator.UseCtor]
		public PxTitanDecorWidget(ModData modData)
		{
			this.modData = modData;
			IgnoreMouseOver = true;
		}

		protected PxTitanDecorWidget(PxTitanDecorWidget other)
			: base(other)
		{
			modData = other.modData;
			Mode = other.Mode;
			PortraitWidget = other.PortraitWidget;
			PortraitSize = other.PortraitSize;
			SubtitleFont = other.SubtitleFont;
			SpecialFont = other.SpecialFont;
			NameFont = other.NameFont;
			SlimNameFont = other.SlimNameFont;
			StatFont = other.StatFont;
			DigitFont = other.DigitFont;
			IgnoreMouseOver = true;
		}

		public override Widget Clone() { return new PxTitanDecorWidget(this); }

		public override bool HandleMouseInput(MouseInput mi) { return false; }

		PxTitanSpawnerInfo Info => info ??= modData.DefaultRules.Actors[SystemActors.World].TraitInfoOrDefault<PxTitanSpawnerInfo>();

		public static bool IsTitan(string id) => !string.IsNullOrEmpty(id) && id != "none" && id != "random";

		// Subtitles/Specials are English in rules/titans.yaml; tools/lang/l10n.py collects them for translation
		string Line(Dictionary<string, string> lines, string id, string fallback) =>
			Info != null && lines.TryGetValue(id, out var s) ? PxText.T(s).Replace("\n", "\\n") : fallback;

		Color Accent(string id) =>
			Info != null && Info.Colors.TryGetValue(id, out var c) ? c : id == "random" ? RandomColor : id == "none" ? NoneColor : Gold;

		/// <summary>Name, one-line specials and accent of this choice, for the picker's detail strip.</summary>
		public (string Id, string Name, string Line, Color Accent) Summary()
		{
			var id = Parent.GetOrNull<ImageWidget>(PortraitWidget)?.GetImageName();
			if (string.IsNullOrEmpty(id))
				id = "none";
			var name = Parent.GetOrNull<LabelWidget>("LABEL")?.GetText() ?? "";
			var line = Info == null ? "" : Line(Info.Specials, id, "").Replace("\\n", "  ·  ");
			return (id, name, line, Accent(id));
		}

		sealed class Stats
		{
			public int HP, Range, Speed;
			public bool AntiAir, Swims, Transforms;
		}

		static Ruleset statsRules;
		static Dictionary<string, Stats> stats;
		static Stats statsMax;

		/// <summary>Armour, reach and speed of every titan in the lobby list, from the actors' rules (so the bars follow
		/// any balance change), with the largest of each as the full bar.</summary>
		Stats StatsFor(string id)
		{
			var rules = modData.DefaultRules;
			if (stats == null || statsRules != rules)
			{
				statsRules = rules;
				stats = new Dictionary<string, Stats>();
				statsMax = new Stats();
				foreach (var (lobbyId, actorName) in Info?.Titans ?? new Dictionary<string, string>())
				{
					if (!rules.Actors.TryGetValue(actorName.ToLowerInvariant(), out var actor))
						continue;
					var arms = actor.TraitInfos<ArmamentInfo>().Where(a => a.WeaponInfo != null).ToList();
					var st = new Stats
					{
						HP = actor.TraitInfoOrDefault<HealthInfo>()?.HP ?? 0,
						Range = arms.Select(a => a.WeaponInfo.Range.Length).DefaultIfEmpty(0).Max(),
						Speed = actor.TraitInfoOrDefault<MobileInfo>()?.Speed ?? 0,
						AntiAir = arms.Any(a => a.WeaponInfo.ValidTargets.Contains("AirborneActor") || a.WeaponInfo.ValidTargets.Contains("Air")),
						Swims = actor.TraitInfoOrDefault<MobileInfo>()?.Locomotor == "titanswim",
						Transforms = actor.HasTraitInfo<Traits.PxTransformerInfo>()
					};
					stats[lobbyId] = st;
					statsMax.HP = Math.Max(statsMax.HP, st.HP);
					statsMax.Range = Math.Max(statsMax.Range, st.Range);
					statsMax.Speed = Math.Max(statsMax.Speed, st.Speed);
				}
			}

			return stats.TryGetValue(id, out var s) ? s : null;
		}

		static string ShortHP(int hp) =>
			hp >= 1000000 ? (hp / 1000000f).ToString("0.##", CultureInfo.InvariantCulture) + "M"
			: hp >= 1000 ? (hp / 1000).ToString(CultureInfo.InvariantCulture) + "K" : hp.ToString(CultureInfo.InvariantCulture);

		void DrawCard(Rectangle rb, string id, string name, string subtitle, Color accent, bool selected, bool hover)
		{
			var card = ChromeProvider.TryGetImage("px-titans", "card-" + id);
			if (card != null)
				WidgetUtils.DrawSprite(card, new float2(rb.X, rb.Y), new float2(rb.Width, rb.Height));

			// The chosen card stands out: the others sit back a little until hovered; hover lights the card from the top
			if (!selected && !hover)
				WidgetUtils.FillRectWithColor(rb, Color.FromArgb(70, 0, 0, 0));
			if (hover)
			{
				var lit = Color.FromArgb(34, accent.R, accent.G, accent.B);
				var none = Color.FromArgb(0, accent.R, accent.G, accent.B);
				WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Y, rb.Width, rb.Height / 2), lit, lit, none, none);
			}

			// Top left: the card number on an accent tick
			var index = (Info?.Titans.Keys.ToList().IndexOf(id) ?? -1) + 1;
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X + 12, rb.Y + 12, 3, 16), accent);
			var digits = Game.Renderer.Fonts[DigitFont];
			digits.DrawTextWithShadow(index.ToString("00", CultureInfo.InvariantCulture), new float2(rb.X + 20, rb.Y + 12), Lighter(accent), Color.Black, 1);

			// Bottom up: ability tags, three stat bars, the role, the name
			const int Pad = 14;
			var x = rb.X + Pad;
			var inner = rb.Width - 2 * Pad;
			var st = StatsFor(id);
			var tagFont = Game.Renderer.Fonts[StatFont];
			var y = rb.Bottom - Pad - 18;
			if (st != null)
			{
				var tags = new List<string>();
				if (st.AntiAir)
					tags.Add(PxText.T("ANTI-AIR"));
				if (st.Swims)
					tags.Add(PxText.T("SWIMS"));
				if (st.Transforms)
					tags.Add(PxText.T("TRANSFORMS"));
				var tx = x;
				foreach (var tag in tags)
				{
					var tw = tagFont.Measure(tag).X + 12;
					if (tx + tw > rb.Right - Pad)
						break;
					WidgetUtils.FillRectWithColor(new Rectangle(tx, y, tw, 18), Color.FromArgb(60, accent.R, accent.G, accent.B));
					DrawFrame(new Rectangle(tx, y, tw, 18), Color.FromArgb(170, accent.R, accent.G, accent.B), 1);
					tagFont.DrawText(tag, new float2(tx + 6, y + 9 - tagFont.Measure(tag).Y / 2), Lighter(accent));
					tx += tw + 6;
				}

				y -= 10 + 3 * 16;
				var rows = new[]
				{
					(PxText.T("ARMOUR"), st.HP, statsMax.HP, ShortHP(st.HP)),
					(PxText.T("RANGE"), st.Range, statsMax.Range, (st.Range / 1024).ToString(CultureInfo.InvariantCulture)),
					(PxText.T("SPEED"), st.Speed, statsMax.Speed, st.Speed.ToString(CultureInfo.InvariantCulture)),
				};
				const int ValueWidth = 38;
				foreach (var (label, value, max, text) in rows)
				{
					tagFont.DrawText(label, new float2(x, y + 1), Color.FromArgb(160, 162, 172));
					digits.DrawText(text, new float2(rb.Right - Pad - digits.Measure(text).X, y), Color.FromArgb(225, 226, 232));
					var bx = x + 58;
					var bw = inner - 58 - ValueWidth - 6;
					const int Segments = 10;
					var seg = (bw - (Segments - 1) * 2) / Segments;
					var filled = max > 0 ? Math.Max(1, (int)Math.Round(Segments * (float)value / max)) : 0;
					for (var i = 0; i < Segments; i++)
						WidgetUtils.FillRectWithColor(new Rectangle(bx + i * (seg + 2), y + 6, seg, 5),
							i < filled ? (i == filled - 1 ? Lighter(accent) : accent) : Color.FromArgb(38, 255, 255, 255));
					y += 16;
				}

				y -= 3 * 16;
			}

			var sub = Game.Renderer.Fonts[SubtitleFont];
			y -= 8 + sub.Measure("A").Y;
			sub.DrawTextWithShadow(WidgetUtils.TruncateText(subtitle.ToUpperInvariant(), inner, sub), new float2(x, y), Lighter(accent), Color.Black, 1);
			var nameFont = Game.Renderer.Fonts[NameFont];
			y -= 4 + nameFont.Measure("A").Y;
			nameFont.DrawTextWithShadow(WidgetUtils.TruncateText(name.ToUpperInvariant(), inner, nameFont), new float2(x, y), Color.White, Color.Black, 2);

			// Frame: an accent border with a soft outer glow when chosen, a light edge on hover, a faint keyline otherwise
			if (selected)
			{
				for (var i = 1; i <= 6; i++)
					DrawFrame(new Rectangle(rb.X - i, rb.Y - i, rb.Width + 2 * i, rb.Height + 2 * i), Color.FromArgb(70 - 11 * i, accent.R, accent.G, accent.B), 1);
				DrawFrame(rb, accent, 2);
				WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Y, rb.Width, 4), accent);
				var c = new float2(rb.Right - 20, rb.Y + 22);
				WidgetUtils.FillEllipseWithColor(new Rectangle((int)c.X - 11, (int)c.Y - 11, 22, 22), accent);
				var tick = ChromeProvider.TryGetImage("px-lobby-icons", "tick");
				if (tick != null)
					WidgetUtils.DrawSprite(tick, c - 0.5f * tick.Size.XY);
			}
			else
				DrawFrame(rb, hover ? Color.FromArgb(210, 255, 255, 255) : Color.FromArgb(60, 255, 255, 255), 1);
		}

		static void DrawFrame(Rectangle r, Color c, int t)
		{
			WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y, r.Width, t), c);
			WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Bottom - t, r.Width, t), c);
			WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y + t, t, r.Height - 2 * t), c);
			WidgetUtils.FillRectWithColor(new Rectangle(r.Right - t, r.Y + t, t, r.Height - 2 * t), c);
		}

		public override void Draw()
		{
			var rb = Parent.RenderBounds;
			var image = Parent.GetOrNull<ImageWidget>(PortraitWidget);
			var id = image?.GetImageName();
			if (string.IsNullOrEmpty(id))
				id = "none";

			var accent = Accent(id);
			var subtitle = Info == null ? "" : Line(Info.Subtitles, id, id == "none" ? PxText.T("NO TITAN") : id == "random" ? PxText.T("SURPRISE") : PxText.T("TITAN"));

			if (Mode == DecorMode.Button)
			{
				// Like the nation box: accent bar, portrait, the engine's name label, the subtitle in the accent colour
				WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Y + 2, 3, rb.Height - 4), accent);
				var portrait = ChromeProvider.TryGetImage("px-titans", "portrait-" + id);
				var py = rb.Y + (rb.Height - PortraitSize.Y) / 2;
				if (portrait != null)
				{
					WidgetUtils.FillRectWithColor(new Rectangle(rb.X + 9, py + 2, PortraitSize.X, PortraitSize.Y), Color.FromArgb(140, 0, 0, 0));
					WidgetUtils.DrawSprite(portrait, new float2(rb.X + 8, py), PortraitSize);
				}

				var font = Game.Renderer.Fonts[SubtitleFont];
				var x = rb.X + PortraitSize.X + 16;
				var text = WidgetUtils.TruncateText(subtitle.ToUpperInvariant(), rb.Right - x - 26, font);
				font.DrawText(text, new float2(x, rb.Bottom - font.Measure(text).Y - 6), Lighter(accent));
				return;
			}

			// Card. A titan: the tall character-select card; None and Random: a slim portrait row
			var selected = Parent is ScrollItemWidget item && item.IsSelected();
			var name = Parent.GetOrNull<LabelWidget>("LABEL")?.GetText() ?? "";
			var hover = Ui.MouseOverWidget == Parent || (Ui.MouseOverWidget != null && Ui.MouseOverWidget.Parent == Parent);
			if (IsTitan(id))
			{
				DrawCard(rb, id, name, subtitle, accent, selected, hover);
				return;
			}

			// None / Random: a slim portrait row
			{
				var portrait = ChromeProvider.TryGetImage("px-titans", "portrait-" + id);
				var py = rb.Y + (rb.Height - PortraitSize.Y) / 2;
				if (portrait != null)
					WidgetUtils.DrawSprite(portrait, new float2(rb.X + 8, py), PortraitSize);

				var x = rb.X + PortraitSize.X + 20;
				Game.Renderer.Fonts[SlimNameFont].DrawText(name, new float2(x, rb.Y + 8), Color.White);
				var line = (Info == null ? "" : Line(Info.Specials, id, subtitle)).Replace("\\n", " ");
				var sf = Game.Renderer.Fonts[SpecialFont];
				sf.DrawText(WidgetUtils.TruncateText(line, rb.Right - x - 36, sf), new float2(x, rb.Y + 31), Lighter(accent));
			}

			// Frame: the accent colour when chosen, a soft light edge on hover
			var edge = selected ? accent : hover ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255);
			var t = selected ? 2 : 1;
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Y, rb.Width, t), edge);
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Bottom - t, rb.Width, t), edge);
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X, rb.Y, t, rb.Height), edge);
			WidgetUtils.FillRectWithColor(new Rectangle(rb.Right - t, rb.Y, t, rb.Height), edge);
			if (selected)
			{
				var c = new float2(rb.Right - 20, rb.Y + 20);
				WidgetUtils.FillEllipseWithColor(new Rectangle((int)c.X - 11, (int)c.Y - 11, 22, 22), accent);
				var tick = ChromeProvider.TryGetImage("px-lobby-icons", "tick");
				if (tick != null)
					WidgetUtils.DrawSprite(tick, c - 0.5f * tick.Size.XY);
			}
		}

		static Color Lighter(Color c) => Color.FromArgb(Math.Min(255, c.R + 60), Math.Min(255, c.G + 60), Math.Min(255, c.B + 60));
	}

	/// <summary>
	/// "Choose your titan": the lobby's titan dropdown as a character-select screen. Titans get tall cards side by side
	/// (up to CardsPerRow a row), a detail strip shows the hovered (or chosen) titan's specials in full, and None and
	/// Random share a slim row underneath. The cards are the TEMPLATE item LobbyUtils clones per option; the titan id
	/// comes from each card's PORTRAIT image.
	/// </summary>
	public class PxTitanPickerPanelWidget : ScrollPanelWidget
	{
		public readonly string Title = PxText.N("CHOOSE YOUR TITAN");
		public readonly string TitleFont = "PXDisplayLarge";
		public readonly string HintFont = "PXSmall";
		public readonly string Hint = PxText.N("One per player. It walks out at the start and cannot be rebuilt.");
		public readonly string CountFont = "PXSidebarSmall";
		public readonly string DetailNameFont = "PXButton";
		public readonly string DetailFont = "PXSmall";
		public readonly int Padding = 20;
		public readonly int TitleHeight = 78;
		public readonly int Gap = 12;
		public readonly int CardHeight = 340;
		public readonly int CardsPerRow = 4;
		public readonly int DetailHeight = 40;
		public readonly int SlimHeight = 56;

		[Desc("Widget the picker must stay inside (the lobby frame), and the margin kept from its edges.")]
		public readonly string Container = "SERVER_LOBBY";
		public readonly int ContainerInset = 16;

		int detailY;

		[ObjectCreator.UseCtor]
		public PxTitanPickerPanelWidget(ModData modData)
			: base(modData) { }

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			Layout = new CardLayout(this);
		}

		public override void Tick()
		{
			base.Tick();

			// Show every card (ShowDropDown caps the height for a list)
			if (Bounds.Height != ContentHeight)
			{
				Bounds.Height = ContentHeight;
				ScrollToTop();
			}

			// Stay inside the lobby frame (on a 1280-wide screen it fills the window edge to edge, so clamping to the
			// screen alone would put the cards over its border), else inside the screen. Checked every tick: the wide
			// card row overflows whatever the height.
			if (Parent != null)
			{
				var screen = Game.Renderer.Resolution;
				var frame = Ui.Root.GetOrNull(Container);
				var area = frame != null && frame.IsVisible() ? frame.RenderBounds : new Rectangle(0, 0, screen.Width, screen.Height);
				area = Rectangle.Intersect(area, new Rectangle(0, 0, screen.Width, screen.Height));
				var minX = area.X + ContainerInset - Parent.RenderOrigin.X;
				var minY = area.Y + ContainerInset - Parent.RenderOrigin.Y;
				var maxX = area.Right - ContainerInset - Bounds.Width - Parent.RenderOrigin.X;
				var maxY = area.Bottom - ContainerInset - Bounds.Height - Parent.RenderOrigin.Y;
				Bounds.X = Math.Max(minX, Math.Min(Bounds.X, maxX));
				Bounds.Y = Math.Max(minY, Math.Min(Bounds.Y, maxY));
			}
		}

		public override void DrawOuter()
		{
			base.DrawOuter();
			var rb = RenderBounds;
			var cards = Children.OfType<ScrollItemWidget>().Where(c => c.IsVisible()).ToList();
			var titans = cards.Count(c => PxTitanDecorWidget.IsTitan(c.GetOrNull<ImageWidget>("PORTRAIT")?.GetImageName()));

			// Header: the title on a gold bar, the hint, the count on the right, a rule underneath
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X + Padding, rb.Y + 18, 4, 28), Color.FromArgb(255, 209, 102));
			Game.Renderer.Fonts[TitleFont].DrawTextWithShadow(PxText.T(Title), new float2(rb.X + Padding + 14, rb.Y + 14), Color.White, Color.Black, 1);
			Game.Renderer.Fonts[HintFont].DrawText(PxText.T(Hint), new float2(rb.X + Padding + 14, rb.Y + 48), Color.FromArgb(150, 151, 160));
			var count = PxText.T("{0} TITANS").Replace("{0}", titans.ToString(CultureInfo.InvariantCulture));
			var cf = Game.Renderer.Fonts[CountFont];
			cf.DrawText(count, new float2(rb.Right - Padding - cf.Measure(count).X, rb.Y + 24), Color.FromArgb(150, 151, 160));
			WidgetUtils.FillRectWithColor(new Rectangle(rb.X + Padding, rb.Y + TitleHeight - 8, rb.Width - 2 * Padding, 1),
				Color.FromArgb(60, 255, 255, 255));

			// Detail strip: the card under the mouse, else the chosen one
			var focus = cards.FirstOrDefault(c => Ui.MouseOverWidget == c || (Ui.MouseOverWidget != null && Ui.MouseOverWidget.Parent == c))
				?? cards.FirstOrDefault(c => c.IsSelected());
			var decor = focus?.GetOrNull<PxTitanDecorWidget>("DECOR");
			if (decor == null)
				return;

			var (_, name, line, accent) = decor.Summary();
			var r = new Rectangle(rb.X + Padding, rb.Y + detailY, rb.Width - 2 * Padding, DetailHeight);
			var clear = Color.FromArgb(0, accent.R, accent.G, accent.B);
			var tint = Color.FromArgb(46, accent.R, accent.G, accent.B);
			WidgetUtils.FillRectWithColor(r, tint, clear, clear, tint);
			WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y, 3, r.Height), accent);
			var nf = Game.Renderer.Fonts[DetailNameFont];
			var df = Game.Renderer.Fonts[DetailFont];
			var label = name.ToUpperInvariant();
			nf.DrawTextWithShadow(label, new float2(r.X + 14, r.Y + (r.Height - nf.Measure(label).Y) / 2), Color.White, Color.Black, 1);
			var lx = r.X + 14 + nf.Measure(label).X + 16;
			var text = WidgetUtils.TruncateText(line, r.Right - lx - 12, df);
			var light = Color.FromArgb(Math.Min(255, accent.R + 70), Math.Min(255, accent.G + 70), Math.Min(255, accent.B + 70));
			df.DrawText(text, new float2(lx, r.Y + (r.Height - df.Measure(text).Y) / 2), light);
		}

		sealed class CardLayout : ILayout
		{
			readonly PxTitanPickerPanelWidget panel;

			public CardLayout(PxTitanPickerPanelWidget panel)
			{
				this.panel = panel;
			}

			// ScrollPanelWidget.AddChild asks for the new child's place before adding it to Children
			public void AdjustChild(Widget w) { Relayout(w); }

			public void AdjustChildren() { Relayout(null); }

			void Relayout(Widget added)
			{
				var p = panel;
				var children = p.Children.Where(c => c is ScrollItemWidget).ToList();
				if (added is ScrollItemWidget && !children.Contains(added))
					children.Add(added);
				var width = p.Bounds.Width - 2 * p.Padding;
				var big = children.Where(c => PxTitanDecorWidget.IsTitan(c.GetOrNull<ImageWidget>("PORTRAIT")?.GetImageName())).ToList();
				var slim = children.Except(big).ToList();

				// Tall cards, CardsPerRow a row at a fixed width; a short last row is centred
				var y = p.TitleHeight;
				var perRow = Math.Max(1, p.CardsPerRow);
				var cardWidth = (width - (perRow - 1) * p.Gap) / perRow;
				for (var row = 0; row * perRow < big.Count; row++)
				{
					var n = Math.Min(perRow, big.Count - row * perRow);
					var x0 = p.Padding + (width - (n * cardWidth + (n - 1) * p.Gap)) / 2;
					for (var i = 0; i < n; i++)
						Place(big[row * perRow + i], x0 + i * (cardWidth + p.Gap), y, cardWidth, p.CardHeight);
					y += p.CardHeight + p.Gap;
				}

				p.detailY = y;
				y += p.DetailHeight + p.Gap;

				var slimWidth = slim.Count > 0 ? (width - (slim.Count - 1) * p.Gap) / slim.Count : 0;
				for (var i = 0; i < slim.Count; i++)
					Place(slim[i], p.Padding + i * (slimWidth + p.Gap), y, slimWidth, p.SlimHeight);

				if (slim.Count > 0)
					y += p.SlimHeight + p.Gap;

				p.ContentHeight = y + p.Padding - p.Gap;
			}

			static void Place(Widget w, int x, int y, int width, int height)
			{
				w.Bounds.X = x;
				w.Bounds.Y = y;
				w.Bounds.Width = width;
				w.Bounds.Height = height;
			}
		}
	}
}

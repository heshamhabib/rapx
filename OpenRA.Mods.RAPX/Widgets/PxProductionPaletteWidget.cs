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
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// Production palette drawn as large cameo tiles: HD art (the `px-` prefixed icon sequence when the
	/// image defines one), a name plate, cost tag, clock-wipe progress, READY glow and a padlock for
	/// items that cannot be built. Input, hotkeys and tooltips are inherited unchanged.
	/// </summary>
	public class PxProductionPaletteWidget : ProductionPaletteWidget
	{
		[Desc("Prefix added to the Buildable icon sequence to find the large cameo.")]
		public readonly string LargeIconPrefix = "px-";

		public readonly string NameFont = "PXSidebarSmall";
		public readonly string ProgressFont = "PXDigitsTile";
		public readonly string SmallFont = "PXDigitsSmall";
		public readonly string BitsCollection = "px-sidebar-bits";
		public readonly string LockImage = "padlock";

		public readonly Color AccentColor = Color.FromArgb(226, 38, 38);
		public readonly Color ReadyColor = Color.FromArgb(255, 209, 102);
		public readonly Color TileColor = Color.FromArgb(21, 22, 26);
		public readonly Color EmptyTileColor = Color.FromArgb(14, 15, 18);
		public readonly Color BorderColor = Color.FromArgb(44, 45, 52);

		[Desc("Draw empty placeholder tiles to fill the visible rows.")]
		public readonly bool DrawEmptySlots = true;

		[Desc("Card details open with each card's info button and stay pinned beside the sidebar in this container",
			"(PxPinnedTooltipContainer) instead of popping up on hover (2026-12-19). Empty: the stock hover tooltip.")]
		public readonly string PinnedTooltipContainer = null;

		readonly WorldRenderer worldRenderer;
		readonly OrderManager orderManager;
		readonly Dictionary<(string Actor, string Faction), (Sprite Sprite, PaletteReference Palette, bool Large)> sprites = new();
		readonly Dictionary<string, string> names = new();
		SpriteFont nameFont, progressFont, smallFont;
		Sprite lockSprite;

		// Info buttons: what was drawn last frame, which one the mouse is over, and the card whose details are pinned
		static readonly System.Reflection.FieldInfo IconsField = typeof(ProductionPaletteWidget)
			.GetField("icons", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
		readonly List<(Rectangle Tile, Rectangle Button, ActorInfo Item)> infoButtons = new();
		PxPinnedTooltipContainerWidget pinnedContainer;
		ActorInfo hoveredInfo, pinned;
		Rectangle pinnedTile;
		bool PinnedMode => !string.IsNullOrEmpty(PinnedTooltipContainer);

		[ObjectCreator.UseCtor]
		public PxProductionPaletteWidget(ModData modData, OrderManager orderManager, World world, WorldRenderer worldRenderer)
			: base(modData, orderManager, world, worldRenderer)
		{
			this.worldRenderer = worldRenderer;
			this.orderManager = orderManager;
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			nameFont = Game.Renderer.Fonts[NameFont];
			progressFont = Game.Renderer.Fonts[ProgressFont];
			smallFont = Game.Renderer.Fonts[SmallFont];
			lockSprite = ChromeProvider.GetImage(BitsCollection, LockImage);
		}

		// The details only open with the info button: no tooltip on hover
		public override void MouseEntered()
		{
			if (!PinnedMode)
				base.MouseEntered();
		}

		public override void MouseExited()
		{
			if (!PinnedMode)
				base.MouseExited();

			hoveredInfo = null;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (PinnedMode)
			{
				var hit = infoButtons.FirstOrDefault(b => b.Button.Contains(mi.Location));
				if (mi.Event == MouseInputEvent.Move)
					hoveredInfo = hit.Item;

				if (hit.Item != null)
				{
					if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
						TogglePin(hit.Item, hit.Tile);

					return true;
				}
			}

			return base.HandleMouseInput(mi);
		}

		/// <summary>Presses the info button of the n-th visible card (dev scripts: DevScreenshots `infopin n`).</summary>
		public void PressInfo(int index)
		{
			if (index >= 0 && index < infoButtons.Count)
				TogglePin(infoButtons[index].Item, infoButtons[index].Tile);
		}

		void TogglePin(ActorInfo item, Rectangle tile)
		{
			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
			if (pinned == item)
			{
				Unpin();
				return;
			}

			pinnedContainer ??= Ui.Root.GetOrNull<PxPinnedTooltipContainerWidget>(PinnedTooltipContainer);
			if (pinnedContainer == null)
				return;

			pinned = item;
			pinnedTile = tile;
			pinnedContainer.Anchor = new int2(RenderBounds.X - 22, tile.Y - 6);
			pinnedContainer.SetTooltip(TooltipTemplate, new WidgetArgs
			{
				{ "player", World.LocalPlayer },
				{ "getTooltipIcon", (Func<ProductionIcon>)PinnedIcon },
				{ "world", World }
			});
		}

		void Unpin()
		{
			pinned = null;
			pinnedContainer?.RemoveTooltip();
		}

		ProductionIcon PinnedIcon()
		{
			if (pinned == null || IconsField?.GetValue(this) is not Dictionary<Rectangle, ProductionIcon> icons)
				return null;

			return icons.Values.FirstOrDefault(i => i.Actor == pinned);
		}

		(Sprite Sprite, PaletteReference Palette, bool Large) GetSprite(ActorInfo item, string faction, Player owner)
		{
			if (sprites.TryGetValue((item.Name, faction), out var cached))
				return cached;

			var image = item.TraitInfo<RenderSpritesInfo>().GetImage(item, faction);
			var bi = item.TraitInfo<BuildableInfo>();
			var large = World.Map.Sequences.HasSequence(image, LargeIconPrefix + bi.Icon);
			var icon = new Animation(World, image);
			icon.Play(large ? LargeIconPrefix + bi.Icon : bi.Icon);

			var palette = bi.IconPaletteIsPlayerPalette ? bi.IconPalette + owner.InternalName : bi.IconPalette;
			return sprites[(item.Name, faction)] = (icon.Image, worldRenderer.Palette(palette), large);
		}

		string GetName(ActorInfo item)
		{
			if (names.TryGetValue(item.Name, out var cached))
				return cached;

			var tooltip = item.TraitInfos<TooltipInfo>().FirstOrDefault(info => info.EnabledByDefault);
			var name = (tooltip != null ? FluentProvider.GetMessage(tooltip.Name) : item.Name).ToUpperInvariant();
			return names[item.Name] = WidgetUtils.TruncateText(name, IconSize.X - 8, nameFont);
		}

		public override void Draw()
		{
			var queue = CurrentQueue;
			var producer = queue?.MostLikelyProducer() ?? default;
			var rb = RenderBounds;
			var visible = new List<(Rectangle Rect, ActorInfo Item)>();

			if (queue != null && producer.Trait != null)
			{
				var index = 0;
				foreach (var item in AllBuildables.Skip(IconRowOffset * Columns).Take(MaxIconRowOffset * Columns))
					visible.Add((TileRect(rb, index++), item));
			}

			if (DrawEmptySlots && MaxIconRowOffset < int.MaxValue)
				for (var i = visible.Count; i < MaxIconRowOffset * Columns; i++)
					DrawEmptyTile(TileRect(rb, i));

			if (visible.Count == 0)
				return;

			var buildable = queue.BuildableItems().Select(a => a.Name).ToHashSet();
			var queued = queue.AllQueued().ToList();
			var hovered = TooltipIcon?.Actor;
			var pios = queue.Actor.Owner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().ToArray();
			var faction = producer.Trait.Faction;

			infoButtons.Clear();
			foreach (var (rect, item) in visible)
			{
				var items = queued.Where(q => q.Item == item.Name).ToList();
				DrawTile(rect, item, faction, producer.Actor.Owner, items, buildable.Contains(item.Name), item == hovered, pios);
				if (PinnedMode)
					DrawInfoButton(rect, item);
			}

			// The pinned card scrolled away or the tab changed: close its details
			if (pinned != null && !visible.Any(v => v.Item == pinned))
				Unpin();
		}

		void DrawInfoButton(Rectangle tile, ActorInfo item)
		{
			var b = new Rectangle(tile.Right - 22, tile.Y + 4, 18, 18);
			infoButtons.Add((tile, b, item));
			var isPinned = item == pinned;
			var isHover = item == hoveredInfo;

			if (isPinned)
			{
				// The pinned card: gold corner brackets and a lead line out to the details beside the sidebar
				var c = Color.FromArgb(235, ReadyColor);
				var cr = Game.Renderer.RgbaColorRenderer;
				foreach (var (sx, sy) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
				{
					var x = sx == 0 ? tile.Left + 1 : tile.Right - 1;
					var y = sy == 0 ? tile.Top + 1 : tile.Bottom - 1;
					var dx = sx == 0 ? 10 : -10;
					var dy = sy == 0 ? 8 : -8;
					cr.DrawLine(new float3(x, y, 0), new float3(x + dx, y, 0), 2, c);
					cr.DrawLine(new float3(x, y, 0), new float3(x, y + dy, 0), 2, c);
				}

				// A short lead from the details panel to the sidebar's edge, level with the card (never across other cards)
				var midY = tile.Y + tile.Height / 2;
				cr.DrawLine(new float3(RenderBounds.X - 20, midY, 0), new float3(RenderBounds.X - 4, midY, 0), 1, Color.FromArgb(170, ReadyColor));
				cr.FillRect(new float3(RenderBounds.X - 6, midY - 3, 0), new float3(RenderBounds.X - 2, midY + 3, 0), Color.FromArgb(220, ReadyColor));
			}

			// Steel button: dark plate, thin bevel, gold "i"; red rim on hover; solid gold when pinned
			var plate = isPinned ? ReadyColor : isHover ? Color.FromArgb(235, 70, 14, 14) : Color.FromArgb(220, 16, 17, 20);
			var rim = isPinned ? Color.FromArgb(255, 255, 236, 170) : isHover ? AccentColor : Color.FromArgb(200, 92, 94, 104);
			var glyph = isPinned ? Color.FromArgb(20, 20, 20) : isHover ? Color.White : ReadyColor;
			WidgetUtils.FillRectWithColor(b, plate);
			WidgetUtils.FillRectWithColor(new Rectangle(b.X + 1, b.Y + 1, b.Width - 2, 1), Color.FromArgb(isPinned ? 120 : 60, 255, 255, 255));
			DrawBorder(b, rim, 1);
			DrawDossier(new float2(b.X + 9f, b.Y + (isHover && !isPinned ? 8.5f : 9.5f)), glyph, isPinned);
		}

		Rectangle TileRect(Rectangle rb, int index)
		{
			var x = index % Columns;
			var y = index / Columns;
			return new Rectangle(rb.X + x * (IconSize.X + IconMargin.X), rb.Y + y * (IconSize.Y + IconMargin.Y), IconSize.X, IconSize.Y);
		}

		void DrawEmptyTile(Rectangle r)
		{
			WidgetUtils.FillRectWithColor(r, EmptyTileColor);
			DrawBorder(r, Color.FromArgb(28, 29, 34), 1);
		}

		void DrawTile(Rectangle r, ActorInfo item, string faction, Player owner, List<ProductionItem> items,
			bool canBuild, bool hovered, IProductionIconOverlay[] pios)
		{
			var first = items.FirstOrDefault();
			var locked = first == null && !canBuild;

			// Cameo art, scaled to cover the tile
			WidgetUtils.FillRectWithColor(r, TileColor);
			var (sprite, palette, large) = GetSprite(item, faction, owner);
			var scale = Math.Max(r.Width / sprite.Size.X, r.Height / sprite.Size.Y);
			var center = new float2(r.X + r.Width / 2f, r.Y + r.Height / 2f);
			var topLeft = center - 0.5f * scale * sprite.Size.XY;
			var tint = locked ? new float3(0.38f, 0.38f, 0.4f) : new float3(1, 1, 1);

			if (!large)
				Game.Renderer.EnableScissor(r);

			Game.Renderer.EnableAntialiasingFilter();
			Game.Renderer.SpriteRenderer.DrawSprite(sprite, palette, topLeft, scale, tint, 1f);
			Game.Renderer.DisableAntialiasingFilter();

			foreach (var pio in pios.Where(p => p.IsOverlayActive(item)))
				WidgetUtils.DrawSpriteCentered(pio.Sprite, worldRenderer.Palette(pio.Palette), center + pio.Offset(IconSize));

			if (!large)
				Game.Renderer.DisableScissor();

			// Name plate
			var plate = new Rectangle(r.X, r.Bottom - 26, r.Width, 26);
			WidgetUtils.FillRectWithColor(plate, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0),
				Color.FromArgb(235, 0, 0, 0), Color.FromArgb(235, 0, 0, 0));
			var name = GetName(item);
			var nameSize = nameFont.Measure(name);
			nameFont.DrawTextWithShadow(name, new float2(r.X + (r.Width - nameSize.X) / 2, r.Bottom - nameSize.Y - 4),
				Color.White, Color.Black, 1);

			if (first == null)
			{
				if (locked)
					WidgetUtils.DrawSprite(lockSprite, center - new float2(0, 8) - 0.5f * lockSprite.Size.XY);
				else
					DrawChip(new float2(r.X + 4, r.Y + 4), "$" + CurrentQueue.GetProductionCost(item).ToString(CultureInfo.InvariantCulture),
						Color.FromArgb(185, 0, 0, 0), ReadyColor, false);
			}
			else
				DrawProgress(r, center, first, items.Count);

			// Border
			if (first != null && first.Done)
			{
				for (var i = 0; i < 5; i++)
					DrawBorder(r.InflateBy(-2 - i * 2, -2 - i * 2, -2 - i * 2, -2 - i * 2), Color.FromArgb(70 - i * 14, ReadyColor), 2);

				DrawBorder(r, ReadyColor, 2);
			}
			else if (hovered)
			{
				DrawBorder(r.InflateBy(1, 1, 1, 1), Color.FromArgb(110, AccentColor), 1);
				DrawBorder(r, AccentColor, 2);
			}
			else
				DrawBorder(r, BorderColor, 1);
		}

		/// <summary>The info button's icon: an intel dossier, a file folder with a red "classified" stripe; open (the front
		/// flap dropped, a white sheet showing) while its details are pinned.</summary>
		static void DrawDossier(float2 c, Color color, bool open)
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			var stripe = Color.FromArgb(235, 214, 46, 46);
			float3 P(float x, float y) => new(c.X + x, c.Y + y, 0);

			// Back panel with its tab (top left)
			cr.FillRect(P(-6, -4.5f), P(-1.5f, -4.5f), P(-0.5f, -3), P(-6, -3), color);
			cr.FillRect(P(-6, -3), P(6, -3), P(6, 4.5f), P(-6, 4.5f), Color.FromArgb(color.A / 3, color));
			cr.DrawRect(P(-6, -3), P(6, 4.5f), 1.2f, color);

			if (open)
			{
				// A sheet sticking up out of the folder, its front flap dropped forward
				var paper = Color.FromArgb(245, 250, 246, 236);
				cr.FillRect(P(-4, -5.5f), P(4.5f, -5.5f), P(4.5f, 2), P(-4, 2), paper);
				cr.DrawLine(P(-2.5f, -3.5f), P(3, -3.5f), 0.8f, Color.FromArgb(200, 60, 60, 60));
				cr.DrawLine(P(-2.5f, -1.8f), P(3, -1.8f), 0.8f, Color.FromArgb(200, 60, 60, 60));
				cr.FillRect(P(-6.5f, 0.5f), P(6.5f, 0.5f), P(5.5f, 5), P(-7.5f, 5), color);
				cr.FillRect(P(-6.9f, 2.2f), P(6.1f, 2.2f), P(5.9f, 3.3f), P(-7.1f, 3.3f), stripe);
			}
			else
			{
				// Front flap closed over the back, the red stripe across it
				cr.FillRect(P(-6, -1.5f), P(6, -1.5f), P(6, 4.5f), P(-6, 4.5f), color);
				cr.FillRect(P(-6, 1), P(6, 1), P(6, 2.4f), P(-6, 2.4f), stripe);
			}
		}

		void DrawProgress(Rectangle r, float2 center, ProductionItem first, int total)
		{
			if (first.Done)
			{
				var blink = orderManager.LocalFrameNumber * World.Timestep / 360 % 2 == 0;
				DrawChip(new float2(r.Right - (PinnedMode ? 27 : 5), r.Y + 5), ReadyText.ToUpperInvariant(),
					blink ? ReadyColor : Color.FromArgb(255, 236, 170), Color.FromArgb(20, 20, 20), true);
			}
			else
			{
				var progress = first.TotalTime > 0 ? (float)(first.TotalTime - first.RemainingTime) / first.TotalTime : 0;
				var waiting = !CurrentQueue.IsProducing(first);
				FillClockWipe(r, progress, Color.FromArgb(waiting || first.Paused ? 190 : 165, 0, 0, 0));

				if (first.Paused || waiting)
				{
					var text = first.Paused ? HoldText.ToUpperInvariant() : "QUEUED";
					var size = nameFont.Measure(text);
					nameFont.DrawTextWithShadow(text, center - new float2(size.X / 2, size.Y / 2 + 8), Color.White, Color.Black, 1);
				}
				else
				{
					var pct = ((int)(progress * 100)).ToString(CultureInfo.InvariantCulture) + "%";
					var size = progressFont.Measure(pct);
					progressFont.DrawTextWithShadow(pct, center - new float2(size.X / 2, size.Y / 2 + 12), Color.White, Color.Black, 2);

					var time = WidgetUtils.FormatTime(CurrentQueue.RemainingTimeActual(first), World.Timestep);
					var timeSize = smallFont.Measure(time);
					smallFont.DrawTextWithShadow(time, center - new float2(timeSize.X / 2, timeSize.Y / 2 - 8), Color.FromArgb(220, 220, 225), Color.Black, 1);
				}

				// Progress bar along the bottom edge
				var bar = new Rectangle(r.X, r.Bottom - 3, (int)(r.Width * progress), 3);
				WidgetUtils.FillRectWithColor(bar.InflateBy(0, 2, 0, 0), Color.FromArgb(90, AccentColor));
				WidgetUtils.FillRectWithColor(bar, AccentColor);
			}

			if (first.Infinite)
				DrawChip(new float2(r.Right - (PinnedMode ? 27 : 5), r.Y + 5), "∞", ReadyColor, Color.FromArgb(20, 20, 20), true);
			else if (total > 1 && !first.Done)
				DrawChip(new float2(r.Right - (PinnedMode ? 27 : 5), r.Y + 5), "×" + total.ToString(CultureInfo.InvariantCulture), ReadyColor, Color.FromArgb(20, 20, 20), true);
		}

		void DrawChip(float2 anchor, string text, Color background, Color color, bool alignRight)
		{
			var size = smallFont.Measure(text);
			var w = size.X + 10;
			var x = alignRight ? anchor.X - w : anchor.X;
			WidgetUtils.FillRectWithColor(new Rectangle((int)x, (int)anchor.Y, w, size.Y + 4), background);
			smallFont.DrawText(text, new float2(x + 5, anchor.Y + 2), color);
		}

		static void DrawBorder(Rectangle r, Color color, int width)
		{
			var cr = Game.Renderer.RgbaColorRenderer;
			var w = width / 2f;
			cr.DrawRect(new float3(r.Left + w, r.Top + w, 0), new float3(r.Right - w, r.Bottom - w, 0), width, color);
		}

		/// <summary>Darkens the part of the tile the clock hand has not swept yet (starting at 12 o'clock, clockwise).</summary>
		static void FillClockWipe(Rectangle r, float progress, Color color)
		{
			if (progress >= 1)
				return;

			var c = new float3(r.X + r.Width / 2f, r.Y + r.Height / 2f, 0);
			var radius = (float)Math.Sqrt(r.Width * r.Width + r.Height * r.Height);
			var start = progress * 2 * Math.PI;
			const int Steps = 48;
			var cr = Game.Renderer.RgbaColorRenderer;
			var segments = Math.Max(1, (int)Math.Ceiling(Steps * (1 - progress)));

			Game.Renderer.EnableScissor(r);
			for (var i = 0; i < segments; i++)
			{
				var a0 = start + (2 * Math.PI - start) * i / segments;
				var a1 = start + (2 * Math.PI - start) * (i + 1) / segments;
				var p0 = c + new float3((float)Math.Sin(a0) * radius, -(float)Math.Cos(a0) * radius, 0);
				var p1 = c + new float3((float)Math.Sin(a1) * radius, -(float)Math.Cos(a1) * radius, 0);
				cr.FillRect(c, p0, p1, p1, color);
			}

			Game.Renderer.DisableScissor();
		}
	}
}

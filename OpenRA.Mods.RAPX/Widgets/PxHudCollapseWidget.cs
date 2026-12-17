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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>HUD panel that a <see cref="PxHudCollapseWidget"/> can fold away without losing its behaviour (e.g. hotkeys).</summary>
	public interface IPxCollapsible
	{
		bool Collapsed { get; set; }

		/// <summary>Something the player should notice while folded away (e.g. a power is ready).</summary>
		bool Alert { get; }
	}

	/// <summary>
	/// Small steel tab with a chevron that folds sibling HUD panels away and back. Collapsible targets stay alive
	/// (hotkeys keep working); other targets are just hidden. The state lasts for the whole session.
	/// </summary>
	public class PxHudCollapseWidget : Widget
	{
		[Desc("Ids of the sibling widgets to fold away.")]
		public readonly string[] Targets = System.Array.Empty<string>();

		[FluentReference]
		[Desc("Fluent key of the tab caption. Empty draws only the chevron.")]
		public readonly string Text = null;

		[Desc("Tab folds sideways (chevron points left/right) instead of up/down.")]
		public readonly bool Vertical = false;

		[Desc("Where the tab moves to while collapsed, relative to its normal place.")]
		public readonly int2 CollapsedOffset = int2.Zero;

		public readonly string Font = "PXSidebarSmall";
		public readonly Color SteelColor = Color.FromArgb(96, 100, 86);

		static readonly Dictionary<string, bool> SessionState = new();

		readonly List<Widget> targets = new();
		bool collapsed;
		string caption;

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			caption = string.IsNullOrEmpty(Text) ? null : FluentProvider.GetMessage(Text);
		}

		bool Collapsed
		{
			get => collapsed;
			set
			{
				collapsed = value;
				SessionState[Id] = value;
				foreach (var t in Resolve())
				{
					if (t is IPxCollapsible c)
						c.Collapsed = value;
					else
						t.Visible = !value;
				}
			}
		}

		List<Widget> Resolve()
		{
			if (targets.Count == 0 && Parent != null)
				foreach (var id in Targets)
					if (Parent.GetOrNull(id) is Widget w)
						targets.Add(w);

			return targets;
		}

		Rectangle Tab
		{
			get
			{
				var rb = RenderBounds;
				return collapsed ? new Rectangle(rb.X + CollapsedOffset.X, rb.Y + CollapsedOffset.Y, rb.Width, rb.Height) : rb;
			}
		}

		public override Rectangle EventBounds => Tab;

		public override void Tick()
		{
			// Restore the session state once the siblings exist
			if (targets.Count == 0 && Resolve().Count > 0 && SessionState.TryGetValue(Id, out var saved) && saved)
				Collapsed = true;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (mi.Button != MouseButton.Left)
				return false;

			if (mi.Event == MouseInputEvent.Down)
				return TakeMouseFocus(mi);

			if (mi.Event != MouseInputEvent.Up || !HasMouseFocus)
				return false;

			YieldMouseFocus(mi);
			if (Tab.Contains(mi.Location))
			{
				Collapsed = !Collapsed;
				Game.Sound.PlayNotification(Game.ModData.DefaultRules, null, "Sounds", ChromeMetrics.Get<string>("ClickSound"), null);
			}

			return true;
		}

		public override void Draw()
		{
			var r = Tab;
			var hover = Ui.MouseOverWidget == this;
			var alert = collapsed && targets.Any(t => t is IPxCollapsible c && c.Alert);
			var pulse = PxWarChrome.Pulse(900);

			var rim = alert ? PxWarChrome.Lerp(PxWarChrome.Darken(PxWarChrome.Friendly, 0.3f), PxWarChrome.Friendly, pulse) : SteelColor;
			if (hover)
				rim = PxWarChrome.Lerp(rim, Color.White, 0.3f);

			PxWarChrome.DrawSteelPlate(r, 5, rim, alert ? 0.3f + 0.5f * pulse : 0, PxWarChrome.Friendly);

			var color = alert ? PxWarChrome.Friendly : hover ? Color.White : PxWarChrome.Stencil;
			var cx = r.X + r.Width / 2f;
			var cy = r.Y + r.Height / 2f;

			if (caption != null && !Vertical)
			{
				var font = Game.Renderer.Fonts[Font];
				var w = PxWarChrome.SpacedWidth(font, caption, 2);
				var h = font.Measure(caption).Y;
				var x = r.X + (r.Width - w - 14) / 2;
				PxWarChrome.DrawSpaced(font, caption, x, r.Y + (r.Height - h) / 2, 2, color);
				cx = x + w + 10;
			}

			// Chevron points the way the panel will move when clicked
			var cr = Game.Renderer.RgbaColorRenderer;
			const float S = 4;
			if (Vertical)
			{
				var d = collapsed ? -S : S;
				cr.FillRect(new float3(cx - d / 2, cy - S, 0), new float3(cx + d / 2, cy, 0), new float3(cx + d / 2, cy, 0), new float3(cx - d / 2, cy + S, 0), color);
			}
			else
			{
				var d = collapsed ? S : -S;
				cr.FillRect(new float3(cx - S, cy - d / 2, 0), new float3(cx, cy + d / 2, 0), new float3(cx, cy + d / 2, 0), new float3(cx + S, cy - d / 2, 0), color);
			}
		}
	}
}

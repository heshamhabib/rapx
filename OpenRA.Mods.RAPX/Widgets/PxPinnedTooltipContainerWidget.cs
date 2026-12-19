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

using System.Linq;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Mods.RAPX.Widgets
{
	/// <summary>
	/// A tooltip container that holds its tooltip still at an anchor instead of following the mouse, and shows it at
	/// once and while the mouse moves: the production card details opened with the card's info button
	/// (PxProductionPaletteWidget, 2026-12-19). The anchor is the point the tooltip's top-right corner sits at.
	/// </summary>
	public class PxPinnedTooltipContainerWidget : TooltipContainerWidget
	{
		/// <summary>Screen point for the tooltip's top-right corner (it hangs to the left of it).</summary>
		public int2 Anchor;

		public PxPinnedTooltipContainerWidget()
		{
			TooltipDelayMilliseconds = 0;
		}

		public override int2 ChildOrigin
		{
			get
			{
				var tooltip = Children.FirstOrDefault();
				if (tooltip == null)
					return Anchor;

				var b = tooltip.Bounds;
				var x = Anchor.X - b.Right;
				var y = Anchor.Y;
				var res = Game.Renderer.Resolution;
				if (y + b.Bottom > res.Height - 8)
					y = res.Height - 8 - b.Bottom;

				return new int2(System.Math.Max(8, x), System.Math.Max(8, y));
			}
		}
	}
}

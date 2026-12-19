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
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets.Logic
{
	/// <summary>The command bar's formation buttons (user, 2026-12-18): FORMATION_LINE / _BOX / _WEDGE put the selected
	/// units in that shape (PxGroupFormation) and they keep it on every move; clicking the lit button again drops it.</summary>
	public class PxFormationBarLogic : ChromeLogic
	{
		readonly World world;

		[ObjectCreator.UseCtor]
		public PxFormationBarLogic(Widget widget, World world)
		{
			this.world = world;
			Bind(widget, "FORMATION_LINE", PxFormationShape.Line);
			Bind(widget, "FORMATION_BOX", PxFormationShape.Box);
			Bind(widget, "FORMATION_WEDGE", PxFormationShape.Wedge);
		}

		void Bind(Widget widget, string id, PxFormationShape shape)
		{
			var button = widget.GetOrNull<ButtonWidget>(id);
			if (button == null)
				return;

			WidgetUtils.BindButtonIcon(button);
			button.IsDisabled = () => world.IsGameOver || !Members().Any();
			button.IsHighlighted = () => IsShape(shape);
			button.OnClick = () =>
			{
				var units = Members().ToList();
				if (units.Count == 0)
					return;

				var next = IsShape(shape) ? PxFormationShape.None : shape;
				foreach (var a in units)
					world.IssueOrder(new Order(PxGroupFormation.SetOrder, a, false) { ExtraData = (uint)next });
			};
		}

		bool IsShape(PxFormationShape shape)
		{
			var any = false;
			foreach (var a in Members())
			{
				if (a.Trait<PxGroupFormation>().Shape != shape)
					return false;

				any = true;
			}

			return any;
		}

		IEnumerable<Actor> Members()
		{
			return world.Selection.Actors.Where(a => !a.IsDead && a.IsInWorld && a.Owner == world.LocalPlayer
				&& a.Info.HasTraitInfo<PxGroupFormationInfo>());
		}
	}
}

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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets.Logic
{
	/// <summary>The command bar's Select Type buttons (user, 2026-12-17): SELECT_TYPE_SCREEN selects every unit of the selected
	/// types on screen, SELECT_TYPE_MAP across the whole map (the Select Units By Type hotkey, W, does both: once for the
	/// screen, twice for the map). The buttons carry no key of their own, so W keeps working as before.</summary>
	public class PxSelectTypeButtonLogic : ChromeLogic
	{
		[FluentReference]
		const string NothingSelected = "nothing-selected";

		[FluentReference("units")]
		const string SelectedUnitsAcrossScreen = "selected-units-across-screen";

		[FluentReference("units")]
		const string SelectedUnitsAcrossMap = "selected-units-across-map";

		[FluentReference("key")]
		const string HotkeyHint = "button-command-bar-select-type-hotkey";

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly bool wholeMap;
		readonly string clickSound = ChromeMetrics.Get<string>("ClickSound");
		readonly string clickDisabledSound = ChromeMetrics.Get<string>("ClickDisabledSound");

		[ObjectCreator.UseCtor]
		public PxSelectTypeButtonLogic(Widget widget, ModData modData, World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
			wholeMap = widget.Id == "SELECT_TYPE_MAP";

			var button = (ButtonWidget)widget;
			button.IsDisabled = () => world.IsGameOver || !OwnedSelection().Any();
			button.OnClick = SelectByType;

			// The description plus the W hotkey (as the player has bound it)
			var hotkey = modData.Hotkeys["SelectUnitsByType"];
			button.GetTooltipDesc = () =>
			{
				var desc = FluentProvider.GetMessage(button.TooltipDesc);
				var key = hotkey.GetValue();
				return key.IsValid() ? desc + "\n" + FluentProvider.GetMessage(HotkeyHint, "key", key.DisplayString()) : desc;
			};
		}

		IEnumerable<Actor> OwnedSelection()
		{
			var eligible = SelectionUtils.GetPlayersToIncludeInSelection(world);
			return world.Selection.Actors.Where(a => !a.IsDead && eligible.Contains(a.Owner));
		}

		void SelectByType()
		{
			var owned = OwnedSelection().ToList();
			if (world.IsGameOver || owned.Count == 0)
			{
				TextNotificationsManager.AddFeedbackLine(NothingSelected);
				Game.Sound.PlayNotification(world.Map.Rules, world.LocalPlayer, "Sounds", clickDisabledSound, null);
				return;
			}

			var eligible = SelectionUtils.GetPlayersToIncludeInSelection(world);
			var classes = owned.Select(a => a.Trait<ISelectable>().Class).ToHashSet();
			var next = wholeMap
				? SelectionUtils.SelectActorsInWorld(world, classes, eligible).ToList()
				: SelectionUtils.SelectActorsOnScreen(world, worldRenderer, classes, eligible).ToList();
			TextNotificationsManager.AddFeedbackLine(wholeMap ? SelectedUnitsAcrossMap : SelectedUnitsAcrossScreen, "units", next.Count);

			world.Selection.Combine(world, next, true, false);
			Game.Sound.PlayNotification(world.Map.Rules, world.LocalPlayer, "Sounds", clickSound, null);
		}
	}
}

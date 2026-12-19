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
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Activities
{
	/// <summary>A unit's move (or attack move) to its own place in a formation (PxGroupFormation). The place is
	/// asked for on the first tick, when every unit of the order has joined the group.</summary>
	public class PxFormationMove : Activity
	{
		readonly PxFormationGroup group;
		readonly bool attackMove;
		readonly bool assault;
		readonly Color lineColor;

		public PxFormationMove(Actor self, PxFormationGroup group, bool attackMove, bool assault, Color lineColor)
		{
			this.group = group;
			this.attackMove = attackMove;
			this.assault = assault;
			this.lineColor = lineColor;
		}

		protected override void OnFirstRun(Actor self)
		{
			var map = self.World.Map;
			var place = group.PlaceFor(self);
			var cell = map.Clamp(map.CellContaining(place));
			if (cell != map.CellContaining(place))
				place = map.CenterOfCell(cell);

			if (attackMove)
				QueueChild(new AttackMoveActivity(self, () => MoveTo(self, place, cell), assault));
			else
				QueueChild(MoveTo(self, place, cell));

			// Then face the formation's heading, so long units lie side by side as spaced (a jet cannot stop to turn)
			var aircraft = self.TraitOrDefault<Aircraft>();
			if (group.Facing.HasValue && self.TraitOrDefault<IFacing>() != null && (aircraft == null || aircraft.Info.CanHover))
				QueueChild(new Turn(self, group.Facing.Value));
		}

		Activity MoveTo(Actor self, WPos place, CPos cell)
		{
			// Aircraft fly to the exact place (a hovering one stops right there, a jet circles near it); ground units
			// and ships take the cell, or the nearest free one
			var aircraft = self.TraitOrDefault<Aircraft>();
			if (aircraft != null)
			{
				var nearEnough = aircraft.Info.CanHover ? WDist.Zero : WDist.FromCells(1);
				return new Fly(self, Target.FromPos(new WPos(place.X, place.Y, 0)), nearEnough, targetLineColor: lineColor);
			}

			return self.Trait<IMove>().MoveTo(cell, 0, null, true, lineColor);
		}

		public override bool Tick(Actor self)
		{
			// Done once the move is (the child runs first)
			return true;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (ChildActivity == null)
				yield break;

			foreach (var n in ChildActivity.TargetLineNodes(self))
				yield return n;
		}
	}
}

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
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Traits;

namespace OpenRA.Mods.RAPX.Activities
{
	/// <summary>
	/// An escort's place in a strike package (IDEA-61): a sweep ahead of and wide of the strike lead, alternating
	/// sides. Before the strike takes off it orbits over home. The package takes it off this to fight bandits and puts
	/// it back afterwards; the activity ends when the package is over.
	/// </summary>
	public class PxStrikeEscort : Activity
	{
		const int OrbitTurn = 10;

		readonly Aircraft aircraft;
		readonly PxStrikePackage package;
		readonly int slot;
		WPos? lastSlot;

		public PxStrikeEscort(Actor self, PxStrikePackage package, int slot)
		{
			aircraft = self.Trait<Aircraft>();
			this.package = package;
			this.slot = slot;
		}

		protected override void OnFirstRun(Actor self)
		{
			QueueChild(new TakeOff(self));
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || package.Over)
				return true;

			if (aircraft.ForceLanding)
			{
				Cancel(self);
				return true;
			}

			var lead = package.EscortLead;
			var speed = Math.Max(1, aircraft.MovementSpeed);
			if (lead == null)
			{
				// Waiting for the strike: a slow orbit
				lastSlot = null;
				var facing = new WAngle(aircraft.Facing.Angle + OrbitTurn);
				Fly.FlyTick(self, aircraft, facing, aircraft.Info.CruiseAltitude, aircraft.FlyStep(speed * 3 / 4, facing));
				return false;
			}

			// Place: a fighter sweep ahead of the lead and well out to one side (further for each pair), so the escorts
			// read as their own flight and meet bandits before the bombers do
			var leadAircraft = lead.Trait<Aircraft>();
			var rotation = WRot.FromYaw(leadAircraft.Facing);
			var forward = new WVec(0, -1024, 0).Rotate(rotation);
			var right = new WVec(1024, 0, 0).Rotate(rotation);
			var rank = 1 + slot / 2;
			var side = slot % 2 == 0 ? 1 : -1;
			var place = lead.CenterPosition + forward * (5120 + 1536 * rank) / 1024 + right * side * (5120 + 1536 * rank) / 1024;
			place = new WPos(place.X, place.Y, self.CenterPosition.Z);

			var leadSpeed = package.EscortSpeed > 0 ? package.EscortSpeed : leadAircraft.MovementSpeed;
			var slotMove = lastSlot.HasValue ? place - lastSlot.Value : leadAircraft.FlyStep(leadSpeed, leadAircraft.Facing);
			slotMove = new WVec(slotMove.X, slotMove.Y, 0);
			if (slotMove.HorizontalLength > speed * 2)
				slotMove = leadAircraft.FlyStep(leadSpeed, leadAircraft.Facing);

			lastSlot = place;

			var error = place - self.CenterPosition;
			error = new WVec(error.X, error.Y, 0);
			var velocity = error.HorizontalLength > WDist.FromCells(6).Length ? error : slotMove + error / 6;
			var length = Math.Max(1, velocity.HorizontalLength);
			var clamped = Math.Clamp(length, speed * 2 / 5, speed * 8 / 5);
			velocity = new WVec(velocity.X * clamped / length, velocity.Y * clamped / length, 0);

			Fly.FlyTick(self, aircraft, velocity.Yaw, aircraft.Info.CruiseAltitude, velocity);
			return false;
		}
	}
}

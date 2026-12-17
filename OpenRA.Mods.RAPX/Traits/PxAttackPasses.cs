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

using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("IDEA-59 real attack passes for jets instead of circling the target: run in, pop up, dive and fire, pull up",
		"and climb away past the target, break off to one side (towards the middle of the map), then a teardrop turn",
		"back for the next pass. Swaps the AttackAircraft's FlyAttack for PxJetAttack (Default attack type only).",
		"Works best with PxFlightModel: the dive wins speed, the climb and the turn back bleed it.")]
	public class PxAttackPassesInfo : ConditionalTraitInfo, Requires<AttackAircraftInfo>
	{
		[Desc("Distance outside weapon range where the run in starts and the jet pops up.")]
		public readonly WDist RunIn = WDist.FromCells(4);

		[Desc("Height above CruiseAltitude at the pop-up and on the climb away.")]
		public readonly WDist PopUp = new(512);

		[Desc("Height below CruiseAltitude the jet dives to while in weapon range.")]
		public readonly WDist DiveDepth = new(896);

		[Desc("How far past the target (beyond weapon range) the jet flies before turning back.")]
		public readonly WDist Extend = WDist.FromCells(3);

		[Desc("Angle the jet breaks off the run line after passing the target.")]
		public readonly WAngle BreakAngle = new(112);

		public override object Create(ActorInitializer init) { return new PxAttackPasses(this); }
	}

	public class PxAttackPasses : ConditionalTrait<PxAttackPassesInfo>, IAircraftAttackActivity
	{
		public PxAttackPasses(PxAttackPassesInfo info)
			: base(info) { }

		Activity IAircraftAttackActivity.GetAttackActivity(Actor self, AttackSource source, in Target target, bool forceAttack, Color? targetLineColor)
		{
			if (IsTraitDisabled)
				return null;

			var attack = self.Trait<AttackAircraft>();
			if (attack.Info.AttackType != AirAttackType.Default || self.Info.TraitInfo<AircraftInfo>().CanHover)
				return null;

			return new PxJetAttack(self, source, target, forceAttack, targetLineColor, Info);
		}
	}
}

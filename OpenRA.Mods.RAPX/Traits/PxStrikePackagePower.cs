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

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Orders;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("Strike package (IDEA-61): plan an air strike with the jets on your airfields. Pick the target, add up to",
		"four waypoints to route round the air defences, and launch: SEAD jets go first, the strike follows as one",
		"formation, escorts fly cover. Uses the selected jets if any are selected, otherwise picks from all ready jets.",
		"The flying and radio are PxStrikePackages / PxStrikeRadio on the World actor.")]
	public class PxStrikePackagePowerInfo : SupportPowerInfo
	{
		public override object Create(ActorInitializer init) { return new PxStrikePackagePower(init.Self, this); }
	}

	public class PxStrikePackagePower : SupportPower
	{
		readonly PxStrikePackagePowerInfo info;

		public PxStrikePackagePower(Actor self, PxStrikePackagePowerInfo info)
			: base(self, info)
		{
			this.info = info;
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new PxStrikePackageTarget(order, manager, info);
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			base.Activate(self, order, manager);
			self.World.WorldActor.TraitOrDefault<PxStrikePackages>()?.Launch(self.Owner, order);
		}
	}
}

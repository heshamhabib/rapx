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
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	public enum PxStrikeRoleType { Strike, Sead, Escort, Bomber }

	[Desc("This jet's role in a strike package (PxStrikePackagePower, IDEA-61): Strike hits the target, Sead goes in",
		"first against the air defences on the route, Escort flies cover against enemy fighters, Bomber is a heavy",
		"Strike jet. A jet only gets a job its weapons can do. While in a package it reports firing, hits and its loss",
		"to the package for the radio calls.")]
	public class PxStrikeRoleInfo : TraitInfo, Requires<AircraftInfo>
	{
		public readonly PxStrikeRoleType Role = PxStrikeRoleType.Strike;

		public override object Create(ActorInitializer init) { return new PxStrikeRole(this); }
	}

	public class PxStrikeRole : INotifyAttack, INotifyDamage, INotifyKilled, INotifyAppliedDamage, IResolveOrder
	{
		public readonly PxStrikeRoleInfo Info;

		/// <summary>The package this jet flies in, or null.</summary>
		public PxStrikePackage Package { get; internal set; }

		public PxStrikeRole(PxStrikeRoleInfo info)
		{
			Info = info;
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			Package?.Fired(self, a);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (e.Damage.Value > 0)
				Package?.Damaged(self, e);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			Package?.Lost(self);
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			// An order from the player (not from the package itself) takes the jet out of the package
			if (Package != null && !Package.Issuing)
				Package.Release(self);
		}

		void INotifyAppliedDamage.AppliedDamage(Actor self, Actor damaged, AttackInfo e)
		{
			if (e.DamageState == DamageState.Dead && e.PreviousDamageState != DamageState.Dead)
				Package?.Killed(self, damaged);
		}
	}
}

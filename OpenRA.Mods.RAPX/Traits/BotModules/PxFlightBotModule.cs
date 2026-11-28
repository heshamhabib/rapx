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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Bot module: the bot's flying soldiers (PxFlightToggle, e.g. the Sky Lancer) take to the air whenever they",
		"stand idle on the ground, where they outrange infantry and can fight aircraft. The squads then use the flier.")]
	public class PxFlightBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Ticks between two looks for grounded fliers.")]
		public readonly int ScanInterval = 60;

		public override object Create(ActorInitializer init) { return new PxFlightBotModule(init.Self, this); }
	}

	public class PxFlightBotModule : ConditionalTrait<PxFlightBotModuleInfo>, IBotTick
	{
		readonly World world;
		readonly Player player;
		int ticks;

		public PxFlightBotModule(Actor self, PxFlightBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void TraitEnabled(Actor self)
		{
			ticks = world.LocalRandom.Next(Info.ScanInterval);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--ticks > 0)
				return;

			ticks = Info.ScanInterval;

			// Soldiers that can fly (the walking form: no Aircraft), idle and in the world (not riding a transport)
			var grounded = world.ActorsHavingTrait<PxFlightToggle>(t => !t.IsTraitDisabled && !t.IsTraitPaused)
				.Where(a => a.Owner == player && !a.IsDead && a.IsInWorld && a.IsIdle && !a.Info.HasTraitInfo<AircraftInfo>());

			foreach (var a in grounded)
				bot.QueueOrder(new Order("PxFlightToggle", a, false));
		}
	}
}

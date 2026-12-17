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
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("The building comes with one free unit, delivered through its own Production (so a plane lands on its",
		"Reservable slot exactly like a bought one). Fires once, the first time the trait is enabled (use",
		"RequiresCondition: !build-incomplete to wait for the make animation), retrying until the exit is free.",
		"Each player gets it once per game, and not while they already own one of the Actors: a lost unit is rebuilt",
		"normally, and selling and rebuilding the building gives nothing. Used by the strategic bomber fields",
		"(rules/fatman.yaml) and the Airborne Base (rules/airborne.yaml).")]
	public class PxFreeProducedActorInfo : ConditionalTraitInfo, Requires<ProductionInfo>
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("Candidates; the first one the owner may build (Buildable.Prerequisites, e.g. its nation) is delivered.")]
		public readonly string[] Actors = Array.Empty<string>();

		[FieldLoader.Require]
		[Desc("Production type to deliver it with (one of Production.Produces).")]
		public readonly string ProductionType = null;

		public override object Create(ActorInitializer init) { return new PxFreeProducedActor(init, this); }
	}

	public class PxFreeProducedActor : ConditionalTrait<PxFreeProducedActorInfo>, ITick
	{
		// Per player: the Actors lists that already handed out their unit this game
		static readonly ConditionalWeakTable<Player, HashSet<string>> Delivered = new();

		// Ticks to wait for the owner to qualify for a candidate before giving up
		const int PrerequisiteWait = 50;

		readonly string key;
		bool pending;
		int waited;

		public PxFreeProducedActor(ActorInitializer init, PxFreeProducedActorInfo info)
			: base(info)
		{
			key = string.Join(",", info.Actors);

			// Map-placed buildings honour the editor's "Spawn Child Actor" checkbox like FreeActor
			pending = init.GetValue<FreeActorInit, bool>(info, true);
		}

		void ITick.Tick(Actor self)
		{
			if (!pending || IsTraitDisabled)
				return;

			var delivered = Delivered.GetOrCreateValue(self.Owner);
			if (delivered.Contains(key) || waited > PrerequisiteWait
				|| self.World.Actors.Any(a => a.Owner == self.Owner && !a.IsDead && Info.Actors.Contains(a.Info.Name)))
			{
				pending = false;
				return;
			}

			var techTree = self.Owner.PlayerActor.Trait<TechTree>();
			var producee = Info.Actors
				.Select(a => self.World.Map.Rules.Actors[a])
				.FirstOrDefault(ai => techTree.HasPrerequisites(ai.TraitInfo<BuildableInfo>().Prerequisites));

			// This building's own prerequisites may not be counted yet: try again next tick
			if (producee == null)
			{
				waited++;
				return;
			}

			var inits = new TypeDictionary
			{
				new OwnerInit(self.Owner),
				new FactionInit(BuildableInfo.GetInitialFaction(producee, self.Owner.Faction.InternalName))
			};

			var production = self.TraitsImplementing<Production>()
				.FirstOrDefault(p => !p.IsTraitDisabled && p.Info.Produces.Contains(Info.ProductionType));

			if (production != null && production.Produce(self, producee, Info.ProductionType, inits, 0))
			{
				pending = false;
				delivered.Add(key);
			}
		}
	}
}

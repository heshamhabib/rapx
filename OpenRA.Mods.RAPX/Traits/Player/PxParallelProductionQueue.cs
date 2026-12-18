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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Classic production queue where every production building works on its own item at the same time.",
		"Two war factories build two queued tanks at once; a unit with BuildAtProductionType only uses buildings of that type.",
		"A finished item keeps its building busy until it is placed or leaves the building.",
		"Paused items free their building for the next item in the queue.",
		"Finished units leave from the building that has waited longest, so every factory delivers.",
		"Use SpeedUp: false: more buildings already mean more items at once.")]
	public class PxParallelProductionQueueInfo : ClassicProductionQueueInfo
	{
		public override object Create(ActorInitializer init) { return new PxParallelProductionQueue(init, this); }
	}

	public class PxParallelProductionQueue : ClassicProductionQueue
	{
		readonly Actor self;

		// Items that got a building on the last tick (drawn as building, the rest as queued)
		readonly HashSet<ProductionItem> active = new();
		readonly Dictionary<string, int> freeByType = new();
		readonly HashSet<Actor> counted = new();

		// World tick each building last delivered a unit
		readonly Dictionary<Actor, int> lastProduced = new();

		public PxParallelProductionQueue(ActorInitializer init, PxParallelProductionQueueInfo info)
			: base(init, info)
		{
			self = init.Self;
		}

		protected string ProductionType(ActorInfo unit)
		{
			// Some units may request a specific production type, which is ignored if the AllTech cheat is enabled
			return developerMode.AllTech ? Info.Type : unit.TraitInfo<BuildableInfo>().BuildAtProductionType ?? Info.Type;
		}

		/// <summary>Working (enabled, not paused) buildings of this player that produce this type.</summary>
		int CountProducers(string type)
		{
			counted.Clear();
			foreach (var p in self.World.ActorsWithTrait<Production>())
				if (p.Actor.Owner == self.Owner && !p.Trait.IsTraitDisabled && !p.Trait.IsTraitPaused && p.Trait.Info.Produces.Contains(type))
					counted.Add(p.Actor);

			return counted.Count;
		}

		public override int ParallelSlots => Math.Max(1, CountProducers(Info.Type));

		public override bool IsProducing(ProductionItem item)
		{
			return active.Contains(item);
		}

		protected override void TickInner(Actor self, bool allProductionPaused)
		{
			CancelUnbuildableItems();
			active.Clear();

			if (Queue.Count == 0 || allProductionPaused)
				return;

			// Give each item, in queue order, a free building of its type. Always tick at least one item
			// (like the classic queue) so a unit whose building is missing still finishes and waits for one.
			freeByType.Clear();
			var total = ParallelSlots;
			var rules = self.World.Map.Rules;
			foreach (var item in Queue.ToArray())
			{
				if (active.Count >= total)
					break;

				if (item.Paused)
					continue;

				var type = ProductionType(rules.Actors[item.Item]);
				if (!freeByType.TryGetValue(type, out var free))
					free = Math.Max(1, CountProducers(type));

				if (free <= 0)
					continue;

				freeByType[type] = free - 1;
				active.Add(item);
				item.Tick(playerResources);
			}
		}

		protected override bool BuildUnit(ActorInfo unit)
		{
			var type = ProductionType(unit);
			var producers = self.World.ActorsWithTrait<Production>()
				.Where(x => x.Actor.Owner == self.Owner && !x.Trait.IsTraitDisabled && x.Trait.Info.Produces.Contains(type))
				.ToList();

			if (producers.Count == 0)
			{
				CancelProduction(unit.Name, 1);
				return false;
			}

			return ProduceAt(unit, type, producers);
		}

		/// <summary>Spawns the finished unit at the building that delivered longest ago (primary building breaks ties).</summary>
		protected bool ProduceAt(ActorInfo unit, string type, IEnumerable<TraitPair<Production>> producers)
		{
			var ordered = producers
				.OrderBy(x => lastProduced.TryGetValue(x.Actor, out var t) ? t : -1)
				.ThenByDescending(x => x.Actor.TraitOrDefault<PrimaryBuilding>()?.IsPrimary == true)
				.ThenByDescending(x => x.Actor.ActorID);

			foreach (var p in ordered)
			{
				if (p.Trait.IsTraitPaused)
					continue;

				var inits = new TypeDictionary
				{
					new OwnerInit(self.Owner),
					new FactionInit(BuildableInfo.GetInitialFaction(unit, p.Trait.Faction))
				};

				var item = Queue.First(i => i.Done && i.Item == unit.Name);
				if (p.Trait.Produce(p.Actor, unit, type, inits, item.TotalCost))
				{
					foreach (var gone in lastProduced.Keys.Where(a => a.IsDead).ToList())
						lastProduced.Remove(gone);

					lastProduced[p.Actor] = self.World.WorldTick;
					EndProduction(item);
					return true;
				}
			}

			return false;
		}
	}
}

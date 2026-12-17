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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Radio call-outs for the local player of some nations: kills, enemy aircraft, attacks on the base, support powers,",
		"heavy losses and promotions. Purely cosmetic. Every kind of call-out has its own cooldown and two call-outs are",
		"never closer than MinimumGap, so a big battle stays readable.")]
	public class PxRadioChatterInfo : TraitInfo
	{
		[Desc("Faction internal names that hear these call-outs.")]
		public readonly HashSet<string> Factions = new();

		[Desc("Prepended to every sound name.")]
		public readonly string Prefix = "";

		public readonly float Volume = 1f;

		[Desc("Ticks between any two call-outs.")]
		public readonly int MinimumGap = 200;

		[Desc("Ticks between scans for enemy aircraft and enemies near the base.")]
		public readonly int ScanInterval = 50;

		[Desc("An enemy killed by the player's units.")]
		public readonly string[] KillSounds = { };
		public readonly int KillCooldown = 750;

		[Desc("An enemy of SniperTypes killed.")]
		public readonly string[] SniperKillSounds = { };
		public readonly HashSet<string> SniperTypes = new();
		public readonly int SniperKillCooldown = 750;

		[Desc("An enemy helicopter (aircraft that can hover) shot down.")]
		public readonly string[] HeliKillSounds = { };
		public readonly int HeliKillCooldown = 750;

		[Desc("The player's units start damaging enemies after EngageQuietTicks without doing so.")]
		public readonly string[] EngageSounds = { };
		public readonly int EngageQuietTicks = 1500;

		[Desc("LosingGroundLosses own units (not buildings) died within LosingGroundWindow ticks.")]
		public readonly string[] LosingGroundSounds = { };
		public readonly int LosingGroundLosses = 6;
		public readonly int LosingGroundWindow = 375;
		public readonly int LosingGroundCooldown = 1500;

		[Desc("A visible enemy helicopter flies within EnemyHeliRange of the player's actors.")]
		public readonly string[] EnemyHeliSounds = { };
		public readonly WDist EnemyHeliRange = WDist.FromCells(10);
		public readonly int EnemyHeliCooldown = 1125;

		[Desc("A visible enemy of UavTypes flies within UavRange of the player's buildings.")]
		public readonly string[] UavSounds = { };
		public readonly HashSet<string> UavTypes = new();
		public readonly WDist UavRange = WDist.FromCells(14);
		public readonly int UavCooldown = 1500;

		[Desc("At least HostilesCount visible enemy ground units come within HostilesRange of one of the player's BaseTypes.")]
		public readonly string[] HostilesSounds = { };
		public readonly HashSet<string> BaseTypes = new();
		public readonly WDist HostilesRange = WDist.FromCells(18);
		public readonly int HostilesCount = 6;
		public readonly int HostilesCooldown = 2250;

		[Desc("One of the player's units gains a level.")]
		public readonly string[] PromotionSounds = { };
		public readonly int PromotionCooldown = 1500;

		[Desc("Support power order name: sounds played when the player fires it.")]
		public readonly Dictionary<string, string[]> PowerSounds = new();

		public override object Create(ActorInitializer init) { return new PxRadioChatter(init.Self, this); }
	}

	public class PxRadioChatter : ITick, INotifyAppliedDamage, INotifyKilled, IResolveOrder
	{
		readonly PxRadioChatterInfo info;
		readonly Player owner;
		readonly World world;
		readonly Dictionary<string, int> nextAllowed = new();
		readonly Queue<int> recentLosses = new();
		HashSet<uint> helisSeen = new();
		Dictionary<uint, int> levels = new();
		SupportPowerManager powers;
		int nextAny;
		int lastDamageDealt = int.MinValue / 2;
		bool hostilesWereNear;

		public PxRadioChatter(Actor self, PxRadioChatterInfo info)
		{
			this.info = info;
			owner = self.Owner;
			world = self.World;
		}

		// Cosmetic only: the local player of a listed nation hears it, nobody else (and no simulation state changes)
		bool Enabled => owner == world.LocalPlayer && owner.WinState == WinState.Undefined
			&& info.Factions.Contains(owner.Faction.InternalName);

		bool Say(string kind, string[] sounds, int cooldown)
		{
			var now = world.WorldTick;
			if (sounds.Length == 0 || now < nextAny || (nextAllowed.TryGetValue(kind, out var next) && now < next))
				return false;

			nextAny = now + info.MinimumGap;
			nextAllowed[kind] = now + cooldown;
			Game.Sound.Play(SoundType.UI, info.Prefix + sounds.Random(Game.CosmeticRandom), info.Volume);
			return true;
		}

		void INotifyAppliedDamage.AppliedDamage(Actor attacker, Actor damaged, AttackInfo e)
		{
			if (!Enabled || damaged.Owner.RelationshipWith(owner) != PlayerRelationship.Enemy)
				return;

			var now = world.WorldTick;
			var quiet = now - lastDamageDealt > info.EngageQuietTicks;
			lastDamageDealt = now;

			if (e.DamageState != DamageState.Dead)
			{
				if (quiet)
					Say("engage", info.EngageSounds, 0);

				return;
			}

			if (info.SniperTypes.Contains(damaged.Info.Name))
				Say("sniper", info.SniperKillSounds, info.SniperKillCooldown);
			else if (damaged.Info.TraitInfoOrDefault<AircraftInfo>()?.CanHover == true)
				Say("chopper", info.HeliKillSounds, info.HeliKillCooldown);
			else if (!quiet || !Say("engage", info.EngageSounds, 0))
				Say("kill", info.KillSounds, info.KillCooldown);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			// self is the player's own actor that died
			if (!Enabled || self.Info.HasTraitInfo<BuildingInfo>())
				return;

			var now = world.WorldTick;
			recentLosses.Enqueue(now);
			while (recentLosses.Count > 0 && now - recentLosses.Peek() > info.LosingGroundWindow)
				recentLosses.Dequeue();

			if (recentLosses.Count >= info.LosingGroundLosses && Say("losing", info.LosingGroundSounds, info.LosingGroundCooldown))
				recentLosses.Clear();
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (!Enabled || !info.PowerSounds.TryGetValue(order.OrderString, out var sounds))
				return;

			// Only when the power really fires: ready now, or just reset by being fired (trait order is not fixed)
			powers ??= self.TraitOrDefault<SupportPowerManager>();
			if (powers != null && powers.Powers.TryGetValue(order.OrderString, out var power)
				&& !(power.Active && (power.Ready || power.RemainingTicks >= power.TotalTicks - 1)))
				return;

			Say("power-" + order.OrderString, sounds, 0);
		}

		void ITick.Tick(Actor self)
		{
			if (world.WorldTick % info.ScanInterval != 0 || !Enabled)
				return;

			ScanAircraft();
			ScanBase();
			ScanPromotions();
		}

		bool IsVisibleEnemy(Actor a)
		{
			return a.IsInWorld && !a.IsDead && a.Owner.RelationshipWith(owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(owner);
		}

		bool OwnActorNear(WPos pos, WDist range, bool buildingsOnly)
		{
			return world.FindActorsInCircle(pos, range).Any(a => a.Owner == owner && !a.IsDead
				&& (!buildingsOnly || a.Info.HasTraitInfo<BuildingInfo>()));
		}

		void ScanAircraft()
		{
			var seen = new HashSet<uint>();
			foreach (var a in world.ActorsHavingTrait<Aircraft>())
			{
				if (!IsVisibleEnemy(a) || world.Map.DistanceAboveTerrain(a.CenterPosition).Length <= 0)
					continue;

				if (info.UavTypes.Contains(a.Info.Name))
				{
					if (OwnActorNear(a.CenterPosition, info.UavRange, true))
						Say("uav", info.UavSounds, info.UavCooldown);

					continue;
				}

				if (a.Info.TraitInfo<AircraftInfo>().CanHover && OwnActorNear(a.CenterPosition, info.EnemyHeliRange, false))
				{
					// Call out helicopters that newly arrive, not the same ones every scan
					seen.Add(a.ActorID);
					if (!helisSeen.Contains(a.ActorID))
						Say("heli", info.EnemyHeliSounds, info.EnemyHeliCooldown);
				}
			}

			helisSeen = seen;
		}

		void ScanBase()
		{
			if (info.HostilesSounds.Length == 0)
				return;

			var near = false;
			foreach (var b in world.ActorsHavingTrait<Building>())
			{
				if (b.Owner != owner || b.IsDead || !b.IsInWorld || !info.BaseTypes.Contains(b.Info.Name))
					continue;

				var count = world.FindActorsInCircle(b.CenterPosition, info.HostilesRange)
					.Count(a => IsVisibleEnemy(a) && a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>());
				if (count >= info.HostilesCount)
				{
					near = true;
					break;
				}
			}

			// Only when they arrive, not for as long as they stay
			if (near && !hostilesWereNear)
				Say("hostiles", info.HostilesSounds, info.HostilesCooldown);

			hostilesWereNear = near;
		}

		void ScanPromotions()
		{
			if (info.PromotionSounds.Length == 0)
				return;

			var now = new Dictionary<uint, int>();
			var promoted = false;
			foreach (var p in world.ActorsWithTrait<GainsExperience>())
			{
				if (p.Actor.Owner != owner || p.Actor.IsDead)
					continue;

				now[p.Actor.ActorID] = p.Trait.Level;
				if (levels.TryGetValue(p.Actor.ActorID, out var before) && p.Trait.Level > before)
					promoted = true;
			}

			levels = now;
			if (promoted)
				Say("promotion", info.PromotionSounds, info.PromotionCooldown);
		}
	}
}

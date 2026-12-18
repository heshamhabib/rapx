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
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Orders
{
	public enum PxBlastFate { Destroyed, Damaged, Friendly }

	public readonly struct PxBlastTarget
	{
		public readonly Actor Actor;
		public readonly WPos Pos;
		public readonly bool Building;
		public readonly PxBlastFate Fate;

		public PxBlastTarget(Actor actor, WPos pos, bool building, PxBlastFate fate)
		{
			Actor = actor;
			Pos = pos;
			Building = building;
			Fate = fate;
		}
	}

	/// <summary>
	/// What a strike weapon's SpreadDamage warheads would do around an impact point (IDEA-60 strike planning HUD):
	/// the same falloff and armour (Versus) maths as SpreadDamageWarhead, without damage modifiers such as prone or
	/// veterancy, so it is an estimate. Scans only what the viewer can see: live actors in view and the frozen
	/// (last seen) buildings under fog, with their last seen health, so nothing hidden leaks.
	/// </summary>
	public sealed class PxBlastModel
	{
		// A target is marked only when the strike takes at least this share of its health
		const int DamagedShare = 15;

		readonly (SpreadDamageWarhead Warhead, WDist[] Ranges)[] spreads;
		readonly int scanRadius;

		/// <summary>Where the unarmoured damage drops under 2% of the peak: the edge drawn on the ground.</summary>
		public readonly int LethalRadius;

		/// <summary>Where it drops under 25%: the core ring.</summary>
		public readonly int CoreRadius;

		PxBlastModel(WeaponInfo weapon)
		{
			spreads = weapon.Warheads.OfType<SpreadDamageWarhead>().Where(w => w.Damage > 0)
				.Select(w => (w, w.Range ?? Exts.MakeArray(w.Falloff.Length, i => i * w.Spread)))
				.ToArray();

			var reach = spreads.Max(s => s.Ranges[^1].Length);
			var peak = DamageAt(0, null);
			for (var r = 0; r <= reach; r += 64)
			{
				var d = DamageAt(r, null);
				if (d * 4 >= peak)
					CoreRadius = r;

				if (d * 50 >= peak)
					LethalRadius = r;

				if (d * 200 >= peak)
					scanRadius = r;
			}
		}

		public static PxBlastModel For(WeaponInfo weapon)
		{
			return weapon != null && weapon.Warheads.OfType<SpreadDamageWarhead>().Any(w => w.Damage > 0) ? new PxBlastModel(weapon) : null;
		}

		/// <summary>The weapon a support power lands on its target, when it is one we can read.</summary>
		public static WeaponInfo WeaponFor(SupportPowerInfo info, Ruleset rules)
		{
			switch (info)
			{
				case NukePowerInfo nuke:
					return nuke.WeaponInfo;
				case PxFatmanStrikePowerInfo fatman:
					foreach (var bomber in fatman.Bombers)
						if (rules.Actors.TryGetValue(bomber.ToLowerInvariant(), out var ai) &&
							ai.TraitInfoOrDefault<PxStrategicBomberInfo>()?.WeaponInfo is WeaponInfo w)
							return w;

					return null;
				default:
					return null;
			}
		}

		static int Falloff(int[] falloff, WDist[] ranges, int distance)
		{
			var inner = ranges[0].Length;
			for (var i = 1; i < ranges.Length; i++)
			{
				var outer = ranges[i].Length;
				if (outer > distance)
					return int2.Lerp(falloff[i - 1], falloff[i], distance - inner, outer - inner);

				inner = outer;
			}

			return 0;
		}

		static int Versus(SpreadDamageWarhead w, ActorInfo victim)
		{
			if (victim == null || w.Versus.Count == 0)
				return 100;

			return Util.ApplyPercentageModifiers(100, victim.TraitInfos<ArmorInfo>()
				.Where(a => a.Type != null && w.Versus.ContainsKey(a.Type))
				.Select(a => w.Versus[a.Type]));
		}

		long DamageAt(int distance, ActorInfo victim, Func<SpreadDamageWarhead, bool> valid = null)
		{
			long total = 0;
			foreach (var (w, ranges) in spreads)
			{
				if (valid != null && !valid(w))
					continue;

				// The rings are sized from area damage only: a direct-hit warhead (Fatman's 100M inside 0c128) would
				// make everything else look like nothing next to its peak
				if (victim == null && valid == null && ranges[^1].Length < 1024)
					continue;

				var f = Falloff(w.Falloff, ranges, distance);
				if (f > 0)
					total += (long)w.Damage * f / 100 * Versus(w, victim) / 100;
			}

			return total;
		}

		// Distance the warheads measure: to the nearest edge of the actor's hit shapes, else to its centre
		static int Distance(Actor a, WPos pos, WPos impact)
		{
			if (a == null || a.IsDead)
				return (pos - impact).Length;

			var best = int.MaxValue;
			foreach (var t in a.EnabledTargetablePositions)
				if (t is HitShape h)
					best = Math.Min(best, h.DistanceFromEdge(a, impact).Length);

			return best == int.MaxValue ? (pos - impact).Length : best;
		}

		static bool Counts(Player owner) => owner != null && owner.Playable && !owner.NonCombatant;

		PxBlastFate? Fate(Player viewer, Player owner, long damage, int hp)
		{
			if (damage <= 0)
				return null;

			if (owner.IsAlliedWith(viewer))
				return PxBlastFate.Friendly;

			if (damage >= hp)
				return PxBlastFate.Destroyed;

			return damage * 100 >= (long)hp * DamagedShare ? PxBlastFate.Damaged : null;
		}

		/// <summary>Everything the viewer can see that the strike would hurt, and how badly.</summary>
		public void Scan(World world, Player viewer, WPos impact, List<PxBlastTarget> into)
		{
			into.Clear();
			var firedBy = viewer.PlayerActor;
			foreach (var a in world.FindActorsOnCircle(impact, new WDist(scanRadius)))
			{
				if (a.IsDead || !a.IsInWorld || !Counts(a.Owner) || a.Info.HasTraitInfo<HuskInfo>() || !a.CanBeViewedByPlayer(viewer))
					continue;

				var health = a.TraitOrDefault<IHealth>();
				if (health == null || health.HP <= 0)
					continue;

				var damage = DamageAt(Distance(a, a.CenterPosition, impact), a.Info, w => w.IsValidAgainst(a, firedBy));
				var fate = Fate(viewer, a.Owner, damage, health.HP);
				if (fate != null)
					into.Add(new PxBlastTarget(a, a.CenterPosition, a.Info.HasTraitInfo<BuildingInfo>(), fate.Value));
			}

			var frozen = viewer.FrozenActorLayer;
			if (frozen == null)
				return;

			foreach (var fa in frozen.FrozenActorsInCircle(world, impact, new WDist(scanRadius)))
			{
				if (!fa.IsValid || fa.HP <= 0 || !Counts(fa.Owner))
					continue;

				// The real actor only lends its shape (buildings do not move); health is the last one seen
				var live = fa.Actor;
				var damage = DamageAt(Distance(live, fa.CenterPosition, impact), fa.Info, w => w.IsValidAgainst(fa, firedBy));
				var fate = Fate(viewer, fa.Owner, damage, fa.HP);
				if (fate != null)
					into.Add(new PxBlastTarget(live, fa.CenterPosition, fa.Info.HasTraitInfo<BuildingInfo>(), fate.Value));
			}
		}
	}
}

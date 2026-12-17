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
using OpenRA.Activities;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Activities
{
	/// <summary>
	/// IDEA-59: the engine's FlyAttack (target tracking, rearming, stance changes) with real attack passes
	/// (PxAttackPass) in place of its fly-over-and-circle runs.
	/// </summary>
	public class PxJetAttack : Activity, IActivityNotifyStanceChanged
	{
		readonly Aircraft aircraft;
		readonly AttackAircraft attackAircraft;
		readonly Rearmable rearmable;
		readonly AttackSource source;
		readonly bool forceAttack;
		readonly Color? targetLineColor;
		readonly PxAttackPassesInfo info;

		Target target;
		Target lastVisibleTarget;
		WDist lastVisibleMaximumRange;
		BitSet<TargetableType> lastVisibleTargetTypes;
		Player lastVisibleOwner;
		bool useLastVisibleTarget;
		bool hasTicked;
		bool returnToBase;

		public PxJetAttack(Actor self, AttackSource source, in Target target, bool forceAttack, Color? targetLineColor, PxAttackPassesInfo info)
		{
			this.source = source;
			this.target = target;
			this.forceAttack = forceAttack;
			this.targetLineColor = targetLineColor;
			this.info = info;

			aircraft = self.Trait<Aircraft>();
			attackAircraft = self.Trait<AttackAircraft>();
			rearmable = self.TraitOrDefault<Rearmable>();

			if ((target.Type == TargetType.Actor && target.Actor.CanBeViewedByPlayer(self.Owner))
				|| target.Type == TargetType.FrozenActor || target.Type == TargetType.Terrain)
			{
				lastVisibleTarget = Target.FromPos(target.CenterPosition);
				lastVisibleMaximumRange = attackAircraft.GetMaximumRangeVersusTarget(target);

				if (target.Type == TargetType.Actor)
				{
					lastVisibleOwner = target.Actor.Owner;
					lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
				}
				else if (target.Type == TargetType.FrozenActor)
				{
					lastVisibleOwner = target.FrozenActor.Owner;
					lastVisibleTargetTypes = target.FrozenActor.TargetTypes;
				}
			}
		}

		public override bool Tick(Actor self)
		{
			returnToBase = false;

			if (aircraft.ForceLanding)
				Cancel(self);

			if (IsCanceling)
				return true;

			// AttackFollow cancelled the target (e.g. a stance change)
			if (hasTicked && attackAircraft.RequestedTarget.Type == TargetType.Invalid)
				return true;

			if (attackAircraft.IsTraitPaused)
				return false;

			target = target.Recalculate(self.Owner, out var targetIsHiddenActor);
			attackAircraft.SetRequestedTarget(target, forceAttack);
			hasTicked = true;

			if (!targetIsHiddenActor && target.Type == TargetType.Actor)
			{
				lastVisibleTarget = Target.FromTargetPositions(target);
				lastVisibleMaximumRange = attackAircraft.GetMaximumRangeVersusTarget(target);
				lastVisibleOwner = target.Actor.Owner;
				lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
			}
			else if (target.Type == TargetType.FrozenActor && !lastVisibleTarget.IsValidFor(self))
			{
				lastVisibleTarget = Target.FromTargetPositions(target);
				lastVisibleMaximumRange = attackAircraft.GetMaximumRangeVersusTarget(target);
				lastVisibleOwner = target.FrozenActor.Owner;
				lastVisibleTargetTypes = target.FrozenActor.TargetTypes;
			}

			useLastVisibleTarget = targetIsHiddenActor || !target.IsValidFor(self);
			if (useLastVisibleTarget && !lastVisibleTarget.IsValidFor(self))
				return true;

			// Out of ammo for this target: home to rearm (and back, unless AbortOnResupply)
			if (rearmable != null && !useLastVisibleTarget && attackAircraft.Armaments.All(x => x.IsTraitPaused || !x.Weapon.IsValidAgainst(target, self.World, self)))
			{
				if (source == AttackSource.AttackMove)
					return true;

				if (attackAircraft.Info.AbortOnResupply)
					NextActivity?.Cancel(self);

				QueueChild(new ReturnToBase(self));
				returnToBase = true;
				return attackAircraft.Info.AbortOnResupply;
			}

			if (lastVisibleMaximumRange == WDist.Zero)
				return true;

			QueueChild(new TakeOff(self));

			if (useLastVisibleTarget)
			{
				// Reached where it was last seen and it is not there: give up
				var pos = self.CenterPosition;
				if (lastVisibleTarget.IsInRange(pos, lastVisibleMaximumRange))
					return true;

				QueueChild(aircraft.MoveWithinRange(target, WDist.Zero, lastVisibleMaximumRange, lastVisibleTarget.CenterPosition, Color.Red));
				return false;
			}

			QueueChild(new PxAttackPass(self, target, lastVisibleMaximumRange, attackAircraft, info));
			return false;
		}

		protected override void OnLastRun(Actor self)
		{
			// Stop chasing the target, but keep firing on it while in range
			attackAircraft.ClearRequestedTarget();
		}

		void IActivityNotifyStanceChanged.StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance)
		{
			if (newStance > oldStance || forceAttack)
				return;

			if (!lastVisibleTarget.IsValidFor(self) || !autoTarget.HasValidTargetPriority(self, lastVisibleOwner, lastVisibleTargetTypes))
				attackAircraft.ClearRequestedTarget();
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (targetLineColor != null)
			{
				if (returnToBase)
					foreach (var n in ChildActivity.TargetLineNodes(self))
						yield return n;
				if (!returnToBase || !attackAircraft.Info.AbortOnResupply)
					yield return new TargetLineNode(useLastVisibleTarget ? lastVisibleTarget : target, targetLineColor.Value);
			}
		}
	}

	/// <summary>
	/// One attack pass: run in (pop up outside weapon range, dive while in it), fly through over the target, climb away
	/// breaking off to the side nearer the middle of the map, extend, then a teardrop turn the other way until the
	/// nose is back on the target. Firing is AttackFollow's, as with FlyAttack.
	/// </summary>
	public class PxAttackPass : Activity
	{
		enum Leg { RunIn, Away, TurnBack }

		readonly Aircraft aircraft;
		readonly AttackAircraft attack;
		readonly PxAttackPassesInfo info;
		readonly WDist range;

		Target target;
		WPos lastTargetPos;
		bool targetIsVisibleActor;
		Leg leg;
		WAngle breakFacing;
		int breakSide;

		public PxAttackPass(Actor self, in Target target, WDist range, AttackAircraft attack, PxAttackPassesInfo info)
		{
			this.target = target;
			this.range = range;
			this.attack = attack;
			this.info = info;
			aircraft = self.Trait<Aircraft>();
			lastTargetPos = target.CenterPosition;
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling)
				return true;

			// Cancel the pass if the target was killed (or became unattackable) while visible
			var targetWasVisibleActor = targetIsVisibleActor;
			target = target.Recalculate(self.Owner, out var targetIsHiddenActor);
			targetIsVisibleActor = target.Type == TargetType.Actor && !targetIsHiddenActor;
			if (targetWasVisibleActor && (!target.IsValidFor(self) || !attack.HasAnyValidWeapons(target)))
				return true;

			if (target.IsValidFor(self) && !targetIsHiddenActor)
				lastTargetPos = attack.GetTargetPosition(self.CenterPosition, target);

			var pos = self.CenterPosition;
			var toTarget = new WVec(lastTargetPos.X - pos.X, lastTargetPos.Y - pos.Y, 0);
			var distance = toTarget.HorizontalLength;
			var cruise = aircraft.Info.CruiseAltitude;
			var forward = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(aircraft.Facing));

			WAngle desired;
			WDist altitude;
			switch (leg)
			{
				case Leg.RunIn:
				{
					desired = distance > 0 ? toTarget.Yaw : aircraft.Facing;

					// Too close to turn onto it: fly on through and come round again
					if (InsideTurnCircle(pos, desired))
						desired = aircraft.Facing;

					altitude = distance > range.Length + info.RunIn.Length ? cruise
						: distance > range.Length ? cruise + info.PopUp
						: cruise - info.DiveDepth;

					// Passed over the target (or it is behind us, inside weapon range): pull up and away
					var behind = (long)forward.X * toTarget.X + (long)forward.Y * toTarget.Y < 0;
					if (distance < 2 * Math.Max(1, aircraft.MovementSpeed) || (behind && distance < range.Length))
						StartAway(self, pos);

					break;
				}

				case Leg.Away:
					desired = breakFacing;
					altitude = cruise + info.PopUp;
					if (distance > range.Length + info.Extend.Length)
						leg = Leg.TurnBack;

					break;

				default:
				{
					// The long way round, opposite the break: a teardrop back onto the run line
					altitude = cruise + info.PopUp;
					var error = (toTarget.Yaw - aircraft.Facing).Angle;
					if (error > 512)
						error = 1024 - error;

					if (error < 96)
						return true;

					desired = aircraft.Facing + new WAngle(-breakSide * 256);
					break;
				}
			}

			Fly.FlyTick(self, aircraft, desired, altitude);
			return false;
		}

		void StartAway(Actor self, WPos pos)
		{
			// Break towards the middle of the map so the turn back stays over the battlefield
			var map = self.World.Map;
			var tl = map.ProjectedTopLeft;
			var br = map.ProjectedBottomRight;
			var middle = new WVec((tl.X + br.X) / 2 - pos.X, (tl.Y + br.Y) / 2 - pos.Y, 0);
			var left = aircraft.Facing + info.BreakAngle;
			var right = aircraft.Facing - info.BreakAngle;
			breakSide = Dot(left, middle) >= Dot(right, middle) ? 1 : -1;
			breakFacing = breakSide > 0 ? left : right;
			leg = Leg.Away;
		}

		static long Dot(WAngle facing, WVec v)
		{
			var f = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(facing));
			return (long)f.X * v.X + (long)f.Y * v.Y;
		}

		bool InsideTurnCircle(WPos pos, WAngle desired)
		{
			// As the engine's Fly, plus a quarter for the roll in
			var radius = Fly.CalculateTurnRadius(aircraft.MovementSpeed, aircraft.TurnSpeed) * 5 / 4;
			var side = aircraft.Facing + new WAngle(Util.GetTurnDirection(aircraft.Facing, desired) * 256);
			var centre = pos + new WVec(0, -radius, 0).Rotate(WRot.FromYaw(side));
			return (lastTargetPos - centre).HorizontalLengthSquared < (long)radius * radius;
		}
	}
}

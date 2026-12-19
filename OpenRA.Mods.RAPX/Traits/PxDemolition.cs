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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.RAPX.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("Plants a timed demolition charge in a building (stock Demolition), for units that also infiltrate: a plain click",
		"plants it where infiltrating is not possible, and the force-attack modifier (Ctrl) plants it anywhere, even on",
		"buildings the unit could infiltrate. Pair with PxDemolishable on the targets for the countdown.")]
	public class PxDemolitionInfo : ConditionalTraitInfo
	{
		[Desc("Ticks from planting to the explosion.")]
		public readonly int DetonationDelay = 375;

		[Desc("Number of times to flash the target when planting.")]
		public readonly int Flashes = 3;

		[Desc("Delay before the flashing starts.")]
		public readonly int FlashesDelay = 4;

		[Desc("Interval between each flash.")]
		public readonly int FlashInterval = 4;

		[Desc("Behaviour when entering the structure.", "Possible values are Exit, Suicide, Dispose.")]
		public readonly EnterBehaviour EnterBehaviour = EnterBehaviour.Exit;

		[Desc("Types of damage that this trait causes. Leave empty for no damage types.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		[VoiceReference]
		public readonly string Voice = "Action";

		public readonly Color TargetLineColor = Color.Crimson;

		public readonly PlayerRelationship TargetRelationships = PlayerRelationship.Enemy | PlayerRelationship.Neutral;

		[CursorReference]
		[Desc("Cursor over a building the charge can go into.")]
		public readonly string Cursor = "detonate";

		public override object Create(ActorInitializer init) { return new PxDemolition(this); }
	}

	public class PxDemolition : ConditionalTrait<PxDemolitionInfo>, IIssueOrder, IResolveOrder, IOrderVoice
	{
		const string OrderName = "PxDetonate";

		public PxDemolition(PxDemolitionInfo info)
			: base(info) { }

		public IEnumerable<IOrderTargeter> Orders
		{
			get
			{
				if (IsTraitDisabled)
					yield break;

				// Above Infiltrate (7) while Ctrl is held, below it otherwise
				yield return new DetonateTargeter(Info, 8, true);
				yield return new DetonateTargeter(Info, 6, false);
			}
		}

		public Order IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID != OrderName || IsTraitDisabled)
				return null;

			return new Order(order.OrderID, self, target, queued);
		}

		public void ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != OrderName || IsTraitDisabled)
				return;

			if (order.Target.Type == TargetType.Actor &&
				!order.Target.Actor.TraitsImplementing<IDemolishable>().Any(i => i.IsValidTarget(order.Target.Actor, self)))
				return;

			self.QueueActivity(order.Queued, new PxDemolish(self, order.Target, Info.EnterBehaviour, Info.DetonationDelay, Info.Flashes,
				Info.FlashesDelay, Info.FlashInterval, Info.DamageTypes, Info.TargetLineColor));
			self.ShowTargetLines();
		}

		public string VoicePhraseForOrder(Actor self, Order order)
		{
			return !IsTraitDisabled && order.OrderString == OrderName ? Info.Voice : null;
		}

		sealed class DetonateTargeter : UnitOrderTargeter
		{
			readonly PxDemolitionInfo info;
			readonly bool forced;

			public DetonateTargeter(PxDemolitionInfo info, int priority, bool forced)
				: base(OrderName, priority, info.Cursor, true, false)
			{
				this.info = info;
				this.forced = forced;
			}

			bool Allowed(Player owner, Player self, TargetModifiers modifiers)
			{
				if (modifiers.HasModifier(TargetModifiers.ForceMove) || modifiers.HasModifier(TargetModifiers.ForceAttack) != forced)
					return false;

				return info.TargetRelationships.HasRelationship(owner.RelationshipWith(self));
			}

			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
			{
				return Allowed(target.Owner, self.Owner, modifiers) &&
					target.Info.HasTraitInfo<BuildingInfo>() &&
					target.TraitsImplementing<IDemolishable>().Any(i => i.IsValidTarget(target, self));
			}

			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
			{
				return Allowed(target.Owner, self.Owner, modifiers) &&
					target.Info.HasTraitInfo<BuildingInfo>() &&
					target.Info.TraitInfos<IDemolishableInfo>().Any(i => i.IsValidTarget(target.Info, self));
			}
		}
	}
}

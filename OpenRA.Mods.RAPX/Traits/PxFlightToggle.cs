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
using System.Reflection;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("Flying soldier (Sky Lancer): Deploy (F) swaps between the walking actor and the flying one (IntoActor).",
		"Unlike Transforms it keeps the current facing. On the soldier, the switch first charges the boot thrusters for",
		"ChargeTicks (ChargeSequence on the infantry body, WithPxThrusterFx glow and dust), then the flier appears on the",
		"ground and climbs away. A flier lands on a free cell first; the soldier it becomes plays LandSequence.",
		"Health, veterancy, selection and control group carry over (engine Transform activity).")]
	public class PxFlightToggleInfo : PausableConditionalTraitInfo, Requires<IFacingInfo>
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("Actor to turn into (the flier on the soldier, the soldier on the flier).")]
		public readonly string IntoActor = null;

		[Desc("Ticks the thrusters charge before take-off (soldier only; 0 = none).")]
		public readonly int ChargeTicks = 0;

		[Desc("Infantry body sequence played while charging (skipped if the image has none).")]
		public readonly string ChargeSequence = "takeoff";

		[Desc("Infantry body sequence played by the soldier right after landing (skipped if the image has none).")]
		public readonly string LandSequence = "land";

		[Desc("Sounds played when the switch starts (the charge on the soldier, the descent on the flier).")]
		public readonly string[] StartSounds = Array.Empty<string>();

		[Desc("Sounds played the moment the actor is swapped.")]
		public readonly string[] Sounds = Array.Empty<string>();

		[CursorReference]
		public readonly string DeployCursor = "deploy";

		[VoiceReference]
		public readonly string Voice = "Action";

		public override object Create(ActorInitializer init) { return new PxFlightToggle(init, this); }
	}

	/// <summary>Set on the actor made by a switch, so it plays its arrival (take-off climb, landing pose and dust).</summary>
	public class PxFlightToggleInit : RuntimeFlagInit, ISingleInstanceInit { }

	public class PxFlightToggle : PausableConditionalTrait<PxFlightToggleInfo>, IIssueOrder, IResolveOrder, IOrderVoice,
		IIssueDeployOrder, ITransformActorInitModifier, INotifyCreated
	{
		const string OrderID = "PxFlightToggle";

		// WithInfantryBody keeps its animation protected; the land / take-off poses play on it directly
		static readonly FieldInfo DefaultAnimationField =
			typeof(WithInfantryBody).GetField("DefaultAnimation", BindingFlags.Instance | BindingFlags.NonPublic);

		readonly IFacing facing;
		readonly string faction;

		/// <summary>0..1 while the thrusters charge for take-off (read by WithPxThrusterFx).</summary>
		public float Charge { get; private set; }

		/// <summary>True on the actor a switch just made (WithPxThrusterFx plays the arrival burst).</summary>
		public bool Arrived { get; }

		public PxFlightToggle(ActorInitializer init, PxFlightToggleInfo info)
			: base(info)
		{
			facing = init.Self.Trait<IFacing>();
			faction = init.GetValue<FactionInit, string>(init.Self.Owner.Faction.InternalName);
			Arrived = init.Contains<PxFlightToggleInit>();
		}

		void INotifyCreated.Created(Actor self)
		{
			if (!Arrived)
				return;

			// A flier made on the ground stays there unless told to climb (Aircraft idles landed when it can land)
			if (self.Info.HasTraitInfo<AircraftInfo>())
				self.QueueActivity(new TakeOff(self));
			else
				PlayBodySequence(self, Info.LandSequence);
		}

		void ITransformActorInitModifier.ModifyTransformActorInit(Actor self, TypeDictionary init)
		{
			init.Add(new PxFlightToggleInit());
		}

		internal void SetCharge(float charge) { Charge = charge; }

		internal static void PlayBodySequence(Actor self, string sequence)
		{
			if (string.IsNullOrEmpty(sequence))
				return;

			var body = self.TraitOrDefault<WithInfantryBody>();
			if (body != null && DefaultAnimationField?.GetValue(body) is Animation anim && anim.HasSequence(sequence))
				anim.PlayThen(sequence, () => body.PlayStandAnimation(self));
		}

		Activity ToggleActivity()
		{
			var transform = new Transform(Info.IntoActor)
			{
				Facing = facing.Facing,
				Sounds = Info.Sounds,
				Faction = faction,
				SkipMakeAnims = true
			};

			return new PxFlightSwitch(this, transform);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (!IsTraitDisabled)
					yield return new DeployOrderTargeter(OrderID, 5, () => Info.DeployCursor);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			return order.OrderID == OrderID ? new Order(OrderID, self, queued) : null;
		}

		Order IIssueDeployOrder.IssueDeployOrder(Actor self, bool queued) { return new Order(OrderID, self, queued); }

		bool IIssueDeployOrder.CanIssueDeployOrder(Actor self, bool queued) { return !IsTraitPaused && !IsTraitDisabled; }

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == OrderID ? Info.Voice : null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString == OrderID && !IsTraitPaused && !IsTraitDisabled)
				self.QueueActivity(order.Queued, ToggleActivity());
		}

		/// <summary>Start sounds, the thruster charge (soldier), then the engine Transform (which lands a flier first).</summary>
		sealed class PxFlightSwitch : Activity
		{
			readonly PxFlightToggle toggle;
			readonly Activity transform;
			int ticks;
			bool charging;

			public PxFlightSwitch(PxFlightToggle toggle, Activity transform)
			{
				this.toggle = toggle;
				this.transform = transform;
			}

			protected override void OnFirstRun(Actor self)
			{
				foreach (var s in toggle.Info.StartSounds)
					Game.Sound.Play(SoundType.World, s, self.CenterPosition);

				charging = toggle.Info.ChargeTicks > 0 && !self.Info.HasTraitInfo<AircraftInfo>();
				if (charging)
				{
					// The charge cannot be interrupted: the thrusters are already lit
					IsInterruptible = false;
					PlayBodySequence(self, toggle.Info.ChargeSequence);
				}
			}

			public override bool Tick(Actor self)
			{
				if (charging)
				{
					ticks++;
					toggle.SetCharge(Math.Min(1f, ticks / (float)toggle.Info.ChargeTicks));
					if (ticks < toggle.Info.ChargeTicks)
						return false;

					charging = false;
					IsInterruptible = true;
					QueueChild(transform);
					return false;
				}

				if (ticks == 0 && !IsCanceling)
				{
					ticks = 1;
					QueueChild(transform);
					return false;
				}

				toggle.SetCharge(0);
				return true;
			}

			protected override void OnLastRun(Actor self)
			{
				toggle.SetCharge(0);
			}
		}
	}
}

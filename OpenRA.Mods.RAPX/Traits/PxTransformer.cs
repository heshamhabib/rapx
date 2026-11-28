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
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("Transformer titans: a vehicle that drives and a robot that fights. Deploy (F) transforms it either way",
		"(ToRobotSequence / ToVehicleSequence on the robot body). The robot walks when ordered to move (or, RobotWalks",
		"false, transforms and drives); a vehicle sent to attack transforms into the robot once it stops in range. While it",
		"stands still (pause Mobile on TransformingCondition) and its attack should pause on !robot || transforming (the",
		"attack trait, not the armaments: with every armament paused the engine drops the attack order).")]
	public class PxTransformerInfo : TraitInfo, Requires<WithSpriteBodyInfo>, Requires<IMoveInfo>
	{
		[Desc("Name of the WithSpriteBody that shows the robot (and plays both transformations).")]
		public readonly string RobotBody = "body";

		[GrantedConditionReference]
		[Desc("Granted while it is (or is turning into) the robot.")]
		public readonly string RobotCondition = "robot";

		[GrantedConditionReference]
		[Desc("Granted while either transformation plays.")]
		public readonly string TransformingCondition = "transforming";

		[SequenceReference]
		public readonly string ToRobotSequence = "torobot";

		[SequenceReference]
		public readonly string ToVehicleSequence = "tovehicle";

		[Desc("Ticks the vehicle -> robot transformation takes (match the sequence: frames x tick / 40).")]
		public readonly int ToRobotTicks = 50;

		[Desc("Ticks the robot -> vehicle transformation takes.")]
		public readonly int ToVehicleTicks = 25;

		[Desc("Ticks a vehicle sent to attack must stand still before it transforms (short waits on the road do not).")]
		public readonly int StopDelay = 12;

		public readonly string DeployCursor = "deploy";

		public readonly string DeployBlockedCursor = "deploy-blocked";

		[Desc("The robot walks when ordered to move (give it a walk sequence). False: it transforms and drives instead.")]
		public readonly bool RobotWalks = true;

		[Desc("Terrain types the robot can stand on. Empty: any. (A flyer stays in jet mode over water and cliffs.)")]
		public readonly string[] RobotTerrainTypes = System.Array.Empty<string>();

		[Desc("Sounds played as each transformation starts (when the direction has none of its own below).")]
		public readonly string[] TransformSounds = System.Array.Empty<string>();

		[Desc("Played as it transforms into the robot.")]
		public readonly string[] ToRobotSounds = System.Array.Empty<string>();

		[Desc("Played as it transforms into the vehicle.")]
		public readonly string[] ToVehicleSounds = System.Array.Empty<string>();

		[VoiceReference]
		[Desc("Voice line for the deploy (transform) order.")]
		public readonly string Voice = "Action";

		public override object Create(ActorInitializer init) { return new PxTransformer(init.Self, this); }
	}

	public class PxTransformer : ITick, INotifyCreated, IIssueOrder, IResolveOrder, IIssueDeployOrder, IOrderVoice
	{
		const string OrderName = "PxTransform";

		enum Mode { Vehicle, ToRobot, Robot, ToVehicle }

		readonly PxTransformerInfo info;
		readonly IMove move;
		WithSpriteBody body;
		Mode mode = Mode.Vehicle;
		int robotToken = Actor.InvalidConditionToken;
		int transformingToken = Actor.InvalidConditionToken;
		int timer;
		int still;

		public PxTransformer(Actor self, PxTransformerInfo info)
		{
			this.info = info;
			move = self.Trait<IMove>();
		}

		void INotifyCreated.Created(Actor self)
		{
			body = self.TraitsImplementing<WithSpriteBody>().First(b => b.Info.Name == info.RobotBody);

			// The robot body starts hidden (vehicle mode), and a hidden WithSpriteBody has no animation until it is
			// first shown; WithMoveAnimation reads its current sequence on every movement change, even while disabled,
			// and crashed on the null. Start the idle on it now (it stays hidden until the robot condition shows it).
			if (body.DefaultAnimation.CurrentSequence == null)
				body.DefaultAnimation.PlayRepeating(body.NormalizeSequence(self, body.Info.Sequence));
		}

		bool Moving => move.CurrentMovementTypes.HasMovementType(MovementType.Horizontal);

		// An attack order (or an auto-target attack) somewhere in the activity chain
		static bool Attacking(Actor self)
		{
			return self.CurrentActivity != null &&
				self.CurrentActivity.ActivitiesImplementing<IActivityNotifyStanceChanged>().Any(a => a is Attack);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				yield return new DeployOrderTargeter(OrderName, 5,
					() => mode == Mode.Vehicle && !CanStandHereCached ? info.DeployBlockedCursor : info.DeployCursor);
			}
		}

		bool CanStandHereCached { get; set; } = true;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			return order.OrderID == OrderName ? new Order(order.OrderID, self, queued) : null;
		}

		Order IIssueDeployOrder.IssueDeployOrder(Actor self, bool queued) { return new Order(OrderName, self, queued); }

		bool IIssueDeployOrder.CanIssueDeployOrder(Actor self, bool queued) { return true; }

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == OrderName ? info.Voice : null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != OrderName)
				return;

			if (mode == Mode.Vehicle && CanStandHere(self))
			{
				self.CancelActivity();
				Begin(self, Mode.ToRobot, info.ToRobotSequence, info.ToRobotTicks);
			}
			else if (mode == Mode.Robot)
			{
				self.CancelActivity();
				Begin(self, Mode.ToVehicle, info.ToVehicleSequence, info.ToVehicleTicks);
			}
		}

		bool CanStandHere(Actor self)
		{
			if (info.RobotTerrainTypes.Length == 0)
				return true;

			var terrain = self.World.Map.GetTerrainInfo(self.Location).Type;
			return info.RobotTerrainTypes.Contains(terrain);
		}

		void Begin(Actor self, Mode next, string sequence, int ticks)
		{
			mode = next;
			timer = ticks;
			if (transformingToken == Actor.InvalidConditionToken)
				transformingToken = self.GrantCondition(info.TransformingCondition);

			if (robotToken == Actor.InvalidConditionToken)
				robotToken = self.GrantCondition(info.RobotCondition);

			body.PlayCustomAnimation(self, sequence);
			var own = next == Mode.ToRobot ? info.ToRobotSounds : info.ToVehicleSounds;
			var sounds = own.Length > 0 ? own : info.TransformSounds;
			if (sounds.Length > 0)
				Game.Sound.Play(SoundType.World, sounds.Random(self.World.SharedRandom), self.CenterPosition);
		}

		void ITick.Tick(Actor self)
		{
			switch (mode)
			{
				case Mode.Vehicle:
					still = Moving ? 0 : still + 1;
					CanStandHereCached = CanStandHere(self);
					if (still >= info.StopDelay && CanStandHereCached && Attacking(self))
						Begin(self, Mode.ToRobot, info.ToRobotSequence, info.ToRobotTicks);

					break;

				case Mode.Robot:
					if (!info.RobotWalks && Moving)
						Begin(self, Mode.ToVehicle, info.ToVehicleSequence, info.ToVehicleTicks);

					break;

				case Mode.ToRobot:
					if (--timer > 0)
						break;

					mode = Mode.Robot;
					transformingToken = self.RevokeCondition(transformingToken);
					break;

				case Mode.ToVehicle:
					if (--timer > 0)
						break;

					mode = Mode.Vehicle;
					still = 0;
					transformingToken = self.RevokeCondition(transformingToken);
					robotToken = self.RevokeCondition(robotToken);
					break;
			}
		}
	}
}

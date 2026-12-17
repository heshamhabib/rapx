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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("IDEA-59 flight model lite for jets: speed is energy (hard turns and climbs bleed it, dives and thrust win it",
		"back), a slower jet turns tighter and a fast one wider, and the jet has to roll into a turn before it turns",
		"(and roll out as it lines up). Drives the engine's Fly.FlyTick whenever the jet flies its own course; formation",
		"places and carrier patterns keep their own speeds. Integer maths only (lockstep-safe).")]
	public class PxFlightModelInfo : ConditionalTraitInfo, Requires<AircraftInfo>
	{
		[Desc("Slowest the jet can bleed down to, percent of its cruise Speed.")]
		public readonly int MinSpeed = 70;

		[Desc("Fastest it can dive up to, percent of cruise.")]
		public readonly int MaxSpeed = 135;

		[Desc("Speed thrust wins back per second while below cruise, percent of cruise.")]
		public readonly int Acceleration = 8;

		[Desc("Speed drag takes per second while above cruise, percent of cruise.")]
		public readonly int Drag = 6;

		[Desc("Speed lost per second in the hardest turn, percent of cruise (grows with the square of the turn rate).")]
		public readonly int TurnBleed = 35;

		[Desc("Speed lost per second climbing at MaximumPitch, percent of cruise; diving that steeply gains as much.")]
		public readonly int ClimbBleed = 18;

		[Desc("Turn rate when slowest, percent of TurnSpeed (turn rate goes as cruise / speed, so fast is wide).")]
		public readonly int MaxTurnBoost = 140;

		[Desc("Turn rate when fastest, percent of TurnSpeed.")]
		public readonly int MinTurnRate = 65;

		[Desc("Ticks from wings level to full bank.")]
		public readonly int RollTicks = 10;

		[Desc("Heading error at which the jet starts rolling out of a turn.")]
		public readonly WAngle RollOutAngle = new(96);

		public override object Create(ActorInitializer init) { return new PxFlightModel(init.Self, this); }
	}

	public class PxFlightModel : ConditionalTrait<PxFlightModelInfo>, IAircraftFlightModel, ITick, ISync
	{
		const int Cruise = 10000;

		// 25 ticks a second; percent of cruise per second -> 1/10000 of cruise per tick
		const int PerSecond = Cruise / 100 / 25;

		readonly Aircraft aircraft;

		[Sync]
		int speed = Cruise;

		[Sync]
		int bank;

		int maxTurn = 1;
		int flownTick = -1;

		/// <summary>Bank, -1024..1024: + is rolled into a turn towards a higher WAngle.</summary>
		public int Bank => bank;

		/// <summary>Speed in percent of cruise.</summary>
		public int SpeedPercent => speed / 100;

		/// <summary>True when the flight model flew the jet this tick (not a formation or carrier override).</summary>
		public bool Flying(Actor self) => flownTick >= self.World.WorldTick - 1;

		public PxFlightModel(Actor self, PxFlightModelInfo info)
			: base(info)
		{
			aircraft = self.Trait<Aircraft>();
		}

		bool IAircraftFlightModel.FlightModelActive => !IsTraitDisabled;

		int IAircraftFlightModel.FlightSpeed(int cruiseSpeed)
		{
			return Math.Max(1, (int)((long)cruiseSpeed * speed / Cruise));
		}

		WAngle IAircraftFlightModel.FlightTurnSpeed(WAngle turnSpeed, WAngle facing, WAngle desiredFacing)
		{
			// G-limited: the turn rate goes as 1 / speed, so a jet that bled speed turns tighter
			var boost = Math.Clamp(Cruise * 100 / Math.Max(1, speed), Info.MinTurnRate, Info.MaxTurnBoost);
			maxTurn = Math.Max(1, turnSpeed.Angle * boost / 100);

			var error = (desiredFacing - facing).Angle;
			if (error > 512)
				error -= 1024;

			var rollOut = Math.Max(1, Info.RollOutAngle.Angle);
			var targetBank = Math.Sign(error) * Math.Min(1024, Math.Abs(error) * 1024 / rollOut);
			var rollStep = 1024 / Math.Max(1, Info.RollTicks);
			bank += Math.Clamp(targetBank - bank, -rollStep, rollStep);

			// Still rolling the other way (or wings level): no turn yet
			if (error == 0 || Math.Sign(bank) != Math.Sign(error))
				return WAngle.Zero;

			return new WAngle(Math.Max(1, maxTurn * Math.Abs(bank) / 1024));
		}

		void IAircraftFlightModel.FlightTicked(Actor self, WAngle turned, in WVec move)
		{
			flownTick = self.World.WorldTick;

			var t = turned.Angle > 512 ? 1024 - turned.Angle : turned.Angle;
			var frac = Math.Min(1024, t * 1024 / maxTurn);
			var delta = -(int)((long)Info.TurnBleed * PerSecond * frac * frac / (1024 * 1024));

			// Climbing trades speed for height, diving the reverse
			var steepest = move.HorizontalLength * aircraft.Info.MaximumPitch.Tan() / 1024;
			if (steepest > 0 && move.Z != 0)
				delta -= (int)Math.Clamp((long)move.Z * Info.ClimbBleed * PerSecond / steepest, -4L * Info.ClimbBleed * PerSecond, 4L * Info.ClimbBleed * PerSecond);

			delta += Throttle();
			speed = Math.Clamp(speed + delta, Info.MinSpeed * 100, Info.MaxSpeed * 100);
		}

		int Throttle()
		{
			if (speed < Cruise)
				return Math.Min(Info.Acceleration * PerSecond, Cruise - speed);

			if (speed > Cruise)
				return -Math.Min(Info.Drag * PerSecond, speed - Cruise);

			return 0;
		}

		void ITick.Tick(Actor self)
		{
			// Flown by something else (formation place, carrier pattern, landing): settle back to level cruise
			if (flownTick >= self.World.WorldTick - 1)
				return;

			var rollStep = 1024 / Math.Max(1, Info.RollTicks);
			bank -= Math.Clamp(bank, -rollStep, rollStep);
			speed += Throttle();
		}
	}
}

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
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	public enum PxFormationShape { None = 0, Line = 1, Box = 2, Wedge = 3 }

	[Desc("A unit the player can put in a formation from the command bar (Line, Box or Wedge buttons, PxFormationBarLogic).",
		"Setting a shape forms the selected units up where they stand; from then on every Move and Attack Move order given",
		"to them together puts each one on its own place of that shape at the destination, spaced by the units' size so",
		"none overlap (PxGroupFormations on the World actor). Units without a shape move as before.")]
	// The engine's AttackMoveInfo is internal: Guard (public) also needs only IMoveInfo, so it is resolved in the same pass
	// as AttackMove, and coming after it puts this trait after AttackMove too (every unit template has both).
	public class PxGroupFormationInfo : TraitInfo, NotBefore<IMoveInfo>, NotBefore<GuardInfo>
	{
		[Desc("Room the unit takes in a formation (width, height). Empty: its DecorationBounds, else its Bounds.")]
		public readonly WDist[] Size = null;

		[Desc("Empty space kept between the unit and its neighbours.")]
		public readonly WDist Gap = new(384);

		[Desc("Step to the unit ahead / behind in a formation, for each of the 8 headings (north first, clockwise), in",
			"world units, all units facing the heading. Empty: worked out from Size. For long units measure them from the",
			"sprite: artsrc/formations/measure_spacing.py.")]
		public readonly int[] ForwardSpacing = null;

		[Desc("Step to the unit alongside, for each of the 8 headings (as ForwardSpacing).")]
		public readonly int[] SideSpacing = null;

		public override object Create(ActorInitializer init) { return new PxGroupFormation(init.Self, this); }
	}

	public class PxGroupFormation : IResolveOrder, ISync
	{
		public const string SetOrder = "PxSetFormation";

		/// <summary>Width and height this unit needs in a formation, gap included (world units).</summary>
		public readonly int2 Room;

		readonly PxGroupFormationInfo info;

		public PxFormationShape Shape { get; private set; }

		// Sync hashes ints only
		[Sync]
		int SyncShape => (int)Shape;

		public PxGroupFormation(Actor self, PxGroupFormationInfo info)
		{
			this.info = info;
			var size = info.Size;
			if (size == null || size.Length < 2)
			{
				var bounds = self.Info.TraitInfos<InteractableInfo>().FirstOrDefault();
				size = bounds?.DecorationBounds ?? bounds?.Bounds;
			}

			var w = size != null && size.Length >= 2 ? size[0].Length : 1024;
			var h = size != null && size.Length >= 2 ? size[1].Length : 1024;
			Room = new int2(w + info.Gap.Length, h + info.Gap.Length);
		}

		/// <summary>Steps to the next unit along and across a formation facing heading (0 = north, clockwise), with
		/// (x, y) its direction in -1..1 steps.</summary>
		public (int Forward, int Side) Steps(int heading, int x, int y)
		{
			if (info.ForwardSpacing?.Length == 8 && info.SideSpacing?.Length == 8)
				return (info.ForwardSpacing[heading], info.SideSpacing[heading]);

			// Size box: far enough along the step that the boxes clear on one axis
			return (Clear(x, y), Clear(-y, x));
		}

		int Clear(int x, int y)
		{
			// A diagonal step moves 724/1024 per axis
			var axis = x != 0 && y != 0 ? 724 : 1024;
			var k = int.MaxValue;
			if (x != 0)
				k = Room.X * 1024 / axis;

			if (y != 0)
				k = System.Math.Min(k, Room.Y * 1024 / axis);

			return k;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			var formations = self.World.WorldActor.TraitOrDefault<PxGroupFormations>();
			if (formations == null)
				return;

			switch (order.OrderString)
			{
				case SetOrder:
				{
					Shape = order.ExtraData <= (uint)PxFormationShape.Wedge ? (PxFormationShape)order.ExtraData : PxFormationShape.None;
					if (Shape == PxFormationShape.None || self.TraitOrDefault<IMove>() == null)
						return;

					// Form up around the group's middle, facing the way the first unit faces
					var group = formations.Join(self, SetOrder + Shape, null, Shape);
					self.QueueActivity(false, new PxFormationMove(self, group, false, false, Color.Green));
					self.ShowTargetLines();
					return;
				}

				case "Move":
				case "AttackMove":
				case "AssaultMove":
				{
					if (Shape == PxFormationShape.None)
						return;

					// The mover (Mobile / Aircraft / AttackMove) resolved this order just before us (NotBefore) and queued
					// its activity last: swap it for our place in the formation.
					var last = self.CurrentActivity;
					while (last?.NextActivity != null)
						last = last.NextActivity;

					var attackMove = order.OrderString != "Move";
					var expected = attackMove ? last is AttackMoveActivity : last is Move or Fly;
					if (!expected || last.State != ActivityState.Queued)
						return;

					last.Cancel(self, true);
					var key = order.OrderString + order.Queued + Shape + TargetKey(order.Target);
					var group = formations.Join(self, key, order.Target.CenterPosition, Shape);
					var color = attackMove ? Color.OrangeRed : Color.Green;
					self.QueueActivity(new PxFormationMove(self, group, attackMove, order.OrderString == "AssaultMove", color));
					self.ShowTargetLines();
					return;
				}
			}
		}

		static string TargetKey(in Target target)
		{
			switch (target.Type)
			{
				case TargetType.Actor:
					return "a" + target.Actor.ActorID;
				case TargetType.FrozenActor:
					return "f" + target.FrozenActor.ID;
				default:
					var p = target.CenterPosition;
					return "t" + p.X + "," + p.Y;
			}
		}
	}
}

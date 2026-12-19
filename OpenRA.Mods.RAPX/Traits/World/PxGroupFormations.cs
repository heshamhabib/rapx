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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Gathers the units given one formation order (PxGroupFormation) into a group and works out each one's place.")]
	public class PxGroupFormationsInfo : TraitInfo<PxGroupFormations> { }

	public sealed class PxGroupFormations
	{
		// Every unit of one click gets its own order, all resolved in the same tick: those with the same key form one group
		readonly Dictionary<(Player Owner, string Key), PxFormationGroup> joining = new();
		int joiningTick = -1;

		public PxFormationGroup Join(Actor self, string key, WPos? destination, PxFormationShape shape)
		{
			var tick = self.World.WorldTick;
			if (tick != joiningTick)
			{
				joining.Clear();
				joiningTick = tick;
			}

			if (!joining.TryGetValue((self.Owner, key), out var group))
				joining[(self.Owner, key)] = group = new PxFormationGroup(destination, shape);

			group.Join(self);
			return group;
		}
	}

	/// <summary>
	/// The units of one formation order. Their places are worked out once, when the first of them starts moving (by
	/// then every unit of the order has joined): the shape is laid out around the destination (or the group's middle
	/// when forming up), turned to the nearest of 8 directions the group travels in, and every unit turns to that
	/// heading when it gets there. The steps between neighbours come from the biggest unit, per heading
	/// (PxGroupFormation.Steps): a long airship needs a long step nose to tail but a short one side by side.
	/// </summary>
	public sealed class PxFormationGroup
	{
		// The 8 headings, north first, clockwise, as steps of -1..1
		static readonly (int X, int Y)[] Headings = { (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1) };

		readonly List<Actor> members = new();
		readonly WPos? destination;
		readonly PxFormationShape shape;
		Dictionary<Actor, WPos> places;

		/// <summary>The way the formation faces once laid out, or null for a lone unit (it keeps its own facing).</summary>
		public WAngle? Facing { get; private set; }

		public PxFormationGroup(WPos? destination, PxFormationShape shape)
		{
			this.destination = destination;
			this.shape = shape;
		}

		public void Join(Actor self)
		{
			if (!members.Contains(self))
				members.Add(self);
		}

		public WPos PlaceFor(Actor self)
		{
			places ??= LayOut();
			return places.TryGetValue(self, out var p) ? p : destination ?? self.CenterPosition;
		}

		Dictionary<Actor, WPos> LayOut()
		{
			var result = new Dictionary<Actor, WPos>();
			var units = members.Where(a => !a.IsDead && a.IsInWorld).OrderBy(a => a.ActorID).ToList();
			var n = units.Count;
			if (n == 0)
				return result;

			long sx = 0, sy = 0;
			foreach (var a in units)
			{
				sx += a.CenterPosition.X;
				sy += a.CenterPosition.Y;
			}

			var middle = new WPos((int)(sx / n), (int)(sy / n), 0);
			var to = destination ?? middle;
			if (n == 1)
			{
				result[units[0]] = to;
				return result;
			}

			// Heading: the way the group travels, or the first unit's facing when forming up or moving less than a cell
			var d = to - middle;
			if (d.HorizontalLengthSquared < 1024L * 1024)
			{
				var facing = units[0].TraitOrDefault<IFacing>()?.Facing ?? WAngle.Zero;
				d = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(facing));
			}

			var (fx, fy) = Octant(d.X, d.Y);
			var heading = Array.IndexOf(Headings, (fx, fy));
			int rx = -fy, ry = fx;
			Facing = new WVec(fx, fy, 0).Yaw;

			var stepF = 1;
			var stepR = 1;
			foreach (var a in units)
			{
				var (f, r) = a.Trait<PxGroupFormation>().Steps(heading, fx, fy);
				stepF = Math.Max(stepF, f);
				stepR = Math.Max(stepR, r);
			}

			// One step along a heading: 1024 per axis straight, 724 per axis on a diagonal
			var unit = fx != 0 && fy != 0 ? 724 : 1024;

			// Places in half steps: (forward, right), front rank first
			var ranks = Ranks(shape, n);
			var slots = new List<(int F, int R)>();
			for (var k = 0; k < ranks.Count; k++)
				for (var j = 0; j < ranks[k]; j++)
					slots.Add((-2 * k, 2 * j - (ranks[k] - 1)));

			// Centre the shape on the destination: forward offsets are kept times n until the end
			var sumF = slots.Sum(s => (long)s.F);

			// Front units take the front rank, left to right; so on down the ranks (keeps paths from crossing)
			long Forward(Actor a) => (long)(a.CenterPosition.X - middle.X) * fx + (long)(a.CenterPosition.Y - middle.Y) * fy;
			long Right(Actor a) => (long)(a.CenterPosition.X - middle.X) * rx + (long)(a.CenterPosition.Y - middle.Y) * ry;
			var queue = units.OrderByDescending(Forward).ThenBy(a => a.ActorID).ToList();
			var next = 0;
			for (var k = 0; k < ranks.Count; k++)
			{
				var rank = queue.Skip(next).Take(ranks[k]).OrderBy(Right).ThenBy(a => a.ActorID).ToList();
				for (var j = 0; j < rank.Count; j++)
				{
					var (f, r) = slots[next + j];
					var forward = (f * n - sumF) * stepF;
					var side = (long)r * n * stepR;
					var x = (forward * fx + side * rx) * unit / (2048L * n);
					var y = (forward * fy + side * ry) * unit / (2048L * n);
					result[rank[j]] = new WPos(to.X + (int)x, to.Y + (int)y, 0);
				}

				next += ranks[k];
			}

			return result;
		}

		/// <summary>How many units stand in each rank, front first.</summary>
		static List<int> Ranks(PxFormationShape shape, int n)
		{
			var ranks = new List<int>();
			switch (shape)
			{
				case PxFormationShape.Line:
					ranks.Add(n);
					break;

				case PxFormationShape.Wedge:
					for (var size = 1; n > 0; size++)
					{
						ranks.Add(Math.Min(size, n));
						n -= size;
					}

					break;

				default:
					// Box: columns = rounded-up square root, so it is as wide as deep or a little wider; the last rank may
					// be short (centred)
					var cols = 1;
					while (cols * cols < n)
						cols++;

					for (var left = n; left > 0; left -= cols)
						ranks.Add(Math.Min(cols, left));

					break;
			}

			return ranks;
		}

		/// <summary>The nearest of the 8 directions as a step (-1, 0 or 1 per axis).</summary>
		static (int X, int Y) Octant(long x, long y)
		{
			var ax = Math.Abs(x);
			var ay = Math.Abs(y);

			// tan(22.5 degrees) = 0.414
			if (ay * 1000 < ax * 414)
				return (Math.Sign(x), 0);

			if (ax * 1000 < ay * 414)
				return (0, Math.Sign(y));

			return (Math.Sign(x), Math.Sign(y));
		}
	}
}

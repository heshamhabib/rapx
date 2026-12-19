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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Strike packages (IDEA-61): plans and flies the packages ordered with PxStrikePackagePower. SEAD jets go first",
		"against the air defences on the route, the strike jets follow as one formation along the player's waypoints and",
		"arrive when the SEAD jets have had time to work, escorts fly cover and take on enemy fighters. Each package talks",
		"on its side's PxStrikeRadio net. Plans only use what the player can see (visible actors, last seen buildings).")]
	public class PxStrikePackagesInfo : TraitInfo, Requires<PxStrikeFormationsInfo>
	{
		[Desc("Most jets one package takes when the player has none selected.")]
		public readonly int MaxJets = 12;

		[Desc("Most SEAD jets one package takes when the player has none selected.")]
		public readonly int MaxSead = 2;

		[Desc("Most escorts one package takes when the player has none selected.")]
		public readonly int MaxEscorts = 2;

		public readonly int MaxWaypoints = 4;

		[Desc("An air defence counts as on the route when the route passes within its range plus this.")]
		public readonly WDist ThreatMargin = WDist.FromCells(2);

		[Desc("Ticks the SEAD jets should be at the air defences before the strike arrives.")]
		public readonly int SeadLead = 250;

		[Desc("Ticks a parked jet needs to get airborne (for the time-on-target estimate).")]
		public readonly int TakeoffTicks = 75;

		[Desc("Target types an anti-air weapon must be able to hit (jets in the air).")]
		public readonly BitSet<TargetableType> AirTargetTypes = new("AirborneActor");

		[Desc("Target types a strike or SEAD jet's weapons must be able to hit.")]
		public readonly BitSet<TargetableType> GroundTargetTypes = new("GroundActor");

		[Desc("Enemy aircraft this close to a package jet are bandits: called out, and the escorts go for them.")]
		public readonly WDist BanditRange = WDist.FromCells(14);

		[Desc("The lead calls the initial point this far from the target, and in hot at InHotRange.")]
		public readonly WDist IpRange = WDist.FromCells(24);

		public readonly WDist InHotRange = WDist.FromCells(12);

		[Desc("A package jet this far outside an air defence's range hears its radar (mud spike).")]
		public readonly WDist MudSpikeMargin = WDist.FromCells(3);

		[Desc("A package that is still flying after this many ticks is called off.")]
		public readonly int MaxSortieTicks = 6000;

		public override object Create(ActorInitializer init) { return new PxStrikePackages(init.World, this); }
	}

	public sealed class PxStrikeThreat
	{
		public Target Target;
		public WPos Pos;
		public int Range;
		public uint Id;
		public bool OnRoute;

		public bool Destroyed => Target.Type switch
		{
			TargetType.Actor => Target.Actor.IsDead || !Target.Actor.IsInWorld,
			TargetType.FrozenActor => Target.FrozenActor.Actor == null || Target.FrozenActor.Actor.IsDead,
			_ => true
		};
	}

	public sealed class PxStrikePlan
	{
		public readonly List<Actor> Sead = new();
		public readonly List<Actor> Escorts = new();
		public readonly List<Actor> Strike = new();
		public readonly List<PxStrikeThreat> Threats = new();
		public readonly List<PxStrikeThreat> SeadTargets = new();
		public readonly List<WPos> Route = new();
		public int StrikeEta;
		public int SeadEta;
		public int LaunchDelay;

		public bool Valid => Strike.Count > 0;
		public int ThreatsOnRoute => Threats.Count(t => t.OnRoute);
		public int TimeOnTarget => LaunchDelay + StrikeEta;
	}

	public sealed class PxStrikePackages : ITick
	{
		public readonly PxStrikePackagesInfo Info;
		readonly World world;
		readonly List<PxStrikePackage> packages = new();
		readonly Dictionary<ActorInfo, (bool Ground, bool Air, int AirRange)> caps = new();
		readonly Dictionary<Player, int> launched = new();
		PxStrikeRadio[] nets;

		public PxStrikePackages(World world, PxStrikePackagesInfo info)
		{
			this.world = world;
			Info = info;
		}

		public PxStrikeRadio NetFor(Player p)
		{
			nets ??= world.WorldActor.TraitsImplementing<PxStrikeRadio>().ToArray();
			return nets.FirstOrDefault(n => n.Info.Factions.Contains(p.Faction.InternalName)) ?? nets.FirstOrDefault();
		}

		/// <summary>The callsign the player's next package gets.</summary>
		public string NextCallsign(Player p)
		{
			var signs = NetFor(p)?.Info.Callsigns;
			if (signs == null || signs.Length == 0)
				return "strike";

			launched.TryGetValue(p, out var n);
			return signs[n % signs.Length];
		}

		/// <summary>Whether an actor type's weapons can hit ground targets, air targets, and its longest anti-air reach.</summary>
		public (bool Ground, bool Air, int AirRange) Capability(ActorInfo ai)
		{
			if (!caps.TryGetValue(ai, out var c))
			{
				var weapons = ai.TraitInfos<ArmamentInfo>().Select(a => a.WeaponInfo).Where(w => w != null).ToList();
				var air = weapons.Where(w => w.IsValidTarget(Info.AirTargetTypes)).ToList();
				c = (weapons.Any(w => w.IsValidTarget(Info.GroundTargetTypes)), air.Count > 0,
					air.Count > 0 ? air.Max(w => w.Range.Length) : 0);
				caps[ai] = c;
			}

			return c;
		}

		public static bool HasAmmo(Actor a)
		{
			var any = false;
			foreach (var p in a.TraitsImplementing<AmmoPool>())
			{
				if (p.HasAmmo)
					return true;

				any = true;
			}

			return !any;
		}

		public static bool Airborne(Actor a) => a.World.Map.DistanceAboveTerrain(a.CenterPosition).Length > 0;

		bool Ready(Actor a, Player owner)
		{
			return a != null && a.Owner == owner && !a.IsDead && a.IsInWorld
				&& a.TraitOrDefault<PxStrikeRole>() is { Package: null } && HasAmmo(a);
		}

		/// <summary>Works out a package: who flies which job, the air defences on the route, and the timing. The same
		/// code plans the HUD preview and the real launch, so what the player sees is what flies.</summary>
		public PxStrikePlan Plan(Player owner, WPos target, IReadOnlyList<WPos> waypoints, IReadOnlyCollection<Actor> chosen)
		{
			var plan = new PxStrikePlan();
			var auto = chosen == null || chosen.Count(a => a != null) == 0;
			var jets = (auto ? world.ActorsHavingTrait<PxStrikeRole>() : chosen)
				.Where(a => Ready(a, owner)).OrderBy(a => a.ActorID).ToList();

			// Home: the middle of the jets taking part
			var home = target;
			if (jets.Count > 0)
			{
				long x = 0, y = 0;
				foreach (var j in jets)
				{
					x += j.CenterPosition.X;
					y += j.CenterPosition.Y;
				}

				home = new WPos((int)(x / jets.Count), (int)(y / jets.Count), 0);
			}

			plan.Route.Add(home);
			plan.Route.AddRange(waypoints);
			plan.Route.Add(target);
			ScanThreats(owner, plan);

			var taken = new HashSet<Actor>();
			PxStrikeRoleType Role(Actor a) => a.Trait<PxStrikeRole>().Info.Role;

			// SEAD only when there is something to suppress
			var onRoute = plan.Threats.Where(t => t.OnRoute)
				.OrderBy(t => (t.Pos - home).HorizontalLengthSquared).ToList();
			if (onRoute.Count > 0)
			{
				foreach (var a in jets.Where(a => Role(a) == PxStrikeRoleType.Sead && Capability(a.Info).Ground)
					.Take(auto ? Info.MaxSead : int.MaxValue))
				{
					plan.SeadTargets.Add(onRoute[plan.Sead.Count % onRoute.Count]);
					plan.Sead.Add(a);
					taken.Add(a);
				}
			}

			foreach (var a in jets.Where(a => !taken.Contains(a) && Capability(a.Info).Air
				&& (Role(a) == PxStrikeRoleType.Escort || !Capability(a.Info).Ground)).Take(auto ? Info.MaxEscorts : int.MaxValue))
			{
				plan.Escorts.Add(a);
				taken.Add(a);
			}

			var order = new[] { PxStrikeRoleType.Bomber, PxStrikeRoleType.Strike, PxStrikeRoleType.Sead, PxStrikeRoleType.Escort };
			var room = auto ? Math.Max(0, Info.MaxJets - taken.Count) : int.MaxValue;
			plan.Strike.AddRange(jets.Where(a => !taken.Contains(a) && Capability(a.Info).Ground)
				.OrderBy(a => Array.IndexOf(order, Role(a))).ThenBy(a => a.ActorID).Take(room));

			// Timing: the formation flies at its slowest jet's speed
			if (plan.Strike.Count > 0)
			{
				var length = 0L;
				for (var i = 1; i < plan.Route.Count; i++)
					length += (plan.Route[i] - plan.Route[i - 1]).HorizontalLength;

				plan.StrikeEta = Info.TakeoffTicks + (int)(length / Speed(plan.Strike));
			}

			if (plan.Sead.Count > 0)
			{
				var eta = 0;
				for (var i = 0; i < plan.Sead.Count; i++)
					eta = Math.Max(eta, (plan.SeadTargets[i].Pos - plan.Sead[i].CenterPosition).HorizontalLength / Speed(new[] { plan.Sead[i] }));

				plan.SeadEta = Info.TakeoffTicks + eta;
				plan.LaunchDelay = Math.Max(0, plan.SeadEta + Info.SeadLead - plan.StrikeEta);
			}

			return plan;
		}

		static int Speed(IEnumerable<Actor> jets)
		{
			return Math.Max(1, jets.Select(a => a.Trait<Aircraft>().MovementSpeed).DefaultIfEmpty(1).Min());
		}

		void ScanThreats(Player owner, PxStrikePlan plan)
		{
			var seen = new HashSet<uint>();
			foreach (var a in world.ActorsHavingTrait<Armament>())
			{
				if (a.IsDead || !a.IsInWorld || a.Owner.RelationshipWith(owner) != PlayerRelationship.Enemy
					|| a.Info.HasTraitInfo<AircraftInfo>() || !a.CanBeViewedByPlayer(owner))
					continue;

				var c = Capability(a.Info);
				if (c.Air && seen.Add(a.ActorID))
					AddThreat(plan, Target.FromActor(a), a.CenterPosition, c.AirRange, a.ActorID);
			}

			// Air defences seen before and still shown under the fog
			foreach (var fa in owner.FrozenActorLayer.FrozenActorsInRegion(world.Map.AllCells))
			{
				if (!fa.IsValid || fa.Owner.RelationshipWith(owner) != PlayerRelationship.Enemy || seen.Contains(fa.ID)
					|| fa.Info.HasTraitInfo<AircraftInfo>())
					continue;

				var c = Capability(fa.Info);
				if (c.Air && seen.Add(fa.ID))
					AddThreat(plan, Target.FromFrozenActor(fa), fa.CenterPosition, c.AirRange, fa.ID);
			}
		}

		void AddThreat(PxStrikePlan plan, Target target, WPos pos, int range, uint id)
		{
			var reach = (long)range + Info.ThreatMargin.Length;
			var onRoute = false;
			for (var i = 1; i < plan.Route.Count && !onRoute; i++)
				onRoute = DistanceToSegment(pos, plan.Route[i - 1], plan.Route[i]) <= reach;

			plan.Threats.Add(new PxStrikeThreat { Target = target, Pos = pos, Range = range, Id = id, OnRoute = onRoute });
		}

		public static long DistanceToSegment(WPos p, WPos a, WPos b)
		{
			long dx = b.X - a.X, dy = b.Y - a.Y;
			long px = p.X - a.X, py = p.Y - a.Y;
			var len2 = dx * dx + dy * dy;
			var t = len2 == 0 ? 0 : Math.Clamp((px * dx + py * dy) * 1024 / len2, 0, 1024);
			long cx = a.X + dx * t / 1024 - p.X, cy = a.Y + dy * t / 1024 - p.Y;
			return (long)Math.Sqrt(cx * cx + cy * cy);
		}

		public static string FormatWaypoints(IEnumerable<CPos> cells) => string.Join(";", cells.Select(c => c.X + "," + c.Y));

		public static IEnumerable<CPos> ParseWaypoints(string s)
		{
			if (string.IsNullOrEmpty(s))
				yield break;

			foreach (var part in s.Split(';'))
			{
				var xy = part.Split(',');
				if (xy.Length == 2 && int.TryParse(xy[0], out var x) && int.TryParse(xy[1], out var y))
					yield return new CPos(x, y);
			}
		}

		public void Launch(Player owner, Order order)
		{
			var target = order.Target;
			if (target.Type == TargetType.Invalid)
				return;

			var waypoints = ParseWaypoints(order.TargetString).Take(Info.MaxWaypoints)
				.Where(c => world.Map.Contains(c)).Select(c => world.Map.CenterOfCell(c)).ToList();
			var plan = Plan(owner, target.CenterPosition, waypoints, order.ExtraActors);
			if (!plan.Valid)
				return;

			var callsign = NextCallsign(owner);
			launched[owner] = launched.GetValueOrDefault(owner) + 1;
			var package = new PxStrikePackage(this, world, owner, target, waypoints, plan, callsign);
			packages.Add(package);
			package.Start();
		}

		void ITick.Tick(Actor self)
		{
			for (var i = packages.Count - 1; i >= 0; i--)
			{
				packages[i].Tick();
				if (packages[i].Finished)
					packages.RemoveAt(i);
			}
		}
	}

	/// <summary>One strike package in the air: its jets, the jobs they were given, and the radio calls.</summary>
	public sealed class PxStrikePackage
	{
		readonly PxStrikePackages manager;
		readonly PxStrikePackagesInfo info;
		readonly World world;
		readonly PxStrikeRadio net;
		readonly Target target;
		readonly WPos targetPos;
		readonly List<WPos> waypoints;
		readonly List<Actor> sead, escorts, strike;
		readonly List<PxStrikeThreat> threats;
		readonly Dictionary<Actor, PxStrikeThreat> seadTarget = new();
		readonly Dictionary<Actor, Actor> escortBandit = new();
		readonly HashSet<uint> mudCalled = new(), banditsCalled = new(), downCalled = new();
		readonly HashSet<Actor> homeBound = new();
		readonly Dictionary<string, int> nextCall = new();
		readonly int startTick;
		readonly int strikeTick;

		bool strikeLaunched, ipSaid, inHotSaid, shackSaid, corridorSaid, passedOver, offTarget;
		int firedTick = -1, offTargetTick, lastReattack = int.MinValue / 2;
		PxStrikeGroup group;
		Actor lastLead;

		public readonly Player Owner;
		public readonly string Callsign;
		public bool Finished { get; private set; }

		/// <summary>True while the package is giving its own jets orders (any other order releases the jet).</summary>
		public bool Issuing { get; private set; }

		public PxStrikePackage(PxStrikePackages manager, World world, Player owner, Target target, List<WPos> waypoints,
			PxStrikePlan plan, string callsign)
		{
			this.manager = manager;
			this.world = world;
			this.target = target;
			this.waypoints = waypoints;
			info = manager.Info;
			Owner = owner;
			Callsign = callsign;
			net = manager.NetFor(owner);
			targetPos = target.CenterPosition;
			sead = plan.Sead.ToList();
			escorts = plan.Escorts.ToList();
			strike = plan.Strike.ToList();
			threats = plan.Threats;
			for (var i = 0; i < sead.Count; i++)
				seadTarget[sead[i]] = plan.SeadTargets[i];

			startTick = world.WorldTick;
			strikeTick = startTick + plan.LaunchDelay;
		}

		IEnumerable<Actor> All => sead.Concat(escorts).Concat(strike);

		static bool Alive(Actor a) => !a.IsDead && a.IsInWorld;

		/// <summary>The jet leading the strike (the formation's lead), or null before launch / when all are lost.</summary>
		public Actor Lead => group?.Lead is Actor l && Alive(l) ? l : strike.FirstOrDefault(Alive);

		/// <summary>What the escorts fly with: the strike lead once the strike is flying.</summary>
		public Actor EscortLead => strikeLaunched && !offTarget ? Lead : null;

		public bool Over => Finished || offTarget;

		public int EscortSpeed => group?.Speed ?? 0;

		bool TargetDestroyed => target.Type switch
		{
			TargetType.Actor => target.Actor.IsDead || !target.Actor.IsInWorld,
			TargetType.FrozenActor => target.FrozenActor.Actor == null || target.FrozenActor.Actor.IsDead,
			_ => false
		};

		void Say(string key, PxRadioPriority priority = PxRadioPriority.Normal, string sfx = null)
		{
			net?.Say(Owner, key, priority, sfx);
		}

		bool CanCall(string kind, int cooldown)
		{
			var now = world.WorldTick;
			if (nextCall.TryGetValue(kind, out var next) && now < next)
				return false;

			nextCall[kind] = now + cooldown;
			return true;
		}

		string Speaker(Actor jet)
		{
			if (sead.Contains(jet))
				return "sead";

			if (escorts.Contains(jet))
				return "escort";

			return jet == (Lead ?? lastLead) ? "lead" : "wing";
		}

		void Issue(Actor jet, Order order)
		{
			Issuing = true;
			try
			{
				jet.ResolveOrder(order);
			}
			finally
			{
				Issuing = false;
			}
		}

		/// <summary>The player took this jet over: it leaves the package.</summary>
		internal void Release(Actor jet)
		{
			sead.Remove(jet);
			escorts.Remove(jet);
			strike.Remove(jet);
			seadTarget.Remove(jet);
			escortBandit.Remove(jet);
			if (jet.TraitOrDefault<PxStrikeRole>() is PxStrikeRole r && r.Package == this)
				r.Package = null;
		}

		public void Start()
		{
			foreach (var a in All)
				a.Trait<PxStrikeRole>().Package = this;

			Say("awacs-cleared-" + Callsign);
			if (sead.Count > 0)
			{
				Say("awacs-picture-hot");
				Say("sead-in", PxRadioPriority.Chatter);
				foreach (var kv in seadTarget)
					Issue(kv.Key, new Order("Attack", kv.Key, kv.Value.Target, false));
			}
			else
				Say(threats.Any(t => t.OnRoute) ? "awacs-picture-hot" : "awacs-picture-clean", PxRadioPriority.Chatter);

			for (var i = 0; i < escorts.Count; i++)
				escorts[i].QueueActivity(false, new PxStrikeEscort(escorts[i], this, i));

			if (escorts.Count > 0)
				Say("escort-up", PxRadioPriority.Chatter);

			if (strikeTick <= world.WorldTick)
				LaunchStrike(false);
			else
				Say("awacs-hold");
		}

		void LaunchStrike(bool pushed)
		{
			strikeLaunched = true;
			if (pushed)
				Say("awacs-push");

			var alive = strike.Where(Alive).ToList();
			if (alive.Count == 0)
				return;

			Say("lead-rolling-" + Callsign);
			if (alive.Count > 1)
				Say("wing-two", PxRadioPriority.Chatter);

			var orderName = target.Type == TargetType.Terrain ? "ForceAttack" : "Attack";
			if (alive.Count == 1 && waypoints.Count > 0)
			{
				// A lone jet flies the waypoints itself, then attacks
				var jet = alive[0];
				for (var i = 0; i < waypoints.Count; i++)
					Issue(jet, new Order("Move", jet, Target.FromCell(world, world.Map.CellContaining(waypoints[i])), i > 0));

				Issue(jet, new Order(orderName, jet, target, true));
				return;
			}

			foreach (var jet in alive)
				Issue(jet, new Order(orderName, jet, target, false));

			group = world.WorldActor.Trait<PxStrikeFormations>().Find(Owner, target, false, world.WorldTick);
			if (group != null && waypoints.Count > 0)
				group.SetRoute(waypoints, left => Say("lead-waypoint", PxRadioPriority.Chatter));
		}

		public void Tick()
		{
			if (Finished)
				return;

			var now = world.WorldTick;
			if (!strikeLaunched && now >= strikeTick)
				LaunchStrike(true);

			var lead = Lead;
			if (lead != null)
				lastLead = lead;

			if (now - startTick > info.MaxSortieTicks)
			{
				EndStrike();
				Finish();
				return;
			}

			if ((now - startTick) % 5 != 0)
				return;

			CheckSead();
			CheckRadars();
			CheckBandits();
			CheckStrike(lead);
			CheckWinchester();

			if (offTarget)
			{
				if (All.Where(Alive).All(a => !PxStrikePackages.Airborne(a)) || now - offTargetTick > 1500)
					Finish();
			}
			else if (strikeLaunched && !strike.Any(a => Alive(a) && !homeBound.Contains(a)))
				EndStrike();
		}

		void CheckSead()
		{
			foreach (var (jet, threat) in seadTarget.ToList())
			{
				if (!Alive(jet))
				{
					seadTarget.Remove(jet);
					continue;
				}

				if (!threat.Destroyed)
				{
					// Lost the threat in the fog and gave up: home
					if (jet.IsIdle)
					{
						seadTarget.Remove(jet);
						GoHome(jet);
					}

					continue;
				}

				if (downCalled.Add(threat.Id))
					Say("sead-sam-down");

				var next = threats.Where(t => t.OnRoute && !t.Destroyed)
					.OrderBy(t => (t.Pos - jet.CenterPosition).HorizontalLengthSquared).FirstOrDefault();
				if (next != null && PxStrikePackages.HasAmmo(jet))
				{
					seadTarget[jet] = next;
					Issue(jet, new Order("Attack", jet, next.Target, false));
				}
				else
				{
					seadTarget.Remove(jet);
					GoHome(jet);
					if (CanCall("sead-winchester", 500))
						Say("sead-winchester", PxRadioPriority.Chatter);
				}
			}

			if (!corridorSaid && sead.Count > 0 && threats.Where(t => t.OnRoute).All(t => t.Destroyed))
			{
				corridorSaid = true;
				Say("awacs-corridor");
				if (!strikeLaunched)
					LaunchStrike(true);
			}
		}

		/// <summary>Enemy air defences: mud spike when a package jet comes near one, missile launch when one aims at a
		/// package jet.</summary>
		void CheckRadars()
		{
			var flying = All.Where(a => Alive(a) && PxStrikePackages.Airborne(a)).ToList();
			if (flying.Count == 0)
				return;

			foreach (var t in threats)
			{
				if (t.Destroyed || mudCalled.Contains(t.Id))
					continue;

				var reach = (long)t.Range + info.MudSpikeMargin.Length;
				var jet = flying.FirstOrDefault(a => (a.CenterPosition - t.Pos).HorizontalLengthSquared <= reach * reach);
				if (jet == null)
					continue;

				mudCalled.Add(t.Id);
				if (!CanCall("mud", 375))
					break;

				if (Speaker(jet) == "sead")
					Say("sead-mud", PxRadioPriority.Normal, "rwr-spike.ogg");
				else
					Say("lead-mud-" + Clock(jet, t.Pos), PxRadioPriority.Normal, "rwr-spike.ogg");

				break;
			}

			// Something visible is aiming at one of ours: that jet calls the launch
			foreach (var t in threats.Concat(VisibleBandits().Select(b => new PxStrikeThreat { Target = Target.FromActor(b) })))
			{
				if (t.Target.Type != TargetType.Actor || t.Destroyed)
					continue;

				var attack = t.Target.Actor.TraitOrDefault<AttackFollow>();
				if (attack == null)
					continue;

				var aim = attack.RequestedTarget.Type == TargetType.Actor ? attack.RequestedTarget : attack.OpportunityTarget;
				if (aim.Type != TargetType.Actor || !flying.Contains(aim.Actor))
					continue;

				var jet = aim.Actor;
				if (CanCall("launch-" + jet.ActorID, 500) && CanCall("launch", 150))
					Say(Speaker(jet) + "-sam-launch", PxRadioPriority.Urgent, "rwr-launch.ogg");
			}
		}

		IEnumerable<Actor> VisibleBandits()
		{
			foreach (var b in world.ActorsHavingTrait<Aircraft>())
				if (!b.IsDead && b.IsInWorld && b.Owner.RelationshipWith(Owner) == PlayerRelationship.Enemy
					&& PxStrikePackages.Airborne(b) && b.CanBeViewedByPlayer(Owner))
					yield return b;
		}

		void CheckBandits()
		{
			var flying = All.Where(a => Alive(a) && PxStrikePackages.Airborne(a)).ToList();
			var range = (long)info.BanditRange.Length;
			var bandits = new List<Actor>();
			foreach (var b in VisibleBandits())
			{
				var near = flying.OrderBy(a => (a.CenterPosition - b.CenterPosition).HorizontalLengthSquared).FirstOrDefault();
				if (near == null || (near.CenterPosition - b.CenterPosition).HorizontalLengthSquared > range * range)
					continue;

				bandits.Add(b);
				if (banditsCalled.Add(b.ActorID) && CanCall("bandits", 375))
					Say("awacs-bandits-" + Clock(near, b.CenterPosition), PxRadioPriority.Normal);
			}

			for (var i = 0; i < escorts.Count; i++)
			{
				var e = escorts[i];
				if (!Alive(e) || homeBound.Contains(e))
					continue;

				if (escortBandit.TryGetValue(e, out var b))
				{
					if (Alive(b) && b.CanBeViewedByPlayer(Owner) && !e.IsIdle)
						continue;

					// Bandit gone: back on the package
					escortBandit.Remove(e);
					if (!Over)
						e.QueueActivity(false, new PxStrikeEscort(e, this, i));
				}

				var pick = bandits.Where(x => manager.Capability(e.Info).Air)
					.OrderBy(x => (x.CenterPosition - e.CenterPosition).HorizontalLengthSquared).FirstOrDefault();
				if (pick == null || (pick.CenterPosition - e.CenterPosition).HorizontalLengthSquared > range * range * 9 / 4)
					continue;

				escortBandit[e] = pick;
				Issue(e, new Order("Attack", e, Target.FromActor(pick), false));
				if (CanCall("engaged", 250))
					Say("escort-engaged");
			}
		}

		void CheckStrike(Actor lead)
		{
			if (!strikeLaunched || offTarget)
				return;

			var now = world.WorldTick;
			if (lead != null)
			{
				var d = (targetPos - lead.CenterPosition).HorizontalLength;
				var routeDone = group == null || group.RouteLeft == 0;
				if (!ipSaid && routeDone && d < info.IpRange.Length && d > info.InHotRange.Length)
				{
					ipSaid = true;
					Say("lead-ip");
				}

				if (!inHotSaid && routeDone && d < info.InHotRange.Length)
				{
					inHotSaid = ipSaid = true;
					Say("lead-in-hot");
					if (strike.Count(Alive) > 1)
						Say("wing-in-hot", PxRadioPriority.Chatter);
				}

				// Flew over the target after firing and it still stands: coming round again
				if (firedTick >= 0 && !TargetDestroyed && target.Type != TargetType.Terrain)
				{
					if (d < WDist.FromCells(3).Length)
						passedOver = true;
					else if (passedOver && d > info.InHotRange.Length && now - lastReattack > 500)
					{
						passedOver = false;
						lastReattack = now;
						Say("lead-reattack");
					}
				}
			}

			if (TargetDestroyed)
			{
				Say(lead != null ? "lead-shack" : "awacs-good-hits");
				if (lead != null)
					Say("awacs-good-hits", PxRadioPriority.Chatter);

				EndStrike();
			}
			else if (target.Type == TargetType.Terrain && !shackSaid && firedTick >= 0 && now - firedTick > 60)
			{
				shackSaid = true;
				Say("lead-shack");
			}
		}

		void CheckWinchester()
		{
			foreach (var a in strike.Concat(escorts))
			{
				if (!Alive(a) || homeBound.Contains(a) || PxStrikePackages.HasAmmo(a))
					continue;

				var speaker = Speaker(a);
				GoHome(a);
				if (CanCall("winchester-" + speaker, 250))
					Say(speaker + "-winchester", PxRadioPriority.Chatter);
			}
		}

		void GoHome(Actor jet)
		{
			if (!homeBound.Add(jet) || !Alive(jet))
				return;

			if (PxStrikePackages.Airborne(jet))
				jet.QueueActivity(false, new ReturnToBase(jet));
			else
				jet.CancelActivity();
		}

		void EndStrike()
		{
			if (offTarget)
				return;

			offTarget = true;
			offTargetTick = world.WorldTick;
			if (Lead != null)
				Say("lead-off-target");

			foreach (var a in All)
				GoHome(a);
		}

		void Finish()
		{
			if (Finished)
				return;

			Finished = true;
			if (All.Any(Alive))
				Say("awacs-complete-" + Callsign, PxRadioPriority.Chatter);

			foreach (var a in All)
				if (!a.IsDead && a.TraitOrDefault<PxStrikeRole>() is PxStrikeRole r && r.Package == this)
					r.Package = null;
		}

		/// <summary>Clock position (1-12, 12 = dead ahead) of a point as the jet's pilot sees it.</summary>
		static int Clock(Actor jet, WPos at)
		{
			var facing = jet.TraitOrDefault<Aircraft>()?.Facing ?? WAngle.Zero;
			var rotation = WRot.FromYaw(facing);
			var forward = new WVec(0, -1024, 0).Rotate(rotation);
			var right = new WVec(1024, 0, 0).Rotate(rotation);
			var to = at - jet.CenterPosition;
			var f = (double)to.X * forward.X + (double)to.Y * forward.Y;
			var r = (double)to.X * right.X + (double)to.Y * right.Y;
			var degrees = Math.Atan2(r, f) * 180 / Math.PI;
			var n = (int)Math.Round((degrees + 360) % 360 / 30) % 12;
			return n == 0 ? 12 : n;
		}

		// ---- reports from the jets (PxStrikeRole) ----
		internal void Fired(Actor jet, Armament a)
		{
			var name = a.Info.Weapon;
			string kind;
			if (name.Contains("AAM"))
				kind = name.Contains("Short") ? "fox2" : "fox3";
			else if (name.Contains("Gun"))
				kind = "guns";
			else if (name.Contains("Bomb") || name.Contains("GBU") || name.Contains("Cluster") || name.Contains("WP"))
				kind = "pickle";
			else
				kind = "rifle";

			if (strike.Contains(jet) && kind != "fox2" && kind != "fox3")
				firedTick = world.WorldTick;

			var speaker = Speaker(jet);
			if (speaker == "sead" && kind == "rifle")
				kind = "magnum";

			if (!CanCall(speaker + "-" + kind, 200) || !CanCall("fire", 50))
				return;

			var priority = speaker == "wing" || kind == "guns" ? PxRadioPriority.Chatter : PxRadioPriority.Normal;
			Say(speaker + "-" + kind, priority, kind == "fox2" ? "seeker-tone.ogg" : null);
		}

		internal void Damaged(Actor jet, AttackInfo e)
		{
			if (e.DamageState >= DamageState.Heavy && e.PreviousDamageState < DamageState.Heavy && e.DamageState != DamageState.Dead)
				Say(Speaker(jet) + "-hit", PxRadioPriority.Urgent);
		}

		internal void Lost(Actor jet)
		{
			// Already counted as dead here, so Lead has moved on: lastLead is still this tick's lead
			var wasLead = strike.Contains(jet) && jet == lastLead;
			var speaker = wasLead ? "lead" : Speaker(jet);
			if (Game.CosmeticRandom.Next(2) == 0)
				Say(speaker + "-eject", PxRadioPriority.Urgent);

			if (strike.Contains(jet))
			{
				var others = strike.Any(a => a != jet && Alive(a));
				if (wasLead && others)
					Say("wing-down-lead", PxRadioPriority.Urgent);
				else if (!wasLead && lastLead != null && Alive(lastLead))
					Say("lead-down-wing", PxRadioPriority.Urgent);
				else
					Say("awacs-lost");
			}
			else
				Say("awacs-lost");
		}

		internal void Killed(Actor jet, Actor victim)
		{
			if (!victim.Info.HasTraitInfo<AircraftInfo>())
				return;

			var key = Speaker(jet) + "-splash";
			Say(net != null && net.Has(key) ? key : "escort-splash");
		}
	}
}

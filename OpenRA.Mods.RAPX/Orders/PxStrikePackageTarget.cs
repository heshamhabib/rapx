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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RAPX.Traits;
using OpenRA.Mods.RAPX.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using static OpenRA.Mods.RAPX.Widgets.PxTargetLockHud;

namespace OpenRA.Mods.RAPX.Orders
{
	/// <summary>
	/// Strike package planning (IDEA-61) in the fire-control style of IDEA-60. The route runs from the jets through the
	/// player's waypoints to the target and turns red where it passes known air defences (their rings are drawn); the
	/// planned jets are bracketed by job; a card shows the package, the risk and the time on target. First click picks
	/// the target, further clicks add waypoints, a click on the target launches, right-click undoes the last step.
	/// </summary>
	public class PxStrikePackageTarget : OrderGenerator
	{
		const string LabelFont = "PXSidebarSmall";
		const int ConfirmSlack = 1;

		static readonly Color Route = Color.FromArgb(120, 200, 255);
		static readonly Color Sead = Color.FromArgb(255, 170, 60);

		[FluentReference("callsign")]
		const string Title = "label-px-package-title";

		[FluentReference("sead", "escort", "strike")]
		const string Roles = "label-px-package-roles";

		[FluentReference("count")]
		const string Risk = "label-px-package-risk";

		[FluentReference]
		const string RiskClear = "label-px-package-risk-clear";

		[FluentReference("time")]
		const string Tot = "label-px-package-tot";

		[FluentReference("time")]
		const string SeadLead = "label-px-package-sead-lead";

		[FluentReference]
		const string NoJets = "label-px-package-none";

		[FluentReference("count")]
		const string Selected = "label-px-package-selected";

		[FluentReference]
		const string HintAim = "label-px-package-hint-aim";

		[FluentReference]
		const string HintRoute = "label-px-package-hint-route";

		[FluentReference]
		const string TagSead = "label-px-package-tag-sead";

		[FluentReference]
		const string TagEscort = "label-px-package-tag-escort";

		[FluentReference]
		const string TagStrike = "label-px-package-tag-strike";

		[FluentReference("name")]
		const string TargetLabel = "label-px-package-target";

		[FluentReference]
		const string TargetGround = "label-px-package-target-ground";

		[FluentReference]
		const string Acquire = "label-px-strike-acquire";

		[FluentReference]
		const string Locked = "label-px-strike-lock";

		readonly SupportPowerManager manager;
		readonly SupportPowerInfo info;
		readonly PxStrikePackages packages;
		readonly Player owner;
		readonly Actor[] chosen;
		readonly List<CPos> waypoints = new();
		readonly long opened = Game.RunTime;

		CPos? locked;
		Target lockedTarget;
		long lockStart;
		PxStrikePlan plan;
		string planKey;
		long nextPlan;

		public string OrderKey { get; }

		public PxStrikePackageTarget(string order, SupportPowerManager manager, SupportPowerInfo info)
		{
			OrderKey = order;
			this.manager = manager;
			this.info = info;
			owner = manager.Self.Owner;
			var world = manager.Self.World;
			packages = world.WorldActor.TraitOrDefault<PxStrikePackages>();

			// Jets selected when the power is picked fly the package; otherwise the planner picks
			chosen = world.Selection.Actors
				.Where(a => a.Owner == owner && !a.IsDead && a.Info.HasTraitInfo<PxStrikeRoleInfo>()).ToArray();
		}

		int MaxWaypoints => packages?.Info.MaxWaypoints ?? 4;

		protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (mi.Button == MouseButton.Right)
			{
				if (waypoints.Count > 0)
					waypoints.RemoveAt(waypoints.Count - 1);
				else if (locked != null)
					locked = null;
				else
					world.CancelInputMode();

				yield break;
			}

			if (mi.Button != MouseButton.Left || !world.Map.Contains(cell))
				yield break;

			var pick = PickTarget(world, cell, worldPixel);
			if (locked is CPos l && (SameTarget(pick, lockedTarget)
				|| (Math.Abs(cell.X - l.X) <= ConfirmSlack && Math.Abs(cell.Y - l.Y) <= ConfirmSlack)))
			{
				UpdatePlan(world, lockedTarget.CenterPosition, true);
				if (plan == null || !plan.Valid)
					yield break;

				world.CancelInputMode();
				yield return new Order(OrderKey, manager.Self, lockedTarget, false, chosen.Length > 0 ? chosen : null)
				{
					TargetString = PxStrikePackages.FormatWaypoints(waypoints),
					SuppressVisualFeedback = true
				};

				yield break;
			}

			if (locked == null)
			{
				lockedTarget = pick;
				locked = world.Map.CellContaining(pick.CenterPosition);
				lockStart = Game.RunTime;
				Game.Sound.PlayNotification(world.Map.Rules, null, "Sounds", "Beacon", null);
			}
			else if (waypoints.Count < MaxWaypoints)
			{
				waypoints.Add(cell);
				Game.Sound.PlayNotification(world.Map.Rules, null, "Sounds", "ClickSound", null);
			}
		}

		static bool SameTarget(in Target a, in Target b)
		{
			if (a.Type != b.Type)
				return false;

			return a.Type switch
			{
				TargetType.Actor => a.Actor == b.Actor,
				TargetType.FrozenActor => a.FrozenActor == b.FrozenActor,
				_ => false
			};
		}

		bool IsEnemy(Actor a) => !a.IsDead && a.IsInWorld && a.Owner.RelationshipWith(owner) == PlayerRelationship.Enemy
			&& a.CanBeViewedByPlayer(owner) && !a.Info.HasTraitInfo<AircraftInfo>();

		/// <summary>The enemy under the mouse, as the attack cursor sees it (the drawn picture, so tall buildings on the
		/// isometric maps work), or the last seen building there; so the jets keep at it until it is gone. Otherwise the
		/// ground itself.</summary>
		Target PickTarget(World world, CPos cell, int2 worldPixel)
		{
			var under = world.ScreenMap.ActorsAtMouse(worldPixel).Select(p => p.Actor).Where(IsEnemy)
				.OrderByDescending(a => a.Info.HasTraitInfo<BuildingInfo>()).FirstOrDefault();
			if (under != null)
				return Target.FromActor(under);

			var frozenUnder = world.ScreenMap.FrozenActorsAtMouse(owner, worldPixel)
				.FirstOrDefault(f => f.IsValid && f.Owner.RelationshipWith(owner) == PlayerRelationship.Enemy);
			if (frozenUnder != null)
				return Target.FromFrozenActor(frozenUnder);

			var actor = world.ActorMap.GetActorsAt(cell)
				.Where(a => !a.IsDead && a.Owner.RelationshipWith(owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(owner))
				.OrderByDescending(a => a.Info.HasTraitInfo<BuildingInfo>()).FirstOrDefault();
			if (actor != null)
				return Target.FromActor(actor);

			var frozen = owner.FrozenActorLayer.FrozenActorsInCircle(world, world.Map.CenterOfCell(cell), new WDist(768))
				.FirstOrDefault(f => f.IsValid && f.Owner.RelationshipWith(owner) == PlayerRelationship.Enemy);
			return frozen != null ? Target.FromFrozenActor(frozen) : Target.FromCell(world, cell);
		}

		void UpdatePlan(World world, WPos at, bool force)
		{
			if (packages == null)
				return;

			var key = at + "|" + PxStrikePackages.FormatWaypoints(waypoints);
			var now = Game.RunTime;
			if (!force && key == planKey && now < nextPlan)
				return;

			planKey = key;
			nextPlan = now + 300;
			plan = packages.Plan(owner, at,
				waypoints.Select(w => world.Map.CenterOfCell(w)).ToList(), chosen);
		}

		static string TargetName(in Target t)
		{
			string name = null;
			if (t.Type == TargetType.Actor)
				name = t.Actor.TraitsImplementing<ITooltip>().FirstOrDefault()?.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Enemy);
			else if (t.Type == TargetType.FrozenActor)
				name = t.FrozenActor.TooltipInfo?.TooltipForPlayerStance(PlayerRelationship.Enemy);

			return !string.IsNullOrEmpty(name)
				? FluentProvider.GetMessage(TargetLabel, "name", name.ToUpperInvariant())
				: FluentProvider.GetMessage(TargetGround);
		}

		protected override void Tick(World world)
		{
			if (!manager.Powers.TryGetValue(OrderKey, out var p) || !p.Active || !p.Ready)
				world.CancelInputMode();
		}

		protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world) { yield break; }
		protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }

		protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
		{
			return PxHudRenderable.One(WPos.Zero, r => Draw(r, world));
		}

		protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			return world.Map.Contains(cell) ? info.Cursor : info.BlockedCursor;
		}

		void Draw(WorldRenderer wr, World world)
		{
			var now = Game.RunTime;
			var res = Game.Renderer.Resolution;
			var dim = Math.Clamp((now - opened) / 250f, 0, 1);
			WidgetUtils.FillRectWithColor(new Rectangle(0, 0, res.Width, res.Height), Color.FromArgb((int)(55 * dim), 0, 0, 8));

			var mouse = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
			var cell = locked ?? mouse;
			if (!world.Map.Contains(cell))
				return;

			var aim = locked != null ? lockedTarget : PickTarget(world, cell, wr.Viewport.ViewToWorldPx(Viewport.LastMousePos));
			var impact = aim.CenterPosition;
			UpdatePlan(world, impact, false);
			if (plan == null)
				return;

			var font = Game.Renderer.Fonts[LabelFont];
			var isLocked = locked != null;
			var alpha = isLocked ? 255 : 170;

			// Air defences: their reach on the ground, red when the route passes through
			foreach (var t in plan.Threats)
			{
				var c = t.OnRoute ? Lock : Color.FromArgb(150, 120, 120);
				FillGroundDisc(wr, t.Pos, t.Range, Color.FromArgb(t.OnRoute ? 40 : 18, c));
				var spin = now / 7000f * 2 * (float)Math.PI;
				for (var i = 0; i < 12; i++)
					GroundArc(wr, t.Pos, t.Range, spin + i * 0.5236f, spin + i * 0.5236f + 0.3f, 1.5f, Color.FromArgb(t.OnRoute ? 200 : 90, c));
			}

			// The route: dashed, red inside an air defence ring on the route
			var route = plan.Route;
			var dash = (now / 60) % 2;
			for (var i = 1; i < route.Count; i++)
			{
				var a = route[i - 1];
				var b = route[i];
				var steps = Math.Max(1, (b - a).HorizontalLength / 512);
				for (var s = 0; s < steps; s++)
				{
					if ((s + dash) % 2 == 1)
						continue;

					var p0 = a + (b - a) * s / steps;
					var p1 = a + (b - a) * (s + 1) / steps;
					var hot = plan.Threats.Any(t => t.OnRoute && !t.Destroyed && (t.Pos - p0).HorizontalLengthSquared < (long)t.Range * t.Range);
					Line(ToScreen(wr, p0), ToScreen(wr, p1), 2, Color.FromArgb(alpha, hot ? Lock : Route));
				}
			}

			// Waypoints: numbered diamonds
			for (var i = 0; i < waypoints.Count; i++)
			{
				var p = ToScreen(wr, world.Map.CenterOfCell(waypoints[i]));
				var r = 7f;
				Line(p + new float2(0, -r), p + new float2(r, 0), 2, Route);
				Line(p + new float2(r, 0), p + new float2(0, r), 2, Route);
				Line(p + new float2(0, r), p + new float2(-r, 0), 2, Route);
				Line(p + new float2(-r, 0), p + new float2(0, -r), 2, Route);
				DrawCentred(font, (i + 1).ToString(), p.X, p.Y - r - 16, Route);
			}

			// The jets in the plan, bracketed by job
			void Mark(IEnumerable<Actor> jets, Color color, string tag)
			{
				var text = FluentProvider.GetMessage(tag);
				foreach (var a in jets)
				{
					if (a.IsDead || !a.IsInWorld)
						continue;

					var box = ScreenBox(wr, a, a.CenterPosition);
					DrawBrackets(box, Color.FromArgb(alpha, color));
					DrawCentred(font, text, box.X + box.Width / 2f, box.Bottom + 2, Color.FromArgb(alpha, color));
				}
			}

			Mark(plan.Sead, Sead, TagSead);
			Mark(plan.Escorts, Route, TagEscort);
			Mark(plan.Strike, Lock, TagStrike);

			// Target reticle (on the building when one is targeted, brackets round its picture)
			var c0 = ToScreen(wr, impact);
			if (aim.Type == TargetType.Actor)
				DrawBrackets(ScreenBox(wr, aim.Actor, impact).InflateBy(4, 4, 4, 4), Color.FromArgb(alpha, Lock));
			Line(c0 - new float2(12, 0), c0 + new float2(12, 0), 1.5f, Color.FromArgb(alpha, Lock));
			Line(c0 - new float2(0, 12), c0 + new float2(0, 12), 1.5f, Color.FromArgb(alpha, Lock));
			var e = isLocked ? (int)(now - lockStart) : 0;
			var conv = isLocked ? Ease(Math.Clamp(e / 450f, 0, 1)) : 1;
			var half = 26 + (1 - conv) * 70 + (isLocked && e > 450 ? 2 * PxWarChrome.Pulse(1200) : 0);
			foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
			{
				var corner = c0 + new float2(sx * half, sy * half);
				Line(corner, corner - new float2(sx * 10, 0), isLocked ? 3 : 2, Color.FromArgb(alpha, Lock));
				Line(corner, corner - new float2(0, sy * 10), isLocked ? 3 : 2, Color.FromArgb(alpha, Lock));
			}

			DrawTitle(font, FluentProvider.GetMessage(isLocked ? Locked : Acquire), c0.X, c0.Y - half - 26, 4, Color.FromArgb(alpha, Lock));

			// The package card, to the right of the target
			var lines = new List<(string Text, Color Color)> { (TargetName(aim), Lock) };
			if (!plan.Valid)
				lines.Add((FluentProvider.GetMessage(NoJets), Lock));
			else
			{
				var callsign = packages.NextCallsign(owner).ToUpperInvariant();
				lines.Add((FluentProvider.GetMessage(Title, "callsign", callsign), Color.White));
				lines.Add((FluentProvider.GetMessage(Roles, "sead", plan.Sead.Count, "escort", plan.Escorts.Count, "strike", plan.Strike.Count), Route));
				var onRoute = plan.ThreatsOnRoute;
				lines.Add(onRoute > 0
					? (FluentProvider.GetMessage(Risk, "count", onRoute), plan.Sead.Count > 0 ? Sead : Lock)
					: (FluentProvider.GetMessage(RiskClear), Route));
				lines.Add((FluentProvider.GetMessage(Tot, "time", WidgetUtils.FormatTime(plan.TimeOnTarget, world.Timestep)), Lock));
				if (plan.Sead.Count > 0)
					lines.Add((FluentProvider.GetMessage(SeadLead, "time",
						WidgetUtils.FormatTime(Math.Max(0, plan.TimeOnTarget - plan.SeadEta), world.Timestep)), Sead));

				if (chosen.Length > 0)
					lines.Add((FluentProvider.GetMessage(Selected, "count", chosen.Length), Color.LightGray));
			}

			lines.Add((FluentProvider.GetMessage(isLocked ? HintRoute : HintAim), Color.FromArgb((int)(150 + 105 * PxWarChrome.Pulse(1100)), Color.White)));

			var bw = lines.Max(l => font.Measure(l.Text).X) + 22;
			var box0 = new Rectangle((int)(c0.X + half + 24), (int)(c0.Y - 8 * lines.Count), bw, 8 + 16 * lines.Count);
			if (box0.Right > res.Width - 8)
				box0 = new Rectangle((int)(c0.X - half - 24 - bw), box0.Y, bw, box0.Height);

			WidgetUtils.FillRectWithColor(box0, Color.FromArgb(alpha * 2 / 3, 0, 14, 28));
			WidgetUtils.FillRectWithColor(new Rectangle(box0.X, box0.Y, 3, box0.Height), Color.FromArgb(alpha, Route));
			Game.Renderer.RgbaColorRenderer.DrawRect(new float3(box0.X, box0.Y, 0), new float3(box0.Right, box0.Bottom, 0), 1,
				Color.FromArgb(alpha / 2, Route));
			for (var i = 0; i < lines.Count; i++)
				font.DrawTextWithShadow(lines[i].Text, new float2(box0.X + 11, box0.Y + 5 + 16 * i),
					Color.FromArgb(alpha, lines[i].Color), Color.Black, 1);
		}
	}
}

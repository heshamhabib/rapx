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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RAPX.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using static OpenRA.Mods.RAPX.Widgets.PxTargetLockHud;

namespace OpenRA.Mods.RAPX.Traits
{
	[Desc("Stock Demolishable (C4 charges from Tanya, the spy...) with a countdown everyone who can see the building",
		"watches: a floating charge timer, a draining ring round the building, closing brackets and a beat every second,",
		"with a beep per second. The owner is warned when a charge is planted.")]
	public class PxDemolishableInfo : ConditionalTraitInfo, IDemolishableInfo
	{
		public bool IsValidTarget(ActorInfo actorInfo, Actor saboteur) { return true; }

		[GrantedConditionReference]
		[Desc("Condition to grant during demolition countdown.")]
		public readonly string Condition = null;

		[Desc("Played at the building on every second of the countdown.")]
		public readonly string TickSound = "ra|audio/ui/bleep9.ogg";

		[Desc("Played instead of TickSound in the last three seconds.")]
		public readonly string FinalTickSound = "ra|audio/ui/bleep17.ogg";

		[Desc("Countdowns shorter than this (ticks, e.g. Tanya's quick C4) skip the beeps and the owner warning.")]
		public readonly int MinimumAnnouncedDelay = 100;

		[FluentReference(optional: true)]
		[Desc("Text shown to the owner when a charge is planted.")]
		public readonly string PlantedTextNotification = null;

		public override object Create(ActorInitializer init) { return new PxDemolishable(init.Self, this); }
	}

	public class PxDemolishable : ConditionalTrait<PxDemolishableInfo>, IDemolishable, ITick, INotifyOwnerChanged, IRenderAnnotations
	{
		const string TitleFont = "PXSidebarSmall";
		const string DigitFont = "PXDigitsTile";

		[FluentReference]
		const string Title = "label-px-demolition-charge";

		static readonly Color Charge = Color.FromArgb(230, 18, 32);
		static readonly Color ChargeHot = Color.FromArgb(255, 70, 78);

		sealed class DemolishAction
		{
			public readonly Actor Saboteur;
			public readonly int Token;
			public readonly int Total;
			public readonly long Planted;
			public int Delay;
			public readonly BitSet<DamageType> DamageTypes;

			public DemolishAction(Actor saboteur, int delay, int token, BitSet<DamageType> damageTypes)
			{
				Saboteur = saboteur;
				Delay = Total = Math.Max(1, delay);
				Token = token;
				DamageTypes = damageTypes;
				Planted = Game.RunTime;
			}
		}

		readonly Actor self;
		readonly List<DemolishAction> actions = new();
		readonly List<DemolishAction> removeActions = new();
		IDamageModifier[] damageModifiers;

		public PxDemolishable(Actor self, PxDemolishableInfo info)
			: base(info)
		{
			this.self = self;
		}

		protected override void Created(Actor self)
		{
			damageModifiers = self.TraitsImplementing<IDamageModifier>()
				.Concat(self.Owner.PlayerActor.TraitsImplementing<IDamageModifier>()).ToArray();
			base.Created(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			damageModifiers = self.TraitsImplementing<IDamageModifier>()
				.Concat(newOwner.PlayerActor.TraitsImplementing<IDamageModifier>()).ToArray();
		}

		bool IDemolishable.IsValidTarget(Actor self, Actor saboteur)
		{
			return !IsTraitDisabled;
		}

		void IDemolishable.Demolish(Actor self, Actor saboteur, int delay, BitSet<DamageType> damageTypes)
		{
			if (IsTraitDisabled)
				return;

			var token = self.GrantCondition(Info.Condition);
			actions.Add(new DemolishAction(saboteur, delay, token, damageTypes));

			if (delay >= Info.MinimumAnnouncedDelay)
				TextNotificationsManager.AddTransientLine(self.Owner, Info.PlantedTextNotification);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || actions.Count == 0)
				return;

			// Beep on each whole second of the soonest charge, for whoever can see the building
			var soonest = actions.MinBy(a => a.Delay);
			if (soonest.Total >= Info.MinimumAnnouncedDelay && soonest.Delay > 0 && !self.World.FogObscures(self))
			{
				var perSecond = Math.Max(1, 1000 / self.World.Timestep);
				if (soonest.Delay % perSecond == 0)
				{
					var final = soonest.Delay <= 3 * perSecond;
					Game.Sound.Play(SoundType.World, final ? Info.FinalTickSound : Info.TickSound, self.CenterPosition);
				}
			}

			foreach (var a in actions)
			{
				if (a.Delay-- <= 0)
				{
					if (OpenRA.Mods.Common.Util.ApplyPercentageModifiers(100, damageModifiers.Select(t => t.GetDamageModifier(self, null))) > 0)
						self.Kill(a.Saboteur, a.DamageTypes);
					else if (a.Token != Actor.InvalidConditionToken)
					{
						self.RevokeCondition(a.Token);
						removeActions.Add(a);
					}
				}
			}

			// Remove expired actions to avoid double-revoking
			foreach (var a in removeActions)
				actions.Remove(a);

			removeActions.Clear();
		}

		bool IRenderAnnotations.SpatiallyPartitionable => true;

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (actions.Count == 0 || !self.IsInWorld || self.IsDead || self.World.FogObscures(self))
				return Enumerable.Empty<IRenderable>();

			var a = actions.MinBy(x => x.Delay);
			return PxHudRenderable.One(self.CenterPosition, r => Draw(r, a));
		}

		void Draw(WorldRenderer wr, DemolishAction a)
		{
			var now = Game.RunTime;
			var world = self.World;
			var cr = Game.Renderer.RgbaColorRenderer;
			var ms = Math.Max(0, a.Delay) * world.Timestep;
			var seconds = ms / 1000f;
			var left = Math.Clamp(a.Delay / (float)a.Total, 0, 1);
			var appear = Ease(Math.Clamp((now - a.Planted) / 400f, 0, 1));
			var final = seconds <= 3;

			// Beat phase: 0 at each whole second (twice a second in the final three)
			var beatLen = final ? 500f : 1000f;
			var phase = 1 - ms % beatLen / beatLen;
			var flash = MathF.Pow(1 - phase, 3);
			var hot = PxWarChrome.Lerp(ChargeHot, Color.White, 0.6f * flash);

			var c = ToScreen(wr, self.CenterPosition);
			var box = ScreenBox(wr, self, self.CenterPosition);

			// Ground: a red wash that throbs with the beat, a ring round the footprint draining clockwise, and a
			// shockwave leaving the building on every beat
			var radius = Radius();
			FillGroundDisc(wr, self.CenterPosition, radius, Color.FromArgb((int)((30 + 50 * flash + (final ? 30 : 0)) * appear), 160, 0, 12));

			var iso = world.Map.Grid.Type == MapGridType.RectangularIsometric;
			var start = iso ? -3 * MathF.PI / 4 : -MathF.PI / 2;
			var ring = radius + 360;
			GroundArc(wr, self.CenterPosition, ring, 0, 2 * MathF.PI, 1, Color.FromArgb((int)(80 * appear), Charge));
			for (var i = 0; i < 40; i++)
			{
				var t = start + 2 * MathF.PI * i / 40;
				var lit = t <= start + 2 * MathF.PI * left;
				var p0 = ToScreen(wr, self.CenterPosition + Polar(t, ring - 180));
				var p1 = ToScreen(wr, self.CenterPosition + Polar(t, ring));
				cr.DrawLine(P(p0), P(p1), 1.5f, Color.FromArgb((int)((lit ? 200 : 45) * appear), lit ? hot : Charge));
			}

			if (left > 0)
			{
				var end = start + 2 * MathF.PI * left;
				GroundArc(wr, self.CenterPosition, ring, start, end, 7, Color.FromArgb((int)(60 * appear), Charge));
				GroundArc(wr, self.CenterPosition, ring, start, end, 3, Color.FromArgb((int)(255 * appear), hot));
			}

			var wave = radius + (int)(ring * 0.6f * Ease(1 - phase));
			GroundArc(wr, self.CenterPosition, wave, 0, 2 * MathF.PI, 2, Color.FromArgb((int)(200 * phase * phase * appear), ChargeHot));

			// Corner brackets closing in on the building as time runs out
			var inset = (int)(18 * left) + (int)(3 * flash);
			DrawBrackets(box.InflateBy(inset, inset, inset, inset), Color.FromArgb((int)(255 * appear), hot));

			// Charge plate floating above the building, joined to it by a leader line
			var titleFont = Game.Renderer.Fonts[TitleFont];
			var digitFont = Game.Renderer.Fonts[DigitFont];
			var title = FluentProvider.GetMessage(Title);
			var time = $"{(int)seconds / 60:00}:{(int)seconds % 60:00}.{ms % 1000 / 100}";
			var ts = digitFont.Measure("00:00.0");
			var tw = PxWarChrome.SpacedWidth(titleFont, title, 3);
			var w = Math.Max(tw + 34, ts.X + 44);
			const int H = 48;
			var shake = final ? new int2((int)(Game.CosmeticRandom.Next(-1, 2) * flash * 2), (int)(Game.CosmeticRandom.Next(-1, 2) * flash * 2)) : int2.Zero;
			var rise = (int)(12 * (1 - appear));
			var plate = new Rectangle((int)(c.X - w / 2f) + shake.X, box.Y - inset - 22 - H + rise + shake.Y, w, H);

			cr.DrawLine(new float3(c.X, plate.Bottom, 0), new float3(c.X, box.Y - inset, 0), 1.5f, Color.FromArgb((int)(220 * appear), hot));
			cr.FillRect(new float3(c.X - 3, box.Y - inset - 3, 0), new float3(c.X + 3, box.Y - inset + 3, 0), Color.FromArgb((int)(255 * appear), hot));

			var al = appear;
			PxWarChrome.FillPlate(new Rectangle(plate.X + 2, plate.Y + 3, plate.Width, plate.Height), 8, Color.FromArgb((int)(100 * al), 0, 0, 0), Color.FromArgb((int)(140 * al), 0, 0, 0));
			if (flash > 0.05f)
				PxWarChrome.FillPlate(plate.InflateBy(3, 3, 3, 3), 10, Color.FromArgb((int)(110 * flash * al), ChargeHot), Color.FromArgb((int)(60 * flash * al), ChargeHot));

			PxWarChrome.FillPlate(plate, 8, Color.FromArgb((int)(255 * al), hot), Color.FromArgb((int)(255 * al), 110, 8, 16));
			PxWarChrome.FillPlate(plate.InflateBy(-2, -2, -2, -2), 7, Color.FromArgb((int)(245 * al), 36, 6, 9), Color.FromArgb((int)(245 * al), 12, 2, 4));
			WidgetUtils.FillRectWithColor(new Rectangle(plate.X + 10, plate.Y + 2, plate.Width - 20, 2), Color.FromArgb((int)(255 * al), hot));

			// Title with a blinking LED
			var led = new Rectangle(plate.X + 10, plate.Y + 8, 6, 6);
			var on = phase > 0.5f;
			WidgetUtils.FillRectWithColor(led.InflateBy(2, 2, 2, 2), Color.FromArgb((int)((on ? 90 : 20) * al), ChargeHot));
			WidgetUtils.FillRectWithColor(led, Color.FromArgb((int)(255 * al), on ? Color.FromArgb(255, 120, 110) : Color.FromArgb(90, 10, 12)));
			PxWarChrome.DrawSpaced(titleFont, title, led.Right + 6, plate.Y + 5, 3, Color.FromArgb((int)(255 * al), ChargeHot));

			// Countdown digits in a sunken window, white flashing to red on each beat
			var win = new Rectangle(plate.X + 8, plate.Y + 19, plate.Width - 16, ts.Y + 6);
			WidgetUtils.FillRectWithColor(win, Color.FromArgb((int)(235 * al), 8, 2, 3));
			var digits = PxWarChrome.Lerp(final ? ChargeHot : Color.White, Color.White, flash);
			var dx = win.X + (win.Width - digitFont.Measure(time).X) / 2f;
			digitFont.DrawTextWithContrast(time, new float2(dx, win.Y + 3), Color.FromArgb((int)(255 * al), digits),
				Color.FromArgb((int)(140 * al), 120, 0, 10), 1);
			for (var y = win.Y + 1; y < win.Bottom; y += 3)
				WidgetUtils.FillRectWithColor(new Rectangle(win.X, y, win.Width, 1), Color.FromArgb((int)(40 * al), 0, 0, 0));

			PxWarChrome.DrawSegments(new Rectangle(plate.X + 10, plate.Bottom - 6, plate.Width - 20, 2), left, Color.FromArgb((int)(255 * al), hot), 4);
		}

		// Half the footprint's long side plus a margin; a cell for anything without a footprint
		int Radius()
		{
			var dims = self.Info.TraitInfoOrDefault<BuildingInfo>()?.Dimensions ?? new CVec(1, 1);
			return Math.Max(dims.X, dims.Y) * 512 + 384;
		}

		static WVec Polar(float angle, int radius) => new((int)(MathF.Cos(angle) * radius), (int)(MathF.Sin(angle) * radius), 0);
	}
}

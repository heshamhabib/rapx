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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RAPX.Graphics;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits.Render
{
	[Desc("Boot thrusters of a flying soldier (Sky Lancer, PxFlightToggle). On the soldier: the take-off charge (thruster",
		"glow and ground light building up, dust starting to swirl) and a landing burst when it arrives from the air. On",
		"the flier: a lift-off blast (flash, dust ring, smoke, sparks) when it appears, boot flames while airborne and",
		"light on the ground under it while low. Purely cosmetic; `pxfx` particles.")]
	public class WithPxThrusterFxInfo : TraitInfo, Requires<BodyOrientationInfo>
	{
		[Desc("Boot nozzles (forward, right, up) relative to the actor centre (flier) or its feet (soldier).")]
		public readonly WVec[] Nozzles = { new(-20, 48, 60), new(-20, -48, 60) };

		[Desc("Hot core colour of the thruster flame.")]
		public readonly Color CoreColor = Color.FromArgb(255, 210, 238, 255);

		[Desc("Outer colour of the thruster flame.")]
		public readonly Color FlameColor = Color.FromArgb(255, 255, 170, 80);

		[Desc("Ground light under the thrusters below this height.")]
		public readonly WDist LightHeight = new(1536);

		public override object Create(ActorInitializer init) { return new WithPxThrusterFx(init.Self, this); }
	}

	public class WithPxThrusterFx : ITickRender, IRender, INotifyCreated
	{
		const float PixelsPerWorld = 24f / 1024f;

		readonly WithPxThrusterFxInfo info;
		readonly PxParticles particles;
		readonly MersenneTwister random = new(Game.CosmeticRandom.Next());
		readonly float3 core, flame, dust;
		BodyOrientation body;
		PxFlightToggle toggle;
		Aircraft aircraft;
		WPos anchor, lastGround;
		bool burstPending;
		long lastTime = -1;

		public WithPxThrusterFx(Actor self, WithPxThrusterFxInfo info)
		{
			this.info = info;
			particles = new PxParticles(self.World) { Max = 260 };
			core = new float3(info.CoreColor.R, info.CoreColor.G, info.CoreColor.B) / 255f;
			flame = new float3(info.FlameColor.R, info.FlameColor.G, info.FlameColor.B) / 255f;
			dust = self.World.Map.Tileset switch
			{
				"SNOW" => new float3(0.92f, 0.94f, 0.97f),
				"DESERT" => new float3(0.78f, 0.68f, 0.5f),
				_ => new float3(0.6f, 0.53f, 0.42f),
			};
		}

		void INotifyCreated.Created(Actor self)
		{
			body = self.Trait<BodyOrientation>();
			toggle = self.TraitOrDefault<PxFlightToggle>();
			aircraft = self.TraitOrDefault<Aircraft>();
			burstPending = toggle != null && toggle.Arrived;
		}

		float Rand(float min, float max) { return min + random.NextFloat() * (max - min); }

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var now = Game.RunTime;
			var dt = lastTime < 0 ? 0 : Math.Min(now - lastTime, 200) / (float)self.World.Timestep;
			lastTime = now;
			if (self.World.Paused)
				return;

			if (dt > 0)
				particles.Update(dt);

			if (!self.IsInWorld)
				return;

			var map = self.World.Map;
			var height = map.DistanceAboveTerrain(self.CenterPosition).Length;
			var ground = new WPos(self.CenterPosition.X, self.CenterPosition.Y, self.CenterPosition.Z - height);

			// Keep the emitter under the actor (it sorts by the anchor): shift the particles so they stay where they are
			if (particles.Items.Count > 0 && ground != anchor)
			{
				var d = ground - anchor;
				var dx = d.X * PixelsPerWorld;
				var dy = d.Y * PixelsPerWorld;
				var items = particles.Items;
				for (var i = 0; i < items.Count; i++)
				{
					var p = items[i];
					p.X -= dx;
					p.Y -= dy;
					items[i] = p;
				}
			}

			anchor = lastGround = ground;

			if (burstPending)
			{
				burstPending = false;
				if (aircraft != null)
					LiftOffBurst(0, 0);
				else
					TouchdownBurst(0, 0);
			}

			if (dt <= 0)
				return;

			var airborne = aircraft != null && !aircraft.AtLandAltitude;
			var charge = toggle?.Charge ?? 0f;
			if (charge > 0)
				Thrust(self, 0, 0, 0, charge, dt);
			else if (airborne)
				Thrust(self, 0, 0, height, 1f, dt);
		}

		/// <summary>Boot flames (both nozzles), ground light and swirling dust; strength 0..1.</summary>
		void Thrust(Actor self, float ox, float oy, int height, float strength, float dt)
		{
			var rotation = body.QuantizeOrientation(self.Orientation);
			var hz = height * PixelsPerWorld;
			foreach (var n in info.Nozzles)
			{
				var v = n.Rotate(rotation);
				var nx = ox + v.X * PixelsPerWorld;
				var ny = oy + v.Y * PixelsPerWorld * 0.78f;
				var nz = hz + v.Z * PixelsPerWorld;

				// White-blue core + orange flame licking downwards
				if (random.NextFloat() < dt * (0.6f + 1.4f * strength))
					particles.Add(new PxParticle
					{
						Kind = PxParticleKind.Glow,
						X = nx,
						Y = ny,
						Z = nz,
						VZ = -Rand(0.6f, 1.1f) * strength,
						Life = Rand(4, 7),
						Size = Rand(0.05f, 0.08f) * (0.5f + 0.5f * strength),
						Grow = 0.6f,
						Alpha = 0.95f,
						Tint = core,
					});

				if (random.NextFloat() < dt * 1.2f * strength)
					particles.Add(new PxParticle
					{
						Kind = PxParticleKind.Flame,
						X = nx + Rand(-0.4f, 0.4f),
						Y = ny + Rand(-0.3f, 0.3f),
						Z = Math.Max(0, nz - 1),
						VZ = -Rand(0.8f, 1.6f),
						Life = Rand(5, 9),
						Size = Rand(0.05f, 0.09f) * strength,
						Grow = 1.4f,
						Alpha = 0.8f,
						Tint = flame,
						TintEnd = new float3(0.35f, 0.32f, 0.3f),
						FadeTint = true,
					});
			}

			if (height >= info.LightHeight.Length)
				return;

			var low = 1f - (float)height / info.LightHeight.Length;
			var s = strength * low;

			// Light thrown on the ground, flickering
			if (random.NextFloat() < dt * 0.5f)
				particles.Add(new PxParticle
				{
					Kind = PxParticleKind.Light,
					X = ox,
					Y = oy,
					Life = Rand(3, 5),
					Size = Rand(0.22f, 0.3f) * (0.4f + 0.6f * s),
					Alpha = 0.55f * s,
					Tint = Lerp(flame, core, 0.4f),
				});

			// Dust pushed outwards from under the boots
			if (random.NextFloat() < dt * 1.3f * s * s)
			{
				var a = Rand(0, MathF.PI * 2);
				var c = MathF.Cos(a);
				var sn = MathF.Sin(a) * 0.78f;
				var v = Rand(0.8f, 1.5f) * (0.5f + 0.5f * s);
				particles.Add(new PxParticle
				{
					Kind = PxParticleKind.Smoke2,
					X = ox + c * 2,
					Y = oy + sn * 2,
					Z = 0.5f,
					VX = c * v,
					VY = sn * v,
					VZ = Rand(0.01f, 0.06f),
					Drag = 0.05f,
					Life = Rand(26, 40),
					Size = Rand(0.07f, 0.11f),
					Grow = Rand(2.2f, 3f),
					Alpha = 0.38f * s,
					Tint = dust,
					Frame = random.Next(12),
					Angle = random.Next(1024),
					Spin = Rand(-2, 2),
				});
			}
		}

		void LiftOffBurst(float ox, float oy)
		{
			var hot = Lerp(flame, core, 0.5f);
			particles.Add(new PxParticle { Kind = PxParticleKind.Flash, X = ox, Y = oy, Z = 2, Life = 7, Size = 0.32f, Grow = 1.2f, Alpha = 0.9f, Tint = hot });
			particles.Add(new PxParticle { Kind = PxParticleKind.Light, X = ox, Y = oy, Life = 12, Size = 0.6f, Grow = 1.1f, Alpha = 0.8f, Tint = hot });
			particles.Add(new PxParticle { Kind = PxParticleKind.Shock, X = ox, Y = oy, Life = 14, Size = 0.18f, Grow = 3.2f, Alpha = 0.45f, Tint = dust });
			particles.Add(new PxParticle { Kind = PxParticleKind.Dust, X = ox, Y = oy, Life = 30, Size = 0.3f, Grow = 1.6f, Alpha = 0.45f, Tint = dust });
			DustRing(ox, oy, 18, 1.5f, 2.6f, 0.5f);

			// Sparks kicked off the ground
			for (var i = 0; i < 10; i++)
			{
				var a = Rand(0, MathF.PI * 2);
				var v = Rand(1.2f, 2.6f);
				particles.Add(new PxParticle
				{
					Kind = PxParticleKind.Ember,
					X = ox,
					Y = oy,
					Z = 1,
					VX = MathF.Cos(a) * v,
					VY = MathF.Sin(a) * v * 0.78f,
					VZ = Rand(0.5f, 1.6f),
					Gravity = 0.12f,
					Life = Rand(8, 14),
					Size = Rand(0.03f, 0.05f),
					Alpha = 0.9f,
					Tint = hot,
					Align = true,
				});
			}
		}

		void TouchdownBurst(float ox, float oy)
		{
			particles.Add(new PxParticle { Kind = PxParticleKind.Light, X = ox, Y = oy, Life = 8, Size = 0.4f, Alpha = 0.5f, Tint = Lerp(flame, core, 0.4f) });
			particles.Add(new PxParticle { Kind = PxParticleKind.Shock, X = ox, Y = oy, Life = 12, Size = 0.14f, Grow = 2.6f, Alpha = 0.35f, Tint = dust });
			particles.Add(new PxParticle { Kind = PxParticleKind.Dust, X = ox, Y = oy, Life = 24, Size = 0.24f, Grow = 1.5f, Alpha = 0.4f, Tint = dust });
			DustRing(ox, oy, 12, 1.0f, 1.9f, 0.42f);
		}

		void DustRing(float ox, float oy, int count, float vMin, float vMax, float alpha)
		{
			for (var i = 0; i < count; i++)
			{
				var a = MathF.PI * 2 * (i + Rand(0, 0.6f)) / count;
				var c = MathF.Cos(a);
				var s = MathF.Sin(a) * 0.78f;
				var v = Rand(vMin, vMax);
				particles.Add(new PxParticle
				{
					Kind = PxParticleKind.Smoke2,
					X = ox + c * 3,
					Y = oy + s * 3,
					Z = 0.5f,
					VX = c * v,
					VY = s * v,
					VZ = Rand(0.02f, 0.1f),
					Drag = 0.06f,
					Life = Rand(34, 52),
					Size = Rand(0.09f, 0.14f),
					Grow = Rand(2.4f, 3.4f),
					Alpha = alpha,
					Tint = dust,
					Frame = random.Next(12),
					Angle = random.Next(1024),
					Spin = Rand(-2, 2),
				});
			}
		}

		static float3 Lerp(float3 a, float3 b, float t) { return a + t * (b - a); }

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (particles.Items.Count == 0)
				return Array.Empty<IRenderable>();

			// Sorts just in front of the actor, so boot flames draw over its feet
			return particles.Render(anchor, 8);
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			if (particles.Items.Count == 0)
				yield break;

			var a = wr.ScreenPxPosition(anchor);
			var g = wr.ScreenPxPosition(self.CenterPosition);
			var l = wr.ScreenPxPosition(lastGround);
			yield return Rectangle.FromLTRB(Math.Min(a.X, Math.Min(g.X, l.X)) - 140, Math.Min(a.Y, Math.Min(g.Y, l.Y)) - 120,
				Math.Max(a.X, Math.Max(g.X, l.X)) + 140, Math.Max(a.Y, Math.Max(g.Y, l.Y)) + 100);
		}
	}
}

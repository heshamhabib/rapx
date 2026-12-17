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
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.RAPX.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("The map's film look: a gentle colour grade and a soft vignette over the whole world view, drawn last (over the",
		"weather, explosions and their light) like a graded film print. One instance per look in rules/film-grades.yaml:",
		"each lists the Maps (map folder or file names) it grades, and the one with Fallback grades every other map. Black",
		"stays black, so the shroud is untouched. RAPX_NO_GRADE=1 turns it off.")]
	public class PxFilmGradeInfo : TraitInfo
	{
		[Desc("Map folder or file names (without .oramap) this look grades.")]
		public readonly string[] Maps = Array.Empty<string>();

		[Desc("Grade every map no other look claims.")]
		public readonly bool Fallback = false;

		[Desc("Overall brightness (1 = as painted).")]
		public readonly float Exposure = 1f;

		[Desc("How much of the soft S-curve (0 = none).")]
		public readonly float Contrast = 0.12f;

		[Desc("Mid-grey the S-curve turns round: lower for dark maps, so their shadows are not crushed.")]
		public readonly float Pivot = 0.45f;

		[Desc("Colour saturation (1 = as painted).")]
		public readonly float Saturation = 1f;

		[Desc("Colour the shadows lean towards (R,G,B multiplier, 1,1,1 = untouched).")]
		public readonly float3 Shadows = new(1, 1, 1);

		[Desc("Colour the highlights lean towards (R,G,B multiplier, 1,1,1 = untouched).")]
		public readonly float3 Highlights = new(1, 1, 1);

		[Desc("How dark the far corners get (0-1).")]
		public readonly float Vignette = 0.3f;

		[Desc("Where the vignette starts: 0 = at the centre, 1 = at the corners.")]
		public readonly float VignetteSize = 0.45f;

		[Desc("What the corners sink towards (R,G,B multiplier): the map's own shadow colour, never plain grey.")]
		public readonly float3 VignetteColor = new(0.28f, 0.26f, 0.3f);

		[Desc("Film grain amplitude (0 = none).")]
		public readonly float Grain = 0.012f;

		public readonly string VertexShader = "ra|shaders/weather.vert";
		public readonly string FragmentShader = "ra|shaders/film_grade.frag";

		public override object Create(ActorInitializer init) { return new PxFilmGrade(init.World, init.Self.Info, this); }
	}

	public sealed class PxFilmGrade : IRenderPostProcessPass, INotifyActorDisposing
	{
		const long TimePeriod = 600000;               // the clock wraps every 10 minutes
		readonly PxFilmGradeInfo info;
		readonly IShader shader;
		readonly IVertexBuffer<RenderPostProcessPassVertex> buffer;

		public PxFilmGrade(World world, ActorInfo worldInfo, PxFilmGradeInfo info)
		{
			this.info = info;
			if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RAPX_NO_GRADE")) || !Claims(world, worldInfo, info))
				return;

			shader = Game.Renderer.CreateShader(new ModShaderBindings(Game.ModData.DefaultFileSystem, info.VertexShader, info.FragmentShader,
				new ShaderVertexAttribute("aVertexPosition", ShaderVertexAttributeType.Float, 2, 0)));

			var vertices = new RenderPostProcessPassVertex[]
			{
				new(-1, -1), new(1, -1), new(1, 1),
				new(1, 1), new(-1, 1), new(-1, -1)
			};

			buffer = Game.Renderer.CreateVertexBuffer<RenderPostProcessPassVertex>(6);
			buffer.SetData(ref vertices, 6);
		}

		static string MapName(World world)
		{
			var name = Path.GetFileName((world.Map.Package?.Name ?? "").TrimEnd('/', '\\'));
			return name.EndsWith(".oramap", StringComparison.OrdinalIgnoreCase) ? name[..^7] : name;
		}

		// This look grades the map if it names it, or if it is the fallback and no other look names it
		static bool Claims(World world, ActorInfo worldInfo, PxFilmGradeInfo info)
		{
			var name = MapName(world);
			if (info.Maps.Contains(name, StringComparer.OrdinalIgnoreCase))
				return true;

			return info.Fallback && !worldInfo.TraitInfos<PxFilmGradeInfo>()
				.Any(i => i.Maps.Contains(name, StringComparer.OrdinalIgnoreCase));
		}

		static void SetColor(IShader shader, string name, float3 c)
		{
			shader.SetVec(name, c.X, c.Y, c.Z);
		}

		PostProcessPassType IRenderPostProcessPass.Type => PostProcessPassType.AfterShroud;
		bool IRenderPostProcessPass.Enabled => shader != null;

		void IRenderPostProcessPass.Draw(WorldRenderer wr)
		{
			var size = wr.Viewport.BottomRight - wr.Viewport.TopLeft;
			var downscale = Game.Renderer.WorldDownscaleFactor;
			shader.SetTexture("WorldTexture", Game.Renderer.WorldBufferSnapshot());
			shader.SetVec("ViewSize", size.X / downscale, size.Y / downscale);
			shader.SetVec("Time", Game.RunTime % TimePeriod / 1000f);
			shader.SetVec("Exposure", info.Exposure);
			shader.SetVec("Contrast", info.Contrast);
			shader.SetVec("Pivot", info.Pivot);
			shader.SetVec("Saturation", info.Saturation);
			SetColor(shader, "Shadows", info.Shadows);
			SetColor(shader, "Highlights", info.Highlights);
			shader.SetVec("Vignette", info.Vignette);
			shader.SetVec("VignetteSize", info.VignetteSize);
			SetColor(shader, "VignetteColor", info.VignetteColor);
			shader.SetVec("Grain", info.Grain);
			shader.PrepareRender();
			Game.Renderer.DrawBatch(buffer, shader, 0, 6, PrimitiveType.TriangleList);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			buffer?.Dispose();
		}
	}
}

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
using OpenRA.Mods.Common.Lint;
using OpenRA.Mods.RAPX.Traits;

namespace OpenRA.Mods.RAPX.Lint
{
	/// <summary>Every strike package radio line and cockpit tone must exist: a missing file only shows up in
	/// sound.log in game, and the net then stays silent (2026-12-18: files copied to the wrong folder).</summary>
	public class CheckStrikeRadioFiles : ILintRulesPass
	{
		static readonly string[] Tones = { "rwr-spike.ogg", "rwr-launch.ogg", "seeker-tone.ogg" };

		void ILintRulesPass.Run(Action<string> emitError, Action<string> emitWarning, ModData modData, Ruleset rules)
		{
			var fs = modData.DefaultFileSystem;
			foreach (var net in rules.Actors[SystemActors.World].TraitInfos<PxStrikeRadioInfo>())
			{
				foreach (var (key, files) in net.Lines)
					foreach (var f in files)
						if (!fs.Exists(net.Prefix + f))
							emitError($"PxStrikeRadio line `{key}`: file `{net.Prefix + f}` does not exist.");

				foreach (var t in Tones)
					if (!fs.Exists(net.SfxPrefix + t))
						emitError($"PxStrikeRadio tone `{net.SfxPrefix + t}` does not exist.");
			}
		}
	}
}

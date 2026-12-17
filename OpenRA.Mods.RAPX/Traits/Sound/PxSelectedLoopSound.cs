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

using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RAPX.Traits.Sound
{
	[Desc("A looping sound (an engine, a jetpack) that plays only while the local player has the actor selected, so a",
		"group of them does not drone on all game. Purely cosmetic: it reads the local selection and touches no synced",
		"state. Use RequiresCondition for when it may play at all (e.g. airborne).")]
	public class PxSelectedLoopSoundInfo : ConditionalTraitInfo
	{
		[FieldLoader.Require]
		[Desc("Looped sound file.")]
		public readonly string SoundFile = null;

		public override object Create(ActorInitializer init) { return new PxSelectedLoopSound(this); }
	}

	public class PxSelectedLoopSound : ConditionalTrait<PxSelectedLoopSoundInfo>, ITick, INotifyRemovedFromWorld
	{
		ISound sound;

		public PxSelectedLoopSound(PxSelectedLoopSoundInfo info)
			: base(info) { }

		void ITick.Tick(Actor self)
		{
			var want = !IsTraitDisabled && self.IsInWorld && self.World.Selection.Contains(self);
			if (sound != null && sound.Complete)
				sound = null;

			if (!want)
			{
				Stop();
				return;
			}

			if (sound == null)
				sound = Game.Sound.PlayLooped(SoundType.World, Info.SoundFile, self.CenterPosition);
			else
				sound.SetPosition(self.CenterPosition);
		}

		void Stop()
		{
			if (sound != null)
				Game.Sound.StopSound(sound);

			sound = null;
		}

		protected override void TraitDisabled(Actor self) { Stop(); }

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) { Stop(); }
	}
}

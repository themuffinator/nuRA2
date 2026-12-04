#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System.Collections.Frozen;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Handles Robot Tank offline power-link transitions: plays online/offline audio and sinks the unit if disabled over water.")]
	public sealed class RobotTankPowerInfo : ConditionalTraitInfo
	{
		[Desc("Terrain types over which this hover unit immediately sinks and dies when offline (retail HoverLocomotionClass behavior).")]
		public readonly FrozenSet<string> SinkTerrainTypes = new[] { "Water" }.ToFrozenSet();

		[Desc("Sound played when this Robot Tank goes offline (Robot Control Center lost or unpowered).")]
		public readonly string OfflineSound = "vroboff.wav";

		[Desc("Sound played when this Robot Tank comes back online.")]
		public readonly string OnlineSound = "vrobon.wav";

		[Desc("Sound played when this Robot Tank sinks into water after losing power.")]
		public readonly string SinkSound = "gnavsina.wav";

		[Desc("Optional sprite image spawned when sinking into water.")]
		public readonly string SinkEffectImage = "explosion";

		[SequenceReference(nameof(SinkEffectImage), allowNullImage: true)]
		[Desc("Optional water splash sequence spawned when sinking into water.")]
		public readonly string SinkEffectSequence = "large_watersplash";

		[PaletteReference]
		[Desc("Palette for the water splash effect.")]
		public readonly string SinkEffectPalette = "effect";

		[Desc("Optional condition granted immediately before killing the sinking unit (e.g. to suppress fiery ground death explosions).")]
		[GrantedConditionReference]
		public readonly string SinkingCondition = null;

		[Desc("Damage types passed when killing the sinking unit.")]
		public readonly BitSet<DamageType> SinkDamageTypes = default;

		public override object Create(ActorInitializer init) { return new RobotTankPower(this); }
	}

	public sealed class RobotTankPower : ConditionalTrait<RobotTankPowerInfo>, ITick
	{
		int createdTick = -1;
		int sinkingToken = Actor.InvalidConditionToken;
		TemporalErasable temporal;

		public RobotTankPower(RobotTankPowerInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			createdTick = self.World.WorldTick;
			temporal = self.TraitOrDefault<TemporalErasable>();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			if (createdTick >= 0 && self.World.WorldTick > createdTick && self.IsInWorld && !self.IsDead
				&& !string.IsNullOrEmpty(Info.OfflineSound))
			{
				Game.Sound.Play(SoundType.World, Info.OfflineSound, self.CenterPosition);
			}
		}

		protected override void TraitDisabled(Actor self)
		{
			if (createdTick >= 0 && self.World.WorldTick > createdTick && self.IsInWorld && !self.IsDead
				&& !string.IsNullOrEmpty(Info.OnlineSound))
			{
				Game.Sound.Play(SoundType.World, Info.OnlineSound, self.CenterPosition);
			}
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (temporal != null && temporal.IsFrozen)
				return;

			if (!self.World.Map.Contains(self.Location))
				return;

			var terrain = self.World.Map.GetTerrainInfo(self.Location).Type;
			if (!Info.SinkTerrainTypes.Contains(terrain))
				return;

			var pos = self.CenterPosition;
			if (!string.IsNullOrEmpty(Info.SinkSound))
				Game.Sound.Play(SoundType.World, Info.SinkSound, pos);

			if (Game.Renderer != null && !string.IsNullOrEmpty(Info.SinkEffectImage) && !string.IsNullOrEmpty(Info.SinkEffectSequence))
			{
				var image = Info.SinkEffectImage;
				var sequence = Info.SinkEffectSequence;
				var palette = Info.SinkEffectPalette;
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing && w.Map.Sequences.HasImage(image) && w.Map.Sequences.HasSequence(image, sequence))
						w.Add(new SpriteEffect(pos, w, image, sequence, palette));
				});
			}

			if (!string.IsNullOrEmpty(Info.SinkingCondition) && sinkingToken == Actor.InvalidConditionToken)
				sinkingToken = self.GrantCondition(Info.SinkingCondition);

			self.Kill(self, Info.SinkDamageTypes);
		}
	}
}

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

using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Not a sprite, but an engine effect.")]
	public class RadBeamInfo : IProjectileInfo
	{
		[Desc("The thickness of the beam.")]
		public readonly WDist Thickness = new(16);

		[Desc("The amplitude of the beam .")]
		public readonly WDist Amplitude = new(128);

		[Desc("The wavelength of the beam.")]
		public readonly WDist WaveLength = new(512);

		[Desc("Draw each cycle with this many quantization steps.")]
		public readonly int QuantizationCount = 8;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 0;

		[Desc("Duration of the beam.")]
		public readonly int BeamDuration = 15;

		public readonly bool ScaleAmplitudeWithDuration = true;

		public readonly bool UsePlayerColor = false;

		[Desc("Beam color in (A),R,G,B.")]
		public readonly Color Color = Color.FromArgb(128, 0, 255, 0);

		[Desc("Impact animation.")]
		public readonly string HitAnim = null;

		[Desc("Sequence of impact animation to use.")]
		[SequenceReference("HitAnim", allowNullImage: true)]
		public readonly string HitAnimSequence = "idle";

		[PaletteReference]
		public readonly string HitAnimPalette = "effect";

		public IProjectile Create(ProjectileArgs args)
		{
			return new RadBeam(args, this);
		}
	}

	public class RadBeam : IProjectile, ISync
	{
		readonly ProjectileArgs args;
		readonly RadBeamInfo info;
		readonly Animation hitanim;
		readonly Color color;

		[VerifySync]
		int ticks = 0;

		[VerifySync]
		bool doneDamage;

		bool animationComplete;

		[VerifySync]
		WPos target;

		public RadBeam(ProjectileArgs args, RadBeamInfo info)
		{
			this.args = args;
			this.info = info;
			color = info.UsePlayerColor ? args.SourceActor.Owner.Color : info.Color;
			target = args.PassiveTarget;

			if (!string.IsNullOrEmpty(info.HitAnim) && !string.IsNullOrEmpty(info.HitAnimSequence)
				&& args.SourceActor.World.Map.Sequences.HasImage(info.HitAnim)
				&& args.SourceActor.World.Map.Sequences.HasSequence(info.HitAnim, info.HitAnimSequence))
				hitanim = new Animation(args.SourceActor.World, info.HitAnim);
		}

		public void Tick(World world)
		{
			// Beam tracks target
			if (args.GuidedTarget.IsValidFor(args.SourceActor))
				target = args.GuidedTarget.CenterPosition;

			if (!doneDamage)
			{
				if (hitanim != null)
					hitanim.PlayThen(info.HitAnimSequence, () => animationComplete = true);
				else
					animationComplete = true;

				var impactTarget = args.GuidedTarget.Type == TargetType.Actor && args.GuidedTarget.IsValidFor(args.SourceActor)
					? args.GuidedTarget
					: Target.FromPos(target);
				args.Weapon.Impact(impactTarget, new WarheadArgs(args));
				doneDamage = true;
			}

			hitanim?.Tick();

			if (++ticks >= info.BeamDuration && animationComplete)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(target) &&
				wr.World.FogObscures(args.Source))
				yield break;

			if (info.BeamDuration > 0 && ticks < info.BeamDuration)
			{
				var amp = info.ScaleAmplitudeWithDuration
					? info.Amplitude * ticks / info.BeamDuration
					: info.Amplitude;

				yield return new RadBeamRenderable(args.Source, info.ZOffset, target - args.Source, info.Thickness, color, amp, info.WaveLength, info.QuantizationCount);
			}

			if (hitanim != null && doneDamage && !animationComplete)
				foreach (var r in hitanim.Render(target, wr.Palette(info.HitAnimPalette)))
					yield return r;
		}
	}
}

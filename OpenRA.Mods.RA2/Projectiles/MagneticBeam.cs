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

using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Retail Yuri's Revenge Magnetron magnetic wave beam projectile (IsMagBeam=yes, MagnaBeamColor=255,200,255).",
		"Delivers instant hit impact and spawns a pulsing MagneticBeamEffect between muzzle and target.")]
	public sealed class MagneticBeamInfo : IProjectileInfo
	{
		[Desc("Duration in ticks of the magnetic wave beam pulse.")]
		public readonly int Duration = 20;

		[Desc("Core beam width in world units.")]
		public readonly WDist Width = new(64);

		[Desc("Primary beam color (retail AudioVisual MagnaBeamColor = 255,200,255).")]
		public readonly Color Color = Color.FromArgb(255, 255, 200, 255);

		[Desc("Wave oscillation amplitude in world units.")]
		public readonly WDist Amplitude = new(144);

		[Desc("Distance between wave crests in world units.")]
		public readonly WDist Wavelength = new(1024);

		[Desc("Z-offset applied to the beam renderable.")]
		public readonly int ZOffset = 2047;

		[Desc("If true, skip spawning the timed pulse visual (used when MagnetronController owns the persistent lift beam).")]
		public readonly bool VisualOwnedByController = false;

		public IProjectile Create(ProjectileArgs args) => new MagneticBeam(this, args);
	}

	public sealed class MagneticBeam : IProjectile
	{
		readonly MagneticBeamInfo info;
		readonly ProjectileArgs args;
		bool impacted;

		public MagneticBeam(MagneticBeamInfo info, ProjectileArgs args)
		{
			this.info = info;
			this.args = args;
		}

		public void Tick(World world)
		{
			if (impacted)
				return;

			impacted = true;
			var targetPos = args.PassiveTarget;

			if (!info.VisualOwnedByController && Game.Renderer != null)
			{
				world.AddFrameEndTask(w => w.Add(new MagneticBeamEffect(
					w,
					args.SourceActor,
					args.Source,
					targetPos,
					info.Color,
					info.Width,
					info.Amplitude,
					info.Wavelength,
					info.Duration,
					info.ZOffset)));
			}

			var warheadArgs = new WarheadArgs(args)
			{
				ImpactOrientation = new WRot(WAngle.Zero, WAngle.Zero, args.Facing),
				ImpactPosition = targetPos,
			};

			args.Weapon.Impact(Target.FromPos(targetPos), warheadArgs);
			world.AddFrameEndTask(w => w.Remove(this));
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			yield break;
		}
	}
}

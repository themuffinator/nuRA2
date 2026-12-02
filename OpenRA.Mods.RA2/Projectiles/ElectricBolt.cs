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
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Not a sprite, but an engine effect.")]
	public class ElectricBoltInfo : IProjectileInfo
	{
		[Desc("The width of the zap.")]
		public readonly WDist Width = new(12);

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 0;

		[Desc("The maximum duration (in ticks) of the beam's existence.")]
		public readonly int Duration = 5;

		[Desc("Colors of the zaps. The amount of zaps are the amount of colors listed here and PlayerColorZaps.")]
		public readonly Color[] Colors =
		[
			Color.FromArgb(80, 80, 255),
			Color.FromArgb(80, 80, 255),
			Color.FromArgb(255, 255, 255)
		];

		[Desc("Additional zaps colored with the player's color.")]
		public readonly int PlayerColorZaps = 0;

		[Desc("Distortion offset.")]
		public readonly int Distortion = 128;

		[Desc("The maximum angle of the arc of the bolt.")]
		public readonly WAngle Angle = WAngle.FromDegrees(90);

		[Desc("Maximum length per segment.")]
		public readonly WDist SegmentLength = new(320);

		[Desc("Image containing launch effect sequence.")]
		public readonly string LaunchEffectImage = null;

		[Desc("Launch effect sequence to play.")]
		[SequenceReference("LaunchEffectImage", allowNullImage: true)]
		public readonly string LaunchEffectSequence = null;

		[Desc("Palette to use for launch effect.")]
		[PaletteReference]
		public readonly string LaunchEffectPalette = "effect";

		public IProjectile Create(ProjectileArgs args)
		{
			return new ElectricBolt(this, args);
		}
	}

	public class ElectricBolt : IProjectile, ISync
	{
		readonly ProjectileArgs args;
		readonly ElectricBoltInfo info;
		readonly WVec leftVector;
		readonly WVec upVector;
		readonly MersenneTwister random;
		readonly bool hasLaunchEffect;
		readonly List<(Color Color, WPos[] BasePoints, WPos[] RenderPoints)> zaps;

		[VerifySync]
		readonly WPos target, source;

		[VerifySync]
		int ticks = 0;

		WPos lastLaunchPos;
		WAngle lastLaunchFacing;

		public ElectricBolt(ElectricBoltInfo info, ProjectileArgs args)
		{
			this.args = args;
			this.info = info;
			var playerColor = args.SourceActor.Owner.Color;
			var colors = new List<Color>(info.Colors.Length + Math.Max(0, info.PlayerColorZaps));
			colors.AddRange(info.Colors);
			for (var i = 0; i < info.PlayerColorZaps; i++)
				colors.Add(playerColor);

			target = args.PassiveTarget;
			source = args.Source;
			lastLaunchPos = args.Source;
			lastLaunchFacing = args.Facing;
			random = args.SourceActor.World.LocalRandom;

			hasLaunchEffect = Game.Renderer != null
				&& !string.IsNullOrEmpty(info.LaunchEffectSequence)
				&& args.SourceActor.World.Map.Sequences.HasImage(info.LaunchEffectImage)
				&& args.SourceActor.World.Map.Sequences.HasSequence(info.LaunchEffectImage, info.LaunchEffectSequence);

			var direction = args.PassiveTarget - args.Source;

			if (info.Distortion != 0)
			{
				leftVector = NormalizeScaled(direction.Y, -direction.X, 0, 1024);

				if (leftVector != WVec.Zero)
				{
					var ux = -(long)direction.X * direction.Z;
					var uy = -(long)direction.Z * direction.Y;
					var uz = (long)direction.X * direction.X + (long)direction.Y * direction.Y;
					upVector = NormalizeScaled(ux, uy, uz, 1024);
				}
				else
					upVector = NormalizeScaled(direction.Z, direction.Z, 0, 1024);
			}

			zaps = new List<(Color, WPos[], WPos[])>(colors.Count);
			foreach (var c in colors)
			{
				var numSegments = Math.Max(1, (direction.Length - 1) / Math.Max(1, info.SegmentLength.Length) + 1);
				var basePoints = new WPos[numSegments + 1];
				var renderPoints = new WPos[numSegments + 1];
				basePoints[0] = args.Source;
				basePoints[^1] = args.PassiveTarget;

				var angle = new WAngle(-info.Angle.Angle / 2 + random.Next(Math.Max(1, info.Angle.Angle)));

				for (var i = 1; i < numSegments; i++)
					basePoints[i] = WPos.LerpQuadratic(source, target, angle, i, numSegments);

				Array.Copy(basePoints, renderPoints, basePoints.Length);
				zaps.Add((c, basePoints, renderPoints));
			}

			UpdateDistortion();
		}

		public static WVec NormalizeScaled(long x, long y, long z, long scale)
		{
			var len = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
			if (len <= 0.0)
				return WVec.Zero;

			return new WVec(
				(int)Math.Round(x * scale / len),
				(int)Math.Round(y * scale / len),
				(int)Math.Round(z * scale / len));
		}

		void UpdateDistortion()
		{
			if (info.Distortion <= 0 || Game.Renderer == null)
				return;

			foreach (var (_, basePoints, renderPoints) in zaps)
			{
				renderPoints[0] = basePoints[0];
				renderPoints[^1] = basePoints[^1];
				for (var i = 1; i < basePoints.Length - 1; i++)
				{
					var angle = WAngle.FromDegrees(random.Next(360));
					var distortion = random.Next(info.Distortion);

					var offset = distortion * angle.Cos() * leftVector / (1024 * 1024)
						+ distortion * angle.Sin() * upVector / (1024 * 1024);

					renderPoints[i] = basePoints[i] + offset;
				}
			}
		}

		public void Tick(World world)
		{
			if (hasLaunchEffect && ticks == 0)
			{
				WPos SafeSource()
				{
					if (args.SourceActor != null && !args.SourceActor.Disposed && args.SourceActor.IsInWorld)
						lastLaunchPos = args.CurrentSource();

					return lastLaunchPos;
				}

				WAngle SafeFacing()
				{
					if (args.SourceActor != null && !args.SourceActor.Disposed && args.SourceActor.IsInWorld)
						lastLaunchFacing = args.CurrentMuzzleFacing();

					return lastLaunchFacing;
				}

				world.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(SafeSource, SafeFacing, w,
							info.LaunchEffectImage, info.LaunchEffectSequence, info.LaunchEffectPalette));
				});
			}

			if (ticks == 0)
				args.Weapon.Impact(Target.FromPos(target), new WarheadArgs(args));

			UpdateDistortion();

			if (++ticks >= info.Duration)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(target) &&
				wr.World.FogObscures(source))
				yield break;

			if (ticks < info.Duration)
			{
				foreach (var zap in zaps)
					yield return new ElectricBoltRenderable(zap.RenderPoints, info.ZOffset, info.Width, zap.Color);
			}
		}
	}
}

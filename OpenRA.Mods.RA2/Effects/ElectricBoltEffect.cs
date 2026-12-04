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

using System;
using System.Collections.Generic;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Effects
{
	public sealed class ElectricBoltEffect : IEffect
	{
		readonly WPos source;
		readonly WPos target;
		readonly WDist width;
		readonly int duration;
		readonly int zOffset;
		readonly int distortion;
		readonly WVec leftVector;
		readonly WVec upVector;
		readonly List<(Color Color, WPos[] BasePoints, WPos[] RenderPoints)> zaps;

		int ticks;

		public ElectricBoltEffect(
			WPos source,
			WPos target,
			Color[] colors,
			WDist width,
			int duration = 5,
			int distortion = 128,
			WAngle angle = default,
			WDist segmentLength = default,
			int zOffset = 2047)
		{
			this.source = source;
			this.target = target;
			this.width = width;
			this.duration = duration > 0 ? duration : 1;
			this.distortion = distortion;
			this.zOffset = zOffset;

			var arcAngle = angle == WAngle.Zero ? WAngle.FromDegrees(90) : angle;
			var segLen = segmentLength.Length > 0 ? segmentLength.Length : 320;
			var direction = target - source;

			if (distortion != 0)
			{
				leftVector = ElectricBolt.NormalizeScaled(direction.Y, -direction.X, 0, 1024);
				if (leftVector != WVec.Zero)
				{
					var ux = -(long)direction.X * direction.Z;
					var uy = -(long)direction.Z * direction.Y;
					var uz = (long)direction.X * direction.X + (long)direction.Y * direction.Y;
					upVector = ElectricBolt.NormalizeScaled(ux, uy, uz, 1024);
				}
				else
					upVector = ElectricBolt.NormalizeScaled(direction.Z, direction.Z, 0, 1024);
			}

			var random = Game.CosmeticRandom;
			var boltColors = colors != null && colors.Length > 0
				? colors
				: [Color.FromArgb(80, 80, 255), Color.FromArgb(80, 80, 255), Color.FromArgb(255, 255, 255)];

			zaps = new List<(Color, WPos[], WPos[])>(boltColors.Length);
			foreach (var c in boltColors)
			{
				var numSegments = Math.Max(1, (direction.Length - 1) / segLen + 1);
				var basePoints = new WPos[numSegments + 1];
				var renderPoints = new WPos[numSegments + 1];
				basePoints[0] = source;
				basePoints[^1] = target;

				var boltAngle = new WAngle(-arcAngle.Angle / 2 + random.Next(Math.Max(1, arcAngle.Angle)));
				for (var i = 1; i < numSegments; i++)
					basePoints[i] = WPos.LerpQuadratic(source, target, boltAngle, i, numSegments);

				Array.Copy(basePoints, renderPoints, basePoints.Length);
				zaps.Add((c, basePoints, renderPoints));
			}

			UpdateDistortion();
		}

		void UpdateDistortion()
		{
			if (distortion <= 0 || Game.Renderer == null)
				return;

			var random = Game.CosmeticRandom;
			foreach (var (_, basePoints, renderPoints) in zaps)
			{
				renderPoints[0] = basePoints[0];
				renderPoints[^1] = basePoints[^1];
				for (var i = 1; i < basePoints.Length - 1; i++)
				{
					var a = WAngle.FromDegrees(random.Next(360));
					var d = random.Next(distortion);
					var offset = d * a.Cos() * leftVector / (1024 * 1024)
						+ d * a.Sin() * upVector / (1024 * 1024);
					renderPoints[i] = basePoints[i] + offset;
				}
			}
		}

		void IEffect.Tick(World world)
		{
			if (++ticks >= duration)
				world.AddFrameEndTask(w => w.Remove(this));
			else if (ticks % 2 == 0)
				UpdateDistortion();
		}

		IEnumerable<IRenderable> IEffect.Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(source) && wr.World.FogObscures(target))
				yield break;

			if (ticks >= duration)
				yield break;

			foreach (var (color, _, renderPoints) in zaps)
				yield return new ElectricBoltRenderable(renderPoints, zOffset, width, color);
		}
	}
}

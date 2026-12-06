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
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Effects
{
	/// <summary>
	/// World-level magnetic beam effect (WaveClass WaveType=3) that either tracks a live
	/// Magnetron-to-target telekinetic hold (extending and retracting cleanly) or fires as a
	/// timed MagneShake pulse against structures.
	/// </summary>
	public sealed class MagneticBeamEffect : IEffect
	{
		readonly World world;
		readonly Actor sourceActor;
		readonly Func<WPos> sourcePosProvider;
		readonly Actor targetActor;
		readonly WPos fixedTargetPos;
		readonly Color color;
		readonly WDist width;
		readonly WDist amplitude;
		readonly WDist wavelength;
		readonly int zOffset;
		readonly int pulseDuration;
		readonly int retractDuration;

		WPos lastSourcePos;
		WPos lastTargetPos;
		int ticks;
		int retractTicks;
		bool released;
		bool completed;

		/// <summary>
		/// Creates a persistent telekinetic lift beam tracking live source and target positions
		/// until <see cref="Release"/> is called.
		/// </summary>
		public MagneticBeamEffect(
			World world,
			Actor sourceActor,
			Func<WPos> sourcePosProvider,
			Actor targetActor,
			Color color,
			WDist width,
			WDist amplitude,
			WDist wavelength,
			int zOffset = 2047,
			int retractDuration = 6)
		{
			this.world = world;
			this.sourceActor = sourceActor;
			this.sourcePosProvider = sourcePosProvider;
			this.targetActor = targetActor;
			fixedTargetPos = targetActor.CenterPosition;
			lastSourcePos = sourcePosProvider();
			lastTargetPos = targetActor.CenterPosition;
			this.color = color;
			this.width = width;
			this.amplitude = amplitude;
			this.wavelength = wavelength;
			this.zOffset = zOffset;
			pulseDuration = 0;
			this.retractDuration = Math.Max(1, retractDuration);
		}

		/// <summary>
		/// Creates a timed magnetic shake beam (e.g. MagneShake against structures) that extends from
		/// source to target and retracts cleanly over <paramref name="duration"/> ticks.
		/// </summary>
		public MagneticBeamEffect(
			World world,
			Actor sourceActor,
			WPos sourcePos,
			WPos targetPos,
			Color color,
			WDist width,
			WDist amplitude,
			WDist wavelength,
			int duration,
			int zOffset = 2047)
		{
			this.world = world;
			this.sourceActor = sourceActor;
			sourcePosProvider = null;
			targetActor = null;
			fixedTargetPos = targetPos;
			lastSourcePos = sourcePos;
			lastTargetPos = targetPos;
			this.color = color;
			this.width = width;
			this.amplitude = amplitude;
			this.wavelength = wavelength;
			this.zOffset = zOffset;
			pulseDuration = Math.Max(1, duration);
			retractDuration = 0;
		}

		public void Release()
		{
			released = true;
		}

		public void Tick(World world)
		{
			if (completed)
				return;

			ticks++;

			if (pulseDuration > 0)
			{
				if (ticks >= pulseDuration)
				{
					completed = true;
					world.AddFrameEndTask(w => w.Remove(this));
				}

				return;
			}

			if (sourceActor != null && !sourceActor.IsDead && !sourceActor.Disposed && sourceActor.IsInWorld && sourcePosProvider != null)
				lastSourcePos = sourcePosProvider();

			if (!released)
			{
				if (sourceActor == null || sourceActor.IsDead || sourceActor.Disposed || !sourceActor.IsInWorld
					|| targetActor == null || targetActor.IsDead || targetActor.Disposed || !targetActor.IsInWorld)
				{
					released = true;
				}
				else
				{
					lastTargetPos = targetActor.CenterPosition;
				}
			}

			if (released)
			{
				retractTicks++;
				if (retractTicks >= retractDuration)
				{
					completed = true;
					world.AddFrameEndTask(w => w.Remove(this));
				}
			}
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (completed)
				yield break;

			var src = lastSourcePos;
			var dst = targetActor != null ? lastTargetPos : fixedTargetPos;

			if (world.FogObscures(src) && world.FogObscures(dst))
				yield break;

			int alphaScale;
			var drawSrc = src;
			var drawDst = dst;

			if (pulseDuration > 0)
			{
				// Retail WaveClass::Update_Magnetic (0x761B77): beam extends from emitter to target, holds briefly, then retracts.
				var extendTicks = Math.Max(1, pulseDuration / 4);
				var holdEndTicks = Math.Max(extendTicks + 1, pulseDuration * 2 / 3);
				if (ticks <= extendTicks)
				{
					var frac = ticks * 1024 / extendTicks;
					drawDst = src + (dst - src) * frac / 1024;
					alphaScale = 255;
				}
				else if (ticks <= holdEndTicks)
				{
					alphaScale = 255;
				}
				else
				{
					var rem = Math.Max(0, pulseDuration - ticks);
					var span = Math.Max(1, pulseDuration - holdEndTicks);
					var frac = rem * 1024 / span;
					drawSrc = dst + (src - dst) * frac / 1024;
					alphaScale = Math.Clamp(rem * 255 / span, 0, 255);
				}
			}
			else if (released)
			{
				var rem = Math.Max(0, retractDuration - retractTicks);
				var frac = rem * 1024 / retractDuration;
				drawDst = src + (dst - src) * frac / 1024;
				alphaScale = Math.Clamp(rem * 255 / retractDuration, 0, 255);
			}
			else
			{
				// Fast 3-tick extension on initial lock-on
				var frac = Math.Min(1024, ticks * 342);
				drawDst = src + (dst - src) * frac / 1024;
				alphaScale = 255;
			}

			yield return new MagneticBeamRenderable(
				drawSrc,
				drawDst,
				zOffset,
				width,
				color,
				amplitude,
				wavelength,
				ticks,
				alphaScale);
		}
	}
}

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
using System.Numerics;
using OpenRA.Graphics;

namespace OpenRA.Traits
{
	[TraitLocation(SystemActors.World)]
	public class ScreenShakerInfo : TraitInfo
	{
		public readonly Vector2 MinMultiplier = new(-3, -3);
		public readonly Vector2 MaxMultiplier = new(3, 3);

		public override object Create(ActorInitializer init) { return new ScreenShaker(this); }
	}

	public class ScreenShaker : ITick, IWorldLoaded
	{
		readonly ScreenShakerInfo info;
		WorldRenderer worldRenderer;
		readonly List<ShakeEffect> shakeEffects = [];
		int ticks = 0;
		Vector2 previousOffset = Vector2.Zero;

		public ScreenShaker(ScreenShakerInfo info)
		{
			this.info = info;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr) { worldRenderer = wr; }

		void ITick.Tick(Actor self)
		{
			if (shakeEffects.Count > 0)
			{
				for (var i = shakeEffects.Count - 1; i >= 0; i--)
				{
					if (shakeEffects[i].ExpiryTime <= ticks)
						shakeEffects.RemoveAt(i);
				}
			}

			if (worldRenderer != null)
			{
				var newOffset = shakeEffects.Count > 0 ? GetScrollOffset() : Vector2.Zero;
				if (newOffset != previousOffset)
				{
					worldRenderer.Viewport.Scroll(newOffset - previousOffset, true);
					previousOffset = newOffset;
				}
			}

			ticks++;
		}

		public void AddEffect(int time, WPos position, int intensity)
		{
			AddEffect(time, position, intensity, Vector2.One);
		}

		public void AddEffect(int time, WPos position, int intensity, Vector2 multiplier)
		{
			if (time <= 0 || intensity <= 0)
				return;

			shakeEffects.Add(new ShakeEffect { ExpiryTime = ticks + time, Position = position, Intensity = intensity, Multiplier = multiplier });
		}

		Vector2 GetScrollOffset()
		{
			return GetMultiplier() * GetIntensity() * new Vector2(
				(float)Math.Sin(ticks * 2 * Math.PI / 4),
				(float)Math.Cos(ticks * 2 * Math.PI / 5));
		}

		Vector2 GetMultiplier()
		{
			var sum = Vector2.Zero;
			for (var i = 0; i < shakeEffects.Count; i++)
				sum += shakeEffects[i].Multiplier;

			return Vector2.Clamp(sum, info.MinMultiplier, info.MaxMultiplier);
		}

		float GetIntensity()
		{
			var cp = worldRenderer.Viewport.CenterPosition;
			var sum = 0f;
			for (var i = 0; i < shakeEffects.Count; i++)
			{
				var e = shakeEffects[i];
				var distSq = Math.Max(1L, (e.Position - cp).LengthSquared);
				sum += (float)e.Intensity / distSq;
			}

			var intensity = 100 * 1024 * 1024 * sum;
			return float.IsFinite(intensity) ? Math.Clamp(intensity, 0f, 10f) : 10f;
		}
	}

	struct ShakeEffect
	{
		public int ExpiryTime;
		public WPos Position;
		public int Intensity;
		public Vector2 Multiplier;
	}
}

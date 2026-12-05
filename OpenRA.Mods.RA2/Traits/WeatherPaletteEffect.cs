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
using OpenRA.Graphics;
using OpenRA.Traits;
using Color = OpenRA.Primitives.Color;

namespace OpenRA.Mods.RA2.Traits
{
	using Util = OpenRA.Graphics.Util;

	[Desc("Global palette effect for atmospheric weather darkening with smooth fade-in, fade-out, and lightning flash pulses.")]
	public class WeatherPaletteEffectInfo : TraitInfo
	{
		public readonly string[] ExcludePalette =
		[
			"cursor", "chrome", "ts-chrome", "cameo-chevron", "colorpicker", "pips",
			"fog", "shroud", "effect", "effect50alpha", "effect75", "effect75alpha", "ra",
			"mouse", "ts-mouse", "shadow", "invuln", "highlight", "moveflash",
			"disabled", "normals", "ts-normals"
		];

		[Desc("Target blend ratio for storm darkening (0 to 1).")]
		public readonly float Ratio = 0.55f;

		[Desc("Default duration in ticks when activated with -1.")]
		public readonly int Length = 260;

		[Desc("Ticks to smoothly ramp darkening in.")]
		public readonly int FadeInTicks = 35;

		[Desc("Ticks to smoothly ramp darkening out.")]
		public readonly int FadeOutTicks = 45;

		public readonly Color Color = Color.FromArgb(255, 8, 17, 46);

		[Desc("Brief lightning flash color overlaid when a bolt strikes.")]
		public readonly Color FlashColor = Color.FromArgb(255, 196, 224, 255);

		[Desc("Blend ratio for a lightning bolt flash pulse.")]
		public readonly float FlashRatio = 0.28f;

		[Desc("Set this when using multiple independent weather effects.")]
		public readonly string Type = null;

		public override object Create(ActorInitializer init) { return new WeatherPaletteEffect(this); }
	}

	public class WeatherPaletteEffect : IPaletteModifier, ITick
	{
		public readonly WeatherPaletteEffectInfo Info;
		readonly HashSet<string> excludedPalettes;

		int totalFrames;
		int remainingFrames;
		int flashFrames;
		int flashTotalFrames;

		public bool IsActive => remainingFrames > 0 || flashFrames > 0;

		public float CurrentIntensity
		{
			get
			{
				if (remainingFrames <= 0)
					return 0f;

				var intensity = 1f;
				var elapsed = totalFrames - remainingFrames;
				if (Info.FadeInTicks > 0 && elapsed < Info.FadeInTicks)
					intensity = Math.Min(intensity, (float)(elapsed + 1) / Info.FadeInTicks);

				if (Info.FadeOutTicks > 0 && remainingFrames < Info.FadeOutTicks)
					intensity = Math.Min(intensity, (float)remainingFrames / Info.FadeOutTicks);

				return intensity.Clamp(0f, 1f) * Info.Ratio;
			}
		}

		public WeatherPaletteEffect(WeatherPaletteEffectInfo info)
		{
			Info = info;
			excludedPalettes = [.. info.ExcludePalette];
		}

		public void Enable(int ticks)
		{
			var duration = ticks == -1 ? Info.Length : Math.Max(0, ticks);
			if (duration <= 0)
			{
				totalFrames = 0;
				remainingFrames = 0;
				return;
			}

			// If already active, extend duration cleanly without restarting fade-in.
			if (remainingFrames > 0)
			{
				var elapsed = totalFrames - remainingFrames;
				remainingFrames = Math.Max(remainingFrames, duration);
				totalFrames = elapsed + remainingFrames;
			}
			else
			{
				totalFrames = duration;
				remainingFrames = duration;
			}
		}

		public void Flash(int ticks = 3)
		{
			if (ticks <= 0)
				return;

			flashTotalFrames = Math.Max(flashTotalFrames, ticks);
			flashFrames = Math.Max(flashFrames, ticks);
		}

		public void Tick()
		{
			if (remainingFrames > 0)
				remainingFrames--;

			if (flashFrames > 0)
			{
				flashFrames--;
				if (flashFrames == 0)
					flashTotalFrames = 0;
			}
		}

		void ITick.Tick(Actor self)
		{
			Tick();
		}

		void IPaletteModifier.AdjustPalette(IReadOnlyDictionary<string, MutablePalette> palettes)
		{
			var darkRatio = CurrentIntensity;
			var flashRatio = flashFrames > 0 && flashTotalFrames > 0
				? Info.FlashRatio * flashFrames / flashTotalFrames
				: 0f;

			if (darkRatio <= 0f && flashRatio <= 0f)
				return;

			var opaqueDarkTarget = Color.FromArgb(255, Info.Color.R, Info.Color.G, Info.Color.B);
			var opaqueFlashTarget = Color.FromArgb(255, Info.FlashColor.R, Info.FlashColor.G, Info.FlashColor.B);

			foreach (var palette in palettes)
			{
				if (excludedPalettes.Contains(palette.Key))
					continue;

				var mutable = palette.Value;
				for (var x = 0; x < Palette.Size; x++)
				{
					var orig = mutable.GetColor(x);
					if (orig.A == 0)
						continue;

					var adjusted = orig;
					if (darkRatio > 0f)
					{
						var tintTarget = orig.A == 255
							? opaqueDarkTarget
							: Util.PremultiplyAlpha(Color.FromArgb(orig.A, Info.Color.R, Info.Color.G, Info.Color.B));
						adjusted = Util.PremultipliedColorLerp(darkRatio, adjusted, tintTarget);
					}

					if (flashRatio > 0f)
					{
						var flashTarget = orig.A == 255
							? opaqueFlashTarget
							: Util.PremultiplyAlpha(Color.FromArgb(orig.A, Info.FlashColor.R, Info.FlashColor.G, Info.FlashColor.B));
						adjusted = Util.PremultipliedColorLerp(flashRatio, adjusted, flashTarget);
					}

					mutable.SetColor(x, adjusted);
				}
			}
		}
	}
}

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
using System.Collections.Immutable;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Effects;

namespace OpenRA.Mods.RA2.Effects
{
	[Desc("Presentation-only 3D sinking voxel ship effect triggered when heavy ships (Weight >= 3.0) are destroyed on water.")]
	public class SinkingShipEffect : IEffect
	{
		readonly World world;
		readonly ModelRenderer renderer;
		readonly ModelAnimation[] components;
		readonly WAngle baseYaw;
		readonly WRot camera;
		readonly WRot lightSource;
		readonly ImmutableArray<float> lightAmbientColor;
		readonly ImmutableArray<float> lightDiffuseColor;
		readonly float scale;
		readonly string paletteName;
		readonly string normalsPalette;
		readonly string shadowPalette;
		readonly int duration;
		readonly int targetPitch;
		readonly int targetRoll;
		readonly int sinkDepth;
		readonly string splashImage;
		readonly string splashSequence;
		readonly string splashPalette;
		readonly int splashInterval;

		int tick;

		public WPos Pos { get; }

		public SinkingShipEffect(
			World world,
			WPos pos,
			WAngle yaw,
			string image,
			string sequence,
			string paletteName,
			string normalsPalette,
			string shadowPalette,
			float scale,
			WAngle cameraPitch,
			WAngle lightPitch,
			WAngle lightYaw,
			ImmutableArray<float> lightAmbientColor,
			ImmutableArray<float> lightDiffuseColor,
			int duration,
			int targetPitch,
			int targetRoll,
			int sinkDepth,
			string sound,
			string splashImage,
			string splashSequence,
			string splashPalette,
			int splashInterval)
		{
			this.world = world;
			Pos = pos;
			baseYaw = yaw;
			this.paletteName = paletteName;
			this.normalsPalette = normalsPalette;
			this.shadowPalette = shadowPalette;
			this.scale = scale;
			this.lightAmbientColor = lightAmbientColor;
			this.lightDiffuseColor = lightDiffuseColor;
			this.duration = Math.Max(1, duration);
			this.targetPitch = targetPitch;
			this.targetRoll = targetRoll;
			this.sinkDepth = Math.Max(0, sinkDepth);
			this.splashImage = splashImage;
			this.splashSequence = splashSequence;
			this.splashPalette = splashPalette;
			this.splashInterval = splashInterval;

			camera = new WRot(WAngle.Zero, cameraPitch - new WAngle(256), new WAngle(256));
			lightSource = new WRot(WAngle.Zero, new WAngle(256) - lightPitch, lightYaw);

			if (!string.IsNullOrEmpty(sound))
				Game.Sound.Play(SoundType.World, sound, pos);

			renderer = world.WorldActor.TraitOrDefault<ModelRenderer>();
			var modelCache = world.WorldActor.TraitOrDefault<IModelCache>();
			if (renderer != null && modelCache != null && !string.IsNullOrEmpty(image) && modelCache.HasModelSequence(image, sequence))
			{
				var model = modelCache.GetModelSequence(image, sequence);
				components = [new ModelAnimation(model, CurrentOffset, CurrentRotation, () => false, () => 0, false)];
			}
		}

		WVec CurrentOffset()
		{
			var t = Math.Clamp((float)tick / duration, 0f, 1f);

			// Ease-in downward sink so ship heels first then slips under faster
			var depth = (int)(sinkDepth * t * t);
			return new WVec(0, 0, -depth);
		}

		WRot CurrentRotation()
		{
			var t = Math.Clamp((float)tick / duration, 0f, 1f);
			var pitch = new WAngle((int)(targetPitch * t));
			var roll = new WAngle((int)(targetRoll * t));
			return new WRot(roll, pitch, baseYaw);
		}

		public void Tick(World world)
		{
			tick++;

			if (Game.Renderer != null && splashInterval > 0 && tick % splashInterval == 0
				&& !string.IsNullOrEmpty(splashImage) && !string.IsNullOrEmpty(splashSequence)
				&& world.Map.Sequences.HasImage(splashImage) && world.Map.Sequences.HasSequence(splashImage, splashSequence))
			{
				var jitterX = world.LocalRandom.Next(-384, 385);
				var jitterY = world.LocalRandom.Next(-384, 385);
				var splashPos = Pos + new WVec(jitterX, jitterY, 0);
				world.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(splashPos, w, splashImage, splashSequence, splashPalette));
				});
			}

			if (tick >= duration)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (renderer == null || components == null || world.FogObscures(Pos))
				yield break;

			var t = Math.Clamp((float)tick / duration, 0f, 1f);
			var alpha = t < 0.55f ? 1f : Math.Clamp(1f - (t - 0.55f) / 0.45f, 0f, 1f);
			if (alpha <= 0.01f)
				yield break;

			var mr = new ModelRenderable(
				renderer,
				components,
				Pos,
				0,
				camera,
				scale,
				lightSource,
				lightAmbientColor,
				lightDiffuseColor,
				wr.Palette(paletteName),
				wr.Palette(normalsPalette),
				wr.Palette(shadowPalette));

			yield return alpha < 0.99f ? mr.WithAlpha(alpha) : mr;
		}
	}
}

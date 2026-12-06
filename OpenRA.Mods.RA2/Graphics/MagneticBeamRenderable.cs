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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Graphics
{
	/// <summary>
	/// Renders the retail Yuri's Revenge Magnetron magnetic beam (WaveClass WaveType=3, MagnaBeamColor=255,200,255):
	/// a vibrant pulsing pink-violet aura with dual counter-phased sinusoidal wave ribbons and a luminous lavender-white core.
	/// </summary>
	public readonly struct MagneticBeamRenderable : IRenderable, IFinalizedRenderable
	{
		readonly WPos source;
		readonly WPos target;
		readonly WDist width;
		readonly Color color;
		readonly WDist amplitude;
		readonly WDist wavelength;
		readonly int phaseTicks;
		readonly int alphaScale;

		public MagneticBeamRenderable(
			WPos source,
			WPos target,
			int zOffset,
			WDist width,
			Color color,
			WDist amplitude,
			WDist wavelength,
			int phaseTicks,
			int alphaScale = 255)
		{
			this.source = source;
			this.target = target;
			ZOffset = zOffset;
			this.width = width;
			this.color = color;
			this.amplitude = amplitude;
			this.wavelength = wavelength;
			this.phaseTicks = phaseTicks;
			this.alphaScale = Math.Clamp(alphaScale, 0, 255);
		}

		public WPos Pos => new((source.X + target.X) / 2, (source.Y + target.Y) / 2, 0);
		public int ZOffset { get; }
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset) =>
			new MagneticBeamRenderable(source, target, newOffset, width, color, amplitude, wavelength, phaseTicks, alphaScale);

		public IRenderable OffsetBy(in WVec vec) =>
			new MagneticBeamRenderable(source + vec, target + vec, ZOffset, width, color, amplitude, wavelength, phaseTicks, alphaScale);

		public IRenderable AsDecoration() => this;

		public IFinalizedRenderable PrepareRender(WorldRenderer wr) => this;

		public void Render(WorldRenderer wr)
		{
			if (alphaScale <= 0)
				return;

			var depthPass = Game.Renderer.WorldSpriteRenderer.CurrentDepthPass;
			if (depthPass == SpriteRenderer.DepthPass.Opaque)
				return;

			var delta = target - source;
			var totalLength = delta.Length;
			if (totalLength <= 0)
				return;

			var renderer = Game.Renderer.WorldRgbaColorRenderer;
			var baseWidth = Math.Max(1.0f, wr.ScreenVector(new WVec(width, WDist.Zero, WDist.Zero))[0]);

			var srcScreen = wr.Screen3DPosition(source);
			var dstScreen = wr.Screen3DPosition(target);

			// Screen-space perpendicular unit vector for authentic 2D screen-aligned magnetic wave distortion.
			var dx = dstScreen.X - srcScreen.X;
			var dy = dstScreen.Y - srcScreen.Y;
			var screenLen = MathF.Sqrt(dx * dx + dy * dy);
			if (screenLen < 0.001f)
				return;

			var perpX = -dy / screenLen;
			var perpY = dx / screenLen;

			var ampPx = wr.ScreenVector(new WVec(amplitude, WDist.Zero, WDist.Zero))[0];
			var waveLen = Math.Max(128, wavelength.Length);
			var cycles = Math.Max(1.5f, (float)totalLength / waveLen);
			var segments = Math.Clamp((int)(cycles * 12), 16, 96);

			// Subtle brightness pulsation matching retail WaveClass intensity oscillation.
			var pulse = 0.85f + 0.15f * MathF.Sin(phaseTicks * 0.65f);
			var baseAlpha = alphaScale * color.A / 255f;

			// 1. Wide soft magenta-violet outer glow envelope
			var glowAlpha = (int)Math.Clamp(baseAlpha * 0.28f * pulse, 0, 255);
			var glowColor = Color.FromArgb(glowAlpha, color.R, (int)(color.G * 0.45f), color.B);
			renderer.DrawLine(srcScreen, dstScreen, baseWidth * 3.1f, glowColor);

			// 2. Dual counter-phased sinusoidal magnetic wave ribbons (traveling from target toward Magnetron)
			var waveAlpha = (int)Math.Clamp(baseAlpha * 0.78f * pulse, 0, 255);
			var waveColorA = Color.FromArgb(waveAlpha, color.R, (int)(color.G * 0.68f), color.B);
			var waveColorB = Color.FromArgb((int)(waveAlpha * 0.82f), (int)(color.R * 0.85f), (int)(color.G * 0.55f), 255);
			var coreAlpha = (int)Math.Clamp(baseAlpha * 0.92f, 0, 255);
			var coreColor = Color.FromArgb(coreAlpha, 255, Math.Min(255, color.G + 45), 255);

			var prevA = srcScreen;
			var prevB = srcScreen;
			var prevCore = srcScreen;
			var phaseRad = phaseTicks * 0.45f;

			for (var i = 1; i <= segments; i++)
			{
				var t = (float)i / segments;
				var cx = srcScreen.X + dx * t;
				var cy = srcScreen.Y + dy * t;
				var cz = srcScreen.Z + (dstScreen.Z - srcScreen.Z) * t;

				// Smooth taper at both ends so waves anchor cleanly into the turret emitter and lifted target.
				var envelope = MathF.Sin(t * MathF.PI);
				var taper = MathF.Min(1f, envelope * 2.4f);

				var angle = t * cycles * MathF.PI * 2f + phaseRad;
				var offA = MathF.Sin(angle) * ampPx * taper;
				var offB = MathF.Sin(angle * 1.35f - phaseRad * 1.7f + MathF.PI) * ampPx * 0.72f * taper;
				var offCore = MathF.Sin(angle * 0.75f - phaseRad * 0.5f) * ampPx * 0.22f * taper;

				var ptA = new Vector3(cx + perpX * offA, cy + perpY * offA, cz);
				var ptB = new Vector3(cx + perpX * offB, cy + perpY * offB, cz);
				var ptCore = new Vector3(cx + perpX * offCore, cy + perpY * offCore, cz);

				renderer.DrawLine(prevA, ptA, baseWidth * 1.25f, waveColorA);
				renderer.DrawLine(prevB, ptB, baseWidth * 0.95f, waveColorB);
				renderer.DrawLine(prevCore, ptCore, baseWidth * 0.65f, coreColor);

				prevA = ptA;
				prevB = ptB;
				prevCore = ptCore;
			}
		}

		public void RenderDebugGeometry(WorldRenderer wr) { }

		public Rectangle ScreenBounds(WorldRenderer wr) => Rectangle.Empty;
	}
}

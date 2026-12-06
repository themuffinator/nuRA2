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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Graphics
{
	public readonly struct ArcRenderable : IRenderable, IFinalizedRenderable
	{
		readonly Color color;
		readonly WPos end;
		readonly WAngle angle;
		readonly WDist width;
		readonly int segments;
		readonly bool psychicTether;
		readonly float pulsePhase;

		public ArcRenderable(WPos start, WPos end, int zOffset, WAngle angle, Color color, WDist width, int segments)
			: this(start, end, zOffset, angle, color, width, segments, false, 0f) { }

		public ArcRenderable(WPos start, WPos end, int zOffset, WAngle angle, Color color, WDist width, int segments, bool psychicTether, float pulsePhase)
		{
			Pos = start;
			ZOffset = zOffset;
			this.end = end;
			this.angle = angle;
			this.color = color;
			this.width = width;
			this.segments = segments;
			this.psychicTether = psychicTether;
			this.pulsePhase = pulsePhase;
		}

		public WPos Pos { get; }
		public int ZOffset { get; }
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset)
		{
			return new ArcRenderable(Pos, end, newOffset, angle, color, width, segments, psychicTether, pulsePhase);
		}

		public IRenderable OffsetBy(in WVec vec)
		{
			return new ArcRenderable(Pos + vec, end + vec, ZOffset, angle, color, width, segments, psychicTether, pulsePhase);
		}

		public IRenderable AsDecoration() { return this; }

		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }

		static Color Brighten(Color baseColor, float mixWhite, int alpha)
		{
			var r = (int)Math.Clamp(baseColor.R + (255 - baseColor.R) * mixWhite, 0, 255);
			var g = (int)Math.Clamp(baseColor.G + (255 - baseColor.G) * mixWhite, 0, 255);
			var b = (int)Math.Clamp(baseColor.B + (255 - baseColor.B) * mixWhite, 0, 255);
			return Color.FromArgb(Math.Clamp(alpha, 0, 255), r, g, b);
		}

		void IFinalizedRenderable.Render(WorldRenderer wr)
		{
			var depthPass = Game.Renderer.WorldSpriteRenderer.CurrentDepthPass;
			if ((depthPass == SpriteRenderer.DepthPass.Opaque && color.A < 253)
				|| (depthPass == SpriteRenderer.DepthPass.Translucent && color.A >= 253))
				return;

			if (segments <= 0)
				return;

			var screenWidth = Math.Max(1f, wr.ScreenVectorComponents(new WVec(width, WDist.Zero, WDist.Zero)).X);
			var renderer = Game.Renderer.WorldRgbaColorRenderer;

			if (!psychicTether)
			{
				var prev = wr.Screen3DPosition(Pos);
				for (var i = 1; i <= segments; i++)
				{
					var next = wr.Screen3DPosition(WPos.LerpQuadratic(Pos, end, angle, i, segments));
					renderer.DrawLine(prev, next, screenWidth, color);
					prev = next;
				}

				return;
			}

			// Retail-style glowing arched psychic link (TechnoClass::DrawMindControlLine 0x704E40):
			// soft outer aura + vivid house-colored body + animated bright psychic wave + endpoint anchor cross.
			var glowColor = Color.FromArgb(Math.Clamp(color.A * 95 / 255, 0, 255), color.R, color.G, color.B);
			var coreWidth = Math.Max(1f, screenWidth * 0.6f);
			var glowWidth = screenWidth * 2.3f;

			var prevPt = wr.Screen3DPosition(Pos);
			for (var i = 1; i <= segments; i++)
			{
				var nextPt = wr.Screen3DPosition(WPos.LerpQuadratic(Pos, end, angle, i, segments));
				var t = (i - 0.5f) / segments;
				var distFromPulse = MathF.Abs((t - pulsePhase + 1.5f) % 1f - 0.5f);
				var pulseBoost = MathF.Max(0f, 1f - distFromPulse * 4.5f);

				renderer.DrawLine(prevPt, nextPt, glowWidth, glowColor);
				renderer.DrawLine(prevPt, nextPt, screenWidth, Brighten(color, pulseBoost * 0.35f, color.A));
				if (pulseBoost > 0.05f)
					renderer.DrawLine(prevPt, nextPt, coreWidth, Brighten(color, 0.75f, (int)(color.A * (0.45f + 0.55f * pulseBoost))));

				prevPt = nextPt;
			}

			// Endpoint anchor cross flare at the controlled target (matching 0x704E57..0x704F0F)
			var endPt = prevPt;
			var flareColor = Brighten(color, 0.65f, color.A);
			var flareHalf = Math.Max(2f, screenWidth * 1.6f);
			renderer.DrawLine(
				new Vector3(endPt.X - flareHalf, endPt.Y, endPt.Z),
				new Vector3(endPt.X + flareHalf, endPt.Y, endPt.Z),
				Math.Max(1.2f, coreWidth),
				flareColor);
			renderer.DrawLine(
				new Vector3(endPt.X, endPt.Y - flareHalf, endPt.Z),
				new Vector3(endPt.X, endPt.Y + flareHalf, endPt.Z),
				Math.Max(1.2f, coreWidth),
				flareColor);
		}

		void IFinalizedRenderable.RenderDebugGeometry(WorldRenderer wr) { }
		Rectangle IFinalizedRenderable.ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }
	}
}

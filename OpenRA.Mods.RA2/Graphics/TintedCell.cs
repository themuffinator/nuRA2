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
using System.Numerics;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Graphics
{
	public class TintedCell : IRenderable, IFinalizedRenderable, IEffect
	{
		public int Ticks = 0;
		readonly TintedCellsLayer layer;
		readonly CPos location;
		readonly IRenderable[] renderables;

		public int Level { get; private set; }
		public int ZOffset => layer.Info.ZOffset;
		public WPos CenteredLocation { get; }

		public TintedCell(TintedCellsLayer layer, CPos location, WPos centeredLocation)
		{
			this.layer = layer;
			this.location = location;
			CenteredLocation = centeredLocation;
			renderables = [this];
		}

		public TintedCell(TintedCell src)
		{
			Ticks = src.Ticks;
			Level = src.Level;
			layer = src.layer;
			location = src.location;
			CenteredLocation = src.CenteredLocation;
			renderables = [this];
		}

		public IRenderable WithZOffset(int newOffset) { return this; }
		public IRenderable OffsetBy(in WVec vec) { return this; }
		public IRenderable AsDecoration() { return this; }

		public PaletteReference Palette => null;
		public bool IsDecoration => false;

		WPos IRenderable.Pos => CenteredLocation;

		IFinalizedRenderable IRenderable.PrepareRender(WorldRenderer wr) { return this; }

		bool firstTime = true;
		Vector3[] screen;
		int alpha;
		public void Render(WorldRenderer wr)
		{
			if (firstTime)
			{
				var map = wr.World.Map;
				var terrainInfo = wr.World.Map.Rules.TerrainInfo;
				var uv = location.ToMPos(map);

				if (!map.Height.Contains(uv))
					return;

				var tile = map.Tiles[uv];
				var ti = terrainInfo.GetTerrainInfo(tile);
				var corners = map.Grid.Ramps[ti.RampType].Corners;
				var zOffset = new WVec(0, 0, ZOffset);
				screen = new Vector3[corners.Length];
				for (var i = 0; i < corners.Length; i++)
					screen[i] = wr.Screen3DPxPosition(CenteredLocation + corners[i] + zOffset);

				SetLevel(Level);
				firstTime = false;
			}

			if (Level == 0 || screen == null || screen.Length < 4)
				return;

			var depthPass = Game.Renderer.WorldSpriteRenderer.CurrentDepthPass;
			if ((depthPass == SpriteRenderer.DepthPass.Opaque && alpha < 253)
				|| (depthPass == SpriteRenderer.DepthPass.Translucent && alpha >= 253))
				return;

			Game.Renderer.WorldRgbaColorRenderer.FillRect(screen[0], screen[1], screen[2], screen[3], Color.FromArgb(alpha, layer.Info.Color));
		}

		public void SetLevel(int value)
		{
			Level = value;

			if (layer == null)
				return;

			// Saturate the visualization to MaxLevel
			var level = Level.Clamp(0, layer.Info.MaxLevel);

			// Linear interpolation, clamped to valid alpha range
			alpha = (layer.Info.Darkest + layer.TintLevel * level / 255).Clamp(0, 255);
		}

		public void RenderDebugGeometry(WorldRenderer wr) { }
		public Rectangle ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }
		public void Tick(World world) { }
		IEnumerable<IRenderable> IEffect.Render(WorldRenderer r) { return renderables; }
	}
}

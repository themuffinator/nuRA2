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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Add to the world actor to apply a global lighting tint and allow actors using the TerrainLightSource to add localised lighting.")]
	public class TerrainLightingInfo : TraitInfo, ILobbyCustomRulesIgnore
	{
		public readonly float Intensity = 1;
		public readonly float HeightStep = 0;
		public readonly float RedTint = 1;
		public readonly float GreenTint = 1;
		public readonly float BlueTint = 1;

		[Desc("Size of light source partition bins (cells)")]
		public readonly int BinSize = 10;

		public override object Create(ActorInitializer init) { return new TerrainLighting(init.World, this); }
	}

	public sealed class TerrainLighting : ITerrainLighting
	{
		sealed class LightSource(WPos pos, CPos cell, WDist range, float intensity, in Vector3 tint)
		{
			public readonly WPos Pos = pos;
			public readonly CPos Cell = cell;
			public readonly WDist Range = range;
			public readonly float Intensity = intensity;
			public readonly Vector3 Tint = tint;
		}

		readonly TerrainLightingInfo info;
		readonly Map map;
		readonly Dictionary<int, LightSource> lightSources = [];
		readonly SpatiallyPartitioned<LightSource> partitionedLightSources;
		readonly Vector3 globalTint;
		readonly Vector3 defaultTint;
		int nextLightSourceToken = 1;

		public event Action<MPos> CellChanged = null;

		public TerrainLighting(World world, TerrainLightingInfo info)
		{
			this.info = info;
			map = world.Map;
			globalTint = new Vector3(info.RedTint, info.GreenTint, info.BlueTint);
			defaultTint = info.Intensity * globalTint;

			var tileScale = map.Grid.TileScale;
			partitionedLightSources = new SpatiallyPartitioned<LightSource>(
				(map.MapSize.Width + 1) * tileScale,
				(map.MapSize.Height + 1) * tileScale,
				info.BinSize * tileScale);
		}

		static Rectangle Bounds(LightSource source)
		{
			var c = source.Pos;
			var r = source.Range.Length;
			return new Rectangle(c.X - r, c.Y - r, 2 * r, 2 * r);
		}

		public int AddLightSource(WPos pos, WDist range, float intensity, in Vector3 tint)
		{
			var token = nextLightSourceToken++;
			var source = new LightSource(pos, map.CellContaining(pos), range, intensity, tint);
			lightSources.Add(token, source);
			if (source.Range.Length > 0)
			{
				partitionedLightSources.Add(source, Bounds(source));
				NotifyCellsChanged(source);
			}

			return token;
		}

		public void RemoveLightSource(int token)
		{
			if (!lightSources.TryGetValue(token, out var source))
				return;

			lightSources.Remove(token);
			if (source.Range.Length > 0)
			{
				partitionedLightSources.Remove(source);
				NotifyCellsChanged(source);
			}
		}

		void NotifyCellsChanged(LightSource source)
		{
			if (CellChanged == null || source.Range.Length <= 0)
				return;

			// Cell spacing along cell axes is 1024 WDist on both rectangular and isometric grids.
			var radius = (source.Range.Length + 1023) / 1024;
			if (radius <= map.Grid.MaximumTileSearchRange)
			{
				foreach (var c in map.FindTilesInCircle(source.Cell, radius))
					CellChanged(c.ToMPos(map));
				return;
			}

			var rangeSq = (long)source.Range.Length * source.Range.Length;
			var halfRange = source.Range.Length;
			var minX = source.Pos.X - halfRange;
			var maxX = source.Pos.X + halfRange;
			var minY = source.Pos.Y - halfRange;
			var maxY = source.Pos.Y + halfRange;
			foreach (var uv in map.AllCells.MapCoords)
			{
				var cellPos = map.CenterOfCell(uv.ToCPos(map));
				if (cellPos.X < minX || cellPos.X > maxX || cellPos.Y < minY || cellPos.Y > maxY)
					continue;

				if ((source.Pos - cellPos).HorizontalLengthSquared <= rangeSq)
					CellChanged(uv);
			}
		}

		Vector3 ITerrainLighting.TintAt(WPos pos)
		{
			if (lightSources.Count == 0 && info.HeightStep == 0f)
				return defaultTint;

			var uv = map.CellContaining(pos).ToMPos(map);
			if (!map.Height.Contains(uv))
				return defaultTint;

			var tint = globalTint;
			var intensity = info.Intensity + info.HeightStep * map.Height[uv];
			if (lightSources.Count > 0)
			{
				foreach (var source in partitionedLightSources.AtFast(new int2(pos.X, pos.Y)))
				{
					var range = source.Range.Length;
					if (range <= 0)
						continue;

					var distSq = (source.Pos - pos).LengthSquared;
					var rangeSq = (long)range * range;
					if (distSq >= rangeSq)
						continue;

					var distance = MathF.Sqrt(distSq);
					var falloff = (range - distance) / range;
					intensity += falloff * source.Intensity;
					tint += falloff * source.Tint;
				}
			}

			return intensity * tint;
		}
	}
}

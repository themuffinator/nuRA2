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
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Maps
{
	public sealed record RA2MapConversionOptions(
		string TitleOverride = null,
		string Author = "Westwood Studios",
		ImmutableArray<string> Categories = default,
		MapVisibility Visibility = MapVisibility.Lobby,
		bool RequireMultiplayerSpawns = false,
		Action<string> LogDiagnostic = null,
		bool IsCampaign = false,
		bool IsCooperative = false,
		bool IsYurisRevenge = false,
		string MissionFilename = null,
		string NextMissionFilename = null,
		string PreferredMoviePrefix = null,
		string BriefingOverride = null,
		string CoopSide = null,
		RA2CampaignTrack? CampaignTrack = null);

	public sealed class ConvertedRA2Map
	{
		readonly ModData modData;
		readonly ITemplatedTerrainInfo terrainInfo;
		readonly MapGrid grid;
		readonly CellLayer<TerrainTile> tiles;
		readonly CellLayer<byte> height;
		readonly CellLayer<ResourceTile> resources;
		readonly List<(CPos Location, string ActorType)> previewActors;
		readonly Lock previewLock = new();
		byte[] cachedPreviewPng;

		public string Title { get; }
		public string Tileset { get; }
		public Size MapSize { get; }
		public Rectangle Bounds { get; }
		public int SpawnCount { get; }
		public byte[] MapYamlBytes { get; }
		public byte[] MapBinBytes { get; }
		public byte[] CampaignIniBytes { get; }
		public byte[] CampaignBindingsBytes { get; }
		public byte[] MapFtlBytes { get; }

		internal ConvertedRA2Map(
			ModData modData,
			ITemplatedTerrainInfo terrainInfo,
			MapGrid grid,
			string title,
			string tileset,
			Size mapSize,
			Rectangle bounds,
			int spawnCount,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			CellLayer<ResourceTile> resources,
			List<(CPos Location, string ActorType)> previewActors,
			byte[] mapYamlBytes,
			byte[] mapBinBytes,
			byte[] campaignIniBytes = null,
			byte[] campaignBindingsBytes = null,
			byte[] mapFtlBytes = null)
		{
			this.modData = modData;
			this.terrainInfo = terrainInfo;
			this.grid = grid;
			Title = title;
			Tileset = tileset;
			MapSize = mapSize;
			Bounds = bounds;
			SpawnCount = spawnCount;
			this.tiles = tiles;
			this.height = height;
			this.resources = resources;
			this.previewActors = previewActors;
			MapYamlBytes = mapYamlBytes;
			MapBinBytes = mapBinBytes;
			CampaignIniBytes = campaignIniBytes;
			CampaignBindingsBytes = campaignBindingsBytes;
			MapFtlBytes = mapFtlBytes;
		}

		/// <summary>
		/// Lazily renders an OpenRA minimap preview PNG matching <see cref="Map.SavePreview"/>
		/// without allocating a full <see cref="Map"/> or <see cref="SequenceSet"/>.
		/// </summary>
		public byte[] RenderPreviewPng()
		{
			if (cachedPreviewPng != null)
				return cachedPreviewPng;

			lock (previewLock)
			{
				if (cachedPreviewPng != null)
					return cachedPreviewPng;

				cachedPreviewPng = RenderPreviewPngInternal();
				return cachedPreviewPng;
			}
		}

		byte[] RenderPreviewPngInternal()
		{
			var isRectangularIsometric = grid.Type == MapGridType.RectangularIsometric;
			var (top, bottom) = ComputeCellSpaceBounds();
			if (top >= bottom)
			{
				top = Math.Clamp(Bounds.Top, 0, Math.Max(0, MapSize.Height - 1));
				bottom = Math.Clamp(Bounds.Bottom, top + 1, MapSize.Height);
			}

			var width = Bounds.Width;
			var heightRows = bottom - top;
			var bitmapWidth = isRectangularIsometric ? 2 * width - 1 : width;
			var stride = bitmapWidth * 4;
			const int PxStride = 4;
			var minimapData = new byte[stride * heightRows];

			var resourceColors = BuildResourceColors();
			var actorColors = BuildActorColors();
			var rng = new MersenneTwister(0);

			for (var y = 0; y < heightRows; y++)
			{
				for (var x = 0; x < width; x++)
				{
					var uv = new MPos(x + Bounds.Left, y + top);
					Color leftColor;
					Color rightColor;

					if (actorColors.TryGetValue(uv, out var actorColor) && actorColor.A != 0)
					{
						leftColor = actorColor;
						rightColor = actorColor;
					}
					else if (resources.Contains(uv) && resourceColors.TryGetValue(resources[uv].Type, out var resColor))
					{
						leftColor = resColor;
						rightColor = resColor;
					}
					else
					{
						(leftColor, rightColor) = GetTerrainColorPair(uv, rng);
					}

					if (isRectangularIsometric)
					{
						var dx = uv.V & 1;
						var xOffset = PxStride * (2 * x + dx);
						if (x + dx > 0)
						{
							var z = y * stride + xOffset - PxStride;
							minimapData[z++] = leftColor.R;
							minimapData[z++] = leftColor.G;
							minimapData[z++] = leftColor.B;
							minimapData[z] = leftColor.A;
						}

						if (xOffset < stride)
						{
							var z = y * stride + xOffset;
							minimapData[z++] = rightColor.R;
							minimapData[z++] = rightColor.G;
							minimapData[z++] = rightColor.B;
							minimapData[z] = rightColor.A;
						}
					}
					else
					{
						var z = y * stride + PxStride * x;
						minimapData[z++] = leftColor.R;
						minimapData[z++] = leftColor.G;
						minimapData[z++] = leftColor.B;
						minimapData[z] = leftColor.A;
					}
				}
			}

			var png = new Png(minimapData, SpriteFrameType.Rgba32, bitmapWidth, heightRows);
			return png.Save();
		}

		(int Top, int Bottom) ComputeCellSpaceBounds()
		{
			if (grid.MaximumTerrainHeight == 0)
				return (Bounds.Top, Bounds.Bottom);

			var top = int.MaxValue;
			var bottom = int.MinValue;
			var minU = Math.Max(0, Bounds.Left);
			var maxU = Math.Min(MapSize.Width, Bounds.Right);

			for (var u = minU; u < maxU; u++)
			{
				for (var v = 0; v < MapSize.Height; v++)
				{
					var uv = new MPos(u, v);
					var h = height[uv];
					var tileInfo = terrainInfo.GetTerrainInfo(tiles[uv]);
					if ((h & 1) == 1 && tileInfo.RampType != 0)
						h++;

					var minProjV = v - h;
					var maxProjV = minProjV;
					if (h > 0 && (h & 1) == 1)
					{
						minProjV = v - h - 1;
						maxProjV = v - h + 1;
					}

					if (Bounds.Top >= minProjV && Bounds.Top <= maxProjV && v < top)
						top = v;

					if (Bounds.Bottom >= minProjV && Bounds.Bottom <= maxProjV && v > bottom)
						bottom = v;
				}
			}

			if (top == int.MaxValue || bottom == int.MinValue)
				return (Math.Clamp(Bounds.Top, 0, Math.Max(0, MapSize.Height - 1)), Math.Clamp(Bounds.Bottom, 1, MapSize.Height));

			return (Math.Clamp(top, 0, MapSize.Height - 1), Math.Clamp(bottom, top + 1, MapSize.Height));
		}

		(Color Left, Color Right) GetTerrainColorPair(MPos uv, MersenneTwister rng)
		{
			if (!tiles.Contains(uv))
				return (Color.Black, Color.Black);

			var type = terrainInfo.GetTerrainInfo(tiles[uv]);
			var left = type.GetColor(rng);
			var right = type.GetColor(rng);

			if (grid.MaximumTerrainHeight > 0 &&
				(terrainInfo.MinHeightColorBrightness != 1.0f || terrainInfo.MaxHeightColorBrightness != 1.0f))
			{
				var scale = OpenRA.Graphics.Util.Lerp(
					terrainInfo.MinHeightColorBrightness,
					terrainInfo.MaxHeightColorBrightness,
					height[uv] * 1f / grid.MaximumTerrainHeight);
				left = Color.FromArgb(
					Math.Clamp((int)(scale * left.R), 0, 255),
					Math.Clamp((int)(scale * left.G), 0, 255),
					Math.Clamp((int)(scale * left.B), 0, 255));
				right = Color.FromArgb(
					Math.Clamp((int)(scale * right.R), 0, 255),
					Math.Clamp((int)(scale * right.G), 0, 255),
					Math.Clamp((int)(scale * right.B), 0, 255));
			}

			return (left, right);
		}

		Dictionary<byte, Color> BuildResourceColors()
		{
			var colors = new Dictionary<byte, Color>();
			var worldActor = modData.DefaultRules.Actors[SystemActors.World];
			if (worldActor == null)
				return colors;

			var resourceLayer = worldActor.TraitInfoOrDefault<IResourceLayerInfo>();
			var resourceRenderer = worldActor.TraitInfoOrDefault<ResourceRendererInfo>();
			if (resourceLayer == null || resourceRenderer == null)
				return colors;

			foreach (var r in resourceRenderer.ResourceTypes.Keys)
			{
				if (!resourceLayer.TryGetResourceIndex(r, out var resourceIndex) || !resourceLayer.TryGetTerrainType(r, out var terrainType))
					continue;

				var info = terrainInfo.TerrainTypes[terrainInfo.GetTerrainIndex(terrainType)];
				colors[resourceIndex] = info.Color;
			}

			return colors;
		}

		Dictionary<MPos, Color> BuildActorColors()
		{
			var colors = new Dictionary<MPos, Color>();
			var actors = modData.DefaultRules.Actors;

			foreach (var (location, actorType) in previewActors)
			{
				if (!actors.TryGetValue(actorType, out var ai))
					continue;

				var previewTrait = ai.TraitInfoOrDefault<AppearsOnMapPreviewInfo>();
				if (previewTrait == null)
					continue;

				Color color;
				if (!string.IsNullOrEmpty(previewTrait.Terrain))
					color = terrainInfo.TerrainTypes[terrainInfo.GetTerrainIndex(previewTrait.Terrain)].Color;
				else if (previewTrait.Color != default)
					color = previewTrait.Color;
				else
					color = Color.FromArgb(238, 238, 238);

				var occupy = ai.TraitInfoOrDefault<IOccupySpaceInfo>();
				if (occupy != null)
				{
					foreach (var c in occupy.OccupiedCells(ai, location))
						colors[c.Key.ToMPos(grid.Type)] = color;
				}
				else
				{
					colors[location.ToMPos(grid.Type)] = color;
				}
			}

			return colors;
		}
	}

	/// <summary>
	/// Converts Westwood Red Alert 2 and Yuri's Revenge maps (.map/.mpr/.yrm) into OpenRA format.
	/// Thread-safe and suitable for both runtime retail map loading and CLI import.
	/// </summary>
	public static class RA2MapConverter
	{
		static readonly Dictionary<byte, string> OverlayToActor = new()
		{
			{ 0x00, "gasand" },
			{ 0x02, "gawall" },
			{ 0x18, "bridge1" },
			{ 0x19, "bridge2" },
			{ 0x1A, "nawall" },
			{ 0x27, "tracks01" },
			{ 0x28, "tracks02" },
			{ 0x29, "tracks03" },
			{ 0x2A, "tracks04" },
			{ 0x2B, "tracks05" },
			{ 0x2C, "tracks06" },
			{ 0x2D, "tracks07" },
			{ 0x2E, "tracks08" },
			{ 0x2F, "tracks09" },
			{ 0x30, "tracks10" },
			{ 0x31, "tracks11" },
			{ 0x32, "tracks12" },
			{ 0x33, "tracks13" },
			{ 0x34, "tracks14" },
			{ 0x35, "tracks15" },
			{ 0x36, "tracks16" },
			{ 0x37, "tracktunnel01" },
			{ 0x38, "tracktunnel02" },
			{ 0x39, "tracktunnel03" },
			{ 0x3A, "tracktunnel04" },

			// Bridges
			{ 0x4A, "lobrdg_b" }, // lobrdg01
			{ 0x4B, "lobrdg_b" }, // lobrdg02
			{ 0x4C, "lobrdg_b" }, // lobrdg03
			{ 0x4D, "lobrdg_b" }, // lobrdg04
			{ 0x4E, "lobrdg_b" }, // lobrdg05
			{ 0x4F, "lobrdg_b" }, // lobrdg06
			{ 0x50, "lobrdg_b" }, // lobrdg07
			{ 0x51, "lobrdg_b" }, // lobrdg08
			{ 0x52, "lobrdg_b" }, // lobrdg09
			{ 0x53, "lobrdg_a" }, // lobrdg10
			{ 0x54, "lobrdg_a" }, // lobrdg11
			{ 0x55, "lobrdg_a" }, // lobrdg12
			{ 0x56, "lobrdg_a" }, // lobrdg13
			{ 0x57, "lobrdg_a" }, // lobrdg14
			{ 0x58, "lobrdg_a" }, // lobrdg15
			{ 0x59, "lobrdg_a" }, // lobrdg16
			{ 0x5A, "lobrdg_a" }, // lobrdg17
			{ 0x5B, "lobrdg_a" }, // lobrdg18
			{ 0x5C, "lobrdg_r_se" }, // lobrdg19
			{ 0x5D, "lobrdg_r_se" }, // lobrdg20
			{ 0x5E, "lobrdg_r_nw" }, // lobrdg21
			{ 0x5F, "lobrdg_r_nw" }, // lobrdg22
			{ 0x60, "lobrdg_r_ne" }, // lobrdg23
			{ 0x61, "lobrdg_r_ne" }, // lobrdg24
			{ 0x62, "lobrdg_r_sw" }, // lobrdg25
			{ 0x63, "lobrdg_r_sw" }, // lobrdg26
			{ 0x64, "lobrdg_b_d" }, // lobrdg27
			{ 0x65, "lobrdg_a_d" }, // lobrdg28

			// Ramps
			{ 0x7A, "lobrdg_r_se" }, // lobrdg1
			{ 0x7B, "lobrdg_r_nw" }, // lobrdg2
			{ 0x7C, "lobrdg_r_ne" }, // lobrdg3
			{ 0x7D, "lobrdg_r_sw" }, // lobrdg4

			// Other
			{ 0xA7, null }, // veinhole
			{ 0xA8, "srock01" },
			{ 0xA9, "srock02" },
			{ 0xAA, "srock03" },
			{ 0xAB, "srock04" },
			{ 0xAC, "srock05" },
			{ 0xAD, "trock01" },
			{ 0xAE, "trock02" },
			{ 0xAF, "trock03" },
			{ 0xB0, "trock04" },
			{ 0xB1, "trock05" },
			{ 0xB2, null }, // veinholedummy
			{ 0xB3, "crate" },

			// Fences
			{ 0xCB, "cafncb" }, // black fence
			{ 0xCC, "cafncw" }, // white fence

			// Concrete Bridges
			{ 0xCD, "lobrdb_b" }, // lobrdb01
			{ 0xCE, "lobrdb_b" }, // lobrdb02
			{ 0xCF, "lobrdb_b" }, // lobrdb03
			{ 0xD0, "lobrdb_b" }, // lobrdb04
			{ 0xD1, "lobrdb_b" }, // lobrdb05
			{ 0xD2, "lobrdb_b" }, // lobrdb06
			{ 0xD3, "lobrdb_b" }, // lobrdb07
			{ 0xD4, "lobrdb_b" }, // lobrdb08
			{ 0xD5, "lobrdb_b" }, // lobrdb09
			{ 0xD6, "lobrdb_a" }, // lobrdb10
			{ 0xD7, "lobrdb_a" }, // lobrdb11
			{ 0xD8, "lobrdb_a" }, // lobrdb12
			{ 0xD9, "lobrdb_a" }, // lobrdb13
			{ 0xDA, "lobrdb_a" }, // lobrdb14
			{ 0xDB, "lobrdb_a" }, // lobrdb15
			{ 0xDC, "lobrdb_a" }, // lobrdb16
			{ 0xDD, "lobrdb_a" }, // lobrdb17
			{ 0xDE, "lobrdb_a" }, // lobrdb18
			{ 0xDF, "lobrdb_r_se" }, // lobrdb19
			{ 0xE0, "lobrdb_r_se" }, // lobrdb20
			{ 0xE1, "lobrdb_r_nw" }, // lobrdb21
			{ 0xE2, "lobrdb_r_nw" }, // lobrdb22
			{ 0xE3, "lobrdb_r_ne" }, // lobrdb23
			{ 0xE4, "lobrdb_r_ne" }, // lobrdb24
			{ 0xE5, "lobrdb_r_sw" }, // lobrdb25
			{ 0xE6, "lobrdb_r_sw" }, // lobrdb26
			{ 0xE7, "lobrdb_b_d" }, // lobrdb27
			{ 0xE8, "lobrdb_a_d" }, // lobrdb28

			// Concrete Ramps
			{ 0xE9, "lobrdb_r_se" }, // lobrdb1
			{ 0xEA, "lobrdb_r_nw" }, // lobrdb2
			{ 0xEB, "lobrdb_r_ne" }, // lobrdb3
			{ 0xEC, "lobrdb_r_sw" }, // lobrdb4

			// Wooden Elevated Bridges
			{ 0xED, "bridgb1" },
			{ 0xEE, "bridgb2" },
			{ 0xEF, null }, // RUBBLE_OVERLAY

			// Others
			{ 0xF0, "cakrmw" }, // Kremlin walls
			{ 0xF1, "cafncp" }, // prison camp fence
			{ 0xF2, "crate" }, // wcrate (water crate)
			{ 0xF3, "gafwll" }, // Yuri's Revenge Citadel Wall
			{ 0xF4, "lunrk1" },
			{ 0xF5, "lunrk2" },
			{ 0xF6, "lunrk3" },
			{ 0xF7, "lunrk4" },
			{ 0xF8, "lunrk5" },
			{ 0xF9, "lunrk6" },
		};

		static readonly Dictionary<byte, Size> OverlayShapes = new()
		{
			{ 0x4A, new Size(1, 3) },
			{ 0x4B, new Size(1, 3) },
			{ 0x4C, new Size(1, 3) },
			{ 0x4D, new Size(1, 3) },
			{ 0x4E, new Size(1, 3) },
			{ 0x4F, new Size(1, 3) },
			{ 0x50, new Size(1, 3) },
			{ 0x51, new Size(1, 3) },
			{ 0x52, new Size(1, 3) },
			{ 0x53, new Size(3, 1) },
			{ 0x54, new Size(3, 1) },
			{ 0x55, new Size(3, 1) },
			{ 0x56, new Size(3, 1) },
			{ 0x57, new Size(3, 1) },
			{ 0x58, new Size(3, 1) },
			{ 0x59, new Size(3, 1) },
			{ 0x5A, new Size(3, 1) },
			{ 0x5B, new Size(3, 1) },
			{ 0x5C, new Size(1, 3) },
			{ 0x5D, new Size(1, 3) },
			{ 0x5E, new Size(1, 3) },
			{ 0x5F, new Size(1, 3) },
			{ 0x60, new Size(3, 1) },
			{ 0x61, new Size(3, 1) },
			{ 0x62, new Size(3, 1) },
			{ 0x63, new Size(3, 1) },
			{ 0x64, new Size(1, 3) },
			{ 0x65, new Size(3, 1) },
			{ 0x7A, new Size(1, 3) },
			{ 0x7B, new Size(1, 3) },
			{ 0x7C, new Size(3, 1) },
			{ 0x7D, new Size(3, 1) },
			{ 0xCD, new Size(1, 3) },
			{ 0xCE, new Size(1, 3) },
			{ 0xCF, new Size(1, 3) },
			{ 0xD0, new Size(1, 3) },
			{ 0xD1, new Size(1, 3) },
			{ 0xD2, new Size(1, 3) },
			{ 0xD3, new Size(1, 3) },
			{ 0xD4, new Size(1, 3) },
			{ 0xD5, new Size(1, 3) },
			{ 0xD6, new Size(3, 1) },
			{ 0xD7, new Size(3, 1) },
			{ 0xD8, new Size(3, 1) },
			{ 0xD9, new Size(3, 1) },
			{ 0xDA, new Size(3, 1) },
			{ 0xDB, new Size(3, 1) },
			{ 0xDC, new Size(3, 1) },
			{ 0xDD, new Size(3, 1) },
			{ 0xDE, new Size(3, 1) },
			{ 0xDF, new Size(1, 3) },
			{ 0xE0, new Size(1, 3) },
			{ 0xE1, new Size(1, 3) },
			{ 0xE2, new Size(1, 3) },
			{ 0xE3, new Size(3, 1) },
			{ 0xE4, new Size(3, 1) },
			{ 0xE5, new Size(3, 1) },
			{ 0xE6, new Size(3, 1) },
			{ 0xE7, new Size(1, 3) },
			{ 0xE8, new Size(3, 1) },
			{ 0xE9, new Size(1, 3) },
			{ 0xEA, new Size(1, 3) },
			{ 0xEB, new Size(3, 1) },
			{ 0xEC, new Size(3, 1) },
		};

		static readonly Dictionary<byte, DamageState> OverlayToHealth = new()
		{
			// 1,3 wooden bridge tiles
			{ 0x4A, DamageState.Undamaged },
			{ 0x4B, DamageState.Undamaged },
			{ 0x4C, DamageState.Undamaged },
			{ 0x4D, DamageState.Undamaged },
			{ 0x4E, DamageState.Heavy },
			{ 0x4F, DamageState.Heavy },
			{ 0x50, DamageState.Heavy },
			{ 0x51, DamageState.Critical },
			{ 0x52, DamageState.Critical },

			// 1,3 concrete bridge tiles
			{ 0xCD, DamageState.Undamaged },
			{ 0xCE, DamageState.Undamaged },
			{ 0xCF, DamageState.Undamaged },
			{ 0xD0, DamageState.Undamaged },
			{ 0xD1, DamageState.Heavy },
			{ 0xD2, DamageState.Heavy },
			{ 0xD3, DamageState.Heavy },
			{ 0xD4, DamageState.Critical },
			{ 0xD5, DamageState.Critical },

			// 3,1 wooden bridge tiles
			{ 0x53, DamageState.Undamaged },
			{ 0x54, DamageState.Undamaged },
			{ 0x55, DamageState.Undamaged },
			{ 0x56, DamageState.Undamaged },
			{ 0x57, DamageState.Heavy },
			{ 0x58, DamageState.Heavy },
			{ 0x59, DamageState.Heavy },
			{ 0x5A, DamageState.Critical },
			{ 0x5B, DamageState.Critical },

			// 3,1 concrete bridge tiles
			{ 0xD6, DamageState.Undamaged },
			{ 0xD7, DamageState.Undamaged },
			{ 0xD8, DamageState.Undamaged },
			{ 0xD9, DamageState.Undamaged },
			{ 0xDA, DamageState.Heavy },
			{ 0xDB, DamageState.Heavy },
			{ 0xDC, DamageState.Heavy },
			{ 0xDD, DamageState.Critical },
			{ 0xDE, DamageState.Critical },

			// Wooden Ramps
			{ 0x5C, DamageState.Undamaged },
			{ 0x5D, DamageState.Heavy },
			{ 0x5E, DamageState.Undamaged },
			{ 0x5F, DamageState.Heavy },
			{ 0x60, DamageState.Undamaged },
			{ 0x61, DamageState.Heavy },
			{ 0x62, DamageState.Undamaged },
			{ 0x63, DamageState.Heavy },

			// Concrete Ramps
			{ 0xDF, DamageState.Undamaged },
			{ 0xE0, DamageState.Heavy },
			{ 0xE1, DamageState.Undamaged },
			{ 0xE2, DamageState.Heavy },
			{ 0xE3, DamageState.Undamaged },
			{ 0xE4, DamageState.Heavy },
			{ 0xE5, DamageState.Undamaged },
			{ 0xE6, DamageState.Heavy },

			// Wooden ramp duplicates
			{ 0x7A, DamageState.Undamaged },
			{ 0x7B, DamageState.Undamaged },
			{ 0x7C, DamageState.Undamaged },
			{ 0x7D, DamageState.Undamaged },

			// Concrete ramp duplicates
			{ 0xE9, DamageState.Undamaged },
			{ 0xEA, DamageState.Undamaged },
			{ 0xEB, DamageState.Undamaged },
			{ 0xEC, DamageState.Undamaged },

			// Wooden dead bridge placeholders
			{ 0x64, DamageState.Undamaged },
			{ 0x65, DamageState.Undamaged },

			// Concrete dead bridge placeholders
			{ 0xE7, DamageState.Undamaged },
			{ 0xE8, DamageState.Undamaged },
		};

		static readonly byte[] OverlayToResourceType = BuildResourceOverlayTable();

		static readonly string[] LampActors =
		[
			"galite", "INGALITE", "NEGLAMP", "redlamp", "negred", "grenlamp", "bluelamp", "yelwlamp",
			"INYELWLAMP", "purplamp", "INPURPLAMP", "INORANLAMP", "INGRNLMP", "INREDLMP", "INBLULMP",
			"TEMMORLAMP", "TEMDAYLAMP", "TEMDUSLAMP", "TEMNITLAMP",
			"SNOMORLAMP", "SNODAYLAMP", "SNODUSLAMP", "SNONITLAMP"
		];

		internal static readonly Dictionary<string, string> ReplaceActors = new(StringComparer.OrdinalIgnoreCase)
		{
			{ "adog", "dog" },
			{ "horv", "harv" },
			{ "cargoplane", "pdplane" },
			{ "garadr", "gaairc" },
			{ "casin01w", "sign01" },
			{ "casin01s", "sign01" },
			{ "casin01e", "sign01" }
		};

		static readonly (int Left, int Top, int Right, int Bottom) Cordon = (1, 16, 1, 4);

		static readonly Dictionary<string, string> TheaterAliases = new(StringComparer.OrdinalIgnoreCase)
		{
			{ "NEWURBAN", "URBANN" },
			{ "URBANN", "URBANN" },
			{ "DESERT", "DESERT" },
			{ "LUNAR", "LUNAR" },
			{ "TEMPERATE", "TEMPERATE" },
			{ "SNOW", "SNOW" },
			{ "URBAN", "URBAN" }
		};

		static byte[] BuildResourceOverlayTable()
		{
			var table = new byte[256];

			// Ore (resource type 1)
			for (byte b = 0x66; b <= 0x79; b++)
				table[b] = 1;
			for (byte b = 0x7F; b <= 0x92; b++)
				table[b] = 1;

			// Gems (resource type 2)
			for (byte b = 0x1B; b <= 0x26; b++)
				table[b] = 2;
			for (byte b = 0x93; b <= 0xA6; b++)
				table[b] = 2;

			return table;
		}

		static MPos ToMPos(int dx, int dy)
		{
			return new MPos(Cordon.Left + (dx + Cordon.Top % 2) / 2, Cordon.Top + dy);
		}

		static MPos ToMPos(int rx, int ry, int mapWidthWithoutCordon)
		{
			var dx = rx - ry + mapWidthWithoutCordon - 1;
			var dy = rx + ry - mapWidthWithoutCordon - 1;
			return ToMPos(dx, dy);
		}

		public static ConvertedRA2Map Convert(ModData modData, Stream stream, string sourceName, RA2MapConversionOptions options = null)
		{
			ArgumentNullException.ThrowIfNull(modData);
			ArgumentNullException.ThrowIfNull(stream);

			options ??= new RA2MapConversionOptions();
			var file = new IniFile(stream);
			return Convert(modData, file, sourceName, options);
		}

		public static ConvertedRA2Map Convert(ModData modData, IniFile file, string sourceName, RA2MapConversionOptions options = null)
		{
			ArgumentNullException.ThrowIfNull(modData);
			ArgumentNullException.ThrowIfNull(file);

			options ??= new RA2MapConversionOptions();
			var log = options.LogDiagnostic;

			var basic = file.GetSection("Basic", true);
			var mapSection = file.GetSection("Map", true);
			if (mapSection == null || !mapSection.Any())
				throw new InvalidDataException($"Missing [Map] section in `{sourceName}`.");

			var rawTileset = mapSection.GetValue("Theater", "").Trim();
			var tileset = TheaterAliases.TryGetValue(rawTileset, out var canonicalTileset)
				? canonicalTileset
				: rawTileset.ToUpperInvariant();

			var iniSize = ParseIntArray(mapSection.GetValue("Size", ""));
			var iniBounds = ParseIntArray(mapSection.GetValue("LocalSize", ""));
			if (iniSize.Length != 4 || iniSize[2] <= 0 || iniSize[3] <= 0)
				throw new InvalidDataException($"Invalid [Map] Size in `{sourceName}`.");
			if (iniBounds.Length != 4 || iniBounds[2] <= 0 || iniBounds[3] <= 0)
				throw new InvalidDataException($"Invalid [Map] LocalSize in `{sourceName}`.");

			if (!modData.DefaultTerrainInfo.TryGetValue(tileset, out var rawTerrainInfo) || rawTerrainInfo is not ITemplatedTerrainInfo terrainInfo)
				throw new InvalidDataException($"Unknown tileset `{tileset}` in `{sourceName}`.");

			var usedAreaSize = new Size(iniSize[2], 2 * iniSize[3]);
			var size = new Size(usedAreaSize.Width + Cordon.Left + Cordon.Right, usedAreaSize.Height + Cordon.Top + Cordon.Bottom);

			var boundsLeft = Math.Clamp(Cordon.Left + iniBounds[0], 0, size.Width - 1);
			var boundsTop = Math.Clamp(Cordon.Top + iniBounds[1], 0, size.Height - 1);
			var boundsWidth = Math.Clamp(iniBounds[2], 1, size.Width - boundsLeft);
			var boundsHeight = Math.Clamp(2 * iniBounds[3] + 2 * iniBounds[1], 1, size.Height - boundsTop);
			var bounds = new Rectangle(boundsLeft, boundsTop, boundsWidth, boundsHeight);

			var grid = modData.GetOrCreate<MapGrid>();
			var tiles = new CellLayer<TerrainTile>(grid.Type, size);
			var height = new CellLayer<byte>(grid.Type, size);
			var resources = new CellLayer<ResourceTile>(grid.Type, size);
			tiles.Clear(terrainInfo.DefaultTerrainTile);

			var fullSize = new int2(iniSize[2], iniSize[3]);
			ReadTiles(tiles, height, terrainInfo, grid.Type, file, fullSize);

			var actorNodes = new List<MiniYamlNode>();
			var previewActors = new List<(CPos Location, string ActorType)>();
			var validActors = modData.DefaultRules.Actors;
			var ruleNodes = new List<MiniYamlNode>();

			var isCampaignMode = options.IsCampaign || options.IsCooperative;
			CampaignMissionData campaignData = null;
			RA2CampaignRetailTables retailTables = null;
			HashSet<string> validPlayerNames = null;
			List<MiniYamlNode> playerNodes = null;
			Dictionary<string, ActorInfo> customActorBaseMap = null;
			List<CampaignActorBinding> actorBindings = null;

			if (isCampaignMode)
			{
				retailTables = RA2CampaignRetailTables.GetOrLoad(modData, options.IsYurisRevenge);
				campaignData = CampaignMissionData.Parse(file, retailTables, grid.Type);
				customActorBaseMap = BuildMapLocalCustomActors(file, validActors, ruleNodes);
				actorBindings = [];
			}

			var effectiveActors = customActorBaseMap != null && customActorBaseMap.Count > 0
				? (IReadOnlyDictionary<string, ActorInfo>)MergeValidActors(validActors, customActorBaseMap)
				: validActors;

			var spawnCount = ReadWaypoints(actorNodes, tiles, grid.Type, file, fullSize, log, isCampaignMode && !options.IsCooperative);

			if (options.IsCampaign && !options.IsCooperative)
			{
				(playerNodes, validPlayerNames) = BuildCampaignPlayers(campaignData, options.CampaignTrack);
			}
			else if (options.IsCooperative)
			{
				(playerNodes, validPlayerNames) = BuildCooperativePlayers(modData, campaignData, Math.Max(4, spawnCount), options.CoopSide);
			}

			ReadActors(actorNodes, previewActors, tiles, effectiveActors, grid.Type, file, "Structures", fullSize, log, isCampaignMode, validPlayerNames, actorBindings);
			ReadActors(actorNodes, previewActors, tiles, effectiveActors, grid.Type, file, "Units", fullSize, log, isCampaignMode, validPlayerNames, actorBindings);
			ReadActors(actorNodes, previewActors, tiles, effectiveActors, grid.Type, file, "Infantry", fullSize, log, isCampaignMode, validPlayerNames, actorBindings);
			if (isCampaignMode)
				ReadActors(actorNodes, previewActors, tiles, effectiveActors, grid.Type, file, "Aircraft", fullSize, log, true, validPlayerNames, actorBindings);
			ReadTerrainActors(actorNodes, previewActors, tiles, effectiveActors, grid.Type, file, fullSize, log);
			ReadOverlay(actorNodes, previewActors, ruleNodes, tiles, height, resources, terrainInfo, effectiveActors, grid.Type, file, fullSize, log);

			if (options.RequireMultiplayerSpawns && spawnCount < 2)
				throw new InvalidDataException($"Map `{sourceName}` has only {spawnCount} multiplayer spawn points.");

			ReadLighting(ruleNodes, file, log);
			ReadSmudges(ruleNodes, tiles, grid.Type, file, fullSize, log);
			ReadLamps(ruleNodes, file);

			var fallbackName = Path.GetFileNameWithoutExtension(sourceName ?? "map");
			var title = !string.IsNullOrWhiteSpace(options.TitleOverride)
				? options.TitleOverride
				: basic?.GetValue("Name", fallbackName)?.Trim();
			if (string.IsNullOrWhiteSpace(title))
				title = fallbackName;

			var author = string.IsNullOrWhiteSpace(options.Author) ? "Westwood Studios" : options.Author;
			var categories = options.Categories.IsDefaultOrEmpty
				? ["Conquest"]
				: options.Categories;

			byte[] campaignIniBytes = null;
			byte[] campaignBindingsBytes = null;
			byte[] mapFtlBytes = null;

			if (isCampaignMode)
			{
				mapFtlBytes = EmitCampaignRules(modData, file, campaignData, retailTables, validActors, ruleNodes, options);
				campaignIniBytes = SerializeStrippedCampaignIni(file);
				campaignBindingsBytes = SerializeCampaignBindings(actorBindings);
			}
			else
			{
				var mapPlayers = new MapPlayers(modData.DefaultRules, spawnCount);
				playerNodes = mapPlayers.ToMiniYaml();
			}

			var mapYamlBytes = SerializeMapYaml(
				modData.Manifest.Id,
				title,
				author,
				tileset,
				size,
				bounds,
				options.Visibility,
				categories,
				playerNodes,
				actorNodes,
				ruleNodes,
				hasFluentFile: mapFtlBytes != null);

			var mapBinBytes = SerializeMapBin(size, grid, tiles, height, resources);

			return new ConvertedRA2Map(
				modData,
				terrainInfo,
				grid,
				title,
				tileset,
				size,
				bounds,
				spawnCount,
				tiles,
				height,
				resources,
				previewActors,
				mapYamlBytes,
				mapBinBytes,
				campaignIniBytes,
				campaignBindingsBytes,
				mapFtlBytes);
		}

		static int[] ParseIntArray(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return [];

			var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
			var result = new int[parts.Length];
			for (var i = 0; i < parts.Length; i++)
			{
				if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result[i]))
					return [];
			}

			return result;
		}

		static byte[] SerializeMapYaml(
			string requiresMod,
			string title,
			string author,
			string tileset,
			Size mapSize,
			Rectangle bounds,
			MapVisibility visibility,
			ImmutableArray<string> categories,
			List<MiniYamlNode> playerNodes,
			List<MiniYamlNode> actorNodes,
			List<MiniYamlNode> ruleNodes,
			bool hasFluentFile = false)
		{
			var root = new List<MiniYamlNode>
			{
				new("MapFormat", FieldSaver.FormatValue(Map.CurrentMapFormat)),
				new("RequiresMod", requiresMod),
				new("Title", title),
				new("Author", author),
				new("Tileset", tileset),
				new("MapSize", FieldSaver.FormatValue(mapSize)),
				new("Bounds", FieldSaver.FormatValue(bounds)),
				new("Visibility", FieldSaver.FormatValue(visibility)),
				new("Categories", FieldSaver.FormatValue(categories)),
				new("Players", new MiniYaml("", playerNodes)),
				new("Actors", new MiniYaml("", actorNodes))
			};

			if (ruleNodes.Count > 0)
				root.Add(new MiniYamlNode("Rules", new MiniYaml("", ruleNodes)));

			if (hasFluentFile)
				root.Add(new MiniYamlNode("FluentMessages", "map.ftl"));

			for (var i = root.Count - 1; i > 0; i--)
				root.Insert(i, new MiniYamlNode("", ""));

			return Encoding.UTF8.GetBytes(root.WriteToString());
		}

		static byte[] SerializeMapBin(
			Size mapSize,
			MapGrid grid,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			CellLayer<ResourceTile> resources)
		{
			const byte TileFormat = 2;
			const uint TilesOffset = 17;
			var cellCount = (uint)(mapSize.Width * mapSize.Height);
			var hasHeights = grid.MaximumTerrainHeight > 0;
			var heightsOffset = hasHeights ? 3 * cellCount + TilesOffset : 0U;
			var resourcesOffset = (hasHeights ? 4U : 3U) * cellCount + TilesOffset;
			var totalSize = (int)(resourcesOffset + 2 * cellCount);

			using var dataStream = new MemoryStream(totalSize);
			using var writer = new BinaryWriter(dataStream);
			writer.Write(TileFormat);
			writer.Write((ushort)mapSize.Width);
			writer.Write((ushort)mapSize.Height);
			writer.Write(TilesOffset);
			writer.Write(heightsOffset);
			writer.Write(resourcesOffset);

			for (var i = 0; i < mapSize.Width; i++)
			{
				for (var j = 0; j < mapSize.Height; j++)
				{
					var tile = tiles[new MPos(i, j)];
					writer.Write(tile.Type);
					writer.Write(tile.Index);
				}
			}

			if (hasHeights)
			{
				for (var i = 0; i < mapSize.Width; i++)
					for (var j = 0; j < mapSize.Height; j++)
						writer.Write(height[new MPos(i, j)]);
			}

			for (var i = 0; i < mapSize.Width; i++)
			{
				for (var j = 0; j < mapSize.Height; j++)
				{
					var res = resources[new MPos(i, j)];
					writer.Write(res.Type);
					writer.Write(res.Index);
				}
			}

			return dataStream.ToArray();
		}

		static uint UnpackLZO(byte[] src, byte[] dest)
		{
			var srcOffset = 0U;
			var destOffset = 0U;

			while (destOffset < dest.Length && srcOffset + 4 <= src.Length)
			{
				var srcLength = BitConverter.ToUInt16(src, (int)srcOffset);
				var destLength = (uint)BitConverter.ToUInt16(src, (int)srcOffset + 2);
				srcOffset += 4;
				if (srcLength == 0 || destLength == 0 || srcOffset + srcLength > src.Length || destOffset + destLength > dest.Length)
					break;

				LZOCompression.DecodeInto(src, srcOffset, srcLength, dest, destOffset, ref destLength);
				srcOffset += srcLength;
				destOffset += destLength;
			}

			return destOffset;
		}

		static void UnpackLCW(byte[] src, byte[] dest, int destCapacity, byte[] temp)
		{
			var srcOffset = 0;
			var destOffset = 0;

			while (destOffset < destCapacity && srcOffset + 4 <= src.Length)
			{
				var srcLength = BitConverter.ToUInt16(src, srcOffset);
				var destLength = BitConverter.ToUInt16(src, srcOffset + 2);
				srcOffset += 4;
				if (srcLength == 0 || destLength == 0 || srcOffset + srcLength > src.Length || destOffset + destLength > destCapacity || destLength > temp.Length)
					break;

				LCWCompression.DecodeInto(src, temp, srcOffset, srcLength: srcLength);
				Array.Copy(temp, 0, dest, destOffset, destLength);
				srcOffset += srcLength;
				destOffset += destLength;
			}
		}

		static void ReadTiles(
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			ITemplatedTerrainInfo terrainInfo,
			MapGridType gridType,
			IniFile file,
			int2 fullSize)
		{
			var mapSection = file.GetSection("IsoMapPack5", true);
			if (mapSection == null || !mapSection.Any())
				throw new InvalidDataException("Map is missing required [IsoMapPack5] section.");

			var data = System.Convert.FromBase64String(string.Concat(mapSection.Select(kvp => kvp.Value)));
			var cellsLong = ((long)fullSize.X * 2 - 1) * fullSize.Y;
			var lzoPackSizeLong = cellsLong * 11 + 4;
			if (cellsLong <= 0 || lzoPackSizeLong > 64 * 1024 * 1024)
				throw new InvalidDataException($"Invalid IsoMapPack5 dimensions: {fullSize.X}x{fullSize.Y}.");

			var lzoPackSize = (int)lzoPackSizeLong;
			var isoMapPack = ArrayPool<byte>.Shared.Rent(lzoPackSize);
			try
			{
				Array.Clear(isoMapPack, 0, lzoPackSize);
				var decodedBytes = UnpackLZO(data, isoMapPack);
				var decodedCells = (int)Math.Min(cellsLong, decodedBytes / 11);

				using var mf = new MemoryStream(isoMapPack, 0, decodedCells * 11, writable: false);
				for (var i = 0; i < decodedCells; i++)
				{
					var rx = mf.ReadUInt16();
					var ry = mf.ReadUInt16();
					var tilenum = mf.ReadUInt16();
					mf.ReadInt16(); // zero1
					var subtile = mf.ReadUInt8();
					var z = mf.ReadUInt8();
					mf.ReadUInt8(); // zero2

					var mapCell = ToMPos(rx, ry, fullSize.X);
					var cell = mapCell.ToCPos(gridType);

					if (tiles.Contains(cell))
					{
						if (!terrainInfo.Templates.TryGetValue(tilenum, out var template) || !template.Contains(subtile))
							tilenum = subtile = 0;

						tiles[cell] = new TerrainTile(tilenum, subtile);
						height[cell] = z;
					}
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(isoMapPack);
			}
		}

		static void ReadOverlay(
			List<MiniYamlNode> actorNodes,
			List<(CPos Location, string ActorType)> previewActors,
			List<MiniYamlNode> ruleNodes,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			CellLayer<ResourceTile> resources,
			ITemplatedTerrainInfo terrainInfo,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			MapGridType gridType,
			IniFile file,
			int2 fullSize,
			Action<string> log)
		{
			var overlaySection = file.GetSection("OverlayPack", true);
			var overlayDataSection = file.GetSection("OverlayDataPack", true);
			if (overlaySection == null || !overlaySection.Any() || overlayDataSection == null || !overlayDataSection.Any())
				return;

			const int OverlayPackSize = 1 << 18;
			var overlayCompressed = System.Convert.FromBase64String(string.Concat(overlaySection.Select(kvp => kvp.Value)));
			var overlayDataCompressed = System.Convert.FromBase64String(string.Concat(overlayDataSection.Select(kvp => kvp.Value)));
			var overlayPack = ArrayPool<byte>.Shared.Rent(OverlayPackSize);
			var temp = ArrayPool<byte>.Shared.Rent(OverlayPackSize);
			var overlayDataPack = ArrayPool<byte>.Shared.Rent(OverlayPackSize);
			try
			{
				Array.Clear(overlayPack, 0, OverlayPackSize);
				Array.Clear(overlayDataPack, 0, OverlayPackSize);
				UnpackLCW(overlayCompressed, overlayPack, OverlayPackSize, temp);
				UnpackLCW(overlayDataCompressed, overlayDataPack, OverlayPackSize, temp);

				var overlayIndex = new CellLayer<int>(gridType, tiles.Size);
				overlayIndex.Clear(-1);

				for (var y = 0; y < fullSize.Y; y++)
				{
					for (var x = fullSize.X * 2 - 2; x >= 0; x--)
					{
						var dx = (ushort)x;
						var dy = (ushort)(y * 2 + x % 2);

						var uv = ToMPos(dx, dy);
						var rx = (ushort)((dx + dy) / 2 + 1);
						var ry = (ushort)(dy - rx + fullSize.X + 1);

						if (!resources.Contains(uv))
							continue;

						overlayIndex[uv] = rx + 512 * ry;
					}
				}

				var tl = new MPos(0, 0).ToCPos(gridType);
				var br = new MPos(tiles.Size.Width - 1, tiles.Size.Height - 1).ToCPos(gridType);
				var allCells = new CellRegion(gridType, tl, br);
				var elevatedBridgeCells = new List<(CPos Cell, byte OverlayType, byte OverlayData)>();

				foreach (var cell in allCells)
				{
					var idx = overlayIndex[cell];
					if (idx < 0 || idx >= OverlayPackSize)
						continue;

					var overlayType = overlayPack[idx];
					if (overlayType == 0xFF)
						continue;

					if (OverlayToActor.TryGetValue(overlayType, out var actorType))
					{
						if (string.IsNullOrEmpty(actorType))
							continue;

						if (!validActors.ContainsKey(actorType))
						{
							log?.Invoke($"Ignoring unsupported overlay actor `{actorType}` at {cell}");
							continue;
						}

						if (OverlayShapes.TryGetValue(overlayType, out var shape))
						{
							// Only import the top-left cell of multi-celled overlays
							var aboveCell = cell - new CVec(1, 0);
							var aboveIdx = overlayIndex.Contains(aboveCell) ? overlayIndex[aboveCell] : -1;
							var aboveType = aboveIdx >= 0 && aboveIdx < OverlayPackSize ? overlayPack[aboveIdx] : (byte)0xFF;
							if (shape.Width > 1 && aboveType != 0xFF)
								if (OverlayToActor.TryGetValue(aboveType, out var a) && a == actorType)
									continue;

							var leftCell = cell - new CVec(0, 1);
							var leftIdx = overlayIndex.Contains(leftCell) ? overlayIndex[leftCell] : -1;
							var leftType = leftIdx >= 0 && leftIdx < OverlayPackSize ? overlayPack[leftIdx] : (byte)0xFF;
							if (shape.Height > 1 && leftType != 0xFF)
								if (OverlayToActor.TryGetValue(leftType, out var a) && a == actorType)
									continue;
						}

						var ar = new ActorReference(actorType)
						{
							new LocationInit(cell),
							new OwnerInit("Neutral")
						};

						if (OverlayToHealth.TryGetValue(overlayType, out var damageState))
						{
							var healthVal = 100;
							if (damageState == DamageState.Critical)
								healthVal = 25;
							else if (damageState == DamageState.Heavy)
								healthVal = 50;
							else if (damageState == DamageState.Medium)
								healthVal = 75;

							if (healthVal != 100)
								ar.Add(new HealthInit(healthVal));
						}

						actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
						previewActors.Add((cell, actorType));

						if (overlayType is 0x18 or 0x19 or 0xED or 0xEE)
							elevatedBridgeCells.Add((cell, overlayType, overlayDataPack[idx]));

						continue;
					}

					var resourceType = OverlayToResourceType[overlayType];
					if (resourceType != 0)
					{
						resources[cell] = new ResourceTile(resourceType, overlayDataPack[idx]);
						continue;
					}

					log?.Invoke($"{cell} unknown overlay {overlayType}");
				}

				BuildElevatedBridgePlaceholders(actorNodes, previewActors, ruleNodes, tiles, height, terrainInfo, validActors, elevatedBridgeCells);
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(overlayPack);
				ArrayPool<byte>.Shared.Return(temp);
				ArrayPool<byte>.Shared.Return(overlayDataPack);
			}
		}

		static void BuildElevatedBridgePlaceholders(
			List<MiniYamlNode> actorNodes,
			List<(CPos Location, string ActorType)> previewActors,
			List<MiniYamlNode> ruleNodes,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			ITemplatedTerrainInfo terrainInfo,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			List<(CPos Cell, byte OverlayType, byte OverlayData)> elevatedCells)
		{
			var worldBridgeNodes = new List<MiniYamlNode>();
			var bridgeIndex = 0;

			var groups = elevatedCells
				.GroupBy(e => (e.OverlayType, Line: e.OverlayType is 0x18 or 0xED ? e.Cell.Y : e.Cell.X));

			foreach (var group in groups)
			{
				var overlayType = group.Key.OverlayType;
				var lineCoord = group.Key.Line;
				var isX = overlayType is 0x18 or 0xED;
				var brokenMinusData = isX ? (byte)0x07 : (byte)0x10;
				var brokenPlusData = isX ? (byte)0x08 : (byte)0x11;
				var deadActor = overlayType switch
				{
					0x18 => "bridge1_d",
					0x19 => "bridge2_d",
					0xED => "bridgb1_d",
					0xEE => "bridgb2_d",
					_ => null
				};

				var sorted = group
					.Select(e => (Axis: isX ? e.Cell.X : e.Cell.Y, e.OverlayData))
					.OrderBy(e => e.Axis)
					.ToList();

				var runs = new List<(int MinAxis, int MaxAxis, byte MinData, byte MaxData)>();
				var runMin = sorted[0].Axis;
				var runMax = sorted[0].Axis;
				var runMinData = sorted[0].OverlayData;
				var runMaxData = sorted[0].OverlayData;

				for (var i = 1; i < sorted.Count; i++)
				{
					var (axis, data) = sorted[i];
					if (axis == runMax + 1)
					{
						runMax = axis;
						runMaxData = data;
					}
					else if (axis > runMax)
					{
						runs.Add((runMin, runMax, runMinData, runMaxData));
						runMin = axis;
						runMax = axis;
						runMinData = data;
						runMaxData = data;
					}
				}

				runs.Add((runMin, runMax, runMinData, runMaxData));

				byte EstimateDeckHeight(int minA, int maxA)
				{
					var minZ = byte.MaxValue;
					for (var a = minA; a <= maxA; a++)
					{
						var c = isX ? new CPos(a, lineCoord) : new CPos(lineCoord, a);
						if (tiles.Contains(c) && height[c] < minZ)
							minZ = height[c];
					}

					if (minZ == byte.MaxValue)
						minZ = 0;

					var eA = isX ? new CPos(minA - 1, lineCoord) : new CPos(lineCoord, minA - 1);
					var eB = isX ? new CPos(maxA + 1, lineCoord) : new CPos(lineCoord, maxA + 1);
					if (tiles.Contains(eA) && height[eA] > minZ)
						return height[eA];
					if (tiles.Contains(eB) && height[eB] > minZ)
						return height[eB];
					return (byte)Math.Clamp(minZ + 4, 4, 16);
				}

				bool IsGapBelowDeck(int startAxis, int endAxis, byte deckH)
				{
					for (var g = startAxis; g <= endAxis; g++)
					{
						var c = isX ? new CPos(g, lineCoord) : new CPos(lineCoord, g);
						if (!tiles.Contains(c) || height[c] >= deckH)
							return false;
					}

					return true;
				}

				// Merge adjacent runs separated by a pre-destroyed bridge gap (either marked by broken-end
				// OverlayData bytes OR geometrically dangling in mid-air above a lower canyon/water gap).
				var spans = new List<(int MinAxis, int MaxAxis, byte MinData, byte MaxData)>();
				var current = runs[0];
				for (var i = 1; i < runs.Count; i++)
				{
					var next = runs[i];
					var gapLength = next.MinAxis - current.MaxAxis - 1;
					var mergeByOverlayData = current.MaxData == brokenPlusData && next.MinData == brokenMinusData;
					var mergeByDanglingGeometry = false;
					if (!mergeByOverlayData && gapLength > 0 && gapLength <= 32)
					{
						var curDeck = EstimateDeckHeight(current.MinAxis, current.MaxAxis);
						var nextDeck = EstimateDeckHeight(next.MinAxis, next.MaxAxis);
						if (curDeck == nextDeck && IsGapBelowDeck(current.MaxAxis + 1, next.MinAxis - 1, curDeck))
							mergeByDanglingGeometry = true;
					}

					if (gapLength > 0 && gapLength <= 32 && (mergeByOverlayData || mergeByDanglingGeometry))
					{
						if (deadActor != null && validActors.ContainsKey(deadActor))
						{
							for (var g = current.MaxAxis + 1; g < next.MinAxis; g++)
							{
								var gapCell = isX ? new CPos(g, lineCoord) : new CPos(lineCoord, g);
								var ar = new ActorReference(deadActor)
								{
									new LocationInit(gapCell),
									new OwnerInit("Neutral")
								};

								actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
								previewActors.Add((gapCell, deadActor));
							}
						}

						current = (current.MinAxis, next.MaxAxis, current.MinData, next.MaxData);
					}
					else
					{
						spans.Add(current);
						current = next;
					}
				}

				spans.Add(current);

				foreach (var (spanMin, spanMax, spanMinData, spanMaxData) in spans)
				{
					var minAxis = spanMin;
					var maxAxis = spanMax;

					var minGroundZ = byte.MaxValue;
					for (var a = minAxis; a <= maxAxis; a++)
					{
						var c = isX ? new CPos(a, lineCoord) : new CPos(lineCoord, a);
						if (tiles.Contains(c) && height[c] < minGroundZ)
							minGroundZ = height[c];
					}

					if (minGroundZ == byte.MaxValue)
						minGroundZ = 0;

					var endA = isX ? new CPos(minAxis - 1, lineCoord) : new CPos(lineCoord, minAxis - 1);
					var endB = isX ? new CPos(maxAxis + 1, lineCoord) : new CPos(lineCoord, maxAxis + 1);
					var hasEndA = tiles.Contains(endA);
					var hasEndB = tiles.Contains(endB);
					var endAZ = hasEndA ? height[endA] : (byte)0;
					var endBZ = hasEndB ? height[endB] : (byte)0;

					// Handle pre-destroyed gaps that reach all the way to a cliff abutment
					var expectedDeck = (byte)Math.Clamp(minGroundZ + 4, 4, 16);
					if (hasEndA && endAZ > minGroundZ)
						expectedDeck = endAZ;
					else if (hasEndB && endBZ > minGroundZ)
						expectedDeck = endBZ;

					if ((spanMinData == brokenMinusData || (hasEndA && endAZ < expectedDeck)) && (!hasEndA || endAZ < expectedDeck))
					{
						for (var step = 1; step <= 24; step++)
						{
							var probe = isX ? new CPos(minAxis - step, lineCoord) : new CPos(lineCoord, minAxis - step);
							if (!tiles.Contains(probe))
								break;

							if (height[probe] >= expectedDeck)
							{
								if (deadActor != null && validActors.ContainsKey(deadActor))
								{
									for (var g = minAxis - step + 1; g < minAxis; g++)
									{
										var gapCell = isX ? new CPos(g, lineCoord) : new CPos(lineCoord, g);
										var ar = new ActorReference(deadActor)
										{
											new LocationInit(gapCell),
											new OwnerInit("Neutral")
										};

										actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
										previewActors.Add((gapCell, deadActor));
									}
								}

								minAxis = minAxis - step + 1;
								endA = probe;
								hasEndA = true;
								endAZ = height[probe];
								break;
							}
						}
					}

					if ((spanMaxData == brokenPlusData || (hasEndB && endBZ < expectedDeck)) && (!hasEndB || endBZ < expectedDeck))
					{
						for (var step = 1; step <= 24; step++)
						{
							var probe = isX ? new CPos(maxAxis + step, lineCoord) : new CPos(lineCoord, maxAxis + step);
							if (!tiles.Contains(probe))
								break;

							if (height[probe] >= expectedDeck)
							{
								if (deadActor != null && validActors.ContainsKey(deadActor))
								{
									for (var g = maxAxis + 1; g < maxAxis + step; g++)
									{
										var gapCell = isX ? new CPos(g, lineCoord) : new CPos(lineCoord, g);
										var ar = new ActorReference(deadActor)
										{
											new LocationInit(gapCell),
											new OwnerInit("Neutral")
										};

										actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
										previewActors.Add((gapCell, deadActor));
									}
								}

								maxAxis = maxAxis + step - 1;
								endB = probe;
								hasEndB = true;
								endBZ = height[probe];
								break;
							}
						}
					}

					byte deckHeight;
					if (hasEndA && hasEndB && endAZ == endBZ && endAZ > minGroundZ)
						deckHeight = endAZ;
					else if (hasEndA && endAZ > minGroundZ && (!hasEndB || endBZ <= minGroundZ))
						deckHeight = endAZ;
					else if (hasEndB && endBZ > minGroundZ && (!hasEndA || endAZ <= minGroundZ))
						deckHeight = endBZ;
					else if (hasEndA && hasEndB && Math.Max(endAZ, endBZ) > minGroundZ)
						deckHeight = Math.Max(endAZ, endBZ);
					else
						deckHeight = (byte)Math.Clamp(minGroundZ + 4, 4, 16);

					var location = isX
						? new CPos(minAxis - 1, lineCoord - 1)
						: new CPos(lineCoord - 1, minAxis - 1);
					var length = maxAxis - minAxis + 2;

					worldBridgeNodes.Add(new MiniYamlNode($"ElevatedBridgePlaceholder@eb{bridgeIndex++}", new MiniYaml("",
					[
						new("Location", FieldSaver.FormatValue(location)),
						new("Orientation", isX ? "X" : "Y"),
						new("Length", FieldSaver.FormatValue(length)),
						new("Height", FieldSaver.FormatValue(deckHeight)),
						new("TerrainType", "Bridge"),
					])));
				}
			}

			// Reconstruct 100% pre-destroyed elevated bridges whose overlays were completely cleared in the map editor
			// (e.g. Cold War (Duel)), identified by pairs of orphaned Bridge Repair Huts flanking elevated road abutments.
			ReconstructCompletelyDestroyedBridges(
				actorNodes, previewActors, worldBridgeNodes, ref bridgeIndex, tiles, height, terrainInfo, validActors);

			if (worldBridgeNodes.Count > 0)
				ruleNodes.Add(new MiniYamlNode("World", new MiniYaml("", worldBridgeNodes)));
		}

		static void ReconstructCompletelyDestroyedBridges(
			List<MiniYamlNode> actorNodes,
			List<(CPos Location, string ActorType)> previewActors,
			List<MiniYamlNode> worldBridgeNodes,
			ref int bridgeIndex,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			ITemplatedTerrainInfo terrainInfo,
			IReadOnlyDictionary<string, ActorInfo> validActors)
		{
			static bool IsBridgeActor(string t)
				=> t.StartsWith("bridge", StringComparison.OrdinalIgnoreCase)
					|| t.StartsWith("bridgb", StringComparison.OrdinalIgnoreCase)
					|| t.StartsWith("lobrd", StringComparison.OrdinalIgnoreCase);

			var bridgeLocations = previewActors
				.Where(p => IsBridgeActor(p.ActorType))
				.Select(p => p.Location)
				.ToList();

			var orphanHuts = previewActors
				.Where(p => p.ActorType.Equals("cabhut", StringComparison.OrdinalIgnoreCase))
				.Select(p => p.Location)
				.Where(h => !bridgeLocations.Any(b => Math.Max(Math.Abs(b.X - h.X), Math.Abs(b.Y - h.Y)) <= 5))
				.ToList();

			if (orphanHuts.Count < 2)
				return;

			var roadIndex = terrainInfo.GetTerrainIndex("Road");
			var usedHuts = new HashSet<int>();

			bool IsAbutmentSlice(int axis, int line, bool isX, out byte deckH)
			{
				deckH = 0;
				var center = isX ? new CPos(axis, line) : new CPos(line, axis);
				if (!tiles.Contains(center))
					return false;

				deckH = height[center];
				if (deckH < 4)
					return false;

				for (var d = -1; d <= 1; d++)
				{
					var c = isX ? new CPos(axis, line + d) : new CPos(line + d, axis);
					if (!tiles.Contains(c) || height[c] != deckH)
						return false;

					if (terrainInfo.GetTerrainInfo(tiles[c]).TerrainType != roadIndex)
						return false;
				}

				return true;
			}

			for (var i = 0; i < orphanHuts.Count; i++)
			{
				if (usedHuts.Contains(i))
					continue;

				for (var j = i + 1; j < orphanHuts.Count; j++)
				{
					if (usedHuts.Contains(j))
						continue;

					var hutA = orphanHuts[i];
					var hutB = orphanHuts[j];
					var dx = Math.Abs(hutA.X - hutB.X);
					var dy = Math.Abs(hutA.Y - hutB.Y);

					bool isX;
					if (dx >= 4 && dx <= 36 && dy <= 6)
						isX = true;
					else if (dy >= 4 && dy <= 36 && dx <= 6)
						isX = false;
					else
						continue;

					var minPerp = isX ? Math.Min(hutA.Y, hutB.Y) : Math.Min(hutA.X, hutB.X);
					var maxPerp = isX ? Math.Max(hutA.Y, hutB.Y) : Math.Max(hutA.X, hutB.X);
					var minAxisBound = isX ? Math.Min(hutA.X, hutB.X) : Math.Min(hutA.Y, hutB.Y);
					var maxAxisBound = isX ? Math.Max(hutA.X, hutB.X) : Math.Max(hutA.Y, hutB.Y);

					var found = false;
					for (var line = minPerp; line <= maxPerp && !found; line++)
					{
						// Find the rightmost abutment slice on the min side and leftmost abutment slice on the max side
						int? endA = null;
						byte deckH = 0;
						for (var a = minAxisBound - 1; a <= maxAxisBound; a++)
						{
							if (IsAbutmentSlice(a, line, isX, out var h))
							{
								endA = a;
								deckH = h;
							}
							else if (endA.HasValue)
								break;
						}

						if (!endA.HasValue)
							continue;

						int? endB = null;
						for (var a = endA.Value + 1; a <= maxAxisBound + 2; a++)
						{
							if (IsAbutmentSlice(a, line, isX, out var h) && h == deckH)
							{
								endB = a;
								break;
							}

							var probe = isX ? new CPos(a, line) : new CPos(line, a);
							if (!tiles.Contains(probe) || height[probe] >= deckH)
								break;
						}

						if (!endB.HasValue || endB.Value - endA.Value < 3)
							continue;

						var spanMin = endA.Value + 1;
						var spanMax = endB.Value - 1;

						// Verify both huts are within Chebyshev distance 4 of the reconstructed span footprint
						bool HutLinks(CPos h)
						{
							for (var a = spanMin; a <= spanMax; a++)
							{
								for (var d = -1; d <= 1; d++)
								{
									var c = isX ? new CPos(a, line + d) : new CPos(line + d, a);
									if (Math.Max(Math.Abs(c.X - h.X), Math.Abs(c.Y - h.Y)) <= 4)
										return true;
								}
							}

							return false;
						}

						if (!HutLinks(hutA) || !HutLinks(hutB))
							continue;

						var endACell = isX ? new CPos(endA.Value, line) : new CPos(line, endA.Value);
						var isWood = terrainInfo.Templates.TryGetValue(tiles[endACell].Type, out var tmpl)
							&& tmpl.Categories.Any(cat => cat.Contains("Wood", StringComparison.OrdinalIgnoreCase));
						var deadActor = isWood
							? (isX ? "bridgb1_d" : "bridgb2_d")
							: (isX ? "bridge1_d" : "bridge2_d");

						if (!validActors.ContainsKey(deadActor))
							continue;

						for (var a = spanMin; a <= spanMax; a++)
						{
							var gapCell = isX ? new CPos(a, line) : new CPos(line, a);
							var ar = new ActorReference(deadActor)
							{
								new LocationInit(gapCell),
								new OwnerInit("Neutral")
							};

							actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
							previewActors.Add((gapCell, deadActor));
							bridgeLocations.Add(gapCell);
						}

						var location = isX ? new CPos(endA.Value, line - 1) : new CPos(line - 1, endA.Value);
						var length = endB.Value - endA.Value;
						worldBridgeNodes.Add(new MiniYamlNode($"ElevatedBridgePlaceholder@eb{bridgeIndex++}", new MiniYaml("",
						[
							new("Location", FieldSaver.FormatValue(location)),
							new("Orientation", isX ? "X" : "Y"),
							new("Length", FieldSaver.FormatValue(length)),
							new("Height", FieldSaver.FormatValue(deckH)),
							new("TerrainType", "Bridge"),
						])));

						usedHuts.Add(i);
						usedHuts.Add(j);
						found = true;
					}
				}
			}
		}

		static int ReadWaypoints(
			List<MiniYamlNode> actorNodes,
			CellLayer<TerrainTile> tiles,
			MapGridType gridType,
			IniFile file,
			int2 fullSize,
			Action<string> log,
			bool singlePlayerCampaign = false)
		{
			var spawnCount = 0;
			var waypointsSection = file.GetSection("Waypoints", true);
			foreach (var kv in waypointsSection)
			{
				if (!int.TryParse(kv.Value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pos))
					continue;

				var ry = pos / 1000;
				var rx = pos - ry * 1000;
				var cell = ToMPos(rx, ry, fullSize.X).ToCPos(gridType);
				if (!tiles.Contains(cell))
				{
					log?.Invoke($"Ignoring out-of-bounds waypoint `{kv.Key}` at {cell}");
					continue;
				}

				var isSpawn = !singlePlayerCampaign
					&& int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wpindex)
					&& wpindex >= 0 && wpindex <= 7;

				if (isSpawn)
					spawnCount++;

				var ar = new ActorReference(isSpawn ? "mpspawn" : "waypoint")
				{
					new LocationInit(cell),
					new OwnerInit("Neutral")
				};

				actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
			}

			return spawnCount;
		}

		static void ReadTerrainActors(
			List<MiniYamlNode> actorNodes,
			List<(CPos Location, string ActorType)> previewActors,
			CellLayer<TerrainTile> tiles,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			MapGridType gridType,
			IniFile file,
			int2 fullSize,
			Action<string> log)
		{
			var terrainSection = file.GetSection("Terrain", true);
			foreach (var kv in terrainSection)
			{
				if (!int.TryParse(kv.Key?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pos))
					continue;

				var ry = pos / 1000;
				var rx = pos - ry * 1000;
				var cell = ToMPos(rx, ry, fullSize.X).ToCPos(gridType);
				var name = kv.Value.Trim().ToLowerInvariant();

				if (!tiles.Contains(cell))
				{
					log?.Invoke($"Ignoring out-of-bounds terrain actor `{name}` at {cell}");
					continue;
				}

				if (ReplaceActors.TryGetValue(name, out var newName))
					name = newName;

				if (!validActors.ContainsKey(name))
				{
					log?.Invoke($"Ignoring unknown actor type: `{name}`");
					continue;
				}

				var ar = new ActorReference(name)
				{
					new LocationInit(cell),
					new OwnerInit("Neutral")
				};

				actorNodes.Add(new MiniYamlNode("Actor" + actorNodes.Count, ar.Save()));
				previewActors.Add((cell, name));
			}
		}

		static void ReadActors(
			List<MiniYamlNode> actorNodes,
			List<(CPos Location, string ActorType)> previewActors,
			CellLayer<TerrainTile> tiles,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			MapGridType gridType,
			IniFile file,
			string type,
			int2 fullSize,
			Action<string> log,
			bool isCampaign = false,
			HashSet<string> validPlayerNames = null,
			List<CampaignActorBinding> actorBindings = null)
		{
			var section = file.GetSection(type, true);
			var minFields = type == "Infantry" ? 8 : 6;
			foreach (var kv in section)
			{
				var entries = kv.Value.Split(',');
				if (entries.Length < minFields)
				{
					log?.Invoke($"Ignoring malformed {type} entry `{kv.Key}`: `{kv.Value}`");
					continue;
				}

				var rawOwner = entries[0].Trim();
				var name = entries[1].Trim().ToLowerInvariant();
				if (ReplaceActors.TryGetValue(name, out var replacedName))
					name = replacedName;

				const NumberStyles IntStyle = NumberStyles.Integer;
				if (!int.TryParse(entries[2].Trim(), IntStyle, CultureInfo.InvariantCulture, out var healthVal)
					|| !int.TryParse(entries[3].Trim(), IntStyle, CultureInfo.InvariantCulture, out var rx)
					|| !int.TryParse(entries[4].Trim(), IntStyle, CultureInfo.InvariantCulture, out var ry)
					|| !int.TryParse(entries[type == "Infantry" ? 7 : 5].Trim(), IntStyle, CultureInfo.InvariantCulture, out var rawFacing))
				{
					log?.Invoke($"Ignoring malformed {type} entry `{kv.Key}`: `{kv.Value}`");
					continue;
				}

				healthVal = Math.Clamp(healthVal, 1, 256);
				var facing = (byte)((224 - rawFacing) & 0xFF);

				var cell = ToMPos(rx, ry, fullSize.X).ToCPos(gridType);
				if (!tiles.Contains(cell))
				{
					log?.Invoke($"Ignoring out-of-bounds actor `{name}` at {cell}");
					continue;
				}

				if (!validActors.ContainsKey(name))
				{
					log?.Invoke($"Ignoring unknown actor type: `{name}`");
					continue;
				}

				var owner = "Neutral";
				if (isCampaign && validPlayerNames != null && validPlayerNames.Contains(rawOwner))
					owner = rawOwner;

				var ar = new ActorReference(name)
				{
					new LocationInit(cell),
					new OwnerInit(owner)
				};

				if (type == "Infantry")
				{
					var subcell = 0;
					if (int.TryParse(entries[5].Trim(), IntStyle, CultureInfo.InvariantCulture, out var rawSubcell))
					{
						switch (rawSubcell)
						{
							case 2: subcell = 3; break;
							case 3: subcell = 1; break;
							case 4: subcell = 2; break;
						}
					}

					if (subcell != 0)
						ar.Add(new SubCellInit((SubCell)subcell));
				}

				if (healthVal != 256)
					ar.Add(new HealthInit(Math.Max(1, 100 * healthVal / 256)));

				ar.Add(new FacingInit(WAngle.FromFacing(facing)));

				var actorKey = "Actor" + actorNodes.Count;
				actorNodes.Add(new MiniYamlNode(actorKey, ar.Save()));
				previewActors.Add((cell, name));

				if (isCampaign && actorBindings != null)
				{
					string tagId;
					var mission = "Guard";
					var veterancy = 0;
					var group = -1;
					var sellable = true;
					var rebuild = false;
					var powered = true;

					if (type == "Structures")
					{
						tagId = entries.Length > 6 ? NormalizeTagId(entries[6]) : null;
						sellable = entries.Length <= 7 || entries[7].Trim() != "0";
						rebuild = entries.Length > 8 && entries[8].Trim() != "0";
						powered = entries.Length <= 9 || entries[9].Trim() != "0";
					}
					else if (type == "Infantry")
					{
						mission = entries.Length > 6 ? entries[6].Trim() : "Guard";
						tagId = entries.Length > 8 ? NormalizeTagId(entries[8]) : null;
						if (entries.Length > 9)
							int.TryParse(entries[9].Trim(), IntStyle, CultureInfo.InvariantCulture, out veterancy);
						if (entries.Length > 10)
							int.TryParse(entries[10].Trim(), IntStyle, CultureInfo.InvariantCulture, out group);
					}
					else
					{
						mission = entries.Length > 6 ? entries[6].Trim() : "Guard";
						tagId = entries.Length > 7 ? NormalizeTagId(entries[7]) : null;
						if (entries.Length > 8)
							int.TryParse(entries[8].Trim(), IntStyle, CultureInfo.InvariantCulture, out veterancy);
						if (entries.Length > 9)
							int.TryParse(entries[9].Trim(), IntStyle, CultureInfo.InvariantCulture, out group);
					}

					if (tagId != null || veterancy > 0 || !mission.Equals("Guard", StringComparison.OrdinalIgnoreCase)
						|| group >= 0 || !sellable || rebuild || !powered)
					{
						actorBindings.Add(new CampaignActorBinding(
							actorKey, type, owner, name, cell, tagId, mission, veterancy, group, sellable, rebuild, powered));
					}
				}
			}
		}

		static string NormalizeTagId(string raw)
		{
			var t = raw?.Trim();
			if (string.IsNullOrEmpty(t)
				|| t.Equals("None", StringComparison.OrdinalIgnoreCase)
				|| t.Equals("<none>", StringComparison.OrdinalIgnoreCase))
				return null;

			return t;
		}

		static Dictionary<string, ActorInfo> MergeValidActors(
			IReadOnlyDictionary<string, ActorInfo> baseActors,
			Dictionary<string, ActorInfo> customActors)
		{
			var merged = new Dictionary<string, ActorInfo>(baseActors, StringComparer.OrdinalIgnoreCase);
			foreach (var kv in customActors)
				merged.TryAdd(kv.Key, kv.Value);
			return merged;
		}

		static Dictionary<string, ActorInfo> BuildMapLocalCustomActors(
			IniFile file,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			List<MiniYamlNode> ruleNodes)
		{
			var customMap = new Dictionary<string, ActorInfo>(StringComparer.OrdinalIgnoreCase);
			var candidateTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			void CollectFromPlacement(string sectionName)
			{
				var sec = file.GetSection(sectionName, true);
				if (sec == null)
					return;

				foreach (var kv in sec)
				{
					var parts = kv.Value.Split(',');
					if (parts.Length >= 2)
						candidateTypes.Add(parts[1].Trim().ToLowerInvariant());
				}
			}

			CollectFromPlacement("Structures");
			CollectFromPlacement("Units");
			CollectFromPlacement("Infantry");
			CollectFromPlacement("Aircraft");

			var tfList = file.GetSection("TaskForces", true);
			if (tfList != null)
			{
				foreach (var kv in tfList)
				{
					var tfSec = file.GetSection(RA2CampaignRetailTables.StripInlineComment(kv.Value), true);
					if (tfSec == null)
						continue;

					foreach (var entry in tfSec)
					{
						if (int.TryParse(entry.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _) && entry.Value.Contains(','))
							candidateTypes.Add(entry.Value.Split(',', 2)[1].Trim().ToLowerInvariant());
					}
				}
			}

			foreach (var actorName in candidateTypes)
			{
				if (string.IsNullOrEmpty(actorName) || validActors.ContainsKey(actorName) || ReplaceActors.ContainsKey(actorName))
					continue;

				var sec = file.GetSection(actorName, true);
				if (sec == null || !sec.Any())
					continue;

				var image = RA2CampaignRetailTables.StripInlineComment(sec.GetValue("Image", "")).ToLowerInvariant();
				if (string.IsNullOrEmpty(image) || !validActors.TryGetValue(image, out var baseInfo))
					continue;

				var childNodes = new List<MiniYamlNode>
				{
					new("Inherits", image),
					new("RenderSprites", new MiniYaml("", [new("Image", image)]))
				};

				ApplySafeActorOverrides(sec, baseInfo, childNodes);
				ruleNodes.Add(new MiniYamlNode(actorName, new MiniYaml("", childNodes)));
				customMap[actorName] = baseInfo;
			}

			return customMap;
		}

		static void ApplySafeActorOverrides(IniSection sec, ActorInfo baseInfo, List<MiniYamlNode> targetNodes)
		{
			if (sec.Contains("Strength") && baseInfo.HasTraitInfo<HealthInfo>()
				&& int.TryParse(RA2CampaignRetailTables.StripInlineComment(sec.GetValue("Strength", "")), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hp)
				&& hp > 0)
			{
				targetNodes.Add(new MiniYamlNode("Health", new MiniYaml("", [new("HP", hp.ToString(CultureInfo.InvariantCulture))])));
			}

			if (sec.Contains("Power") && baseInfo.HasTraitInfo<PowerInfo>()
				&& int.TryParse(RA2CampaignRetailTables.StripInlineComment(sec.GetValue("Power", "")), NumberStyles.Integer, CultureInfo.InvariantCulture, out var power))
			{
				targetNodes.Add(new MiniYamlNode("Power", new MiniYaml("", [new("Amount", power.ToString(CultureInfo.InvariantCulture))])));
			}

			if (sec.Contains("Sight") && baseInfo.HasTraitInfo<RevealsShroudInfo>()
				&& int.TryParse(RA2CampaignRetailTables.StripInlineComment(sec.GetValue("Sight", "")), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sight)
				&& sight > 0)
			{
				// OpenRA Shroud enforces MaximumTileSearchRange (50); clamp retail Sight=100/200 overrides safely.
				var clampedSight = Math.Clamp(sight, 1, 45);
				targetNodes.Add(new MiniYamlNode("RevealsShroud", new MiniYaml("", [new("Range", $"{clampedSight}c0")])));
			}

			if (sec.Contains("Unsellable") && CampaignMissionData.ParseIniBool(sec.GetValue("Unsellable", "no"))
				&& baseInfo.HasTraitInfo<SellableInfo>())
			{
				targetNodes.Add(new MiniYamlNode("-Sellable", ""));
			}

			if ((sec.Contains("CanBeOccupied") && !CampaignMissionData.ParseIniBool(sec.GetValue("CanBeOccupied", "yes"), true))
				|| (sec.Contains("MaxNumberOccupants")
					&& int.TryParse(
						RA2CampaignRetailTables.StripInlineComment(sec.GetValue("MaxNumberOccupants", "")),
						NumberStyles.Integer,
						CultureInfo.InvariantCulture,
						out var maxOcc)
					&& maxOcc <= 0))
			{
				if (baseInfo.HasTraitInfo<GarrisonableInfo>())
					targetNodes.Add(new MiniYamlNode("Garrisonable", new MiniYaml("", [new("MaxOccupants", "0")])));
			}

			if (sec.Contains("Capturable") && !CampaignMissionData.ParseIniBool(sec.GetValue("Capturable", "yes"), true)
				&& baseInfo.HasTraitInfo<CapturableInfo>())
			{
				targetNodes.Add(new MiniYamlNode("-Capturable", ""));
			}
		}

		static (List<MiniYamlNode> PlayerNodes, HashSet<string> ValidPlayerNames) BuildCampaignPlayers(
			CampaignMissionData data,
			RA2CampaignTrack? campaignTrack)
		{
			var trackDefaultFaction = campaignTrack == RA2CampaignTrack.Soviet ? "russia" : "america";
			var players = new Dictionary<string, PlayerReference>(StringComparer.OrdinalIgnoreCase);

			var humanHouseName = data.Basic.PlayerHouse;
			if (string.IsNullOrWhiteSpace(humanHouseName) || !data.HousesByName.ContainsKey(humanHouseName))
			{
				humanHouseName = data.Houses.FirstOrDefault(h => h.PlayerControl)?.Name
					?? data.Houses.FirstOrDefault(h => h.Side != "Civilian")?.Name
					?? "Player";
			}

			var humanDef = data.HousesByName.TryGetValue(humanHouseName, out var hd) ? hd : null;

			// Ensure Neutral owns the world and exists even if not listed in [Houses]
			var neutralDef = data.HousesByName.TryGetValue("Neutral", out var nd) ? nd : null;
			players["Neutral"] = new PlayerReference
			{
				Name = "Neutral",
				OwnsWorld = true,
				NonCombatant = true,
				Playable = false,
				Faction = "Random",
				Color = neutralDef?.Color ?? Color.FromArgb(238, 238, 238)
			};

			// Build every map house
			foreach (var h in data.Houses)
			{
				if (h.Name.Equals("Neutral", StringComparison.OrdinalIgnoreCase))
					continue;

				var isHuman = h.Name.Equals(humanHouseName, StringComparison.OrdinalIgnoreCase);
				var isCivilian = !isHuman && (h.Side == "Civilian"
					|| h.Name.StartsWith("Civ", StringComparison.OrdinalIgnoreCase)
					|| h.Name.Equals("Special", StringComparison.OrdinalIgnoreCase));

				var allies = new List<string>();
				var enemies = new List<string>();
				var allySet = new HashSet<string>(h.Allies, StringComparer.OrdinalIgnoreCase) { h.Name };

				foreach (var other in data.Houses)
				{
					if (other.Name.Equals(h.Name, StringComparison.OrdinalIgnoreCase))
						continue;

					if (other.Name.Equals("Neutral", StringComparison.OrdinalIgnoreCase))
						continue;

					var otherIsCiv = !other.Name.Equals(humanHouseName, StringComparison.OrdinalIgnoreCase)
						&& (other.Side == "Civilian"
							|| other.Name.StartsWith("Civ", StringComparison.OrdinalIgnoreCase)
							|| other.Name.Equals("Special", StringComparison.OrdinalIgnoreCase));

					if (allySet.Contains(other.Name))
						allies.Add(other.Name);
					else if (!isCivilian && !otherIsCiv)
						enemies.Add(other.Name);
				}

				var faction = isHuman && h.Side == "Civilian" && campaignTrack.HasValue
					? trackDefaultFaction
					: h.OpenRAFaction;

				players[h.Name] = new PlayerReference
				{
					Name = h.Name,
					Playable = isHuman,
					Required = isHuman,
					AllowBots = false,
					NonCombatant = isCivilian,
					LockFaction = true,
					LockColor = true,
					LockSpawn = true,
					LockTeam = true,
					Faction = faction,
					Color = h.Color,
					Allies = allies.ToImmutableArray(),
					Enemies = enemies.ToImmutableArray()
				};
			}

			if (!players.Values.Any(p => p.Playable))
			{
				var fallbackFaction = humanDef != null && humanDef.Side != "Civilian"
					? humanDef.OpenRAFaction
					: trackDefaultFaction;

				players[humanHouseName] = new PlayerReference
				{
					Name = humanHouseName,
					Playable = true,
					Required = true,
					AllowBots = false,
					LockFaction = true,
					LockColor = true,
					LockSpawn = true,
					LockTeam = true,
					Faction = fallbackFaction,
					Color = humanDef?.Color ?? (campaignTrack == RA2CampaignTrack.Soviet
						? Color.FromArgb(242, 24, 24)
						: Color.FromArgb(40, 112, 240))
				};
			}

			var nodes = new List<MiniYamlNode>(players.Count);
			foreach (var pr in players.Values)
				nodes.Add(new MiniYamlNode($"PlayerReference@{pr.Name}", FieldSaver.SaveDifferences(pr, new PlayerReference())));

			return (nodes, new HashSet<string>(players.Keys, StringComparer.OrdinalIgnoreCase));
		}

		static (List<MiniYamlNode> PlayerNodes, HashSet<string> ValidPlayerNames) BuildCooperativePlayers(
			ModData modData,
			CampaignMissionData data,
			int spawnCount,
			string coopSide)
		{
			var mapPlayers = new MapPlayers(modData.DefaultRules, spawnCount);
			var defaultCoopFaction = coopSide?.ToLowerInvariant() switch
			{
				"allies" => "random-allies",
				"soviets" => "random-soviets",
				"yuri" => "yuri",
				_ => "Random"
			};

			// Configure slots 0 & 1 as Team 1 co-op partners, slots 2+ as Team 2 enemy forces.
			for (var i = 0; i < spawnCount; i++)
			{
				var key = $"Multi{i}";
				if (!mapPlayers.Players.TryGetValue(key, out var pr))
					continue;

				var isCoopPartner = i < 2;
				pr.Team = isCoopPartner ? 1 : 2;
				pr.LockTeam = true;
				pr.Spawn = i + 1;
				pr.LockSpawn = true;
				pr.AllowBots = true;
				if (isCoopPartner && defaultCoopFaction != "Random")
					pr.Faction = defaultCoopFaction;
			}

			// Also add any non-playable houses defined on the co-op map so pre-placed actors keep ownership.
			foreach (var h in data.Houses)
			{
				if (mapPlayers.Players.ContainsKey(h.Name))
					continue;

				mapPlayers.Players[h.Name] = new PlayerReference
				{
					Name = h.Name,
					Playable = false,
					AllowBots = false,
					NonCombatant = h.Side == "Civilian"
						|| h.Name.Equals("Neutral", StringComparison.OrdinalIgnoreCase)
						|| h.Name.Equals("Special", StringComparison.OrdinalIgnoreCase),
					Faction = h.OpenRAFaction,
					Color = h.Color
				};
			}

			return (mapPlayers.ToMiniYaml(), new HashSet<string>(mapPlayers.Players.Keys, StringComparer.OrdinalIgnoreCase));
		}

		static byte[] EmitCampaignRules(
			ModData modData,
			IniFile file,
			CampaignMissionData data,
			RA2CampaignRetailTables tables,
			IReadOnlyDictionary<string, ActorInfo> validActors,
			List<MiniYamlNode> ruleNodes,
			RA2MapConversionOptions options)
		{
			var fs = modData.DefaultFileSystem;
			var prefix = options.PreferredMoviePrefix;
			var isYr = options.IsYurisRevenge;

			var introOrBrief = !string.IsNullOrEmpty(data.Basic.IntroMovie) ? data.Basic.IntroMovie : data.Basic.BriefMovie;
			var startVideo = RA2CampaignCatalog.ResolveMoviePath(fs, introOrBrief, prefix, isYr);
			var briefingVideo = RA2CampaignCatalog.ResolveMoviePath(fs, data.Basic.BriefMovie ?? data.Basic.IntroMovie, prefix, isYr);
			var winVideo = RA2CampaignCatalog.ResolveMoviePath(fs, data.Basic.WinMovie ?? data.Basic.PostScoreMovie, prefix, isYr);
			var lossVideo = RA2CampaignCatalog.ResolveMoviePath(fs, data.Basic.LoseMovie, prefix, isYr);
			var postScoreVideo = RA2CampaignCatalog.ResolveMoviePath(fs, data.Basic.PostScoreMovie, prefix, isYr);

			var briefing = !string.IsNullOrWhiteSpace(options.BriefingOverride)
				? options.BriefingOverride
				: RA2CampaignCatalog.ResolveCsfOrLiteral(tables.Csf, data.Basic.BriefingKey);
			if (string.IsNullOrWhiteSpace(briefing))
				briefing = options.TitleOverride ?? data.Basic.Name ?? options.MissionFilename ?? "Campaign Mission";

			var worldTraits = new List<MiniYamlNode>();

			// RA2CampaignRuntime trait
			var runtimeNodes = new List<MiniYamlNode>
			{
				new("MissionFilename", options.MissionFilename ?? ""),
				new("IsYurisRevenge", FieldSaver.FormatValue(isYr)),
				new("IsCooperative", FieldSaver.FormatValue(options.IsCooperative)),
				new("FreeRadar", FieldSaver.FormatValue(data.Basic.FreeRadar))
			};
			if (!string.IsNullOrEmpty(options.NextMissionFilename))
				runtimeNodes.Add(new("NextMissionFilename", options.NextMissionFilename));
			if (!string.IsNullOrEmpty(prefix))
				runtimeNodes.Add(new("PreferredMoviePrefix", prefix));
			if (!string.IsNullOrEmpty(winVideo))
				runtimeNodes.Add(new("WinMovie", winVideo));
			if (!string.IsNullOrEmpty(lossVideo))
				runtimeNodes.Add(new("LoseMovie", lossVideo));
			if (!string.IsNullOrEmpty(postScoreVideo))
				runtimeNodes.Add(new("PostScoreMovie", postScoreVideo));
			if (!string.IsNullOrEmpty(data.Basic.Theme) && !data.Basic.Theme.Equals("No theme", StringComparison.OrdinalIgnoreCase))
				runtimeNodes.Add(new("Theme", data.Basic.Theme));

			worldTraits.Add(new MiniYamlNode("RA2CampaignRuntime", new MiniYaml("", runtimeNodes)));

			if (!string.IsNullOrEmpty(data.Basic.Theme)
				&& !data.Basic.Theme.Equals("No theme", StringComparison.OrdinalIgnoreCase)
				&& tables.TryResolveMusicTrack(
					data.Basic.Theme,
					modData.DefaultRules?.Music,
					out var startingMusicKey,
					out _,
					out var stopRequested,
					out var pickAnother)
				&& !stopRequested
				&& !pickAnother
				&& !string.IsNullOrEmpty(startingMusicKey))
			{
				worldTraits.Add(new MiniYamlNode("MusicPlaylist", new MiniYaml("",
				[
					new("StartingMusic", startingMusicKey)
				])));
			}

			// MissionData trait (Briefing + FMVs)
			var missionDataNodes = new List<MiniYamlNode>
			{
				new("Briefing", "mission-briefing")
			};
			if (!string.IsNullOrEmpty(briefingVideo))
				missionDataNodes.Add(new("BriefingVideo", briefingVideo));
			if (!string.IsNullOrEmpty(startVideo))
				missionDataNodes.Add(new("StartVideo", startVideo));
			if (!string.IsNullOrEmpty(winVideo))
				missionDataNodes.Add(new("WinVideo", winVideo));
			if (!string.IsNullOrEmpty(postScoreVideo) && !string.Equals(postScoreVideo, winVideo, StringComparison.OrdinalIgnoreCase))
				missionDataNodes.Add(new("PostWinVideo", postScoreVideo));
			if (!string.IsNullOrEmpty(lossVideo))
				missionDataNodes.Add(new("LossVideo", lossVideo));

			worldTraits.Add(new MiniYamlNode("MissionData", new MiniYaml("", missionDataNodes)));
			worldTraits.Add(new MiniYamlNode("ObjectivesPanel", new MiniYaml("", [new("PanelName", "MISSION_OBJECTIVES")])));

			// Difficulty dropdown
			worldTraits.Add(new MiniYamlNode("ScriptLobbyDropdown@difficulty", new MiniYaml("",
			[
				new("ID", "difficulty"),
				new("Label", "dropdown-missionbrowser-difficulty.label"),
				new("Description", "dropdown-missionbrowser-difficulty.description"),
				new("Default", "normal"),
				new("Values", new MiniYaml("",
				[
					new("easy", "button-ra2-difficulty-easy"),
					new("normal", "button-ra2-difficulty-normal"),
					new("hard", "button-ra2-difficulty-hard")
				]))
			])));

			var playerTraits = new List<MiniYamlNode>
			{
				new("RA2CampaignPlayerHook", "")
			};

			if (!options.IsCooperative)
			{
				// Single-player campaign: remove skirmish spawners/timers and hide skirmish-only lobby options
				worldTraits.Add(new MiniYamlNode("-RA2SpawnStartingUnits", ""));
				worldTraits.Add(new MiniYamlNode("-CrateSpawner", ""));
				worldTraits.Add(new MiniYamlNode("-TimeLimitManager", ""));
				worldTraits.Add(new MiniYamlNode("-MapStartingLocations", ""));
				worldTraits.Add(new MiniYamlNode("RA2GameMode", new MiniYaml("",
				[
					new("DropdownVisible", "false"),
					new("DropdownLocked", "true")
				])));
				worldTraits.Add(new MiniYamlNode("DestroyableBridges", new MiniYaml("",
				[
					new("CheckboxVisible", "false"),
					new("CheckboxLocked", "true"),
					new("CheckboxEnabled", FieldSaver.FormatValue(data.SpecialFlags.DestroyableBridges))
				])));
				worldTraits.Add(new MiniYamlNode("MapBuildRadius", new MiniYaml("",
				[
					new("AllyBuildRadiusCheckboxVisible", "false"),
					new("BuildRadiusCheckboxVisible", "false")
				])));
				worldTraits.Add(new MiniYamlNode("MapOptions", new MiniYaml("",
				[
					new("ShortGameCheckboxVisible", "false"),
					new("ShortGameCheckboxEnabled", "false"),
					new("TechLevelDropdownVisible", "false"),
					new("TechLevel", "unrestricted")
				])));

				playerTraits.Add(new MiniYamlNode("-ConquestVictoryConditions", ""));
				playerTraits.Add(new MiniYamlNode("MissionObjectives", new MiniYaml("",
				[
					new("EarlyGameOver", "true")
				])));
				playerTraits.Add(new MiniYamlNode("PlayerResources", new MiniYaml("",
				[
					new("DefaultCashDropdownVisible", "false"),
					new("DefaultCash", "0")
				])));
				playerTraits.Add(new MiniYamlNode("Shroud", new MiniYaml("",
				[
					new("FogCheckboxVisible", "false"),
					new("ExploredMapCheckboxVisible", "false"),
					new("FogCheckboxEnabled", FieldSaver.FormatValue(data.SpecialFlags.FogOfWar)),
					new("ExploredMapCheckboxEnabled", "false")
				])));
				playerTraits.Add(new MiniYamlNode("DeveloperMode", new MiniYaml("",
				[
					new("CheckboxVisible", "false")
				])));
				playerTraits.Add(new MiniYamlNode("LobbyPrerequisiteCheckbox@GLOBALSUPERWEAPONS", new MiniYaml("",
				[
					new("Visible", "false"),
					new("Enabled", "true")
				])));
				playerTraits.Add(new MiniYamlNode("LobbyPrerequisiteCheckbox@GLOBALFACTUNDEPLOY", new MiniYaml("",
				[
					new("Visible", "false"),
					new("Enabled", FieldSaver.FormatValue(data.SpecialFlags.MCVDeploy))
				])));
				playerTraits.Add(new MiniYamlNode("LobbyPrerequisiteCheckbox@GLOBALMULTIENGINEER", new MiniYaml("",
				[
					new("Visible", "false"),
					new("Enabled", "false")
				])));
			}
			else
			{
				// Cooperative campaign: keep skirmish starting units + bots, enable cooperative objectives
				playerTraits.Add(new MiniYamlNode("MissionObjectives", new MiniYaml("",
				[
					new("Cooperative", "true"),
					new("EarlyGameOver", "true")
				])));
			}

			MergeActorRuleNode(ruleNodes, "World", worldTraits);
			MergeActorRuleNode(ruleNodes, "Player", playerTraits);

			// Apply safe map-specific rule overrides for existing actors
			foreach (var sec in file.Sections)
			{
				var key = sec.Name.Trim().ToLowerInvariant();
				if (key is "world" or "player" or "^baseworld" or "^baseplayer")
					continue;

				if (!validActors.TryGetValue(key, out var baseInfo))
					continue;

				var overrides = new List<MiniYamlNode>();
				ApplySafeActorOverrides(sec, baseInfo, overrides);
				if (overrides.Count > 0)
					MergeActorRuleNode(ruleNodes, key, overrides);
			}

			return BuildMapFluentBytes(briefing);
		}

		static void MergeActorRuleNode(List<MiniYamlNode> ruleNodes, string actorKey, List<MiniYamlNode> childNodes)
		{
			if (childNodes.Count == 0)
				return;

			for (var i = 0; i < ruleNodes.Count; i++)
			{
				if (ruleNodes[i].Key.Equals(actorKey, StringComparison.OrdinalIgnoreCase))
				{
					var existing = ruleNodes[i];
					ruleNodes[i] = existing.WithValue(existing.Value.WithNodes(existing.Value.Nodes.AddRange(childNodes)));
					return;
				}
			}

			ruleNodes.Add(new MiniYamlNode(actorKey, new MiniYaml("", childNodes)));
		}

		static byte[] BuildMapFluentBytes(string briefing)
		{
			var sb = new StringBuilder();
			sb.AppendLine("mission-briefing =");
			var lines = (briefing ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
			foreach (var rawLine in lines)
			{
				if (string.IsNullOrWhiteSpace(rawLine))
				{
					sb.AppendLine("    ");
					continue;
				}

				sb.Append("    ");
				foreach (var ch in rawLine)
				{
					if (ch == '{')
						sb.Append("{ \"{\" }");
					else if (ch == '}')
						sb.Append("{ \"}\" }");
					else
						sb.Append(ch);
				}

				sb.AppendLine();
			}

			return Encoding.UTF8.GetBytes(sb.ToString());
		}

		static byte[] SerializeStrippedCampaignIni(IniFile file)
		{
			var sb = new StringBuilder(32768);
			foreach (var sec in file.Sections)
			{
				if (sec.Name.Equals("IsoMapPack5", StringComparison.OrdinalIgnoreCase)
					|| sec.Name.Equals("OverlayPack", StringComparison.OrdinalIgnoreCase)
					|| sec.Name.Equals("OverlayDataPack", StringComparison.OrdinalIgnoreCase)
					|| sec.Name.Equals("PreviewPack", StringComparison.OrdinalIgnoreCase)
					|| sec.Name.Equals("Preview", StringComparison.OrdinalIgnoreCase)
					|| sec.Name.Equals("Digest", StringComparison.OrdinalIgnoreCase))
					continue;

				sb.Append('[').Append(sec.Name).AppendLine("]");
				foreach (var kv in sec)
					sb.Append(kv.Key).Append('=').AppendLine(kv.Value);
				sb.AppendLine();
			}

			return Encoding.UTF8.GetBytes(sb.ToString());
		}

		static byte[] SerializeCampaignBindings(List<CampaignActorBinding> bindings)
		{
			if (bindings == null || bindings.Count == 0)
				return Encoding.UTF8.GetBytes("# empty\n");

			var nodes = new List<MiniYamlNode>(bindings.Count);
			foreach (var b in bindings)
			{
				var child = new List<MiniYamlNode>();
				if (!string.IsNullOrEmpty(b.TagId))
					child.Add(new("Tag", b.TagId));
				if (!string.IsNullOrEmpty(b.InitialMission) && !b.InitialMission.Equals("Guard", StringComparison.OrdinalIgnoreCase))
					child.Add(new("Mission", b.InitialMission));
				if (b.Veterancy > 0)
					child.Add(new("Veterancy", b.Veterancy.ToString(CultureInfo.InvariantCulture)));
				if (b.Group >= 0)
					child.Add(new("Group", b.Group.ToString(CultureInfo.InvariantCulture)));
				if (!b.Sellable)
					child.Add(new("Sellable", "false"));
				if (b.Rebuild)
					child.Add(new("Rebuild", "true"));
				if (!b.Powered)
					child.Add(new("Powered", "false"));

				if (child.Count > 0)
					nodes.Add(new MiniYamlNode(b.ActorKey, new MiniYaml("", child)));
			}

			return Encoding.UTF8.GetBytes(nodes.WriteToString());
		}

		static void ReadLighting(List<MiniYamlNode> ruleNodes, IniFile file, Action<string> log)
		{
			var lightingTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				{ "Red", "RedTint" },
				{ "Green", "GreenTint" },
				{ "Blue", "BlueTint" },
				{ "Ambient", "Intensity" },
				{ "Level", "HeightStep" },
				{ "Ground", null },
				{ "IonAmbient", null },
				{ "IonRed", null },
				{ "IonGreen", null },
				{ "IonBlue", null },
				{ "IonGround", null },
				{ "IonLevel", null },
				{ "DominatorAmbient", null },
				{ "DominatorRed", null },
				{ "DominatorGreen", null },
				{ "DominatorBlue", null },
				{ "DominatorGround", null },
				{ "DominatorLevel", null },
				{ "DominatorAmbientChangeRate", null }
			};

			var lightingSection = file.GetSection("Lighting", true);
			if (lightingSection == null || !lightingSection.Any())
				return;

			var parsed = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			var lightingNodes = new List<MiniYamlNode>();

			foreach (var kv in lightingSection)
			{
				if (lightingTypes.ContainsKey(kv.Key))
				{
					if (float.TryParse(kv.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
						parsed[kv.Key] = value;
				}
				else
				{
					log?.Invoke($"Ignoring unknown lighting type: `{kv.Key}`");
				}
			}

			// Merge Ground into Ambient
			if (parsed.TryGetValue("Ground", out var ground))
			{
				if (!parsed.ContainsKey("Ambient"))
					parsed["Ambient"] = 1f;
				parsed["Ambient"] -= ground;
			}

			foreach (var node in lightingTypes)
			{
				if (node.Value != null && parsed.TryGetValue(node.Key, out var val) &&
					((node.Key == "Level" && val != 0) || (node.Key != "Level" && val != 1.0f)))
					lightingNodes.Add(new MiniYamlNode(node.Value, FieldSaver.FormatValue(val)));
			}

			if (lightingNodes.Count > 0)
				AddBaseWorldRuleNode(ruleNodes, new MiniYamlNode("TerrainLighting", new MiniYaml("", lightingNodes)));
		}

		static void ReadSmudges(
			List<MiniYamlNode> ruleNodes,
			CellLayer<TerrainTile> tiles,
			MapGridType gridType,
			IniFile file,
			int2 fullSize,
			Action<string> log)
		{
			var smudgeSection = file.GetSection("Smudge", true);
			if (smudgeSection == null || !smudgeSection.Any())
				return;

			var smudges = new Dictionary<CPos, string>();
			foreach (var kv in smudgeSection)
			{
				var entries = kv.Value.Split(',');
				if (entries.Length < 4)
				{
					log?.Invoke($"Ignoring malformed Smudge entry `{kv.Key}`: `{kv.Value}`");
					continue;
				}

				var typeName = entries[0].Trim().ToLowerInvariant();
				if (!int.TryParse(entries[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rx)
					|| !int.TryParse(entries[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ry)
					|| !int.TryParse(entries[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var data))
				{
					log?.Invoke($"Ignoring malformed Smudge entry `{kv.Key}`: `{kv.Value}`");
					continue;
				}

				// Retail SmudgeClass::Read_INI only spawns smudges whose Data field is 0 (origin cell).
				if (data != 0)
					continue;

				if (!RA2SmudgeLayerInfo.IsKnownSmudgeType(typeName))
				{
					log?.Invoke($"Ignoring unknown smudge type `{typeName}`");
					continue;
				}

				var cell = ToMPos(rx, ry, fullSize.X).ToCPos(gridType);
				if (!tiles.Contains(cell))
				{
					log?.Invoke($"Ignoring out-of-bounds smudge `{typeName}` at {cell}");
					continue;
				}

				smudges[cell] = typeName;
			}

			if (smudges.Count == 0)
				return;

			var initialSmudgeNodes = new List<MiniYamlNode>(smudges.Count);
			foreach (var kv in smudges)
				initialSmudgeNodes.Add(new MiniYamlNode(FieldSaver.FormatValue(kv.Key), kv.Value));

			AddBaseWorldRuleNode(ruleNodes, new MiniYamlNode("RA2SmudgeLayer", new MiniYaml("",
			[
				new("InitialSmudges", new MiniYaml("", initialSmudgeNodes))
			])));
		}

		static void AddBaseWorldRuleNode(List<MiniYamlNode> ruleNodes, MiniYamlNode traitNode)
		{
			for (var i = 0; i < ruleNodes.Count; i++)
			{
				if (ruleNodes[i].Key == "^BaseWorld")
				{
					var existing = ruleNodes[i];
					ruleNodes[i] = existing.WithValue(existing.Value.WithNodes(existing.Value.Nodes.Add(traitNode)));
					return;
				}
			}

			ruleNodes.Add(new MiniYamlNode("^BaseWorld", new MiniYaml("", [traitNode])));
		}

		static void ReadLamps(List<MiniYamlNode> ruleNodes, IniFile file)
		{
			var lightingTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				{ "LightIntensity", "Intensity" },
				{ "LightRedTint", "RedTint" },
				{ "LightGreenTint", "GreenTint" },
				{ "LightBlueTint", "BlueTint" },
			};

			foreach (var lamp in LampActors)
			{
				var lightingSection = file.GetSection(lamp, true);
				if (lightingSection == null || !lightingSection.Any())
					continue;

				var lightingNodes = new List<MiniYamlNode>();

				foreach (var kv in lightingSection)
				{
					if (kv.Key.Equals("LightVisibility", StringComparison.OrdinalIgnoreCase))
					{
						if (int.TryParse(kv.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var visibility))
							lightingNodes.Add(new MiniYamlNode("Range", FieldSaver.FormatValue(new WDist(visibility * 4))));
					}
					else if (lightingTypes.TryGetValue(kv.Key, out var lightingType))
					{
						if (float.TryParse(kv.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
							lightingNodes.Add(new MiniYamlNode(lightingType, FieldSaver.FormatValue(value)));
					}
				}

				if (lightingNodes.Count > 0)
				{
					ruleNodes.Add(new MiniYamlNode(lamp, new MiniYaml("",
					[
						new("TerrainLightSource", new MiniYaml("", lightingNodes))
					])));
				}
			}
		}
	}
}

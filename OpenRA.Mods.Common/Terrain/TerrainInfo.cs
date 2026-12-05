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

using System.Collections.Frozen;
using System.Collections.Immutable;
using OpenRA.Mods.Common.MapGenerator;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Terrain
{
	public interface ITemplatedTerrainInfo : ITerrainInfo
	{
		ImmutableArray<string> EditorTemplateOrder { get; }
		FrozenDictionary<ushort, TerrainTemplateInfo> Templates { get; }
		ImmutableArray<TerrainTemplateInfo> TemplatesInDefinitionOrder { get; }
		FrozenDictionary<string, ImmutableArray<MultiBrushInfo>> MultiBrushCollections { get; }
	}

	public interface ITerrainInfoNotifyMapCreated : ITerrainInfo
	{
		void MapCreated(Map map);
	}

	public class TerrainTemplateInfo
	{
		public readonly ushort Id;
		public readonly int2 Size;
		public readonly bool PickAny;
		public readonly bool Morphable;
		public readonly ImmutableArray<string> Categories;

		readonly TerrainTileInfo[] tileInfo;

		public TerrainTemplateInfo(ITerrainInfo terrainInfo, MiniYaml my)
		{
			FieldLoader.Load(this, my);

			var nodes = my.NodeWithKey("Tiles").Value.Nodes;

			if (!PickAny)
			{
				tileInfo = new TerrainTileInfo[Size.X * Size.Y];
				foreach (var node in nodes)
				{
					if (!int.TryParse(node.Key, out var key))
						throw new YamlException(
							$"Tileset `{terrainInfo.Id}` template `{Id}` defines a frame `{node.Key}` that is not a valid integer.");

					if (key < 0 || key >= tileInfo.Length)
						throw new YamlException(
							$"Tileset `{terrainInfo.Id}` template `{Id}` references frame {key}, " +
							$"but only [0..{tileInfo.Length - 1}] are valid for a {Size.X}x{Size.Y} Size template.");

					tileInfo[key] = LoadTileInfo(terrainInfo, node.Value);
				}
			}
			else
			{
				tileInfo = new TerrainTileInfo[nodes.Length];

				var i = 0;
				foreach (var node in nodes)
				{
					if (!int.TryParse(node.Key, out var key))
						throw new YamlException($"Tileset `{terrainInfo.Id}` template `{Id}` defines a frame `{node.Key}` that is not a valid integer.");

					if (key != i++)
						throw new YamlException($"Tileset `{terrainInfo.Id}` template `{Id}` is missing a definition for frame {i - 1}.");

					tileInfo[key] = LoadTileInfo(terrainInfo, node.Value);
				}
			}
		}

		protected virtual TerrainTileInfo LoadTileInfo(ITerrainInfo terrainInfo, MiniYaml my)
		{
			var terrainType = terrainInfo.GetTerrainIndex(my.Value);
			var overrideColor = terrainInfo.TerrainTypes[terrainType].Color;
			byte height = 0;
			byte rampType = 0;
			var minColor = overrideColor;
			var maxColor = overrideColor;
			var riser = TerrainTileInfo.DefaultRiser;

			foreach (var node in my.Nodes)
			{
				switch (node.Key)
				{
					case nameof(TerrainTileInfo.Height):
						height = FieldLoader.GetValue<byte>(node.Key, node.Value.Value);
						break;
					case nameof(TerrainTileInfo.RampType):
						rampType = FieldLoader.GetValue<byte>(node.Key, node.Value.Value);
						break;
					case nameof(TerrainTileInfo.MinColor):
					{
						var c = FieldLoader.GetValue<Color>(node.Key, node.Value.Value);
						if (c != default)
							minColor = c;
						break;
					}

					case nameof(TerrainTileInfo.MaxColor):
					{
						var c = FieldLoader.GetValue<Color>(node.Key, node.Value.Value);
						if (c != default)
							maxColor = c;
						break;
					}

					case nameof(TerrainTileInfo.Riser):
						riser = new Riser(node.Value);
						break;
					default:
					{
						// Fallback to FieldLoader for custom/unexpected fields so validation errors remain identical.
						var fallback = new TerrainTileInfo();
						FieldLoader.Load(fallback, my);
						return new TerrainTileInfo(
							terrainType,
							fallback.Height,
							fallback.RampType,
							fallback.MinColor == default ? overrideColor : fallback.MinColor,
							fallback.MaxColor == default ? overrideColor : fallback.MaxColor,
							fallback.Riser);
					}
				}
			}

			return new TerrainTileInfo(terrainType, height, rampType, minColor, maxColor, riser);
		}

		public TerrainTileInfo this[int index] => tileInfo[index];

		public bool Contains(int index)
		{
			return index >= 0 && index < tileInfo.Length;
		}

		public int TilesCount => tileInfo.Length;
	}
}

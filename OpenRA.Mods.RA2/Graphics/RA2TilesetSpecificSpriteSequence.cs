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
using System.Collections.Immutable;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;

namespace OpenRA.Mods.RA2.Graphics
{
	public sealed class RA2TilesetSpecificSpriteSequenceLoader : TilesetSpecificSpriteSequenceLoader
	{
		public override TilesetSpecificSpriteSequence CreateSequence(
			ModData modData, string tileSet, SpriteCache cache, string image, string sequence, MiniYaml data, MiniYaml defaults)
		{
			return new RA2TilesetSpecificSpriteSequence(cache, this, image, sequence, data, defaults);
		}
	}

	[Desc("Tileset-specific sprite sequence loader with fallback from Yuri's Revenge theaters (DESERT, LUNAR, URBANN) to compatible base RA2 theater sprites.")]
	public sealed class RA2TilesetSpecificSpriteSequence : TilesetSpecificSpriteSequence
	{
		static readonly string[] UrbanNFallbacks = ["URBAN", "TEMPERATE"];
		static readonly string[] DesertFallbacks = ["TEMPERATE", "URBAN"];
		static readonly string[] LunarFallbacks = ["TEMPERATE", "SNOW"];

		public RA2TilesetSpecificSpriteSequence(SpriteCache cache, ISpriteSequenceLoader loader, string image, string sequence, MiniYaml data, MiniYaml defaults)
			: base(cache, loader, image, sequence, data, defaults) { }

		static string[] GetFallbackTilesets(string tileset)
		{
			if (tileset.Equals("URBANN", StringComparison.OrdinalIgnoreCase))
				return UrbanNFallbacks;
			if (tileset.Equals("DESERT", StringComparison.OrdinalIgnoreCase))
				return DesertFallbacks;
			if (tileset.Equals("LUNAR", StringComparison.OrdinalIgnoreCase))
				return LunarFallbacks;

			return [];
		}

		static string ResolveEffectiveTileset(string tileset, MiniYaml data, MiniYaml defaults)
		{
			if (string.IsNullOrEmpty(tileset))
				return tileset;

			// Match TilesetSpecificSpriteSequence.ParseFilenames precedence: TilesetFilenamesPattern before TilesetFilenames
			var node = data.NodeWithKeyOrDefault("TilesetFilenamesPattern")
				?? defaults.NodeWithKeyOrDefault("TilesetFilenamesPattern")
				?? data.NodeWithKeyOrDefault("TilesetFilenames")
				?? defaults.NodeWithKeyOrDefault("TilesetFilenames");

			if (node == null)
				return tileset;

			if (node.Value.NodeWithKeyOrDefault(tileset) != null)
				return tileset;

			foreach (var candidate in GetFallbackTilesets(tileset))
			{
				if (node.Value.NodeWithKeyOrDefault(candidate) != null)
					return candidate;
			}

			return tileset;
		}

		protected override System.Collections.Generic.IEnumerable<ReservationInfo> ParseFilenames(
			ModData modData, string tileset, ImmutableArray<int> frames, MiniYaml data, MiniYaml defaults)
		{
			return base.ParseFilenames(modData, ResolveEffectiveTileset(tileset, data, defaults), frames, data, defaults);
		}

		protected override System.Collections.Generic.IEnumerable<ReservationInfo> ParseCombineFilenames(
			ModData modData, string tileset, ImmutableArray<int> frames, MiniYaml data)
		{
			if (string.IsNullOrEmpty(tileset))
				return base.ParseCombineFilenames(modData, tileset, frames, data);

			var effectiveTileset = tileset;
			var node = data.NodeWithKeyOrDefault("TilesetFilenames");
			if (node != null && node.Value.NodeWithKeyOrDefault(tileset) == null)
			{
				foreach (var candidate in GetFallbackTilesets(tileset))
				{
					if (node.Value.NodeWithKeyOrDefault(candidate) != null)
					{
						effectiveTileset = candidate;
						break;
					}
				}
			}

			return base.ParseCombineFilenames(modData, effectiveTileset, frames, data);
		}
	}
}

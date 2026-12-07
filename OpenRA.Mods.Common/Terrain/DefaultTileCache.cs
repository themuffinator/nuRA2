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
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Support;

namespace OpenRA.Mods.Common.Terrain
{
	public record TheaterTemplate(Sprite[] Sprites, int Stride, int Variants);

	public sealed class DefaultTileCache : IDisposable
	{
		readonly DefaultTerrain terrainInfo;
		readonly Action<uint, string> onMissingImage;
		readonly Cache<SheetType, SheetBuilder> sheetBuilders;
		readonly Dictionary<ushort, TheaterTemplate> templates = [];
		readonly HashSet<ushort> missingTemplates = [];
		readonly MersenneTwister random;

		public Sprite MissingTile { get; }

		public DefaultTileCache(DefaultTerrain terrainInfo, Action<uint, string> onMissingImage = null, HashSet<ushort> preloadTemplates = null)
		{
			this.terrainInfo = terrainInfo;
			this.onMissingImage = onMissingImage;
			sheetBuilders = new Cache<SheetType, SheetBuilder>(t => new SheetBuilder(t, terrainInfo.SheetSize));

			random = new MersenneTwister();

			var templatesToLoad = new List<KeyValuePair<ushort, TerrainTemplateInfo>>();
			if (preloadTemplates == null)
				templatesToLoad.AddRange(terrainInfo.Templates);
			else
			{
				foreach (var id in preloadTemplates)
				{
					if (terrainInfo.Templates.TryGetValue(id, out var info))
						templatesToLoad.Add(new KeyValuePair<ushort, TerrainTemplateInfo>(id, info));
				}
			}

			// Phase 1: Collect unique image files and read raw bytes sequentially (MIX archives share an underlying FileStream).
			var uniqueFilenames = new List<string>();
			var filenameIndex = new Dictionary<string, int>();
			foreach (var t in templatesToLoad)
			{
				var templateInfo = (DefaultTerrainTemplateInfo)t.Value;
				foreach (var img in templateInfo.Images)
				{
					if (filenameIndex.TryAdd(img, uniqueFilenames.Count))
						uniqueFilenames.Add(img);
				}

				if (terrainInfo.EnableDepth && templateInfo.DepthImages != null && templateInfo.DepthImages.Length == templateInfo.Images.Length)
				{
					foreach (var dimg in templateInfo.DepthImages)
					{
						if (filenameIndex.TryAdd(dimg, uniqueFilenames.Count))
							uniqueFilenames.Add(dimg);
					}
				}
			}

			var fileSystem = Game.ModData.DefaultFileSystem;
			var spriteLoaders = Game.ModData.SpriteLoaders;
			var fileCount = uniqueFilenames.Count;
			var rawFiles = new byte[fileCount][];
			for (var f = 0; f < fileCount; f++)
			{
				var filename = uniqueFilenames[f];
				if (fileSystem.TryOpen(filename, out var stream))
				{
					using (stream)
						rawFiles[f] = stream.ReadAllBytes();
				}
			}

			// Phase 2: Decode terrain sprite frames in parallel across CPU cores.
			var decodedFiles = new ISpriteFrame[fileCount][];
			if (fileCount > 1)
			{
				Parallel.For(0, fileCount, f =>
				{
					var bytes = rawFiles[f];
					if (bytes == null)
						return;

					using var ms = new MemoryStream(bytes, writable: false);
					decodedFiles[f] = FrameLoader.GetFrames(ms, spriteLoaders, uniqueFilenames[f], out _);
					rawFiles[f] = null;
				});
			}
			else if (fileCount == 1 && rawFiles[0] != null)
			{
				using var ms = new MemoryStream(rawFiles[0], writable: false);
				decodedFiles[0] = FrameLoader.GetFrames(ms, spriteLoaders, uniqueFilenames[0], out _);
				rawFiles[0] = null;
			}

			// Phase 3: Pack decoded frames into sheets.
			foreach (var t in templatesToLoad)
				LoadTemplateFromDecoded(t.Key, (DefaultTerrainTemplateInfo)t.Value, filenameIndex, decodedFiles);

			// 1x1px transparent tile
			var missingDataLength = 1;
			var missingFrameType = SpriteFrameType.Indexed8;
			var missingSheetType = SheetType.Indexed;

			// Avoid creating an indexed sheet if all tiles are BGRA
			var missing = sheetBuilders.FirstOrDefault();
			if (missing.Value != null && missing.Key == SheetType.BGRA)
			{
				missingDataLength = 4;
				missingFrameType = SpriteFrameType.Bgra32;
				missingSheetType = SheetType.BGRA;
			}

			MissingTile = sheetBuilders[missingSheetType].Add(new byte[missingDataLength], missingFrameType, new Size(1, 1));
			foreach (var sb in sheetBuilders.Values)
				sb.Current?.ReleaseBuffer();
		}

		void LoadTemplateFromDecoded(
			ushort key,
			DefaultTerrainTemplateInfo templateInfo,
			Dictionary<string, int> filenameIndex,
			ISpriteFrame[][] decodedFiles)
		{
			var variants = new List<Sprite[]>(templateInfo.Images.Length);
			for (var ii = 0; ii < templateInfo.Images.Length; ii++)
			{
				var img = templateInfo.Images[ii];
				var allFrames = decodedFiles[filenameIndex[img]];
				if (allFrames == null)
				{
					if (onMissingImage != null)
					{
						onMissingImage(key, img);
						continue;
					}

					throw new FileNotFoundException($"File not found: {img}", img);
				}

				ISpriteFrame[] depthFrames = null;
				if (terrainInfo.EnableDepth && templateInfo.DepthImages != null && templateInfo.DepthImages.Length == templateInfo.Images.Length)
				{
					var dimg = templateInfo.DepthImages[ii];
					depthFrames = decodedFiles[filenameIndex[dimg]];
					if (depthFrames == null)
					{
						if (onMissingImage != null)
						{
							onMissingImage(key, dimg);
							continue;
						}

						throw new FileNotFoundException($"File not found: {dimg}", dimg);
					}
				}

				AddTemplateVariant(key, templateInfo, img, allFrames, depthFrames, variants);
			}

			FinalizeTemplate(templateInfo, variants);
		}

		bool TryLoadTemplateOnDemand(ushort templateId, out TheaterTemplate template)
		{
			if (missingTemplates.Contains(templateId) || !terrainInfo.Templates.TryGetValue(templateId, out var rawTemplate))
			{
				template = null;
				return false;
			}

			var templateInfo = (DefaultTerrainTemplateInfo)rawTemplate;
			var frameCache = new FrameCache(Game.ModData.DefaultFileSystem, Game.ModData.SpriteLoaders);
			var variants = new List<Sprite[]>(templateInfo.Images.Length);

			for (var ii = 0; ii < templateInfo.Images.Length; ii++)
			{
				var img = templateInfo.Images[ii];
				ISpriteFrame[] allFrames;
				ISpriteFrame[] depthFrames = null;

				try
				{
					allFrames = frameCache[img];
				}
				catch (FileNotFoundException)
				{
					if (onMissingImage != null)
					{
						onMissingImage(templateId, img);
						continue;
					}

					missingTemplates.Add(templateId);
					template = null;
					return false;
				}

				if (terrainInfo.EnableDepth && templateInfo.DepthImages != null && templateInfo.DepthImages.Length == templateInfo.Images.Length)
				{
					var dimg = templateInfo.DepthImages[ii];
					try
					{
						depthFrames = frameCache[dimg];
					}
					catch (FileNotFoundException)
					{
						if (onMissingImage != null)
						{
							onMissingImage(templateId, dimg);
							continue;
						}

						missingTemplates.Add(templateId);
						template = null;
						return false;
					}
				}

				AddTemplateVariant(templateId, templateInfo, img, allFrames, depthFrames, variants);
			}

			FinalizeTemplate(templateInfo, variants);
			foreach (var sb in sheetBuilders.Values)
				sb.Current?.ReleaseBuffer();

			return templates.TryGetValue(templateId, out template);
		}

		void AddTemplateVariant(
			ushort key,
			DefaultTerrainTemplateInfo templateInfo,
			string imageName,
			ISpriteFrame[] allFrames,
			ISpriteFrame[] depthFrames,
			List<Sprite[]> variants)
		{
			var frameCount = terrainInfo.EnableDepth && depthFrames == null ? allFrames.Length / 2 : allFrames.Length;
			var indices = templateInfo.Frames != null ? templateInfo.Frames : Exts.MakeArray(templateInfo.TilesCount, j => j).ToImmutableArray();

			var start = int.MaxValue;
			var end = int.MinValue;
			for (var k = 0; k < indices.Length; k++)
			{
				var idx = indices[k];
				if (idx < start)
					start = idx;
				if (idx > end)
					end = idx;
			}

			if (indices.Length > 0 && (start < 0 || end >= frameCount))
				throw new YamlException($"Template `{key}` uses frames [{start}..{end}] of {imageName}, but only [0..{frameCount - 1}] actually exist");

			var sprites = new Sprite[indices.Length];
			for (var k = 0; k < indices.Length; k++)
			{
				var j = indices[k];
				var f = allFrames[j];
				var tile = templateInfo.Contains(j) ? (DefaultTerrainTileInfo)templateInfo[j] : null;

				// The internal z axis is inverted from expectation (negative is closer)
				var zOffset = tile != null ? -tile.ZOffset : 0;
				var zRamp = tile != null ? tile.ZRamp : 1f;
				var offset = new Vector3(f.Offset, zOffset);
				var type = SheetBuilder.FrameTypeToSheetType(f.Type);

				var s = sheetBuilders[type].Allocate(f.Size, zRamp, offset);
				OpenRA.Graphics.Util.FastCopyIntoChannel(s, f.Data, f.Type);

				if (terrainInfo.EnableDepth)
				{
					var depthFrame = depthFrames != null ? depthFrames[j] : allFrames[j + frameCount];
					var depthType = SheetBuilder.FrameTypeToSheetType(depthFrame.Type);
					var ss = sheetBuilders[depthType].Allocate(depthFrame.Size, zRamp, offset);
					OpenRA.Graphics.Util.FastCopyIntoChannel(ss, depthFrame.Data, depthFrame.Type);
					s = new SpriteWithSecondaryData(s, ss.Sheet, ss.Bounds, ss.Channel);
				}

				sprites[k] = s;
			}

			variants.Add(sprites);
		}

		void FinalizeTemplate(DefaultTerrainTemplateInfo templateInfo, List<Sprite[]> variants)
		{
			if (variants.Count == 0)
			{
				missingTemplates.Add(templateInfo.Id);
				return;
			}

			var stride = variants[0].Length;
			var total = 0;
			for (var v = 0; v < variants.Count; v++)
				total += variants[v].Length;

			var allSprites = new Sprite[total];
			var writeIdx = 0;
			for (var v = 0; v < variants.Count; v++)
			{
				var arr = variants[v];
				for (var j = 0; j < arr.Length; j++)
				{
					var s = arr[j];

					// Ignore the offsets baked into R8 sprites
					allSprites[writeIdx++] = terrainInfo.IgnoreTileSpriteOffsets
						? new Sprite(s.Sheet, s.Bounds, s.ZRamp, new Vector3(Vector2.Zero, s.Offset.Z), s.Channel, s.BlendMode)
						: s;
				}
			}

			templates[templateInfo.Id] = new TheaterTemplate(allSprites, stride, variants.Count);
		}

		public bool HasTileSprite(TerrainTile r, int? variant = null)
		{
			return TileSprite(r, variant) != MissingTile;
		}

		public Sprite TileSprite(TerrainTile r, int? variant = null)
		{
			if (!templates.TryGetValue(r.Type, out var template) && !TryLoadTemplateOnDemand(r.Type, out template))
				return MissingTile;

			if (r.Index >= template.Stride)
				return MissingTile;

			var start = template.Variants > 1 ? variant ?? random.Next(template.Variants) : 0;
			return template.Sprites[start * template.Stride + r.Index];
		}

		public Sprite TileSpriteDeterministic(TerrainTile r, int hash)
		{
			if (!templates.TryGetValue(r.Type, out var template) && !TryLoadTemplateOnDemand(r.Type, out template))
				return MissingTile;

			if (r.Index >= template.Stride)
				return MissingTile;

			var start = template.Variants > 1 ? (int)((uint)hash % (uint)template.Variants) : 0;
			return template.Sprites[start * template.Stride + r.Index];
		}

		public SheetBuilder GetSheetBuilder(SheetType sheetType)
		{
			return sheetBuilders[sheetType];
		}

		public void Dispose()
		{
			foreach (var sb in sheetBuilders.Values)
				sb.Dispose();
		}
	}
}

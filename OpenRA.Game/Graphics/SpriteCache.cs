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
using System.Threading.Tasks;
using OpenRA.FileSystem;

namespace OpenRA.Graphics
{
	public delegate ISpriteFrame AdjustFrame(ISpriteFrame input, int index, int total);

	public sealed class SpriteCache : IDisposable
	{
		public readonly Dictionary<SheetType, SheetBuilder> SheetBuilders;
		readonly ISpriteLoader[] loaders;
		readonly IReadOnlyFileSystem fileSystem;

		readonly Dictionary<
			int,
			(ImmutableArray<int> Frames, MiniYamlNode.SourceLocation Location, AdjustFrame AdjustFrame, bool Premultiplied)> spriteReservations = [];
		readonly Dictionary<string, List<int>> reservationsByFilename = [];

		readonly Dictionary<int, Sprite[]> resolvedSprites = [];

		readonly Dictionary<int, (string Filename, MiniYamlNode.SourceLocation Location)> missingFiles = [];

		int nextReservationToken = 1;

		public SpriteCache(
			IReadOnlyFileSystem fileSystem, ISpriteLoader[] loaders, int bgraSheetSize, int indexedSheetSize, int bgraSheetMargin = 1, int indexedSheetMargin = 1)
		{
			SheetBuilders = new Dictionary<SheetType, SheetBuilder>
			{
				{ SheetType.Indexed, new SheetBuilder(SheetType.Indexed, indexedSheetSize, indexedSheetMargin) },
				{ SheetType.BGRA, new SheetBuilder(SheetType.BGRA, bgraSheetSize, bgraSheetMargin) }
			};

			this.fileSystem = fileSystem;
			this.loaders = loaders;
		}

		public int ReserveSprites(string filename, ImmutableArray<int> frames, MiniYamlNode.SourceLocation location,
			AdjustFrame adjustFrame = null, bool premultiplied = false)
		{
			var token = nextReservationToken++;
			spriteReservations[token] = (frames, location, adjustFrame, premultiplied);
			reservationsByFilename.GetOrAdd(filename, _ => []).Add(token);
			return token;
		}

		static ISpriteFrame[] ParseFrames(Stream stream, string filename, ISpriteLoader[] loaders)
		{
			var startPos = stream.CanSeek ? stream.Position : 0;

			// Try loaders matching the file extension hint first to avoid redundant magic checks on common assets.
			var ext = Path.GetExtension(filename);
			var preferredIndex = -1;
			if (!string.IsNullOrEmpty(ext))
			{
				for (var i = 0; i < loaders.Length; i++)
				{
					var typeName = loaders[i].GetType().Name;
					if ((ext.Equals(".shp", StringComparison.OrdinalIgnoreCase) && typeName.StartsWith("Shp", StringComparison.Ordinal)) ||
						(ext.Equals(".png", StringComparison.OrdinalIgnoreCase) && typeName.StartsWith("Png", StringComparison.Ordinal)) ||
						((ext.Equals(".tem", StringComparison.OrdinalIgnoreCase) || ext.Equals(".sno", StringComparison.OrdinalIgnoreCase) ||
							ext.Equals(".urb", StringComparison.OrdinalIgnoreCase) || ext.Equals(".des", StringComparison.OrdinalIgnoreCase) ||
							ext.Equals(".lun", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ubn", StringComparison.OrdinalIgnoreCase)) &&
							typeName.StartsWith("Tmp", StringComparison.Ordinal)))
					{
						preferredIndex = i;
						break;
					}
				}
			}

			if (preferredIndex >= 0)
			{
				if (stream.CanSeek)
					stream.Position = startPos;
				if (loaders[preferredIndex].TryParseSprite(stream, filename, out var frames, out _))
					return frames;
			}

			for (var i = 0; i < loaders.Length; i++)
			{
				if (i == preferredIndex)
					continue;

				if (stream.CanSeek)
					stream.Position = startPos;

				if (loaders[i].TryParseSprite(stream, filename, out var frames, out _))
					return frames;
			}

			return null;
		}

		static ISpriteFrame[] GetFrames(IReadOnlyFileSystem fileSystem, string filename, ISpriteLoader[] loaders)
		{
			if (!fileSystem.TryOpen(filename, out var stream))
				return null;

			using (stream)
				return ParseFrames(stream, filename, loaders);
		}

		public ISpriteFrame[] LoadFramesUncached(string filename)
		{
			return GetFrames(fileSystem, filename, loaders);
		}

		struct UniqueFrameEntry
		{
			public ISpriteFrame Frame;
			public bool Premultiplied;
			public Sprite[] FirstTarget;
			public int FirstFrameIndex;
			public List<(Sprite[] Target, int FrameIndex)> ExtraConsumers;
		}

		public void LoadReservations(ModData modData)
		{
			var fileCount = reservationsByFilename.Count;
			var filenames = new string[fileCount];
			var tokenLists = new List<int>[fileCount];
			var rawFiles = new byte[fileCount][];

			// Phase 1: Read raw file bytes sequentially from fileSystem (MIX archives share an underlying FileStream).
			var fileIdx = 0;
			foreach (var (filename, tokens) in reservationsByFilename)
			{
				if ((fileIdx & 63) == 0)
					modData.LoadScreen?.Display();

				filenames[fileIdx] = filename;
				tokenLists[fileIdx] = tokens;
				if (fileSystem.TryOpen(filename, out var stream))
				{
					using (stream)
						rawFiles[fileIdx] = stream.ReadAllBytes();
				}

				fileIdx++;
			}

			// Phase 2: Decompress and decode sprite frames in parallel across CPU cores.
			var decodedFiles = new ISpriteFrame[fileCount][];
			if (fileCount > 1)
			{
				Parallel.For(0, fileCount, i =>
				{
					var bytes = rawFiles[i];
					if (bytes == null)
						return;

					using var ms = new MemoryStream(bytes, writable: false);
					decodedFiles[i] = ParseFrames(ms, filenames[i], loaders);
					rawFiles[i] = null;
				});
			}
			else if (fileCount == 1 && rawFiles[0] != null)
			{
				using var ms = new MemoryStream(rawFiles[0], writable: false);
				decodedFiles[0] = ParseFrames(ms, filenames[0], loaders);
				rawFiles[0] = null;
			}

			modData.LoadScreen?.Display();

			// Phase 3: Deduplicate sprite frames before sorting by height for sheet packing.
			var uniqueEntries = new List<UniqueFrameEntry>();
			var keyToEntryIndex = new Dictionary<(string Filename, int FrameIndex, bool Premultiplied), int>();

			for (var idx = 0; idx < fileCount; idx++)
			{
				var filename = filenames[idx];
				var loadedFrames = decodedFiles[idx];
				var tokens = tokenLists[idx];

				foreach (var token in tokens)
				{
					if (!spriteReservations.TryGetValue(token, out var rs))
						continue;

					if (loadedFrames != null)
					{
						var resolved = new Sprite[loadedFrames.Length];
						resolvedSprites[token] = resolved;
						if (rs.Frames != null)
						{
							List<int> invalidFrames = null;
							foreach (var frameIdx in rs.Frames)
							{
								if (frameIdx < 0 || frameIdx >= loadedFrames.Length)
								{
									invalidFrames ??= [];
									invalidFrames.Add(frameIdx);
								}
							}

							if (invalidFrames != null)
								throw new InvalidOperationException($"{rs.Location}: {filename} does not contain frames: " +
									string.Join(',', invalidFrames));
						}

						var total = rs.Frames != null ? rs.Frames.Length : loadedFrames.Length;
						for (var j = 0; j < total; j++)
						{
							var frameIndex = rs.Frames != null ? rs.Frames[j] : j;
							if (rs.AdjustFrame != null)
							{
								var adjusted = rs.AdjustFrame(loadedFrames[frameIndex], j, total);
								uniqueEntries.Add(new UniqueFrameEntry
								{
									Frame = adjusted,
									Premultiplied = rs.Premultiplied,
									FirstTarget = resolved,
									FirstFrameIndex = frameIndex
								});
								continue;
							}

							var key = (filename, frameIndex, rs.Premultiplied);
							if (!keyToEntryIndex.TryGetValue(key, out var entryIdx))
							{
								var frame = loadedFrames[frameIndex];
								entryIdx = uniqueEntries.Count;
								keyToEntryIndex.Add(key, entryIdx);
								uniqueEntries.Add(new UniqueFrameEntry
								{
									Frame = frame,
									Premultiplied = rs.Premultiplied,
									FirstTarget = resolved,
									FirstFrameIndex = frameIndex
								});
							}
							else
							{
								var entry = uniqueEntries[entryIdx];
								entry.ExtraConsumers ??= [];
								entry.ExtraConsumers.Add((resolved, frameIndex));
								uniqueEntries[entryIdx] = entry;
							}
						}
					}
					else
					{
						resolvedSprites[token] = null;
						missingFiles[token] = (filename, rs.Location);
					}
				}
			}

			spriteReservations.Clear();
			spriteReservations.TrimExcess();
			reservationsByFilename.Clear();
			reservationsByFilename.TrimExcess();

			// When the sheet builder is adding sprites, it reserves height for the tallest sprite seen along the row.
			// We can achieve better sheet packing by keeping sprites with similar heights together.
			uniqueEntries.Sort(static (a, b) => a.Frame.Size.Height.CompareTo(b.Frame.Size.Height));

			for (var i = 0; i < uniqueEntries.Count; i++)
			{
				var entry = uniqueEntries[i];
				var sheetBuilder = SheetBuilders[SheetBuilder.FrameTypeToSheetType(entry.Frame.Type)];
				var sprite = sheetBuilder.AddDeferred(entry.Frame, entry.Premultiplied);

				entry.FirstTarget[entry.FirstFrameIndex] = sprite;
				if (entry.ExtraConsumers != null)
				{
					var extra = entry.ExtraConsumers;
					for (var c = 0; c < extra.Count; c++)
					{
						var (target, frameIndex) = extra[c];
						target[frameIndex] = sprite;
					}
				}

				if ((i & 1023) == 0)
					modData.LoadScreen?.Display();
			}

			foreach (var sb in SheetBuilders.Values)
				sb.Current?.ReleaseBuffer();
		}

		public Sprite[] ResolveSprites(int token)
		{
			if (!resolvedSprites.Remove(token, out var resolved))
				throw new InvalidOperationException($"{nameof(token)} {token} has either already been resolved, or was never reserved via {nameof(ReserveSprites)}");

			if (missingFiles.TryGetValue(token, out var r))
				throw new FileNotFoundException($"{r.Location}: {r.Filename} not found", r.Filename);

			return resolved;
		}

		public IEnumerable<(string Filename, MiniYamlNode.SourceLocation Location)> MissingFiles => missingFiles.Values.ToHashSet();

		public void Dispose()
		{
			foreach (var sb in SheetBuilders.Values)
				sb.Dispose();
		}
	}
}

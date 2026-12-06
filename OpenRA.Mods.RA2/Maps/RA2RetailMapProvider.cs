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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using OpenRA.FileSystem;
using OpenRA.Mods.RA2.FileFormats;
using OpenRA.Mods.RA2.FileSystem;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Mods.RA2.Maps
{
	/// <summary>
	/// Supplies official retail Red Alert 2 and Yuri's Revenge skirmish maps directly
	/// from the player's legally owned .mix archives (multi.mix / multimd.mix) to <see cref="MapCache"/>.
	/// </summary>
	public sealed class RA2RetailMapProvider : IMapPackageProvider
	{
		[Desc("Retail MIX archive containing skirmish .map files (e.g., multi.mix or multimd.mix).")]
		public readonly string MapArchive = "multi.mix";

		[Desc("Westwood multiplayer map catalog file inside the mounted filesystem (e.g., missions.pkt or missionsmd.pkt).")]
		public readonly string PktFile = "missions.pkt";

		[Desc("Ordered list of Westwood .csf string table files to resolve localized map names.")]
		public readonly ImmutableArray<string> CsfFiles = ["ra2.csf"];

		[Desc("Map classification used to group retail maps in the Map Chooser.")]
		public readonly MapClassification Classification = MapClassification.System;

		public IEnumerable<(IReadOnlyPackage Package, MapClassification Classification)> LoadMapPackages(ModData modData)
		{
			if (modData == null || string.IsNullOrWhiteSpace(MapArchive) || string.IsNullOrWhiteSpace(PktFile))
				yield break;

			var mapArchivePackage = TryOpenMapArchive(modData, MapArchive);
			if (mapArchivePackage == null)
			{
				Log.Write("debug", $"RA2RetailMapProvider: `{MapArchive}` not found; skipping retail skirmish maps.");
				yield break;
			}

			if (!modData.DefaultFileSystem.TryOpen(PktFile, out var pktStream))
			{
				mapArchivePackage.Dispose();
				Log.Write("debug", $"RA2RetailMapProvider: `{PktFile}` not found; skipping retail skirmish maps.");
				yield break;
			}

			var csf = LoadCsfTables(modData);
			IReadOnlyList<PktMapEntry> catalog;
			try
			{
				// IniFile disposes pktStream.
				catalog = PktMapCatalog.Parse(pktStream, csf);
			}
			catch (Exception ex)
			{
				mapArchivePackage.Dispose();
				Log.Write("debug", $"RA2RetailMapProvider: failed to parse `{PktFile}`: {ex.Message}");
				yield break;
			}

			var entries = new Dictionary<string, (string ArchiveFilename, PktMapEntry Metadata)>(StringComparer.OrdinalIgnoreCase);
			var orderedKeys = new List<string>();
			foreach (var item in catalog)
			{
				if (!PktMapCatalog.IsSkirmishPlayable(item))
					continue;

				var archiveFilename = FindMapFilenameInArchive(mapArchivePackage, item.MapId);
				if (archiveFilename == null)
					continue;

				var key = archiveFilename.ToLowerInvariant();
				if (entries.TryAdd(key, (archiveFilename, item)))
					orderedKeys.Add(key);
			}

			if (orderedKeys.Count == 0)
			{
				mapArchivePackage.Dispose();
				Log.Write("debug", $"RA2RetailMapProvider: no playable skirmish maps resolved from `{MapArchive}` via `{PktFile}`.");
				yield break;
			}

			// Pre-warm shared IGlobalModData modules before MapCache runs Parallel.ForEach.
			_ = modData.GetOrCreate<MapGrid>();
			_ = modData.GetOrCreate<DefaultPlayer>();

			Log.Write("debug", $"RA2RetailMapProvider: mounted {orderedKeys.Count} retail skirmish maps from `{MapArchive}` ({PktFile}).");
			yield return (new RA2RetailMapCollectionPackage(modData, MapArchive, mapArchivePackage, orderedKeys, entries), Classification);
		}

		CsfFile LoadCsfTables(ModData modData)
		{
			var csf = new CsfFile();
			if (CsfFiles.IsDefaultOrEmpty)
				return csf;

			foreach (var csfName in CsfFiles)
			{
				if (string.IsNullOrWhiteSpace(csfName))
					continue;

				if (!modData.DefaultFileSystem.TryOpen(csfName, out var stream))
					continue;

				try
				{
					using (stream)
						csf.Load(stream, overwriteExisting: true);
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"RA2RetailMapProvider: failed to load `{csfName}`: {ex.Message}");
				}
			}

			return csf;
		}

		static IReadOnlyPackage TryOpenMapArchive(ModData modData, string archiveName)
		{
			try
			{
				if (modData.FileSystemLoader is RA2FileSystemLoader loader && loader.DiscoveredInstall != null)
				{
					var resolved = RetailInstallLocator.FindFileCaseInsensitive(loader.DiscoveredInstall.RootDirectory, archiveName);
					if (resolved != null)
					{
						var stream = File.OpenRead(resolved);
						if (modData.ModFiles.TryParsePackage(stream, resolved, out var parsed))
							return parsed;

						stream.Dispose();
					}
				}

				if (modData.ModFiles.TryOpen(archiveName, out var fsStream))
				{
					if (modData.ModFiles.TryParsePackage(fsStream, archiveName, out var parsed))
						return parsed;

					fsStream.Dispose();
				}
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2RetailMapProvider: error opening `{archiveName}`: {ex.Message}");
			}

			return null;
		}

		static string FindMapFilenameInArchive(IReadOnlyPackage archive, string mapId)
		{
			string[] candidates =
			[
				mapId + ".map",
				mapId + ".yrm",
				mapId + ".mpr",
				mapId.ToLowerInvariant() + ".map",
				mapId.ToLowerInvariant() + ".yrm",
				mapId.ToLowerInvariant() + ".mpr"
			];

			foreach (var candidate in candidates)
			{
				if (archive.Contains(candidate))
					return candidate;
			}

			return null;
		}
	}

	sealed class RA2RetailMapCollectionPackage : IReadOnlyPackage, IMapPreviewPngProvider
	{
		readonly ModData modData;
		readonly IReadOnlyPackage archive;
		readonly IReadOnlyList<string> orderedKeys;
		readonly Dictionary<string, (string ArchiveFilename, PktMapEntry Metadata)> entries;
		readonly ConcurrentDictionary<string, byte[]> previewPngCache = new(StringComparer.OrdinalIgnoreCase);

		public string Name { get; }
		public IEnumerable<string> Contents => orderedKeys;

		public RA2RetailMapCollectionPackage(
			ModData modData,
			string name,
			IReadOnlyPackage archive,
			IReadOnlyList<string> orderedKeys,
			Dictionary<string, (string ArchiveFilename, PktMapEntry Metadata)> entries)
		{
			this.modData = modData;
			Name = name;
			this.archive = archive;
			this.orderedKeys = orderedKeys;
			this.entries = entries;
		}

		public bool TryGetCachedPreviewPng(string filename, out byte[] pngBytes)
		{
			if (string.IsNullOrEmpty(filename))
			{
				pngBytes = null;
				return false;
			}

			return previewPngCache.TryGetValue(filename, out pngBytes);
		}

		internal void CachePreviewPng(string filename, byte[] pngBytes)
		{
			if (!string.IsNullOrEmpty(filename) && pngBytes != null && pngBytes.Length > 0)
				previewPngCache.TryAdd(filename, pngBytes);
		}

		public bool Contains(string filename)
		{
			return !string.IsNullOrEmpty(filename) && entries.ContainsKey(filename);
		}

		public Stream GetStream(string filename)
		{
			return null;
		}

		public IReadOnlyPackage OpenPackage(string filename, FS context)
		{
			if (string.IsNullOrEmpty(filename) || !entries.TryGetValue(filename, out var entry))
				return null;

			try
			{
				var rawStream = archive.GetStream(entry.ArchiveFilename);
				if (rawStream == null)
					return null;

				var options = new RA2MapConversionOptions(
					TitleOverride: entry.Metadata.DisplayTitle,
					Author: "Westwood Studios",
					Categories: PktMapCatalog.GetCategories(entry.Metadata),
					Visibility: MapVisibility.Lobby,
					RequireMultiplayerSpawns: true);

				var converted = RA2MapConverter.Convert(modData, rawStream, entry.ArchiveFilename, options);
				return new ConvertedRA2MapPackage(this, filename, converted);
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2RetailMapProvider: skipping `{entry.ArchiveFilename}` ({entry.Metadata.DisplayTitle}): {ex.Message}");
				return null;
			}
		}

		public void Dispose()
		{
			archive.Dispose();
		}
	}

	sealed class ConvertedRA2MapPackage : IReadOnlyPackage
	{
		static readonly string[] FileList = ["map.yaml", "map.bin", "map.png"];

		readonly RA2RetailMapCollectionPackage parent;
		readonly ConvertedRA2Map converted;

		public string Name { get; }
		public IEnumerable<string> Contents => FileList;

		public ConvertedRA2MapPackage(RA2RetailMapCollectionPackage parent, string name, ConvertedRA2Map converted)
		{
			this.parent = parent;
			Name = name;
			this.converted = converted;
		}

		public bool Contains(string filename)
		{
			return filename == "map.yaml" || filename == "map.bin" || filename == "map.png";
		}

		public Stream GetStream(string filename)
		{
			return filename switch
			{
				"map.yaml" => new MemoryStream(converted.MapYamlBytes, writable: false),
				"map.bin" => new MemoryStream(converted.MapBinBytes, writable: false),
				"map.png" => GetPreviewPngStream(),
				_ => null
			};
		}

		MemoryStream GetPreviewPngStream()
		{
			if (parent != null && parent.TryGetCachedPreviewPng(Name, out var cached))
				return new MemoryStream(cached, writable: false);

			var pngBytes = converted.RenderPreviewPng();
			parent?.CachePreviewPng(Name, pngBytes);
			return new MemoryStream(pngBytes, writable: false);
		}

		public IReadOnlyPackage OpenPackage(string filename, FS context)
		{
			return null;
		}

		public void Dispose() { }
	}
}

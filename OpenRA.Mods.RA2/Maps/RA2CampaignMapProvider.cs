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
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.FileFormats;
using OpenRA.Mods.RA2.FileSystem;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Mods.RA2.Maps
{
	/// <summary>
	/// Supplies official retail Red Alert 2 and Yuri's Revenge single-player campaign maps
	/// (and Yuri's Revenge 2-player cooperative campaign maps) directly from the player's legally owned
	/// retail .mix archives (maps01.mix, maps02.mix, mapsmd03.mix, multimd.mix) to <see cref="MapCache"/>.
	/// </summary>
	public sealed class RA2CampaignMapProvider : IMapPackageProvider
	{
		[Desc("Whether this provider loads Yuri's Revenge campaigns (true) or base Red Alert 2 campaigns (false).")]
		public readonly bool IsYurisRevenge = false;

		[Desc("Westwood mission metadata INI inside the mounted filesystem (mission.ini or missionmd.ini).")]
		public readonly string MissionIni = "mission.ini";

		[Desc("Ordered list of Westwood .csf string table files to resolve localized mission titles and briefings.")]
		public readonly ImmutableArray<string> CsfFiles = ["ra2.csf"];

		[Desc("Whether to also mount official Yuri's Revenge 2-player cooperative campaign missions in the lobby.")]
		public readonly bool IncludeCooperativeMissions = false;

		[Desc("Map classification used to group retail campaign maps.")]
		public readonly MapClassification Classification = MapClassification.System;

		public IEnumerable<(IReadOnlyPackage Package, MapClassification Classification)> LoadMapPackages(ModData modData)
		{
			if (modData == null)
				yield break;

			var csf = LoadCsfTables(modData);
			var allEntries = new List<RA2CampaignMissionEntry>(RA2CampaignCatalog.GetSinglePlayerMissions(IsYurisRevenge));
			if (IncludeCooperativeMissions && IsYurisRevenge)
				allEntries.AddRange(RA2CampaignCatalog.YurisRevengeCoopMissions);

			var resolvedMeta = RA2CampaignCatalog.LoadResolvedMetadata(modData, allEntries, MissionIni, csf);

			var openedArchives = new Dictionary<string, IReadOnlyPackage>(StringComparer.OrdinalIgnoreCase);
			IReadOnlyPackage GetArchive(string archiveName)
			{
				if (openedArchives.TryGetValue(archiveName, out var existing))
					return existing;

				var opened = TryOpenArchive(modData, archiveName);
				openedArchives[archiveName] = opened;
				return opened;
			}

			var items = new Dictionary<string, (IReadOnlyPackage Archive, string ArchiveFilename, RA2ResolvedMissionInfo Meta)>(StringComparer.OrdinalIgnoreCase);
			var orderedKeys = new List<string>();

			foreach (var entry in allEntries)
			{
				IReadOnlyPackage matchedArchive = null;
				string matchedFilename = null;

				foreach (var archiveName in entry.ArchiveCandidates)
				{
					var archive = GetArchive(archiveName);
					if (archive == null)
						continue;

					var found = FindMapInArchive(archive, entry.MapFilename);
					if (found != null)
					{
						matchedArchive = archive;
						matchedFilename = found;
						break;
					}
				}

				if (matchedArchive == null || matchedFilename == null)
					continue;

				var key = entry.MapFilename.ToLowerInvariant();
				if (items.TryAdd(key, (matchedArchive, matchedFilename, resolvedMeta[entry.MapFilename])))
					orderedKeys.Add(key);
			}

			var liveArchives = new List<IReadOnlyPackage>();
			foreach (var kv in openedArchives)
			{
				if (kv.Value != null)
					liveArchives.Add(kv.Value);
			}

			if (orderedKeys.Count == 0)
			{
				foreach (var a in liveArchives)
					a.Dispose();

				Log.Write("debug", $"RA2CampaignMapProvider: no retail campaign maps found (YR={IsYurisRevenge}).");
				yield break;
			}

			// Pre-warm shared IGlobalModData modules & retail tables before MapCache runs Parallel.ForEach.
			_ = modData.GetOrCreate<MapGrid>();
			_ = modData.GetOrCreate<DefaultPlayer>();
			_ = RA2CampaignRetailTables.GetOrLoad(modData, IsYurisRevenge);

			var spCount = 0;
			var coopCount = 0;
			foreach (var key in orderedKeys)
			{
				if (items[key].Meta.Entry.IsCooperative)
					coopCount++;
				else
					spCount++;
			}

			Log.Write("debug", $"RA2CampaignMapProvider: mounted {spCount} campaign missions and {coopCount} co-op missions (YR={IsYurisRevenge}).");
			var packageName = IsYurisRevenge ? "yr-campaigns" : "ra2-campaigns";
			yield return (new RA2CampaignCollectionPackage(modData, packageName, liveArchives, orderedKeys, items), Classification);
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
					Log.Write("debug", $"RA2CampaignMapProvider: failed to load `{csfName}`: {ex.Message}");
				}
			}

			return csf;
		}

		static IReadOnlyPackage TryOpenArchive(ModData modData, string archiveName)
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
				Log.Write("debug", $"RA2CampaignMapProvider: error opening `{archiveName}`: {ex.Message}");
			}

			return null;
		}

		static string FindMapInArchive(IReadOnlyPackage archive, string mapFilename)
		{
			string[] candidates =
			[
				mapFilename,
				mapFilename.ToLowerInvariant(),
				mapFilename.ToUpperInvariant()
			];

			foreach (var candidate in candidates)
			{
				if (archive.Contains(candidate))
					return candidate;
			}

			return null;
		}
	}

	sealed class RA2CampaignCollectionPackage : IReadOnlyPackage, IMapPreviewPngProvider
	{
		readonly ModData modData;
		readonly List<IReadOnlyPackage> ownedArchives;
		readonly IReadOnlyList<string> orderedKeys;
		readonly Dictionary<string, (IReadOnlyPackage Archive, string ArchiveFilename, RA2ResolvedMissionInfo Meta)> items;
		readonly ConcurrentDictionary<string, byte[]> previewPngCache = new(StringComparer.OrdinalIgnoreCase);

		public string Name { get; }
		public IEnumerable<string> Contents => orderedKeys;

		public RA2CampaignCollectionPackage(
			ModData modData,
			string name,
			List<IReadOnlyPackage> ownedArchives,
			IReadOnlyList<string> orderedKeys,
			Dictionary<string, (IReadOnlyPackage Archive, string ArchiveFilename, RA2ResolvedMissionInfo Meta)> items)
		{
			this.modData = modData;
			Name = name;
			this.ownedArchives = ownedArchives;
			this.orderedKeys = orderedKeys;
			this.items = items;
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
			return !string.IsNullOrEmpty(filename) && items.ContainsKey(filename);
		}

		public Stream GetStream(string filename)
		{
			return null;
		}

		public IReadOnlyPackage OpenPackage(string filename, FS context)
		{
			if (string.IsNullOrEmpty(filename) || !items.TryGetValue(filename, out var item))
				return null;

			try
			{
				var rawStream = item.Archive.GetStream(item.ArchiveFilename);
				if (rawStream == null)
					return null;

				var entry = item.Meta.Entry;
				var options = new RA2MapConversionOptions(
					TitleOverride: item.Meta.DisplayTitle,
					Author: "Westwood Studios",
					Categories: RA2CampaignCatalog.GetCategories(entry),
					Visibility: entry.IsCooperative ? MapVisibility.Lobby : MapVisibility.MissionSelector,
					RequireMultiplayerSpawns: entry.IsCooperative,
					IsCampaign: !entry.IsCooperative,
					IsCooperative: entry.IsCooperative,
					IsYurisRevenge: entry.IsYurisRevenge,
					MissionFilename: entry.MapFilename,
					NextMissionFilename: entry.NextMapFilename,
					PreferredMoviePrefix: entry.PreferredMoviePrefix,
					BriefingOverride: item.Meta.BriefingText,
					CoopSide: entry.CoopSide,
					CampaignTrack: entry.IsCooperative ? null : entry.Track);

				var converted = RA2MapConverter.Convert(modData, rawStream, item.ArchiveFilename, options);
				return new ConvertedRA2CampaignMapPackage(this, filename, converted);
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2CampaignMapProvider: failed converting `{item.ArchiveFilename}` ({item.Meta.DisplayTitle}): {ex.Message}");
				return null;
			}
		}

		public void Dispose()
		{
			foreach (var archive in ownedArchives)
				archive.Dispose();
		}
	}

	sealed class ConvertedRA2CampaignMapPackage : IReadOnlyPackage
	{
		readonly RA2CampaignCollectionPackage parent;
		readonly ConvertedRA2Map converted;
		readonly string[] fileList;

		public string Name { get; }
		public IEnumerable<string> Contents => fileList;

		public ConvertedRA2CampaignMapPackage(RA2CampaignCollectionPackage parent, string name, ConvertedRA2Map converted)
		{
			this.parent = parent;
			Name = name;
			this.converted = converted;

			var files = new List<string>(6) { "map.yaml", "map.bin", "map.png" };
			if (converted.CampaignIniBytes != null)
				files.Add("campaign.ini");
			if (converted.CampaignBindingsBytes != null)
				files.Add("campaign-bindings.yaml");
			if (converted.MapFtlBytes != null)
				files.Add("map.ftl");
			fileList = files.ToArray();
		}

		public bool Contains(string filename)
		{
			for (var i = 0; i < fileList.Length; i++)
			{
				if (fileList[i].Equals(filename, StringComparison.OrdinalIgnoreCase))
					return true;
			}

			return false;
		}

		public Stream GetStream(string filename)
		{
			return filename?.ToLowerInvariant() switch
			{
				"map.yaml" => new MemoryStream(converted.MapYamlBytes, writable: false),
				"map.bin" => new MemoryStream(converted.MapBinBytes, writable: false),
				"map.png" => GetPreviewPngStream(),
				"campaign.ini" => converted.CampaignIniBytes != null ? new MemoryStream(converted.CampaignIniBytes, writable: false) : null,
				"campaign-bindings.yaml" => converted.CampaignBindingsBytes != null ? new MemoryStream(converted.CampaignBindingsBytes, writable: false) : null,
				"map.ftl" => converted.MapFtlBytes != null ? new MemoryStream(converted.MapFtlBytes, writable: false) : null,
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

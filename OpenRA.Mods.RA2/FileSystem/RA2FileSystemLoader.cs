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
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OpenRA.Mods.Common.FileSystem;

namespace OpenRA.Mods.RA2.FileSystem
{
	[Desc("Mounts retail Red Alert 2 and Yuri's Revenge archives read-only from auto-discovered or user-installed directories.")]
	public class RA2FileSystemLoader : IFileSystemLoader, IFileSystemExternalContent
	{
		static readonly Regex ExpandMdPattern = new(@"^expandmd(?<num>\d+)\.mix$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		[FieldLoader.Require]
		[Desc("Mod to use for content installation when no retail directory is detected.")]
		public readonly string ContentInstallerMod = null;

		[Desc("Fallback user content folder inside SupportDir.")]
		public readonly string SupportContentDirectory = "^SupportDir|Content/ra2";

		[Desc("Whether this manifest represents the Yuri's Revenge expansion ruleset.")]
		public readonly bool IsYurisRevenge = false;

		[Desc("Whether to auto-discover and mount retail expandmd*.mix archives in ascending numeric order.")]
		public readonly bool MountExpandMdArchives = false;

		[Desc("Mod-provided packages mounted before retail content.")]
		[FieldLoader.LoadUsing(nameof(LoadSystemPackages))]
		public readonly ImmutableArray<KeyValuePair<string, string>> SystemPackages = [];

		[Desc("Retail content archives mounted once a retail directory is available.")]
		[FieldLoader.LoadUsing(nameof(LoadContentPackages))]
		public readonly ImmutableArray<KeyValuePair<string, string>> ContentPackages = [];

		[Desc("Mod-provided override packages mounted after retail content.")]
		[FieldLoader.LoadUsing(nameof(LoadOverridePackages))]
		public readonly ImmutableArray<KeyValuePair<string, string>> OverridePackages = [];

		public RetailInstallInfo DiscoveredInstall { get; private set; }
		public ImmutableArray<string> MountedExpandMdArchives { get; private set; } = [];
		public bool IsYurisRevengeAvailable => DiscoveredInstall?.HasYurisRevenge ?? false;
		public bool IsContentAvailable { get; private set; } = true;

		static object LoadSystemPackages(MiniYaml yaml)
		{
			return LoadPackages(yaml, nameof(SystemPackages), true);
		}

		static object LoadContentPackages(MiniYaml yaml)
		{
			return LoadPackages(yaml, nameof(ContentPackages), false);
		}

		static object LoadOverridePackages(MiniYaml yaml)
		{
			return LoadPackages(yaml, nameof(OverridePackages), false);
		}

		static ImmutableArray<KeyValuePair<string, string>> LoadPackages(MiniYaml yaml, string key, bool required)
		{
			var packageNode = yaml.NodeWithKeyOrDefault(key);
			if (packageNode == null)
			{
				if (required)
					throw new FieldLoader.MissingFieldsException([key]);

				return [];
			}

			var packages = new List<KeyValuePair<string, string>>(packageNode.Value.Nodes.Length);
			foreach (var node in packageNode.Value.Nodes)
				packages.Add(KeyValuePair.Create(node.Key, node.Value.Value));

			return packages.ToImmutableArray();
		}

		public void Mount(Manifest manifest, OpenRA.FileSystem.FileSystem fileSystem, ObjectCreator objectCreator)
		{
			IsContentAvailable = true;

			foreach (var kv in SystemPackages)
				fileSystem.Mount(kv.Key, kv.Value);

			var resolvedSupportContent = Platform.ResolvePath(SupportContentDirectory);
			var diagnostics = new List<string>();
			DiscoveredInstall = RetailInstallLocator.FindInstallation(resolvedSupportContent, diagnostics: diagnostics);

			foreach (var message in diagnostics)
				Log.Write("debug", $"nuRA2 retail discovery: {message}");

			if (DiscoveredInstall != null)
			{
				Log.Write("debug",
					$"nuRA2 retail assets mounted read-only from '{DiscoveredInstall.RootDirectory}' " +
					$"(Source: {DiscoveredInstall.SourceName}, RA2: {DiscoveredInstall.HasBaseGame}, " +
					$"YR: {DiscoveredInstall.HasYurisRevenge}, Music: {DiscoveredInstall.HasBaseMusic}/{DiscoveredInstall.HasYurisRevengeMusic}, " +
					$"Movies: {DiscoveredInstall.HasMovies})");

				fileSystem.Mount(DiscoveredInstall.RootDirectory);

				foreach (var kv in ContentPackages)
				{
					var optional = kv.Key.StartsWith('~');
					try
					{
						var mountName = kv.Key;
						var bareName = optional ? mountName[1..] : mountName;
						if (!bareName.Contains('|') && !bareName.Contains('/') && !bareName.Contains('\\'))
						{
							var resolved = RetailInstallLocator.FindFileCaseInsensitive(DiscoveredInstall.RootDirectory, bareName);
							if (resolved != null)
								mountName = (optional ? "~" : "") + Path.GetFileName(resolved);
						}

						fileSystem.Mount(mountName, kv.Value);
					}
					catch (Exception ex)
					{
						Log.Write("debug", $"nuRA2 failed to mount content package '{kv.Key}': {ex.Message}");
						if (!optional)
							IsContentAvailable = false;
					}
				}
			}
			else
			{
				Log.Write("debug",
					"nuRA2 could not locate a retail Red Alert 2 installation (checked NURA2_RETAIL_DIR/RA2_PATH, " +
					$"'{resolvedSupportContent}', Steam AppId {RetailInstallLocator.SteamAppId}, registry, and common paths).");
				IsContentAvailable = false;
			}

			var mountedExpandMd = new List<string>();
			if (MountExpandMdArchives && DiscoveredInstall != null && DiscoveredInstall.HasYurisRevenge)
			{
				foreach (var expandFile in EnumerateExpandMdArchives(DiscoveredInstall.RootDirectory))
				{
					try
					{
						fileSystem.Mount(expandFile);
						mountedExpandMd.Add(expandFile);
						Log.Write("debug", $"nuRA2 mounted Yuri's Revenge expansion archive '{expandFile}'.");
					}
					catch (Exception ex)
					{
						Log.Write("debug", $"nuRA2 failed to mount Yuri's Revenge expansion archive '{expandFile}': {ex.Message}");
					}
				}
			}

			MountedExpandMdArchives = mountedExpandMd.ToImmutableArray();

			foreach (var kv in OverridePackages)
				fileSystem.Mount(kv.Key, kv.Value);
		}

		public static IEnumerable<string> EnumerateExpandMdArchives(string rootDirectory)
		{
			if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
				return [];

			try
			{
				return Directory.EnumerateFiles(rootDirectory)
					.Select(path => (Path: path, Name: Path.GetFileName(path)))
					.Select(entry => (entry.Path, entry.Name, Match: ExpandMdPattern.Match(entry.Name)))
					.Where(entry => entry.Match.Success && RetailInstallLocator.IsValidMixHeader(entry.Path))
					.OrderBy(entry => int.TryParse(entry.Match.Groups["num"].Value, out var n) ? n : int.MaxValue)
					.ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
					.Select(entry => entry.Name)
					.ToArray();
			}
			catch
			{
				return [];
			}
		}

		bool IFileSystemExternalContent.InstallContentIfRequired(ModData modData)
		{
			if (!IsContentAvailable && Game.Mods != null && Game.Mods.TryGetValue(ContentInstallerMod, out var mod))
			{
				Game.InitializeMod(mod, new Arguments());
				return true;
			}

			return false;
		}

		void IFileSystemExternalContent.ManageContent(ModData modData)
		{
			if (Game.Mods.TryGetValue(ContentInstallerMod, out var mod))
				Game.RunAfterTick(() => Game.InitializeMod(mod, new Arguments()));
		}
	}
}

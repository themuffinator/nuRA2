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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OpenRA.Mods.RA2.FileSystem
{
	public sealed record RetailInstallInfo(
		string RootDirectory,
		string SourceName,
		bool HasBaseGame,
		bool HasYurisRevenge,
		bool HasBaseMusic,
		bool HasYurisRevengeMusic,
		bool HasMovies);

	public static class RetailInstallLocator
	{
		public const string SteamAppId = "2229850";

		static readonly string[] EnvVarNames = ["NURA2_RETAIL_DIR", "RA2_PATH"];
		static readonly Regex KeyValueManifestRegex = new("^\\s*\"(?<key>[^\"]*)\"\\s*\"(?<value>[^\"]*)\"\\s*$", RegexOptions.Compiled);
		static readonly Regex LibraryFolderPathRegex = new("^\\s*\"path\"\\s*\"(?<value>[^\"]*)\"\\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		static readonly (string KeyPath, string ValueName, string SubDirectory, string Label)[] WindowsRegistryLocations =
		[
			(@"EA Games\Command and Conquer Red Alert II", "Install Dir", "", "EA App / Origin"),
			(@"Westwood\Red Alert 2", "InstallPath", "", "Retail Red Alert 2 Registry"),
			(@"Westwood\Yuri's Revenge", "InstallPath", "", "Retail Yuri's Revenge Registry"),
			(@"Electronic Arts\EA Games\Command and Conquer The First Decade", "InstallFolder", @"Command & Conquer Red Alert(tm) II\RA2", "The First Decade")
		];

		static readonly string[] WindowsRegistryPrefixes =
		[
			@"HKEY_LOCAL_MACHINE\SOFTWARE\",
			@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\"
		];

		static readonly string[] CommonWindowsDirectories =
		[
			@"C:\Games\Red Alert 2",
			@"D:\Games\Red Alert 2",
			@"E:\Games\Red Alert 2",
			@"C:\Games\RA2",
			@"D:\Games\RA2",
			@"E:\Games\RA2",
			@"C:\Westwood\RA2",
			@"C:\Program Files (x86)\EA Games\Command and Conquer Red Alert II",
			@"C:\Program Files\EA Games\Command and Conquer Red Alert II",
			@"C:\Program Files (x86)\Origin Games\Command and Conquer Red Alert II",
			@"C:\Program Files (x86)\Steam\steamapps\common\Command & Conquer Red Alert II"
		];

		public static RetailInstallInfo FindInstallation(
			string supportContentDir,
			IEnumerable<string> extraSearchDirectories = null,
			List<string> diagnostics = null)
		{
			foreach (var candidate in EnumerateCandidates(supportContentDir, extraSearchDirectories))
			{
				var info = ProbeDirectory(candidate.Path, candidate.SourceName, diagnostics);
				if (info != null)
					return info;
			}

			return null;
		}

		public static RetailInstallInfo ProbeDirectory(
			string directory,
			string sourceName = "Local",
			List<string> diagnostics = null)
		{
			if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
				return null;

			string fullPath;
			try
			{
				fullPath = Path.GetFullPath(directory);
			}
			catch
			{
				return null;
			}

			var ra2Mix = FindFileCaseInsensitive(fullPath, "ra2.mix");
			if (ra2Mix == null)
				return null;

			if (!IsValidMixHeader(ra2Mix))
			{
				diagnostics?.Add($"Ignoring '{fullPath}' ({sourceName}): 'ra2.mix' has an invalid or zeroed MIX header.");
				return null;
			}

			var languageMix = FindFileCaseInsensitive(fullPath, "language.mix");
			var langMdMix = FindFileCaseInsensitive(fullPath, "langmd.mix");
			var hasValidLanguage = (languageMix != null && IsValidMixHeader(languageMix))
				|| (langMdMix != null && IsValidMixHeader(langMdMix));

			if (!hasValidLanguage)
			{
				if (languageMix != null || langMdMix != null)
					diagnostics?.Add($"Ignoring '{fullPath}' ({sourceName}): language MIX archive has an invalid or zeroed header.");
				else
					diagnostics?.Add($"Ignoring '{fullPath}' ({sourceName}): missing required 'language.mix' or 'langmd.mix'.");

				return null;
			}

			var ra2MdMix = FindFileCaseInsensitive(fullPath, "ra2md.mix");
			var hasYurisRevenge = ra2MdMix != null && IsValidMixHeader(ra2MdMix)
				&& langMdMix != null && IsValidMixHeader(langMdMix);

			var themeMix = FindFileCaseInsensitive(fullPath, "theme.mix");
			var themeMdMix = FindFileCaseInsensitive(fullPath, "thememd.mix");
			var hasBaseMusic = themeMix != null && IsValidMixHeader(themeMix);
			var hasYrMusic = themeMdMix != null && IsValidMixHeader(themeMdMix);

			var hasMovies = HasValidFile(fullPath, "movies01.mix")
				|| HasValidFile(fullPath, "movies02.mix")
				|| HasValidFile(fullPath, "movmd03.mix");

			return new RetailInstallInfo(
				fullPath,
				sourceName,
				true,
				hasYurisRevenge,
				hasBaseMusic,
				hasYrMusic,
				hasMovies);
		}

		public static bool IsValidMixHeader(string filePath)
		{
			if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
				return false;

			try
			{
				using var stream = File.OpenRead(filePath);
				if (stream.Length < 10)
					return false;

				Span<byte> header = stackalloc byte[16];
				var toRead = (int)Math.Min(header.Length, stream.Length);
				var read = stream.ReadAtLeast(header[..toRead], 10, throwOnEndOfStream: false);
				if (read < 10)
					return false;

				var firstWord = BinaryPrimitives.ReadUInt16LittleEndian(header[..2]);
				if (firstWord != 0)
				{
					// Classic C&C unencrypted MIX: [numFiles:u16][dataSize:u32][entries...]
					return true;
				}

				// RA/TS/RA2 MIX: [0x0000:u16][flags:u16][...]
				var flags = BinaryPrimitives.ReadUInt16LittleEndian(header[2..4]);
				var isEncrypted = (flags & 0x2) != 0;
				if (isEncrypted)
				{
					// Encrypted header has an 80-byte Blowfish keyblock starting at offset 4
					if (stream.Length < 84)
						return false;

					for (var i = 4; i < read; i++)
						if (header[i] != 0)
							return true;

					return false;
				}

				// Unencrypted RA/TS/RA2 MIX: [0x0000:u16][flags:u16][numFiles:u16][dataSize:u32]
				var numFiles = BinaryPrimitives.ReadUInt16LittleEndian(header[4..6]);
				return numFiles > 0;
			}
			catch
			{
				return false;
			}
		}

		public static string FindFileCaseInsensitive(string directory, string filename)
		{
			var direct = Path.Combine(directory, filename);
			if (File.Exists(direct))
				return direct;

			try
			{
				foreach (var entry in Directory.EnumerateFiles(directory))
				{
					if (string.Equals(Path.GetFileName(entry), filename, StringComparison.OrdinalIgnoreCase))
						return entry;
				}
			}
			catch
			{
				return null;
			}

			return null;
		}

		static bool HasValidFile(string directory, string filename)
		{
			var path = FindFileCaseInsensitive(directory, filename);
			return path != null && IsValidMixHeader(path);
		}

		static StringComparer PathComparer =>
			RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

		static string FindSubdirectoryCaseInsensitive(string directory, string name)
		{
			var direct = Path.Combine(directory, name);
			if (Directory.Exists(direct))
				return direct;

			try
			{
				foreach (var entry in Directory.EnumerateDirectories(directory))
				{
					if (string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))
						return entry;
				}
			}
			catch
			{
				return null;
			}

			return null;
		}

		static IEnumerable<(string Path, string SourceName)> EnumerateCandidates(string supportContentDir, IEnumerable<string> extraSearchDirectories)
		{
			var seen = new HashSet<string>(PathComparer);

			IEnumerable<(string Path, string SourceName)> YieldUnique(IEnumerable<(string Path, string SourceName)> items)
			{
				foreach (var item in items)
				{
					if (string.IsNullOrWhiteSpace(item.Path))
						continue;

					string normalized;
					try
					{
						normalized = Path.GetFullPath(item.Path);
					}
					catch
					{
						continue;
					}

					if (seen.Add(normalized))
						yield return (normalized, item.SourceName);
				}
			}

			var candidates = new List<(string Path, string SourceName)>();

			// 1. Explicit environment variable overrides
			foreach (var envVar in EnvVarNames)
			{
				var value = Environment.GetEnvironmentVariable(envVar);
				if (!string.IsNullOrWhiteSpace(value))
					candidates.Add((value, $"Environment ({envVar})"));
			}

			// 2. Explicit extra directories configured in manifest/tests
			if (extraSearchDirectories != null)
			{
				foreach (var dir in extraSearchDirectories)
				{
					if (!string.IsNullOrWhiteSpace(dir))
						candidates.Add((dir, "Configured Search Path"));
				}
			}

			// 3. SupportDir/Content/ra2 (standard OpenRA content directory)
			if (!string.IsNullOrWhiteSpace(supportContentDir))
				candidates.Add((supportContentDir, "SupportDir Content"));

			// 4. Steam library discovery (cross-platform)
			foreach (var steamInstall in FindSteamInstallDirectories())
				candidates.Add((steamInstall, $"Steam (AppId {SteamAppId})"));

			// 5. Windows Registry (EA App / Origin / The First Decade / Retail Disc)
			candidates.AddRange(FindWindowsRegistryDirectories());

			// 6. Common local paths
			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				foreach (var dir in CommonWindowsDirectories)
					candidates.Add((dir, "Common Windows Path"));
			}
			else
			{
				var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (!string.IsNullOrWhiteSpace(home))
				{
					candidates.Add((Path.Combine(home, "Games", "Red Alert 2"), "Common User Path"));
					candidates.Add((Path.Combine(home, "Games", "RA2"), "Common User Path"));
					candidates.Add((Path.Combine(home, "Games", "ra2"), "Common User Path"));
				}
			}

			return YieldUnique(candidates);
		}

		static IEnumerable<string> FindSteamInstallDirectories()
		{
			var results = new List<string>();
			foreach (var steamRoot in EnumerateSteamLibraries())
			{
				var steamAppsDir = FindSubdirectoryCaseInsensitive(steamRoot, "steamapps");
				if (steamAppsDir == null)
					continue;

				var manifestPath = FindFileCaseInsensitive(steamAppsDir, $"appmanifest_{SteamAppId}.acf");
				if (manifestPath == null)
					continue;

				var kv = ParseKeyValueManifest(manifestPath);
				if (kv.TryGetValue("installdir", out var installDir) && !string.IsNullOrWhiteSpace(installDir))
				{
					var commonDir = FindSubdirectoryCaseInsensitive(steamAppsDir, "common") ?? Path.Combine(steamAppsDir, "common");
					results.Add(Path.Combine(commonDir, installDir));
				}
			}

			return results;
		}

		static IEnumerable<string> EnumerateSteamLibraries()
		{
			var roots = new List<string>();
			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				foreach (var prefix in WindowsRegistryPrefixes)
				{
					try
					{
						if (Registry.GetValue($"{prefix}Valve\\Steam", "InstallPath", null) is string path && !string.IsNullOrWhiteSpace(path))
							roots.Add(path);
					}
					catch
					{
						// Ignore inaccessible registry hives
					}
				}

				try
				{
					if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string userSteamPath
						&& !string.IsNullOrWhiteSpace(userSteamPath))
						roots.Add(userSteamPath);
				}
				catch
				{
					// Ignore inaccessible registry hives
				}
			}
			else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
			{
				var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (!string.IsNullOrWhiteSpace(home))
					roots.Add(Path.Combine(home, "Library", "Application Support", "Steam"));
			}
			else
			{
				var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (!string.IsNullOrWhiteSpace(home))
				{
					roots.Add(Path.Combine(home, ".local", "share", "Steam"));
					roots.Add(Path.Combine(home, ".steam", "steam"));
					roots.Add(Path.Combine(home, ".steam", "root"));
					roots.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
					roots.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".steam", "root"));
					roots.Add(Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"));
					roots.Add(Path.Combine(home, "snap", "steam", "common", ".steam", "steam"));
				}
			}

			var libraries = new HashSet<string>(PathComparer);
			foreach (var root in roots.Where(Directory.Exists))
			{
				if (libraries.Add(root))
					yield return root;

				var steamAppsDir = FindSubdirectoryCaseInsensitive(root, "steamapps");
				if (steamAppsDir == null)
					continue;

				var vdfPath = FindFileCaseInsensitive(steamAppsDir, "libraryfolders.vdf");
				if (vdfPath == null)
					continue;

				foreach (var path in ParseLibraryFolderPaths(vdfPath))
				{
					if (Directory.Exists(path) && libraries.Add(path))
						yield return path;
				}
			}
		}

		static IEnumerable<(string Path, string SourceName)> FindWindowsRegistryDirectories()
		{
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
				yield break;

			foreach (var (keyPath, valueName, subDirectory, label) in WindowsRegistryLocations)
			{
				foreach (var prefix in WindowsRegistryPrefixes)
				{
					string value;
					try
					{
						value = Registry.GetValue(prefix + keyPath, valueName, null) as string;
					}
					catch
					{
						continue;
					}

					if (string.IsNullOrWhiteSpace(value))
						continue;

					var dir = File.Exists(value) ? Path.GetDirectoryName(value) : value;
					if (!string.IsNullOrWhiteSpace(subDirectory) && !string.IsNullOrWhiteSpace(dir))
						dir = Path.Combine(dir, subDirectory);

					if (!string.IsNullOrWhiteSpace(dir))
						yield return (dir, label);
				}
			}
		}

		static Dictionary<string, string> ParseKeyValueManifest(string path)
		{
			var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			try
			{
				foreach (var line in File.ReadLines(path))
				{
					var match = KeyValueManifestRegex.Match(line);
					if (match.Success)
						result[match.Groups["key"].Value] = match.Groups["value"].Value;
				}
			}
			catch
			{
				// Ignore unreadable Steam manifests
			}

			return result;
		}

		static IEnumerable<string> ParseLibraryFolderPaths(string path)
		{
			var paths = new List<string>();

			try
			{
				foreach (var line in File.ReadLines(path))
				{
					var match = LibraryFolderPathRegex.Match(line);
					if (match.Success)
						paths.Add(match.Groups["value"].Value.Replace(@"\\", @"\"));
				}
			}
			catch
			{
				// Ignore unreadable libraryfolders.vdf
			}

			return paths;
		}
	}
}

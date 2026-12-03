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
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.FileFormats
{
	public sealed record PktMapEntry(
		string MapId,
		string DescriptionKey,
		string DisplayTitle,
		int MinPlayers,
		int MaxPlayers,
		ImmutableArray<string> GameModes);

	/// <summary>
	/// Parser for Westwood multiplayer map catalog files (missions.pkt and missionsmd.pkt).
	/// </summary>
	public static class PktMapCatalog
	{
		static readonly Regex TrailingPlayerCountRegex = new(@"\s*\(\s*\d+(?:\s*-\s*\d+)?\s*\)\s*$", RegexOptions.Compiled);

		public static IReadOnlyList<PktMapEntry> Parse(Stream stream, CsfFile csf = null)
		{
			ArgumentNullException.ThrowIfNull(stream);

			var ini = new IniFile(stream);
			var results = new List<PktMapEntry>();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			var multiMapsSection = ini.GetSection("MultiMaps", true);
			var candidateIds = new List<string>();
			if (multiMapsSection != null && multiMapsSection.Any())
			{
				foreach (var kv in multiMapsSection)
				{
					var id = kv.Value?.Trim();
					if (!string.IsNullOrEmpty(id) && seen.Add(id))
						candidateIds.Add(id);
				}
			}

			// Base RA2 retail missions.pkt sometimes has ";===[MultiMaps]" commented out on disk;
			// fall back to enumerating all sections with GameMode/Description metadata.
			if (candidateIds.Count == 0)
			{
				foreach (var section in ini.Sections)
				{
					if (section.Name.Equals("MultiMaps", StringComparison.OrdinalIgnoreCase))
						continue;

					if (!section.Contains("GameMode") && !section.Contains("Description"))
						continue;

					var id = section.Name.Trim();
					if (!string.IsNullOrEmpty(id) && seen.Add(id))
						candidateIds.Add(id);
				}
			}

			foreach (var mapId in candidateIds)
			{
				var section = ini.GetSection(mapId, true);
				if (section == null || !section.Any())
					continue;

				var descriptionKey = section.GetValue("Description", "").Trim();
				var rawModes = section.GetValue("GameMode", "");
				var gameModes = rawModes
					.Split(',', StringSplitOptions.RemoveEmptyEntries)
					.Select(SanitizeGameMode)
					.Where(m => !string.IsNullOrEmpty(m))
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToImmutableArray();

				var minPlayers = ParsePositiveInt(section.GetValue("MinPlayers", "2"), 2);
				var maxPlayers = ParsePositiveInt(section.GetValue("MaxPlayers", "2"), minPlayers);
				var displayTitle = ResolveDisplayTitle(mapId, descriptionKey, gameModes, csf);

				results.Add(new PktMapEntry(mapId, descriptionKey, displayTitle, minPlayers, maxPlayers, gameModes));
			}

			return results;
		}

		public static bool IsSkirmishPlayable(PktMapEntry entry)
		{
			if (entry == null || entry.GameModes.IsDefaultOrEmpty)
				return false;

			// Exclude scripted co-op missions (C1A01MD, etc.) and campaign/WDT-only modes from skirmish lobby.
			if (entry.GameModes.Any(m =>
				m.Equals("cooperative", StringComparison.OrdinalIgnoreCase) ||
				m.Equals("coop", StringComparison.OrdinalIgnoreCase) ||
				m.Equals("campaign", StringComparison.OrdinalIgnoreCase)))
				return false;

			return true;
		}

		public static ImmutableArray<string> GetCategories(PktMapEntry entry)
		{
			if (entry == null || entry.GameModes.IsDefaultOrEmpty)
				return ["Official", "Conquest"];

			var categories = new List<string> { "Official" };
			var isMegawealthOnly = IsOnlyMode(entry.GameModes, "megawealth");
			var isDuelOnly = IsOnlyMode(entry.GameModes, "duel");

			if (isMegawealthOnly)
				categories.Add("Megawealth");
			else if (isDuelOnly)
				categories.Add("Duel");
			else
				categories.Add("Conquest");

			if (!isMegawealthOnly && entry.GameModes.Contains("megawealth", StringComparer.OrdinalIgnoreCase))
				categories.Add("Megawealth");

			if (!isDuelOnly && entry.GameModes.Contains("duel", StringComparer.OrdinalIgnoreCase))
				categories.Add("Duel");

			return categories.ToImmutableArray();
		}

		public static string ResolveDisplayTitle(string mapId, string descriptionKey, ImmutableArray<string> gameModes, CsfFile csf)
		{
			string title = null;
			if (csf != null && !string.IsNullOrEmpty(descriptionKey) && csf.TryGetValue(descriptionKey, out var resolved))
				title = resolved?.Trim();

			if (string.IsNullOrEmpty(title))
				title = mapId;

			// Strip Westwood's trailing "(2)" / "(2-6)" suffix because OpenRA's Map Chooser renders player counts separately.
			var stripped = TrailingPlayerCountRegex.Replace(title, "").Trim();
			if (!string.IsNullOrEmpty(stripped))
				title = stripped;

			if (!gameModes.IsDefaultOrEmpty)
			{
				if (IsOnlyMode(gameModes, "megawealth") && !title.Contains("Megawealth", StringComparison.OrdinalIgnoreCase))
					title += " (Megawealth)";
				else if (IsOnlyMode(gameModes, "duel") && !title.Contains("Duel", StringComparison.OrdinalIgnoreCase))
					title += " (Duel)";
			}

			return title;
		}

		static bool IsOnlyMode(ImmutableArray<string> modes, string targetMode)
		{
			return modes.Length == 1 && modes[0].Equals(targetMode, StringComparison.OrdinalIgnoreCase);
		}

		static string SanitizeGameMode(string rawMode)
		{
			var trimmed = rawMode.Trim();
			if (trimmed.Length == 0)
				return string.Empty;

			// Guard against retail PKT formatting glitches (e.g. stray trailing tokens)
			var bracketIndex = trimmed.IndexOf('[');
			if (bracketIndex >= 0)
				trimmed = trimmed[..bracketIndex].Trim();

			return trimmed.ToLowerInvariant();
		}

		static int ParsePositiveInt(string raw, int fallback)
		{
			return int.TryParse(raw?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0
				? parsed
				: fallback;
		}
	}
}

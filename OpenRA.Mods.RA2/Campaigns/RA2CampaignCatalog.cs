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
using System.Text;
using System.Threading;
using OpenRA.FileSystem;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.FileFormats;

namespace OpenRA.Mods.RA2.Campaigns
{
	public enum RA2CampaignTrack
	{
		Allied,
		Soviet,
		BootCamp,
		CooperativeAllied,
		CooperativeSoviet,
		CooperativeYuri,
		CooperativeBonus
	}

	public enum RA2CampaignDifficulty
	{
		Easy = 0,
		Normal = 1,
		Hard = 2
	}

	public sealed record RA2CampaignMissionEntry(
		string MapFilename,
		RA2CampaignTrack Track,
		int MissionNumber,
		string DefaultTitle,
		string NextMapFilename,
		string PreferredMoviePrefix,
		bool IsYurisRevenge,
		bool IsCooperative,
		ImmutableArray<string> ArchiveCandidates,
		string CoopDescriptionKey = null,
		string CoopSide = null);

	public sealed record RA2ResolvedMissionInfo(
		RA2CampaignMissionEntry Entry,
		string DisplayTitle,
		string BriefingText,
		string LoadMessage,
		string LoadBriefing);

	/// <summary>
	/// Authoritative catalog of official Red Alert 2 and Yuri's Revenge campaign and cooperative missions,
	/// metadata resolution from retail mission.ini/missionmd.ini + CSF string tables, and movie lookup.
	/// </summary>
	public static class RA2CampaignCatalog
	{
		public const string AlliedCategory = "Allied Campaign";
		public const string SovietCategory = "Soviet Campaign";
		public const string BootCampCategory = "Boot Camp";
		public const string CooperativeCategory = "Cooperative";

		public static readonly ImmutableArray<RA2CampaignMissionEntry> BaseRA2Missions =
		[
			new("trn01t.map", RA2CampaignTrack.BootCamp, 1, "Boot Camp 1", "trn02t.map", "movies01", false, false, ["maps01.mix", "maps02.mix"]),
			new("trn02t.map", RA2CampaignTrack.BootCamp, 2, "Boot Camp 2", null, "movies01", false, false, ["maps01.mix", "maps02.mix"]),

			// Red Alert 2 Allied Campaign (12 missions)
			new("all01t.map", RA2CampaignTrack.Allied, 1, "Operation: Lone Guardian", "all02s.map", "movies01", false, false, ["maps01.mix", "maps02.mix"]),
			new("all02s.map", RA2CampaignTrack.Allied, 2, "Operation: Eagle Dawn", "all03u.map", "movies01", false, false, ["maps01.mix"]),
			new("all03u.map", RA2CampaignTrack.Allied, 3, "Operation: Hail to the Chief", "all04u.map", "movies01", false, false, ["maps01.mix"]),
			new("all04u.map", RA2CampaignTrack.Allied, 4, "Operation: Last Chance", "all05s.map", "movies01", false, false, ["maps01.mix"]),
			new("all05s.map", RA2CampaignTrack.Allied, 5, "Operation: Dark Night", "all06u.map", "movies01", false, false, ["maps01.mix"]),
			new("all06u.map", RA2CampaignTrack.Allied, 6, "Operation: Liberty", "all07t.map", "movies01", false, false, ["maps01.mix"]),
			new("all07t.map", RA2CampaignTrack.Allied, 7, "Operation: Deep Sea", "all08u.map", "movies01", false, false, ["maps01.mix"]),
			new("all08u.map", RA2CampaignTrack.Allied, 8, "Operation: Free Gateway", "all09t.map", "movies01", false, false, ["maps01.mix"]),
			new("all09t.map", RA2CampaignTrack.Allied, 9, "Operation: Sun Temple", "all10s.map", "movies01", false, false, ["maps01.mix"]),
			new("all10s.map", RA2CampaignTrack.Allied, 10, "Operation: Mirage", "all11t.map", "movies01", false, false, ["maps01.mix"]),
			new("all11t.map", RA2CampaignTrack.Allied, 11, "Operation: Fallout", "all12s.map", "movies01", false, false, ["maps01.mix"]),
			new("all12s.map", RA2CampaignTrack.Allied, 12, "Operation: Chrono Storm", null, "movies01", false, false, ["maps01.mix"]),

			// Red Alert 2 Soviet Campaign (12 missions)
			new("sov01t.map", RA2CampaignTrack.Soviet, 1, "Operation: Red Dawn", "sov02t.map", "movies02", false, false, ["maps02.mix", "maps01.mix"]),
			new("sov02t.map", RA2CampaignTrack.Soviet, 2, "Operation: Hostile Shore", "sov03u.map", "movies02", false, false, ["maps02.mix"]),
			new("sov03u.map", RA2CampaignTrack.Soviet, 3, "Operation: Big Apple", "sov04s.map", "movies02", false, false, ["maps02.mix"]),
			new("sov04s.map", RA2CampaignTrack.Soviet, 4, "Operation: Home Front", "sov05u.map", "movies02", false, false, ["maps02.mix"]),
			new("sov05u.map", RA2CampaignTrack.Soviet, 5, "Operation: City of Lights", "sov06t.map", "movies02", false, false, ["maps02.mix"]),
			new("sov06t.map", RA2CampaignTrack.Soviet, 6, "Operation: Sub-Divide", "sov07s.map", "movies02", false, false, ["maps02.mix"]),
			new("sov07s.map", RA2CampaignTrack.Soviet, 7, "Operation: Chrono Defense", "sov08u.map", "movies02", false, false, ["maps02.mix"]),
			new("sov08u.map", RA2CampaignTrack.Soviet, 8, "Operation: Desecration", "sov09u.map", "movies02", false, false, ["maps02.mix"]),
			new("sov09u.map", RA2CampaignTrack.Soviet, 9, "Operation: The Fox and the Hound", "sov10t.map", "movies02", false, false, ["maps02.mix"]),
			new("sov10t.map", RA2CampaignTrack.Soviet, 10, "Operation: Weathered Alliance", "sov11s.map", "movies02", false, false, ["maps02.mix"]),
			new("sov11s.map", RA2CampaignTrack.Soviet, 11, "Operation: Red Revolution", "sov12s.map", "movies02", false, false, ["maps02.mix"]),
			new("sov12s.map", RA2CampaignTrack.Soviet, 12, "Operation: Polar Storm", null, "movies02", false, false, ["maps02.mix"]),
		];

		public static readonly ImmutableArray<RA2CampaignMissionEntry> YurisRevengeMissions =
		[
			new("all01umd.map", RA2CampaignTrack.Allied, 1, "Operation: Time Shift", "all02umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all02umd.map", RA2CampaignTrack.Allied, 2, "Operation: Hollywood and Vain", "all03umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all03umd.map", RA2CampaignTrack.Allied, 3, "Operation: Power Play", "all04dmd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all04dmd.map", RA2CampaignTrack.Allied, 4, "Operation: Tomb Raided", "all05umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all05umd.map", RA2CampaignTrack.Allied, 5, "Operation: Clones Down Under", "all06umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all06umd.map", RA2CampaignTrack.Allied, 6, "Operation: Trick or Treaty", "all07smd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("all07smd.map", RA2CampaignTrack.Allied, 7, "Operation: Brain Dead", null, "movmd03", true, false, ["mapsmd03.mix"]),

			// Yuri's Revenge Soviet Campaign (7 missions)
			new("sov01umd.map", RA2CampaignTrack.Soviet, 1, "Operation: Time Lapse", "sov02smd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov02smd.map", RA2CampaignTrack.Soviet, 2, "Operation: Deja Vu", "sov03umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov03umd.map", RA2CampaignTrack.Soviet, 3, "Operation: Brain Wash", "sov04dmd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov04dmd.map", RA2CampaignTrack.Soviet, 4, "Operation: Romanov on the Run", "sov05umd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov05umd.map", RA2CampaignTrack.Soviet, 5, "Operation: Escape Velocity", "sov06lmd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov06lmd.map", RA2CampaignTrack.Soviet, 6, "Operation: To the Moon", "sov07tmd.map", "movmd03", true, false, ["mapsmd03.mix"]),
			new("sov07tmd.map", RA2CampaignTrack.Soviet, 7, "Operation: Head Games", null, "movmd03", true, false, ["mapsmd03.mix"]),
		];

		public static readonly ImmutableArray<RA2CampaignMissionEntry> YurisRevengeCoopMissions =
		[
			new("c1a01md.map", RA2CampaignTrack.CooperativeAllied, 1, "Allied Co-op 1: Free Gateway", "c1a02md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C1M1", "Allies"),
			new("c1a02md.map", RA2CampaignTrack.CooperativeAllied, 2, "Allied Co-op 2: Power Surge", "c1a03md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C1M2", "Allies"),
			new("c1a03md.map", RA2CampaignTrack.CooperativeAllied, 3, "Allied Co-op 3: Fortress", null,
				"movmd03", true, true, ["multimd.mix"], "DESC:C1M3", "Allies"),

			// Yuri's Revenge Soviet Co-op (3 missions)
			new("c2s01md.map", RA2CampaignTrack.CooperativeSoviet, 1, "Soviet Co-op 1: Red Tide", "c2s02md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C2M1", "Soviets"),
			new("c2s02md.map", RA2CampaignTrack.CooperativeSoviet, 2, "Soviet Co-op 2: Iron Will", "c2s03md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C2M2", "Soviets"),
			new("c2s03md.map", RA2CampaignTrack.CooperativeSoviet, 3, "Soviet Co-op 3: Red Revolution", null,
				"movmd03", true, true, ["multimd.mix"], "DESC:C2M3", "Soviets"),

			// Yuri's Revenge Yuri Co-op (3 missions)
			new("c3y01md.map", RA2CampaignTrack.CooperativeYuri, 1, "Yuri Co-op 1: Mind Games", "c3y02md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C3M1", "Yuri"),
			new("c3y02md.map", RA2CampaignTrack.CooperativeYuri, 2, "Yuri Co-op 2: Psychic Storm", "c3y03md.map",
				"movmd03", true, true, ["multimd.mix"], "DESC:C3M2", "Yuri"),
			new("c3y03md.map", RA2CampaignTrack.CooperativeYuri, 3, "Yuri Co-op 3: Total Domination", null,
				"movmd03", true, true, ["multimd.mix"], "DESC:C3M3", "Yuri"),

			// Bonus Co-op
			new("c4w01md.map", RA2CampaignTrack.CooperativeBonus, 1, "Co-op Bonus: Twin Peaks", null,
				"movmd03", true, true, ["multimd.mix"], "DESC:C4M1", "Random"),
		];

		public static ImmutableArray<RA2CampaignMissionEntry> GetSinglePlayerMissions(bool isYurisRevenge)
		{
			return isYurisRevenge ? YurisRevengeMissions : BaseRA2Missions;
		}

		public static ImmutableArray<RA2CampaignMissionEntry> GetTrackMissions(bool isYurisRevenge, RA2CampaignTrack track)
		{
			return GetSinglePlayerMissions(isYurisRevenge)
				.Where(m => m.Track == track)
				.OrderBy(m => m.MissionNumber)
				.ToImmutableArray();
		}

		public static RA2CampaignMissionEntry FindByMapFilename(string filename, bool? isYurisRevenge = null)
		{
			if (string.IsNullOrWhiteSpace(filename))
				return null;

			var normalized = Path.GetFileName(filename.Trim());
			var pool = isYurisRevenge switch
			{
				true => YurisRevengeMissions.Concat(YurisRevengeCoopMissions),
				false => BaseRA2Missions.AsEnumerable(),
				null => BaseRA2Missions.Concat(YurisRevengeMissions).Concat(YurisRevengeCoopMissions)
			};

			return pool.FirstOrDefault(e => e.MapFilename.Equals(normalized, StringComparison.OrdinalIgnoreCase));
		}

		public static string GetCategoryForTrack(RA2CampaignTrack track)
		{
			return track switch
			{
				RA2CampaignTrack.Allied => AlliedCategory,
				RA2CampaignTrack.Soviet => SovietCategory,
				RA2CampaignTrack.BootCamp => BootCampCategory,
				_ => CooperativeCategory
			};
		}

		public static ImmutableArray<string> GetCategories(RA2CampaignMissionEntry entry)
		{
			if (entry.IsCooperative)
				return ["Official", CooperativeCategory];

			return [GetCategoryForTrack(entry.Track)];
		}

		public static string FormatOrderedMissionTitle(RA2CampaignMissionEntry entry, string resolvedName)
		{
			var clean = string.IsNullOrWhiteSpace(resolvedName) ? entry.DefaultTitle : resolvedName.Trim();
			if (entry.IsCooperative)
				return clean;

			return $"{entry.MissionNumber:D2}. {clean}";
		}

		public static Dictionary<string, RA2ResolvedMissionInfo> LoadResolvedMetadata(
			ModData modData,
			IEnumerable<RA2CampaignMissionEntry> entries,
			string missionIniName,
			CsfFile csf)
		{
			var result = new Dictionary<string, RA2ResolvedMissionInfo>(StringComparer.OrdinalIgnoreCase);
			IniFile missionIni = null;
			if (!string.IsNullOrWhiteSpace(missionIniName) && modData.DefaultFileSystem.TryOpen(missionIniName, out var iniStream))
			{
				try
				{
					using (iniStream)
					using (var utf8Stream = RA2CampaignRetailTables.DecodeWestwoodIniToUtf8Stream(iniStream))
						missionIni = new IniFile(utf8Stream);
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"RA2CampaignCatalog: failed to parse `{missionIniName}`: {ex.Message}");
				}
			}

			foreach (var entry in entries)
			{
				var section = missionIni?.GetSection(entry.MapFilename, true);
				if ((section == null || !section.Any()) && missionIni != null)
					section = missionIni.GetSection(entry.MapFilename.ToUpperInvariant(), true);

				string uiName = null;
				if (section != null && section.Contains("UIName"))
					uiName = ResolveCsfOrLiteral(csf, section.GetValue("UIName", ""));

				if (string.IsNullOrWhiteSpace(uiName) && !string.IsNullOrWhiteSpace(entry.CoopDescriptionKey))
					uiName = ResolveCsfOrLiteral(csf, entry.CoopDescriptionKey);

				var displayTitle = FormatOrderedMissionTitle(entry, uiName);

				var briefing = "";
				if (section != null && section.Contains("Briefing"))
					briefing = ResolveCsfOrLiteral(csf, section.GetValue("Briefing", ""));

				var loadMessage = "";
				if (section != null && section.Contains("LSLoadMessage"))
					loadMessage = ResolveCsfOrLiteral(csf, section.GetValue("LSLoadMessage", ""));

				var loadBriefing = "";
				if (section != null && section.Contains("LSLoadBriefing"))
					loadBriefing = ResolveCsfOrLiteral(csf, section.GetValue("LSLoadBriefing", ""));

				if (string.IsNullOrWhiteSpace(briefing))
					briefing = !string.IsNullOrWhiteSpace(loadBriefing) ? loadBriefing : displayTitle;

				result[entry.MapFilename] = new RA2ResolvedMissionInfo(
					entry,
					displayTitle,
					CleanBriefingText(briefing),
					CleanBriefingText(loadMessage),
					CleanBriefingText(loadBriefing));
			}

			return result;
		}

		public static string ResolveCsfOrLiteral(CsfFile csf, string keyOrLiteral)
		{
			if (string.IsNullOrWhiteSpace(keyOrLiteral))
				return string.Empty;

			var trimmed = keyOrLiteral.Trim();
			if (csf != null && csf.TryGetValue(trimmed, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
				return RA2CampaignRetailTables.SanitizeWestwoodText(resolved).Trim();

			return RA2CampaignRetailTables.SanitizeWestwoodText(trimmed);
		}

		public static string CleanBriefingText(string text)
		{
			if (string.IsNullOrWhiteSpace(text))
				return string.Empty;

			return text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
		}

		/// <summary>
		/// Resolves a Westwood movie stem (e.g. "A01_f00e", "S02_p01e") to a mounted OpenRA filesystem path,
		/// preferring the exact expansion/disc archive prefix so base RA2 and Yuri's Revenge movies never collide.
		/// </summary>
		public static string ResolveMoviePath(IReadOnlyFileSystem fs, string rawMovieName, string preferredPrefix, bool isYurisRevenge)
		{
			if (fs == null || string.IsNullOrWhiteSpace(rawMovieName))
				return null;

			var trimmed = rawMovieName.Trim();
			if (trimmed.Equals("<none>", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("none", StringComparison.OrdinalIgnoreCase))
				return null;

			var withExt = trimmed.EndsWith(".bik", StringComparison.OrdinalIgnoreCase)
				? trimmed
				: trimmed + ".bik";
			var lowerExt = withExt.ToLowerInvariant();
			var upperExt = withExt.ToUpperInvariant();

			var prefixes = new List<string>(4);
			if (!string.IsNullOrWhiteSpace(preferredPrefix))
				prefixes.Add(preferredPrefix);

			if (isYurisRevenge)
			{
				prefixes.Add(null);
				prefixes.Add("movmd03");
				prefixes.Add("movies01");
				prefixes.Add("movies02");
			}
			else
			{
				if (lowerExt.StartsWith('s'))
				{
					prefixes.Add("movies02");
					prefixes.Add("movies01");
				}
				else
				{
					prefixes.Add("movies01");
					prefixes.Add("movies02");
				}

				prefixes.Add(null);
			}

			var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var prefix in prefixes)
			{
				string[] variants = [lowerExt, withExt, upperExt];
				foreach (var variant in variants)
				{
					var candidate = string.IsNullOrEmpty(prefix) ? variant : $"{prefix}|{variant}";
					if (!tried.Add(candidate))
						continue;

					if (fs.Exists(candidate))
						return candidate;
				}
			}

			return null;
		}

		public static RA2CampaignDifficulty ParseDifficulty(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
				return RA2CampaignDifficulty.Normal;

			return raw.Trim().ToLowerInvariant() switch
			{
				"easy" or "0" => RA2CampaignDifficulty.Easy,
				"hard" or "difficult" or "2" => RA2CampaignDifficulty.Hard,
				_ => RA2CampaignDifficulty.Normal
			};
		}

		public static string FormatDifficultyKey(RA2CampaignDifficulty difficulty)
		{
			return difficulty switch
			{
				RA2CampaignDifficulty.Easy => "easy",
				RA2CampaignDifficulty.Hard => "hard",
				_ => "normal"
			};
		}
	}

	/// <summary>
	/// Persists campaign mission completion and difficulty unlocks inside the active SupportDir.
	/// </summary>
	public sealed class RA2CampaignProgress
	{
		const string ProgressFileName = "campaign-progress.yaml";

		static readonly Lock SyncLock = new();
		readonly Dictionary<string, HashSet<RA2CampaignDifficulty>> completed = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, HashSet<int>> globalVariablesByScope = new(StringComparer.OrdinalIgnoreCase);

		public string LastPlayedMission { get; private set; }
		public RA2CampaignDifficulty LastDifficulty { get; private set; } = RA2CampaignDifficulty.Normal;

		public static string GetProgressFilePath()
		{
			return Path.Combine(Platform.SupportDir, ProgressFileName);
		}

		public static RA2CampaignProgress Load()
		{
			var progress = new RA2CampaignProgress();
			var path = GetProgressFilePath();
			lock (SyncLock)
			{
				if (!File.Exists(path))
					return progress;

				try
				{
					var nodes = MiniYaml.FromFile(path);
					foreach (var node in nodes)
					{
						if (node.Key == "LastPlayedMission")
							progress.LastPlayedMission = node.Value.Value?.Trim();
						else if (node.Key == "LastDifficulty")
							progress.LastDifficulty = RA2CampaignCatalog.ParseDifficulty(node.Value.Value);
						else if (node.Key == "Completed")
						{
							foreach (var child in node.Value.Nodes)
							{
								var diffs = new HashSet<RA2CampaignDifficulty>();
								var raw = child.Value.Value ?? "";
								foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
									diffs.Add(RA2CampaignCatalog.ParseDifficulty(part));

								if (diffs.Count > 0)
									progress.completed[child.Key.Trim()] = diffs;
							}
						}
						else if (node.Key == "GlobalVariables")
						{
							foreach (var child in node.Value.Nodes)
							{
								var vars = new HashSet<int>();
								var raw = child.Value.Value ?? "";
								foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
								{
									if (int.TryParse(part.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var idx))
										vars.Add(idx);
								}

								if (vars.Count > 0)
									progress.globalVariablesByScope[child.Key.Trim()] = vars;
							}
						}
					}
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"RA2CampaignProgress: failed to load `{path}`: {ex.Message}");
				}
			}

			return progress;
		}

		public void MarkCompleted(string mapFilename, RA2CampaignDifficulty difficulty)
		{
			if (string.IsNullOrWhiteSpace(mapFilename))
				return;

			var normalized = Path.GetFileName(mapFilename.Trim()).ToLowerInvariant();
			if (!completed.TryGetValue(normalized, out var set))
			{
				set = [];
				completed[normalized] = set;
			}

			set.Add(difficulty);
			LastPlayedMission = normalized;
			LastDifficulty = difficulty;
		}

		public void RecordLaunched(string mapFilename, RA2CampaignDifficulty difficulty)
		{
			if (!string.IsNullOrWhiteSpace(mapFilename))
				LastPlayedMission = Path.GetFileName(mapFilename.Trim()).ToLowerInvariant();
			LastDifficulty = difficulty;
		}

		public bool IsCompleted(string mapFilename)
		{
			if (string.IsNullOrWhiteSpace(mapFilename))
				return false;

			var normalized = Path.GetFileName(mapFilename.Trim()).ToLowerInvariant();
			return completed.TryGetValue(normalized, out var set) && set.Count > 0;
		}

		public RA2CampaignDifficulty? GetHighestCompletedDifficulty(string mapFilename)
		{
			if (string.IsNullOrWhiteSpace(mapFilename))
				return null;

			var normalized = Path.GetFileName(mapFilename.Trim()).ToLowerInvariant();
			if (!completed.TryGetValue(normalized, out var set) || set.Count == 0)
				return null;

			return set.Max();
		}

		public int GetCompletedCount(bool isYurisRevenge, RA2CampaignTrack track)
		{
			return RA2CampaignCatalog.GetTrackMissions(isYurisRevenge, track)
				.Count(m => IsCompleted(m.MapFilename));
		}

		public RA2CampaignMissionEntry GetNextMissionForTrack(bool isYurisRevenge, RA2CampaignTrack track)
		{
			var missions = RA2CampaignCatalog.GetTrackMissions(isYurisRevenge, track);
			if (missions.IsDefaultOrEmpty)
				return null;

			foreach (var mission in missions)
			{
				if (!IsCompleted(mission.MapFilename))
					return mission;
			}

			return missions[0];
		}

		public bool IsUnlocked(bool isYurisRevenge, RA2CampaignMissionEntry entry)
		{
			if (entry == null || entry.MissionNumber <= 1)
				return true;

			var missions = RA2CampaignCatalog.GetTrackMissions(isYurisRevenge, entry.Track);
			var prev = missions.FirstOrDefault(m => m.MissionNumber == entry.MissionNumber - 1);
			return prev == null || IsCompleted(prev.MapFilename) || IsCompleted(entry.MapFilename);
		}

		public IReadOnlyCollection<int> GetGlobalVariables(string scopeKey)
		{
			if (string.IsNullOrWhiteSpace(scopeKey))
				return [];

			return globalVariablesByScope.TryGetValue(scopeKey.Trim(), out var set) ? set : [];
		}

		public void SetGlobalVariables(string scopeKey, IEnumerable<int> activeIndices)
		{
			if (string.IsNullOrWhiteSpace(scopeKey))
				return;

			var normalized = scopeKey.Trim();
			var set = new HashSet<int>(activeIndices ?? []);
			if (set.Count == 0)
				globalVariablesByScope.Remove(normalized);
			else
				globalVariablesByScope[normalized] = set;
		}

		public void Save()
		{
			var path = GetProgressFilePath();
			lock (SyncLock)
			{
				try
				{
					var dir = Path.GetDirectoryName(path);
					if (!string.IsNullOrEmpty(dir))
						Directory.CreateDirectory(dir);

					var completedNodes = completed
						.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
						.Select(kv => new MiniYamlNode(
							kv.Key,
							string.Join(",", kv.Value.Order().Select(RA2CampaignCatalog.FormatDifficultyKey))))
						.ToList();

					var globalNodes = globalVariablesByScope
						.Where(kv => kv.Value.Count > 0)
						.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
						.Select(kv => new MiniYamlNode(
							kv.Key,
							string.Join(",", kv.Value.Order().Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))))
						.ToList();

					var root = new List<MiniYamlNode>
					{
						new("LastPlayedMission", LastPlayedMission ?? ""),
						new("LastDifficulty", RA2CampaignCatalog.FormatDifficultyKey(LastDifficulty)),
						new("Completed", new MiniYaml("", completedNodes)),
						new("GlobalVariables", new MiniYaml("", globalNodes))
					};

					File.WriteAllText(path, root.WriteToString(), Encoding.UTF8);
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"RA2CampaignProgress: failed to save `{path}`: {ex.Message}");
				}
			}
		}
	}
}

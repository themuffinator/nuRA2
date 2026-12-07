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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Campaigns
{
	public sealed record CampaignEvaEntry(
		string Name,
		string AlliedWav,
		string RussianWav,
		string YuriWav,
		string SubtitleText,
		int Priority = 0,
		float Volume = 1.0f);

	public sealed record CampaignSoundEntry(
		string Name,
		ImmutableArray<string> WavFiles,
		float Volume,
		bool IsLooping,
		bool IsLocal);

	public sealed record CampaignWeaponEntry(
		string Name,
		int Damage,
		string Warhead);

	/// <summary>
	/// Runtime lookup tables parsed directly from the player's mounted retail rules/art/eva/sound/theme/csf/ai files.
	/// Cached per ModData so campaign loading and trigger evaluation stay fast and zero-hardcode.
	/// </summary>
	public sealed class RA2CampaignRetailTables
	{
		static readonly ConcurrentDictionary<string, RA2CampaignRetailTables> Cache = new(StringComparer.OrdinalIgnoreCase);

		public bool IsYurisRevenge { get; }
		public ImmutableArray<string> BaseCountries { get; }
		public ImmutableArray<string> BuildingTypes { get; }
		public ImmutableArray<string> VehicleTypes { get; }
		public ImmutableArray<string> InfantryTypes { get; }
		public ImmutableArray<string> AircraftTypes { get; }
		public ImmutableArray<string> TechnoTypes { get; }
		public int RevealTriggerRadius { get; }
		public int FlashFrameTime { get; }
		public ImmutableArray<string> SuperWeaponTypes { get; }
		public ImmutableArray<string> Animations { get; }
		public ImmutableArray<string> Movies { get; }
		public ImmutableArray<string> SoundList { get; }
		public ImmutableArray<CampaignWeaponEntry> WeaponTypes { get; }
		public ImmutableDictionary<string, Color> Colors { get; }
		public ImmutableDictionary<string, string> CountrySides { get; }
		public ImmutableDictionary<string, CampaignEvaEntry> EvaDialogs { get; }
		public ImmutableDictionary<string, CampaignSoundEntry> Sounds { get; }
		public ImmutableDictionary<string, string> Themes { get; }
		public ImmutableArray<string> ThemeNames { get; }
		public ImmutableDictionary<string, CampaignTaskForceDef> GlobalTaskForces { get; }
		public ImmutableDictionary<string, CampaignScriptDef> GlobalScripts { get; }
		public ImmutableArray<string> GlobalOrderedScriptIds { get; }
		public ImmutableDictionary<string, CampaignTeamTypeDef> GlobalTeamTypes { get; }
		public ImmutableArray<string> GlobalOrderedTeamIds { get; }
		public ImmutableArray<CampaignAITriggerDef> GlobalAITriggers { get; }
		public CsfFile Csf { get; }

		RA2CampaignRetailTables(
			bool isYurisRevenge,
			ImmutableArray<string> baseCountries,
			ImmutableArray<string> buildingTypes,
			ImmutableArray<string> vehicleTypes,
			ImmutableArray<string> infantryTypes,
			ImmutableArray<string> aircraftTypes,
			ImmutableArray<string> technoTypes,
			int revealTriggerRadius,
			int flashFrameTime,
			ImmutableArray<string> superWeaponTypes,
			ImmutableArray<string> animations,
			ImmutableArray<string> movies,
			ImmutableArray<string> soundList,
			ImmutableArray<CampaignWeaponEntry> weaponTypes,
			ImmutableDictionary<string, Color> colors,
			ImmutableDictionary<string, string> countrySides,
			ImmutableDictionary<string, CampaignEvaEntry> evaDialogs,
			ImmutableDictionary<string, CampaignSoundEntry> sounds,
			ImmutableDictionary<string, string> themes,
			ImmutableArray<string> themeNames,
			ImmutableDictionary<string, CampaignTaskForceDef> globalTaskForces,
			ImmutableDictionary<string, CampaignScriptDef> globalScripts,
			ImmutableArray<string> globalOrderedScriptIds,
			ImmutableDictionary<string, CampaignTeamTypeDef> globalTeamTypes,
			ImmutableArray<string> globalOrderedTeamIds,
			ImmutableArray<CampaignAITriggerDef> globalAITriggers,
			CsfFile csf)
		{
			IsYurisRevenge = isYurisRevenge;
			BaseCountries = baseCountries;
			BuildingTypes = buildingTypes;
			VehicleTypes = vehicleTypes;
			InfantryTypes = infantryTypes;
			AircraftTypes = aircraftTypes;
			TechnoTypes = technoTypes;
			RevealTriggerRadius = revealTriggerRadius;
			FlashFrameTime = flashFrameTime;
			SuperWeaponTypes = superWeaponTypes;
			Animations = animations;
			Movies = movies;
			SoundList = soundList;
			WeaponTypes = weaponTypes;
			Colors = colors;
			CountrySides = countrySides;
			EvaDialogs = evaDialogs;
			Sounds = sounds;
			Themes = themes;
			ThemeNames = themeNames;
			GlobalTaskForces = globalTaskForces;
			GlobalScripts = globalScripts;
			GlobalOrderedScriptIds = globalOrderedScriptIds;
			GlobalTeamTypes = globalTeamTypes;
			GlobalOrderedTeamIds = globalOrderedTeamIds;
			GlobalAITriggers = globalAITriggers;
			Csf = csf;
		}

		public static RA2CampaignRetailTables GetOrLoad(ModData modData, bool isYurisRevenge)
		{
			if (modData == null)
				return LoadInternal(null, isYurisRevenge);

			var key = $"{modData.Manifest.Id}:{(isYurisRevenge ? "yr" : "ra2")}";
			if (Cache.TryGetValue(key, out var cached) && !cached.SoundList.IsDefaultOrEmpty)
				return cached;

			var loaded = LoadInternal(modData, isYurisRevenge);
			if (!loaded.SoundList.IsDefaultOrEmpty)
				Cache[key] = loaded;

			return loaded;
		}

		public static void ClearCache()
		{
			Cache.Clear();
		}

		static RA2CampaignRetailTables LoadInternal(ModData modData, bool isYurisRevenge)
		{
			var rulesIni = TryLoadIni(modData, isYurisRevenge ? "rulesmd.ini" : "rules.ini")
				?? TryLoadIni(modData, "rules.ini");
			var artIni = TryLoadIni(modData, isYurisRevenge ? "artmd.ini" : "art.ini")
				?? TryLoadIni(modData, "art.ini");
			var evaIni = TryLoadIni(modData, isYurisRevenge ? "evamd.ini" : "eva.ini")
				?? TryLoadIni(modData, "eva.ini");
			var soundIni = TryLoadIni(modData, isYurisRevenge ? "soundmd.ini" : "sound.ini")
				?? TryLoadIni(modData, "sound.ini");
			var themeIni = TryLoadIni(modData, isYurisRevenge ? "thememd.ini" : "theme.ini")
				?? TryLoadIni(modData, "theme.ini");
			var aiIni = TryLoadIni(modData, isYurisRevenge ? "aimd.ini" : "ai.ini")
				?? TryLoadIni(modData, "ai.ini");

			var csf = new CsfFile();
			TryLoadCsf(modData, "ra2.csf", csf);
			if (isYurisRevenge)
				TryLoadCsf(modData, "ra2md.csf", csf);

			var baseCountries = ParseOrderedList(rulesIni, "Countries");
			if (baseCountries.IsDefaultOrEmpty)
			{
				baseCountries = isYurisRevenge
					? ["Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs",
						"Confederation", "Russians", "YuriCountry", "GDI", "Nod", "Neutral", "Special"]
					: ["Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs",
						"Confederation", "Russians", "GDI", "Nod", "Neutral", "Special"];
			}

			var buildingTypes = ParseOrderedList(rulesIni, "BuildingTypes");
			var vehicleTypes = ParseOrderedList(rulesIni, "VehicleTypes");
			var infantryTypes = ParseOrderedList(rulesIni, "InfantryTypes");
			var aircraftTypes = ParseOrderedList(rulesIni, "AircraftTypes");
			var technoTypes = BuildDeduplicatedTechnoTypes(buildingTypes, vehicleTypes, aircraftTypes, infantryTypes);
			var generalSection = rulesIni?.GetSection("General", true);
			var revealTriggerRadius = ParseIntOrDefault(StripInlineComment(generalSection?.GetValue("RevealTriggerRadius", "")), 9);
			var flashFrameTime = ParseIntOrDefault(StripInlineComment(generalSection?.GetValue("FlashFrameTime", "")), 7);
			var superWeaponTypes = ParseOrderedList(rulesIni, "SuperWeaponTypes");
			var animations = ParseOrderedList(rulesIni, "Animations");
			var movies = ParseOrderedList(artIni, "Movies");
			var soundList = ParseOrderedList(soundIni, "SoundList");
			var weaponTypes = ParseWeapons(rulesIni);
			var colors = ParseColors(rulesIni);
			var countrySides = ParseSides(rulesIni);
			var evaDialogs = ParseEvaDialogs(evaIni);
			var sounds = ParseSounds(soundIni);
			var themes = ParseThemes(themeIni);
			var themeNames = ParseOrderedList(themeIni, "Themes");

			var globalTaskForces = aiIni != null
				? CampaignMissionData.ParseTaskForces(aiIni)
				: [];
			var (globalScripts, globalOrderedScriptIds) = aiIni != null
				? CampaignMissionData.ParseScriptsWithOrder(aiIni)
				: (ImmutableDictionary<string, CampaignScriptDef>.Empty, ImmutableArray<string>.Empty);
			var (globalTeamTypes, globalOrderedTeamIds) = aiIni != null
				? CampaignMissionData.ParseTeamTypesWithOrder(aiIni)
				: (ImmutableDictionary<string, CampaignTeamTypeDef>.Empty, ImmutableArray<string>.Empty);
			var globalAITriggers = aiIni != null
				? CampaignMissionData.ParseAITriggers(aiIni)
				: [];

			return new RA2CampaignRetailTables(
				isYurisRevenge,
				baseCountries,
				buildingTypes,
				vehicleTypes,
				infantryTypes,
				aircraftTypes,
				technoTypes,
				revealTriggerRadius,
				flashFrameTime,
				superWeaponTypes,
				animations,
				movies,
				soundList,
				weaponTypes,
				colors,
				countrySides,
				evaDialogs,
				sounds,
				themes,
				themeNames,
				globalTaskForces,
				globalScripts,
				globalOrderedScriptIds,
				globalTeamTypes,
				globalOrderedTeamIds,
				globalAITriggers,
				csf);
		}

		static IniFile TryLoadIni(ModData modData, string filename)
		{
			if (modData?.DefaultFileSystem == null || !modData.DefaultFileSystem.TryOpen(filename, out var stream))
				return null;

			try
			{
				using (stream)
				using (var utf8Stream = DecodeWestwoodIniToUtf8Stream(stream))
					return new IniFile(utf8Stream);
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2CampaignRetailTables: failed to parse `{filename}`: {ex.Message}");
				return null;
			}
		}

		/// <summary>
		/// Decodes a Westwood single-byte Windows-1252 INI stream into clean UTF-8 bytes so punctuation such as
		/// ellipsis (0x85), smart quotes (0x91-0x94), and dashes (0x96-0x97) never render as replacement glyphs.
		/// </summary>
		public static MemoryStream DecodeWestwoodIniToUtf8Stream(Stream stream)
		{
			using var rawMs = new MemoryStream();
			stream.CopyTo(rawMs);
			var raw = rawMs.ToArray();
			var sb = new StringBuilder(raw.Length + 32);

			foreach (var b in raw)
			{
				switch (b)
				{
					case 0x85: sb.Append("..."); break;
					case 0x91:
					case 0x92: sb.Append('\''); break;
					case 0x93:
					case 0x94: sb.Append('"'); break;
					case 0x95: sb.Append('*'); break;
					case 0x96: sb.Append('-'); break;
					case 0x97: sb.Append(" - "); break;
					case 0xA0: sb.Append(' '); break;
					default:
						if (b < 0x80 || b >= 0xA1)
							sb.Append((char)b);
						else
							sb.Append(' ');
						break;
				}
			}

			return new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString()));
		}

		/// <summary>
		/// Normalizes Westwood CSF/INI text so zero-extended Windows-1252 C1 codepoints (e.g. U+0085 ellipsis)
		/// and typographic glyphs missing from compact fonts display cleanly with zero replacement characters.
		/// </summary>
		public static string SanitizeWestwoodText(string text)
		{
			if (string.IsNullOrEmpty(text))
				return string.Empty;

			var sb = new StringBuilder(text.Length);
			foreach (var ch in text)
			{
				switch (ch)
				{
					case '\u0085':
					case '\u2026':
						sb.Append("...");
						break;
					case '\u0091':
					case '\u0092':
					case '\u2018':
					case '\u2019':
						sb.Append('\'');
						break;
					case '\u0093':
					case '\u0094':
					case '\u201C':
					case '\u201D':
						sb.Append('"');
						break;
					case '\u0096':
					case '\u2013':
						sb.Append('-');
						break;
					case '\u0097':
					case '\u2014':
						sb.Append(" - ");
						break;
					case '\u00A0':
						sb.Append(' ');
						break;
					case '\uFFFD':
						sb.Append("...");
						break;
					default:
						if (ch >= 0x20 && !(ch >= 0x7F && ch <= 0x9F))
							sb.Append(ch);
						else if (ch is '\r' or '\n' or '\t')
							sb.Append(ch);
						break;
				}
			}

			return sb.ToString();
		}

		static void TryLoadCsf(ModData modData, string filename, CsfFile csf)
		{
			if (modData?.DefaultFileSystem == null || !modData.DefaultFileSystem.TryOpen(filename, out var stream))
				return;

			try
			{
				using (stream)
					csf.Load(stream, overwriteExisting: true);
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2CampaignRetailTables: failed to parse `{filename}`: {ex.Message}");
			}
		}

		static ImmutableArray<string> ParseOrderedList(IniFile ini, string sectionName)
		{
			if (ini == null)
				return [];

			var section = ini.GetSection(sectionName, true);
			if (section == null || !section.Any())
				return [];

			var list = new List<string>();
			foreach (var kv in section)
			{
				var val = StripInlineComment(kv.Value);
				if (!string.IsNullOrEmpty(val))
					list.Add(val);
			}

			return list.ToImmutableArray();
		}

		static ImmutableDictionary<string, Color> ParseColors(IniFile rulesIni)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, Color>(StringComparer.OrdinalIgnoreCase);

			// Built-in fallback palette matching retail RA2/YR [Colors]
			builder["LightGold"] = Color.FromArgb(255, 224, 96);
			builder["Gold"] = Color.FromArgb(242, 212, 24);
			builder["LightGrey"] = Color.FromArgb(240, 240, 240);
			builder["Grey"] = Color.FromArgb(131, 131, 131);
			builder["Red"] = Color.FromArgb(184, 96, 48);
			builder["DarkRed"] = Color.FromArgb(242, 24, 24);
			builder["Orange"] = Color.FromArgb(242, 148, 24);
			builder["Magenta"] = Color.FromArgb(255, 102, 210);
			builder["Purple"] = Color.FromArgb(164, 60, 212);
			builder["LightBlue"] = Color.FromArgb(112, 224, 255);
			builder["DarkBlue"] = Color.FromArgb(40, 112, 240);
			builder["NeonBlue"] = Color.FromArgb(128, 128, 255);
			builder["Green"] = Color.FromArgb(40, 220, 80);
			builder["DarkGreen"] = Color.FromArgb(28, 148, 56);
			builder["Yellow"] = Color.FromArgb(242, 232, 32);
			builder["White"] = Color.FromArgb(236, 236, 236);

			var section = rulesIni?.GetSection("Colors", true);
			if (section != null)
			{
				foreach (var kv in section)
				{
					var val = StripInlineComment(kv.Value);
					var parts = val.Split(',', StringSplitOptions.RemoveEmptyEntries);
					if (parts.Length >= 3
						&& int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
						&& int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)
						&& int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
					{
						builder[kv.Key.Trim()] = WestwoodHsvToRgb(h, s, v);
					}
				}
			}

			return builder.ToImmutable();
		}

		public static Color WestwoodHsvToRgb(int h255, int s255, int v255)
		{
			var h = Math.Clamp(h255, 0, 255) / 255f;
			var s = Math.Clamp(s255, 0, 255) / 255f;
			var v = Math.Clamp(v255, 0, 255) / 255f;

			if (s <= 0.001f)
			{
				var gray = (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);
				return Color.FromArgb(gray, gray, gray);
			}

			var sector = h * 6f;
			var i = (int)Math.Floor(sector);
			var f = sector - i;
			var p = v * (1f - s);
			var q = v * (1f - s * f);
			var t = v * (1f - s * (1f - f));

			float r, g, b;
			switch (i % 6)
			{
				case 0: r = v; g = t; b = p; break;
				case 1: r = q; g = v; b = p; break;
				case 2: r = p; g = v; b = t; break;
				case 3: r = p; g = q; b = v; break;
				case 4: r = t; g = p; b = v; break;
				default: r = v; g = p; b = q; break;
			}

			return Color.FromArgb(
				Math.Clamp((int)Math.Round(r * 255f), 0, 255),
				Math.Clamp((int)Math.Round(g * 255f), 0, 255),
				Math.Clamp((int)Math.Round(b * 255f), 0, 255));
		}

		static ImmutableDictionary<string, string> ParseSides(IniFile rulesIni)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
			var section = rulesIni?.GetSection("Sides", true);
			if (section != null)
			{
				foreach (var kv in section)
				{
					var sideName = kv.Key.Trim();
					var countries = StripInlineComment(kv.Value).Split(',', StringSplitOptions.RemoveEmptyEntries);
					foreach (var country in countries)
					{
						var c = country.Trim();
						if (!string.IsNullOrEmpty(c))
							builder[c] = sideName;
					}
				}
			}

			return builder.ToImmutable();
		}

		static ImmutableDictionary<string, CampaignEvaEntry> ParseEvaDialogs(IniFile evaIni)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignEvaEntry>(StringComparer.OrdinalIgnoreCase);
			if (evaIni == null)
				return builder.ToImmutable();

			foreach (var section in evaIni.Sections)
			{
				if (section.Name.Equals("DialogList", StringComparison.OrdinalIgnoreCase))
					continue;

				var allied = StripInlineComment(section.GetValue("Allied", ""));
				var russian = StripInlineComment(section.GetValue("Russian", ""));
				var yuri = StripInlineComment(section.GetValue("Yuri", ""));
				var text = SanitizeWestwoodText(section.GetValue("Text", "").Trim());
				if (string.IsNullOrEmpty(allied) && string.IsNullOrEmpty(russian) && string.IsNullOrEmpty(yuri) && string.IsNullOrEmpty(text))
					continue;

				var rawPriority = StripInlineComment(section.GetValue("Priority", ""));
				var priority = rawPriority.ToUpperInvariant() switch
				{
					"CRITICAL" => 2,
					"IMPORTANT" => 1,
					_ => 0
				};

				var volume = 1.0f;
				if (int.TryParse(StripInlineComment(section.GetValue("Volume", "100")), NumberStyles.Integer, CultureInfo.InvariantCulture, out var evaVol))
					volume = Math.Clamp(evaVol / 100f, 0.1f, 1.5f);

				builder[section.Name.Trim()] = new CampaignEvaEntry(section.Name.Trim(), allied, russian, yuri, text, priority, volume);
			}

			return builder.ToImmutable();
		}

		static ImmutableDictionary<string, CampaignSoundEntry> ParseSounds(IniFile soundIni)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignSoundEntry>(StringComparer.OrdinalIgnoreCase);
			if (soundIni == null)
				return builder.ToImmutable();

			foreach (var section in soundIni.Sections)
			{
				if (section.Name.Equals("SoundList", StringComparison.OrdinalIgnoreCase)
					|| section.Name.Equals("Defaults", StringComparison.OrdinalIgnoreCase))
					continue;

				var rawSounds = StripInlineComment(section.GetValue("Sounds", ""));
				if (string.IsNullOrEmpty(rawSounds))
					continue;

				var wavs = rawSounds
					.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries)
					.Select(s => s.Trim())
					.Where(s => !string.IsNullOrEmpty(s))
					.ToImmutableArray();
				if (wavs.Length == 0)
					continue;

				// Retail RA2 maps sound.ini Volume=0..100 through DirectSound's logarithmic curve (0x816380),
				// so low ambient values (30-40) sit softly behind speech instead of competing at linear gain.
				var volume = 0.70f;
				if (int.TryParse(StripInlineComment(section.GetValue("Volume", "80")), NumberStyles.Integer, CultureInfo.InvariantCulture, out var volInt))
				{
					var norm = Math.Clamp(volInt / 100f, 0.05f, 1.5f);
					volume = norm <= 1f ? MathF.Pow(norm, 1.6f) : norm;
				}

				var control = StripInlineComment(section.GetValue("Control", ""));
				var type = StripInlineComment(section.GetValue("Type", ""));
				var isLooping = control.Contains("loop", StringComparison.OrdinalIgnoreCase)
					|| control.Contains("ambient", StringComparison.OrdinalIgnoreCase);
				var isLocal = type.Contains("local", StringComparison.OrdinalIgnoreCase);

				builder[section.Name.Trim()] = new CampaignSoundEntry(section.Name.Trim(), wavs, volume, isLooping, isLocal);
			}

			return builder.ToImmutable();
		}

		static ImmutableDictionary<string, string> ParseThemes(IniFile themeIni)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
			if (themeIni == null)
				return builder.ToImmutable();

			foreach (var section in themeIni.Sections)
			{
				if (section.Name.Equals("Themes", StringComparison.OrdinalIgnoreCase))
					continue;

				var sound = StripInlineComment(section.GetValue("Sound", ""));
				if (!string.IsNullOrEmpty(sound))
					builder[section.Name.Trim()] = sound;
			}

			return builder.ToImmutable();
		}

		public static string StripInlineComment(string raw)
		{
			if (string.IsNullOrEmpty(raw))
				return string.Empty;

			var idx = raw.IndexOf(';');
			return (idx >= 0 ? raw[..idx] : raw).Trim();
		}

		public string ResolveBuildingType(int index)
		{
			return index >= 0 && index < BuildingTypes.Length ? BuildingTypes[index].ToLowerInvariant() : null;
		}

		public string ResolveVehicleType(int index)
		{
			return index >= 0 && index < VehicleTypes.Length ? VehicleTypes[index].ToLowerInvariant() : null;
		}

		public string ResolveInfantryType(int index)
		{
			return index >= 0 && index < InfantryTypes.Length ? InfantryTypes[index].ToLowerInvariant() : null;
		}

		public string ResolveAircraftType(int index)
		{
			return index >= 0 && index < AircraftTypes.Length ? AircraftTypes[index].ToLowerInvariant() : null;
		}

		/// <summary>
		/// Resolves a Westwood TechnoType specifier from Action 115 (FlashCameo):
		/// Base RA2 maps store a numeric index into TechnoTypeClass::Array (BuildingTypes + VehicleTypes + AircraftTypes + InfantryTypes),
		/// whereas Yuri's Revenge maps store the INI type string directly (e.g. BFRT, GAROBO, ROBO).
		/// </summary>
		public string ResolveTechnoType(string nameOrIndex)
		{
			if (string.IsNullOrWhiteSpace(nameOrIndex))
				return null;

			var trimmed = nameOrIndex.Trim();
			if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
				return idx >= 0 && idx < TechnoTypes.Length ? TechnoTypes[idx].ToLowerInvariant() : null;

			return trimmed.ToLowerInvariant();
		}

		static ImmutableArray<string> BuildDeduplicatedTechnoTypes(
			ImmutableArray<string> buildingTypes,
			ImmutableArray<string> vehicleTypes,
			ImmutableArray<string> aircraftTypes,
			ImmutableArray<string> infantryTypes)
		{
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var builder = ImmutableArray.CreateBuilder<string>();

			void AddRange(ImmutableArray<string> source)
			{
				if (source.IsDefaultOrEmpty)
					return;

				foreach (var item in source)
				{
					if (!string.IsNullOrWhiteSpace(item) && seen.Add(item))
						builder.Add(item);
				}
			}

			// Retail TechnoTypeClass::Array registration order (rules.ini / rulesmd.ini):
			// BuildingTypes -> VehicleTypes -> AircraftTypes -> InfantryTypes (deduplicated)
			AddRange(buildingTypes);
			AddRange(vehicleTypes);
			AddRange(aircraftTypes);
			AddRange(infantryTypes);

			return builder.ToImmutable();
		}

		static int ParseIntOrDefault(string raw, int fallback)
		{
			return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
		}

		public string ResolveMovieByIndex(int index)
		{
			return index >= 0 && index < Movies.Length ? Movies[index] : null;
		}

		static ImmutableArray<CampaignWeaponEntry> ParseWeapons(IniFile rulesIni)
		{
			if (rulesIni == null)
				return [];

			var list = new List<CampaignWeaponEntry>();
			foreach (var section in rulesIni.Sections)
			{
				if (!section.Contains("Damage") || !section.Contains("Warhead"))
					continue;

				var rawDamage = StripInlineComment(section.GetValue("Damage", "0"));
				if (!int.TryParse(rawDamage, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dmg))
					continue;

				var warhead = StripInlineComment(section.GetValue("Warhead", ""));
				list.Add(new CampaignWeaponEntry(section.Name.Trim(), dmg, warhead));
			}

			return list.ToImmutableArray();
		}

		public string ResolveSuperWeaponName(int index)
		{
			return index >= 0 && index < SuperWeaponTypes.Length ? SuperWeaponTypes[index] : null;
		}

		public string ResolveAnimationName(int index)
		{
			return index >= 0 && index < Animations.Length ? Animations[index] : null;
		}

		public string ResolveSoundByIndex(int index)
		{
			return index >= 0 && index < SoundList.Length ? SoundList[index] : null;
		}

		public CampaignWeaponEntry ResolveWeaponByIndex(int index)
		{
			return index >= 0 && index < WeaponTypes.Length ? WeaponTypes[index] : null;
		}

		public bool TryResolveMusicTrack(
			string rawTheme,
			IReadOnlyDictionary<string, MusicInfo> rulesMusic,
			out string musicKey,
			out MusicInfo musicInfo,
			out bool stopRequested,
			out bool pickAnother)
		{
			musicKey = null;
			musicInfo = null;
			stopRequested = false;
			pickAnother = false;

			if (string.IsNullOrWhiteSpace(rawTheme))
				return false;

			var trimmed = rawTheme.Trim();
			if (trimmed.Equals("No theme", StringComparison.OrdinalIgnoreCase)
				|| trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)
				|| trimmed.Equals("<none>", StringComparison.OrdinalIgnoreCase)
				|| trimmed.Equals("Quiet", StringComparison.OrdinalIgnoreCase)
				|| trimmed == "-1"
				|| trimmed == "-3")
			{
				stopRequested = true;
				return true;
			}

			if (trimmed == "-2")
			{
				pickAnother = true;
				return true;
			}

			if (rulesMusic == null || rulesMusic.Count == 0)
				return false;

			if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var themeIndex)
				&& themeIndex >= 0 && themeIndex < ThemeNames.Length)
				trimmed = ThemeNames[themeIndex];

			var soundStem = Themes.TryGetValue(trimmed, out var mapped) ? mapped : trimmed;
			var bareStem = Path.GetFileNameWithoutExtension(soundStem);

			// 1. Exact key match (case-insensitive) on mapped Sound= stem or raw theme name
			foreach (var kv in rulesMusic)
			{
				if (kv.Key.Equals(bareStem, StringComparison.OrdinalIgnoreCase)
					|| kv.Key.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
				{
					musicKey = kv.Key;
					musicInfo = kv.Value;
					return true;
				}
			}

			// 2. Filename match (with or without extension) on mapped Sound= stem
			foreach (var kv in rulesMusic)
			{
				var fileStem = Path.GetFileNameWithoutExtension(kv.Value.Filename);
				if (kv.Value.Filename.Equals(soundStem, StringComparison.OrdinalIgnoreCase)
					|| fileStem.Equals(bareStem, StringComparison.OrdinalIgnoreCase))
				{
					musicKey = kv.Key;
					musicInfo = kv.Value;
					return true;
				}
			}

			// 3. Exact or space/punctuation-normalized Title match (e.g. "EagleHunter" -> "Eagle Hunter", "DefendTheBase" -> "Defend the Base")
			var normalizedQuery = NormalizeAlphanumeric(trimmed);
			foreach (var kv in rulesMusic)
			{
				if (kv.Value.Title.Equals(trimmed, StringComparison.OrdinalIgnoreCase)
					|| (!string.IsNullOrEmpty(normalizedQuery)
						&& NormalizeAlphanumeric(kv.Value.Title).Equals(normalizedQuery, StringComparison.OrdinalIgnoreCase)))
				{
					musicKey = kv.Key;
					musicInfo = kv.Value;
					return true;
				}
			}

			return false;
		}

		static string NormalizeAlphanumeric(string text)
		{
			if (string.IsNullOrEmpty(text))
				return string.Empty;

			var sb = new StringBuilder(text.Length);
			for (var i = 0; i < text.Length; i++)
			{
				var c = text[i];
				if (char.IsLetterOrDigit(c))
					sb.Append(char.ToLowerInvariant(c));
			}

			return sb.ToString();
		}
	}

	public sealed record CampaignHouseDef(
		string Name,
		string CountryName,
		int CountryIndex,
		string OpenRAFaction,
		string Side,
		Color Color,
		int Credits,
		int TechLevel,
		int IQ,
		string Edge,
		bool PlayerControl,
		ImmutableArray<string> Allies,
		ImmutableArray<(string BuildingType, CPos Cell)> BaseNodes);

	public sealed record CampaignVariableDef(int Index, string Name, bool InitialValue);

	public sealed record CampaignTagDef(string Id, int Persistence, string Name, string TriggerId);

	public sealed record CampaignEventDef(
		int TypeId,
		int ParamKind,
		int ParamValue,
		string TeamId,
		string StringParam);

	public sealed record CampaignActionDef(
		int TypeId,
		int ParamKind,
		int IntParam,
		string StringParam,
		int ExtraParam1,
		int ExtraParam2,
		int ExtraParam3,
		int ExtraParam4,
		string TailParam,
		int WaypointIndex);

	public sealed record CampaignTriggerDef(
		string Id,
		string HouseOrCountry,
		string AttachedTriggerId,
		string Name,
		bool InitiallyDisabled,
		bool Easy,
		bool Normal,
		bool Hard,
		ImmutableArray<CampaignEventDef> Events,
		ImmutableArray<CampaignActionDef> Actions);

	public sealed record CampaignTaskForceDef(
		string Id,
		string Name,
		int Group,
		ImmutableArray<(int Count, string ActorType)> Entries);

	public sealed record CampaignScriptStep(int OpCode, int Param);

	public sealed record CampaignScriptDef(
		string Id,
		string Name,
		ImmutableArray<CampaignScriptStep> Steps);

	public sealed record CampaignTeamTypeDef(
		string Id,
		string Name,
		string House,
		string TaskForceId,
		string ScriptId,
		string TagId,
		int Waypoint,
		int TransportWaypoint,
		int Max,
		int Priority,
		int VeteranLevel,
		int Group,
		bool Full,
		bool Loadable,
		bool Reinforce,
		bool Autocreate,
		bool Prebuild,
		bool Recruiter,
		bool LooseRecruit,
		bool Aggressive,
		bool Suicide,
		bool Droppod,
		bool OnTransOnly,
		bool TransportsReturnOnUnload,
		bool AreTeamMembersRecruitable,
		bool IsBaseDefense,
		bool OnlyTargetHouseEnemy,
		bool UseTransportOrigin,
		int MindControlDecision = 0,
		bool AvoidThreats = false,
		bool GuardSlower = false,
		bool Whiner = false,
		bool Annoyance = false);

	public sealed record CampaignAITriggerDef(
		string Id,
		string Name,
		string Team1Id,
		string OwnerHouse,
		int TechLevel,
		int ConditionType,
		string ComparisonObject,
		int Comparator,
		int Threshold,
		double Weight,
		double MinWeight,
		double MaxWeight,
		int Side,
		bool IsBaseDefense,
		string Team2Id,
		bool Easy,
		bool Normal,
		bool Hard,
		bool InitiallyEnabled);

	public sealed record CampaignActorBinding(
		string ActorKey,
		string Category,
		string OwnerHouse,
		string ActorType,
		CPos Cell,
		string TagId,
		string InitialMission,
		int Veterancy,
		int Group,
		bool Sellable,
		bool Rebuild,
		bool Powered);

	public sealed record CampaignSpecialFlags(
		bool DestroyableBridges,
		bool MCVDeploy,
		bool TiberiumGrows,
		bool FogOfWar,
		bool InitialVeteran,
		bool HarvesterImmune);

	public sealed record CampaignBasicInfo(
		string Name,
		string PlayerHouse,
		string BriefingKey,
		string Theme,
		string IntroMovie,
		string BriefMovie,
		string WinMovie,
		string LoseMovie,
		string ActionMovie,
		string PostScoreMovie,
		bool FreeRadar,
		bool EndOfGame,
		bool IgnoreGlobalAITriggers,
		int InitTime,
		int CarryOverCap,
		int HomeCell = 98,
		int AltHomeCell = -1);

	/// <summary>
	/// Complete parsed representation of a retail Westwood RA2/YR campaign mission (.map INI).
	/// </summary>
	public sealed class CampaignMissionData
	{
		public CampaignBasicInfo Basic { get; init; }
		public CampaignSpecialFlags SpecialFlags { get; init; }
		public int RevealTriggerRadius { get; init; } = 9;
		public int2 FullSize { get; init; }
		public ImmutableArray<string> CountriesByIndex { get; init; }
		public ImmutableArray<CampaignHouseDef> Houses { get; init; }
		public ImmutableDictionary<string, CampaignHouseDef> HousesByName { get; init; }
		public ImmutableDictionary<int, CPos> Waypoints { get; init; }
		public ImmutableDictionary<int, int2> RawWaypoints { get; init; }
		public ImmutableArray<CampaignVariableDef> Variables { get; init; }
		public ImmutableDictionary<string, CampaignTagDef> Tags { get; init; }
		public ImmutableDictionary<string, CampaignTriggerDef> Triggers { get; init; }
		public ImmutableArray<CampaignTriggerDef> OrderedTriggers { get; init; }
		public ImmutableDictionary<CPos, ImmutableArray<string>> CellTags { get; init; }
		public ImmutableDictionary<CPos, int2> RawCellTagCoords { get; init; }
		public ImmutableDictionary<string, CampaignTaskForceDef> TaskForces { get; init; }
		public ImmutableDictionary<string, CampaignScriptDef> Scripts { get; init; }
		public ImmutableArray<string> OrderedScriptIds { get; init; }
		public ImmutableDictionary<string, CampaignTeamTypeDef> TeamTypes { get; init; }
		public ImmutableArray<string> OrderedTeamIds { get; init; }
		public ImmutableArray<CampaignAITriggerDef> AITriggers { get; init; }
		public ImmutableDictionary<string, CampaignActorBinding> ActorBindingsByKey { get; init; }

		/// <summary>
		/// Decodes a Westwood base-26 waypoint code ("A"=0, "Z"=25, "AA"=26, "AB"=27, "CC"=80, etc.).
		/// </summary>
		public static int ParseWaypointCode(string code)
		{
			if (string.IsNullOrWhiteSpace(code))
				return -1;

			var trimmed = code.Trim();
			if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
				return numeric;

			var upper = trimmed.ToUpperInvariant();
			var result = 0;
			for (var i = 0; i < upper.Length; i++)
			{
				var c = upper[i];
				if (c < 'A' || c > 'Z')
					return -1;

				if (i == 0)
					result = c - 'A';
				else
					result = (result + 1) * 26 + (c - 'A');
			}

			return result;
		}

		public static CPos DecodeWestwoodCell(int rx, int ry, int mapWidthWithoutCordon, MapGridType gridType)
		{
			const int CordonLeft = 1;
			const int CordonTop = 16;
			var dx = rx - ry + mapWidthWithoutCordon - 1;
			var dy = rx + ry - mapWidthWithoutCordon - 1;
			var mpos = new MPos(CordonLeft + (dx + CordonTop % 2) / 2, CordonTop + dy);
			return mpos.ToCPos(gridType);
		}

		public static int2 EncodeWestwoodCell(CPos cell, int mapWidthWithoutCordon, MapGridType gridType)
		{
			const int CordonLeft = 1;
			const int CordonTop = 16;
			var mpos = cell.ToMPos(gridType);
			var dy = mpos.V - CordonTop;
			var dx = (mpos.U - CordonLeft) * 2 + (dy & 1);
			var rx = (dx + dy) / 2 + 1;
			var ry = (dy - dx) / 2 + mapWidthWithoutCordon;
			return new int2(rx, ry);
		}

		public CampaignScriptDef ResolveScriptByIndex(int index)
		{
			if (index < 0 || index >= OrderedScriptIds.Length)
				return null;

			return Scripts.TryGetValue(OrderedScriptIds[index], out var script) ? script : null;
		}

		public CampaignTeamTypeDef ResolveTeamByIndex(int index)
		{
			if (index < 0 || index >= OrderedTeamIds.Length)
				return null;

			return TeamTypes.TryGetValue(OrderedTeamIds[index], out var team) ? team : null;
		}

		public static string MapCountryToOpenRAFaction(string countryOrParent, string side, bool isYurisRevenge)
		{
			var canonicalSide = MapCountryToCanonicalSide(countryOrParent, side, isYurisRevenge);
			var key = (countryOrParent ?? "").Trim().ToLowerInvariant();
			var (countryFaction, countrySide) = key switch
			{
				"americans" or "america" or "gdi" or "allies" => ("america", "Allies"),
				"alliance" or "korea" or "koreans" => ("korea", "Allies"),
				"french" or "france" => ("france", "Allies"),
				"germans" or "germany" => ("germany", "Allies"),
				"british" or "england" => ("england", "Allies"),
				"russians" or "russian" or "russia" or "ussr" or "nod" or "soviet" or "soviets" or "sovietunion" => ("russia", "Soviets"),
				"confederation" or "cuba" => ("cuba", "Soviets"),
				"africans" or "libya" => ("libya", "Soviets"),
				"arabs" or "iraq" => ("iraq", "Soviets"),
				"yuricountry" or "yuri" or "yuris" or "psi" => (isYurisRevenge ? "yuri" : "russia", isYurisRevenge ? "Yuri" : "Soviets"),
				_ => (null, null)
			};

			// An explicit Side= on a custom map country (e.g. sov01t.map [Player] ParentCountry=Americans + Side=Nod)
			// overrides ParentCountry's side in retail ra2.exe/gamemd.exe.
			if (countryFaction != null && (canonicalSide == "Civilian" || canonicalSide == countrySide))
				return countryFaction;

			return canonicalSide switch
			{
				"Yuri" => isYurisRevenge ? "yuri" : "russia",
				"Soviets" => "russia",
				_ => "america"
			};
		}

		public static string MapCountryToCanonicalSide(string countryOrParent, string rawSide, bool isYurisRevenge)
		{
			var s = (rawSide ?? "").Trim().ToLowerInvariant();
			if (s == "thirdside" || s == "yuri")
				return isYurisRevenge ? "Yuri" : "Soviets";
			if (s == "nod" || s == "soviet" || s == "soviets")
				return "Soviets";
			if (s == "gdi" || s == "allied" || s == "allies")
				return "Allies";
			if (s == "civilian" || s == "mutant" || s == "neutral")
				return "Civilian";

			var c = (countryOrParent ?? "").Trim().ToLowerInvariant();
			if (c.Contains("yuri") || c.Contains("psi"))
				return isYurisRevenge ? "Yuri" : "Soviets";
			if (c is "russians" or "russian" or "ussr" or "soviet" or "soviets" or "sovietunion"
				or "confederation" or "africans" or "arabs" or "nod" or "russia" or "cuba" or "libya" or "iraq")
				return "Soviets";
			if (c is "americans" or "alliance" or "french" or "germans" or "british" or "gdi" or "america" or "korea" or "france" or "germany" or "england")
				return "Allies";

			return "Civilian";
		}

		public static CampaignMissionData Parse(
			IniFile ini,
			RA2CampaignRetailTables tables,
			MapGridType gridType,
			IReadOnlyDictionary<string, CampaignActorBinding> actorBindings = null)
		{
			ArgumentNullException.ThrowIfNull(ini);
			ArgumentNullException.ThrowIfNull(tables);

			var mapSection = ini.GetSection("Map", true);
			var sizeParts = ParseIntList(mapSection?.GetValue("Size", "") ?? "");
			var fullSize = sizeParts.Length >= 4 ? new int2(sizeParts[2], sizeParts[3]) : new int2(100, 100);

			var basic = ParseBasic(ini);
			var specialFlags = ParseSpecialFlags(ini);
			var mapGeneralSection = ini.GetSection("General", true);
			var mapRevealRadiusRaw = RA2CampaignRetailTables.StripInlineComment(mapGeneralSection?.GetValue("RevealTriggerRadius", ""));
			var revealTriggerRadius = int.TryParse(mapRevealRadiusRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rtr) && rtr > 0
				? rtr
				: tables.RevealTriggerRadius;
			var countries = BuildCountryList(ini, tables);
			var houses = ParseHouses(ini, tables, countries, fullSize, gridType);
			var housesByName = houses.ToImmutableDictionary(h => h.Name, StringComparer.OrdinalIgnoreCase);
			var (waypoints, rawWaypoints) = ParseWaypointsWithRaw(ini, fullSize, gridType);
			var variables = ParseVariables(ini);
			var tags = ParseTags(ini);
			var (triggers, orderedTriggers) = ParseTriggers(ini);
			var (cellTags, rawCellTagCoords) = ParseCellTagsWithRaw(ini, fullSize, gridType);

			// Merge global ai.ini/aimd.ini definitions first so map-local definitions override by ID
			// and combined ScriptTypes/TeamTypes arrays match retail S17/S18 indices.
			var localTaskForces = ParseTaskForces(ini);
			var taskForces = MergeDictionaries(tables.GlobalTaskForces, localTaskForces);

			var (localScripts, localScriptIds) = ParseScriptsWithOrder(ini);
			var scripts = MergeDictionaries(tables.GlobalScripts, localScripts);
			var orderedScriptIds = MergeOrderedIds(tables.GlobalOrderedScriptIds, localScriptIds);

			var (localTeamTypes, localTeamIds) = ParseTeamTypesWithOrder(ini);
			var teamTypes = MergeDictionaries(tables.GlobalTeamTypes, localTeamTypes);
			var orderedTeamIds = MergeOrderedIds(tables.GlobalOrderedTeamIds, localTeamIds);

			var localAITriggers = ParseAITriggers(ini);
			var aiTriggers = MergeAITriggers(ini, basic.IgnoreGlobalAITriggers, tables.GlobalAITriggers, localAITriggers);

			return new CampaignMissionData
			{
				Basic = basic,
				SpecialFlags = specialFlags,
				RevealTriggerRadius = revealTriggerRadius,
				FullSize = fullSize,
				CountriesByIndex = countries,
				Houses = houses,
				HousesByName = housesByName,
				Waypoints = waypoints,
				RawWaypoints = rawWaypoints,
				Variables = variables,
				Tags = tags,
				Triggers = triggers,
				OrderedTriggers = orderedTriggers,
				CellTags = cellTags,
				RawCellTagCoords = rawCellTagCoords,
				TaskForces = taskForces,
				Scripts = scripts,
				OrderedScriptIds = orderedScriptIds,
				TeamTypes = teamTypes,
				OrderedTeamIds = orderedTeamIds,
				AITriggers = aiTriggers,
				ActorBindingsByKey = actorBindings != null
					? actorBindings.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase)
					: []
			};
		}

		/// <summary>
		/// Resolves a Westwood house/country index (or country/house name) from Events/Actions to a house name on this map.
		/// </summary>
		public string ResolveHouseNameByIndex(int index, string triggerOwnerHouse)
		{
			// 0x2325 (8997) is Westwood's special "same house as trigger owner" sentinel.
			if (index == 0x2325)
				return triggerOwnerHouse;

			if (index < 0)
				return null;

			if (index < CountriesByIndex.Length)
			{
				var countryName = CountriesByIndex[index];

				// First match a house whose Country equals this country name.
				foreach (var h in Houses)
				{
					if (h.CountryName.Equals(countryName, StringComparison.OrdinalIgnoreCase))
						return h.Name;
				}

				// Fallback: match house directly by name.
				if (HousesByName.TryGetValue(countryName, out var houseByName))
					return houseByName.Name;
			}

			// Fallback: direct index into Houses if index matches map house order.
			if (index < Houses.Length)
				return Houses[index].Name;

			return null;
		}

		public string ResolveHouseNameByNameOrCountry(string nameOrCountry)
		{
			if (string.IsNullOrWhiteSpace(nameOrCountry))
				return null;

			var trimmed = nameOrCountry.Trim();
			if (HousesByName.TryGetValue(trimmed, out var exact))
				return exact.Name;

			foreach (var h in Houses)
			{
				if (h.CountryName.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
					return h.Name;
			}

			return trimmed;
		}

		static CampaignBasicInfo ParseBasic(IniFile ini)
		{
			var sec = ini.GetSection("Basic", true);
			string Get(string k, string def = "") => RA2CampaignRetailTables.StripInlineComment(sec?.GetValue(k, def) ?? def);
			bool GetBool(string k, bool def = false) => ParseIniBool(Get(k, def ? "yes" : "no"), def);
			int GetInt(string k, int def = 0) => int.TryParse(Get(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;

			return new CampaignBasicInfo(
				Name: Get("Name", ""),
				PlayerHouse: Get("Player", ""),
				BriefingKey: Get("Briefing", ""),
				Theme: Get("Theme", ""),
				IntroMovie: NormalizeMovieToken(Get("Intro", "")),
				BriefMovie: NormalizeMovieToken(Get("Brief", "")),
				WinMovie: NormalizeMovieToken(Get("Win", "")),
				LoseMovie: NormalizeMovieToken(Get("Lose", "")),
				ActionMovie: NormalizeMovieToken(Get("Action", "")),
				PostScoreMovie: NormalizeMovieToken(Get("PostScore", "")),
				FreeRadar: GetBool("FreeRadar", false),
				EndOfGame: GetBool("EndOfGame", false),
				IgnoreGlobalAITriggers: GetBool("IgnoreGlobalAITriggers", false),
				InitTime: GetInt("InitTime", 10000),
				CarryOverCap: GetInt("CarryOverCap", 0),
				HomeCell: GetInt("HomeCell", 98),
				AltHomeCell: GetInt("AltHomeCell", -1));
		}

		static string NormalizeMovieToken(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw)
				|| raw.Equals("<none>", StringComparison.OrdinalIgnoreCase)
				|| raw.Equals("none", StringComparison.OrdinalIgnoreCase))
				return null;

			return raw.Trim();
		}

		static CampaignSpecialFlags ParseSpecialFlags(IniFile ini)
		{
			var sec = ini.GetSection("SpecialFlags", true);
			bool GetBool(string k, bool def) => ParseIniBool(RA2CampaignRetailTables.StripInlineComment(sec?.GetValue(k, "") ?? ""), def);

			return new CampaignSpecialFlags(
				DestroyableBridges: GetBool("DestroyableBridges", true),
				MCVDeploy: GetBool("MCVDeploy", false),
				TiberiumGrows: GetBool("TiberiumGrows", true),
				FogOfWar: GetBool("FogOfWar", false),
				InitialVeteran: GetBool("InitialVeteran", false),
				HarvesterImmune: GetBool("HarvesterImmune", false));
		}

		static ImmutableArray<string> BuildCountryList(IniFile ini, RA2CampaignRetailTables tables)
		{
			var list = new List<string>(tables.BaseCountries);
			var existing = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);

			var countriesSec = ini.GetSection("Countries", true);
			if (countriesSec != null)
			{
				foreach (var kv in countriesSec)
				{
					var country = RA2CampaignRetailTables.StripInlineComment(kv.Value);
					if (!string.IsNullOrEmpty(country) && existing.Add(country))
						list.Add(country);
				}
			}

			return list.ToImmutableArray();
		}

		static ImmutableArray<CampaignHouseDef> ParseHouses(
			IniFile ini,
			RA2CampaignRetailTables tables,
			ImmutableArray<string> countries,
			int2 fullSize,
			MapGridType gridType)
		{
			var countryIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < countries.Length; i++)
				countryIndexMap.TryAdd(countries[i], i);

			var housesSec = ini.GetSection("Houses", true);
			var result = new List<CampaignHouseDef>();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			if (housesSec != null)
			{
				foreach (var kv in housesSec)
				{
					var houseName = RA2CampaignRetailTables.StripInlineComment(kv.Value);
					if (string.IsNullOrEmpty(houseName) || !seen.Add(houseName))
						continue;

					var hSec = ini.GetSection(houseName, true);
					var countryName = RA2CampaignRetailTables.StripInlineComment(hSec?.GetValue("Country", houseName) ?? houseName);
					if (string.IsNullOrEmpty(countryName))
						countryName = houseName;

					// Look up custom map country section (e.g., [Player] ParentCountry=Americans, Side=GDI),
					// walking up to 4 hops of ParentCountry inheritance if needed.
					var cSec = ini.GetSection(countryName, true);
					var effectiveCountry = countryName;
					var rawSide = "";
					var cursor = countryName;
					for (var hop = 0; hop < 4; hop++)
					{
						var hopSec = ini.GetSection(cursor, true);
						if (hopSec == null)
							break;

						if (string.IsNullOrEmpty(rawSide))
							rawSide = RA2CampaignRetailTables.StripInlineComment(hopSec.GetValue("Side", ""));

						var nextParent = RA2CampaignRetailTables.StripInlineComment(hopSec.GetValue("ParentCountry", ""));
						if (string.IsNullOrEmpty(nextParent) || nextParent.Equals(cursor, StringComparison.OrdinalIgnoreCase))
							break;

						effectiveCountry = nextParent;
						cursor = nextParent;
					}

					if (string.IsNullOrEmpty(rawSide))
						tables.CountrySides.TryGetValue(effectiveCountry, out rawSide);

					var openRaFaction = MapCountryToOpenRAFaction(effectiveCountry, rawSide, tables.IsYurisRevenge);
					var canonicalSide = MapCountryToCanonicalSide(effectiveCountry, rawSide, tables.IsYurisRevenge);

					var colorName = RA2CampaignRetailTables.StripInlineComment(hSec?.GetValue("Color", "") ?? "");
					if (string.IsNullOrEmpty(colorName))
						colorName = RA2CampaignRetailTables.StripInlineComment(cSec?.GetValue("Color", "") ?? "");

					var color = !string.IsNullOrEmpty(colorName) && tables.Colors.TryGetValue(colorName, out var c)
						? c
						: (canonicalSide == "Allies" ? Color.FromArgb(40, 112, 240)
							: canonicalSide == "Soviets" ? Color.FromArgb(242, 24, 24)
							: canonicalSide == "Yuri" ? Color.FromArgb(164, 60, 212)
							: Color.FromArgb(220, 220, 220));

					var creditsRaw = ParseInt(hSec?.GetValue("Credits", "0"), 0);
					var credits = Math.Max(0, creditsRaw * 100);
					var techLevel = ParseInt(hSec?.GetValue("TechLevel", "10"), 10);
					var iq = ParseInt(hSec?.GetValue("IQ", "0"), 0);
					var edge = RA2CampaignRetailTables.StripInlineComment(hSec?.GetValue("Edge", "North") ?? "North");
					var playerControl = ParseIniBool(hSec?.GetValue("PlayerControl", "no"), false);

					var alliesRaw = RA2CampaignRetailTables.StripInlineComment(hSec?.GetValue("Allies", "") ?? "");
					var allies = alliesRaw
						.Split(',', StringSplitOptions.RemoveEmptyEntries)
						.Select(a => a.Trim())
						.Where(a => !string.IsNullOrEmpty(a))
						.Distinct(StringComparer.OrdinalIgnoreCase)
						.ToImmutableArray();

					var baseNodes = new List<(string BuildingType, CPos Cell)>();
					if (hSec != null)
					{
						var nodeCount = ParseInt(hSec.GetValue("NodeCount", "0"), 0);
						for (var n = 0; n < nodeCount; n++)
						{
							var key = n.ToString("D3", CultureInfo.InvariantCulture);
							var rawNode = hSec.Contains(key) ? hSec.GetValue(key, "") : hSec.GetValue(n.ToString(CultureInfo.InvariantCulture), "");
							if (string.IsNullOrWhiteSpace(rawNode))
								continue;

							var parts = rawNode.Split(',', StringSplitOptions.RemoveEmptyEntries);
							if (parts.Length >= 3
								&& int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rx)
								&& int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ry))
							{
								var bType = parts[0].Trim().ToLowerInvariant();
								var cell = DecodeWestwoodCell(rx, ry, fullSize.X, gridType);
								baseNodes.Add((bType, cell));
							}
						}
					}

					var countryIndex = countryIndexMap.TryGetValue(countryName, out var ci) ? ci : -1;
					result.Add(new CampaignHouseDef(
						houseName,
						countryName,
						countryIndex,
						openRaFaction,
						canonicalSide,
						color,
						credits,
						techLevel,
						iq,
						edge,
						playerControl,
						allies,
						baseNodes.ToImmutableArray()));
				}
			}

			return result.ToImmutableArray();
		}

		static (ImmutableDictionary<int, CPos> Cells, ImmutableDictionary<int, int2> Raw) ParseWaypointsWithRaw(
			IniFile ini, int2 fullSize, MapGridType gridType)
		{
			var builder = ImmutableDictionary.CreateBuilder<int, CPos>();
			var rawBuilder = ImmutableDictionary.CreateBuilder<int, int2>();
			var sec = ini.GetSection("Waypoints", true);
			if (sec == null)
				return (builder.ToImmutable(), rawBuilder.ToImmutable());

			foreach (var kv in sec)
			{
				if (!int.TryParse(kv.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var wpIdx))
					continue;
				if (!int.TryParse(RA2CampaignRetailTables.StripInlineComment(kv.Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var packed))
					continue;

				var ry = packed / 1000;
				var rx = packed - ry * 1000;
				builder[wpIdx] = DecodeWestwoodCell(rx, ry, fullSize.X, gridType);
				rawBuilder[wpIdx] = new int2(rx, ry);
			}

			return (builder.ToImmutable(), rawBuilder.ToImmutable());
		}

		static ImmutableArray<CampaignVariableDef> ParseVariables(IniFile ini)
		{
			var list = new List<CampaignVariableDef>();
			var sec = ini.GetSection("VariableNames", true);
			if (sec == null)
				return [];

			foreach (var kv in sec)
			{
				if (!int.TryParse(kv.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
					continue;

				var parts = RA2CampaignRetailTables.StripInlineComment(kv.Value).Split(',');
				var name = parts.Length > 0 ? parts[0].Trim() : kv.Key;
				var init = parts.Length > 1 && ParseIniBool(parts[1], false);
				list.Add(new CampaignVariableDef(idx, name, init));
			}

			return list.ToImmutableArray();
		}

		static ImmutableDictionary<string, CampaignTagDef> ParseTags(IniFile ini)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignTagDef>(StringComparer.OrdinalIgnoreCase);
			var sec = ini.GetSection("Tags", true);
			if (sec == null)
				return builder.ToImmutable();

			foreach (var kv in sec)
			{
				var parts = RA2CampaignRetailTables.StripInlineComment(kv.Value).Split(',');
				if (parts.Length < 3)
					continue;

				var persistence = ParseInt(parts[0], 0);
				var name = parts[1].Trim();
				var triggerId = parts[2].Trim();
				var id = kv.Key.Trim();
				builder[id] = new CampaignTagDef(id, persistence, name, triggerId);
			}

			return builder.ToImmutable();
		}

		static (ImmutableDictionary<string, CampaignTriggerDef> Map, ImmutableArray<CampaignTriggerDef> Ordered) ParseTriggers(IniFile ini)
		{
			var triggersSec = ini.GetSection("Triggers", true);
			var eventsSec = ini.GetSection("Events", true);
			var actionsSec = ini.GetSection("Actions", true);

			var map = ImmutableDictionary.CreateBuilder<string, CampaignTriggerDef>(StringComparer.OrdinalIgnoreCase);
			var ordered = new List<CampaignTriggerDef>();

			if (triggersSec == null)
				return (map.ToImmutable(), []);

			foreach (var kv in triggersSec)
			{
				var id = kv.Key.Trim();
				var parts = RA2CampaignRetailTables.StripInlineComment(kv.Value).Split(',');
				if (parts.Length < 7)
					continue;

				var houseOrCountry = parts[0].Trim();
				var attached = parts[1].Trim();
				if (attached.Equals("<none>", StringComparison.OrdinalIgnoreCase) || attached.Equals("none", StringComparison.OrdinalIgnoreCase))
					attached = null;

				var name = parts[2].Trim();
				var initiallyDisabled = ParseInt(parts[3], 0) != 0;
				var easy = ParseInt(parts[4], 1) != 0;
				var normal = ParseInt(parts[5], 1) != 0;
				var hard = ParseInt(parts[6], 1) != 0;

				var events = ParseTriggerEvents(eventsSec?.GetValue(id, "") ?? "");
				var actions = ParseTriggerActions(actionsSec?.GetValue(id, "") ?? "");

				var def = new CampaignTriggerDef(
					id,
					houseOrCountry,
					attached,
					name,
					initiallyDisabled,
					easy,
					normal,
					hard,
					events,
					actions);

				map[id] = def;
				ordered.Add(def);
			}

			return (map.ToImmutable(), ordered.ToImmutableArray());
		}

		static ImmutableArray<CampaignEventDef> ParseTriggerEvents(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
				return [];

			var parts = RA2CampaignRetailTables.StripInlineComment(raw).Split(',');
			if (parts.Length < 1 || !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
				return [];

			var list = new List<CampaignEventDef>(count);
			var idx = 1;
			for (var i = 0; i < count && idx + 2 < parts.Length; i++)
			{
				var typeId = ParseInt(parts[idx], 0);
				var paramKind = ParseInt(parts[idx + 1], 0);
				var paramToken = parts[idx + 2].Trim();
				var paramValue = ParseInt(paramToken, 0);
				string teamId = null;
				string strParam = null;

				if (paramKind == 1)
				{
					teamId = paramToken;
					idx += 3;
				}
				else if (paramKind == 2 && idx + 3 < parts.Length)
				{
					strParam = parts[idx + 3].Trim();
					idx += 4;
				}
				else
				{
					idx += 3;
				}

				list.Add(new CampaignEventDef(typeId, paramKind, paramValue, teamId, strParam));
			}

			return list.ToImmutableArray();
		}

		static ImmutableArray<CampaignActionDef> ParseTriggerActions(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
				return [];

			var parts = RA2CampaignRetailTables.StripInlineComment(raw).Split(',');
			if (parts.Length < 1 || !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
				return [];

			var list = new List<CampaignActionDef>(count);
			var idx = 1;
			for (var i = 0; i < count && idx + 7 < parts.Length; i++)
			{
				var typeId = ParseInt(parts[idx], 0);
				var paramKind = ParseInt(parts[idx + 1], 0);
				var p2 = parts[idx + 2].Trim();
				var intParam = ParseInt(p2, 0);
				var extra1 = ParseInt(parts[idx + 3], 0);
				var extra2 = ParseInt(parts[idx + 4], 0);
				var extra3 = ParseInt(parts[idx + 5], 0);
				var extra4 = ParseInt(parts[idx + 6], 0);
				var tail = parts[idx + 7].Trim();
				var wpIndex = ParseWaypointCode(tail);

				list.Add(new CampaignActionDef(typeId, paramKind, intParam, p2, extra1, extra2, extra3, extra4, tail, wpIndex));
				idx += 8;
			}

			return list.ToImmutableArray();
		}

		static (ImmutableDictionary<CPos, ImmutableArray<string>> Cells, ImmutableDictionary<CPos, int2> RawCoords) ParseCellTagsWithRaw(
			IniFile ini, int2 fullSize, MapGridType gridType)
		{
			var temp = new Dictionary<CPos, List<string>>();
			var rawCoords = ImmutableDictionary.CreateBuilder<CPos, int2>();
			var sec = ini.GetSection("CellTags", true);
			if (sec != null)
			{
				foreach (var kv in sec)
				{
					if (!int.TryParse(kv.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var packed))
						continue;

					var tagId = RA2CampaignRetailTables.StripInlineComment(kv.Value);
					if (string.IsNullOrEmpty(tagId))
						continue;

					var ry = packed / 1000;
					var rx = packed - ry * 1000;
					var cell = DecodeWestwoodCell(rx, ry, fullSize.X, gridType);
					rawCoords[cell] = new int2(rx, ry);
					if (!temp.TryGetValue(cell, out var list))
					{
						list = [];
						temp[cell] = list;
					}

					if (!list.Contains(tagId, StringComparer.OrdinalIgnoreCase))
						list.Add(tagId);
				}
			}

			return (temp.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.ToImmutableArray()), rawCoords.ToImmutable());
		}

		internal static ImmutableDictionary<string, CampaignTaskForceDef> ParseTaskForces(IniFile ini)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignTaskForceDef>(StringComparer.OrdinalIgnoreCase);
			var listSec = ini.GetSection("TaskForces", true);
			if (listSec == null)
				return builder.ToImmutable();

			foreach (var kv in listSec)
			{
				var id = RA2CampaignRetailTables.StripInlineComment(kv.Value);
				if (string.IsNullOrEmpty(id))
					continue;

				var tfSec = ini.GetSection(id, true);
				if (tfSec == null || !tfSec.Any())
					continue;

				var name = RA2CampaignRetailTables.StripInlineComment(tfSec.GetValue("Name", id));
				var group = ParseInt(tfSec.GetValue("Group", "-1"), -1);
				var entries = new List<(int Count, string ActorType)>();

				foreach (var entryKv in tfSec)
				{
					if (!int.TryParse(entryKv.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
						continue;

					var parts = RA2CampaignRetailTables.StripInlineComment(entryKv.Value).Split(',');
					if (parts.Length < 2)
						continue;

					var count = ParseInt(parts[0], 0);
					var actorType = parts[1].Trim().ToLowerInvariant();
					if (count > 0 && !string.IsNullOrEmpty(actorType))
						entries.Add((count, actorType));
				}

				builder[id] = new CampaignTaskForceDef(id, name, group, entries.ToImmutableArray());
			}

			return builder.ToImmutable();
		}

		internal static (ImmutableDictionary<string, CampaignScriptDef> Map, ImmutableArray<string> OrderedIds) ParseScriptsWithOrder(IniFile ini)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignScriptDef>(StringComparer.OrdinalIgnoreCase);
			var ordered = new List<string>();
			var listSec = ini.GetSection("ScriptTypes", true);
			if (listSec == null)
				return (builder.ToImmutable(), []);

			foreach (var kv in listSec)
			{
				var id = RA2CampaignRetailTables.StripInlineComment(kv.Value);
				if (string.IsNullOrEmpty(id))
					continue;

				var scSec = ini.GetSection(id, true);
				if (scSec == null || !scSec.Any())
					continue;

				var name = RA2CampaignRetailTables.StripInlineComment(scSec.GetValue("Name", id));
				var indexedSteps = new List<(int LineIndex, CampaignScriptStep Step)>();

				foreach (var stepKv in scSec)
				{
					if (!int.TryParse(stepKv.Key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var lineIdx))
						continue;

					var parts = RA2CampaignRetailTables.StripInlineComment(stepKv.Value).Split(',');
					if (parts.Length < 1)
						continue;

					var op = ParseInt(parts[0], 0);
					var param = parts.Length > 1 ? ParseInt(parts[1], 0) : 0;
					indexedSteps.Add((lineIdx, new CampaignScriptStep(op, param)));
				}

				var steps = indexedSteps
					.OrderBy(x => x.LineIndex)
					.Select(x => x.Step)
					.ToImmutableArray();

				if (!builder.ContainsKey(id))
					ordered.Add(id);

				builder[id] = new CampaignScriptDef(id, name, steps);
			}

			return (builder.ToImmutable(), ordered.ToImmutableArray());
		}

		internal static (ImmutableDictionary<string, CampaignTeamTypeDef> Map, ImmutableArray<string> OrderedIds) ParseTeamTypesWithOrder(IniFile ini)
		{
			var builder = ImmutableDictionary.CreateBuilder<string, CampaignTeamTypeDef>(StringComparer.OrdinalIgnoreCase);
			var ordered = new List<string>();
			var listSec = ini.GetSection("TeamTypes", true);
			if (listSec == null)
				return (builder.ToImmutable(), []);

			foreach (var kv in listSec)
			{
				var id = RA2CampaignRetailTables.StripInlineComment(kv.Value);
				if (string.IsNullOrEmpty(id))
					continue;

				var tmSec = ini.GetSection(id, true);
				if (tmSec == null || !tmSec.Any())
					continue;

				string Get(string k, string def = "") => RA2CampaignRetailTables.StripInlineComment(tmSec.GetValue(k, def));
				bool GetBool(string k, bool def = false) => ParseIniBool(Get(k, def ? "yes" : "no"), def);

				var wpStr = Get("Waypoint", "");
				var twpStr = Get("TransportWaypoint", "");
				var tagId = Get("Tag", "");
				if (tagId.Equals("<none>", StringComparison.OrdinalIgnoreCase) || tagId.Equals("none", StringComparison.OrdinalIgnoreCase))
					tagId = null;

				if (!builder.ContainsKey(id))
					ordered.Add(id);

				builder[id] = new CampaignTeamTypeDef(
					Id: id,
					Name: Get("Name", id),
					House: Get("House", ""),
					TaskForceId: Get("TaskForce", ""),
					ScriptId: Get("Script", ""),
					TagId: tagId,
					Waypoint: ParseWaypointCode(wpStr),
					TransportWaypoint: ParseWaypointCode(twpStr),
					Max: ParseInt(Get("Max", "5"), 5),
					Priority: ParseInt(Get("Priority", "5"), 5),
					VeteranLevel: ParseInt(Get("VeteranLevel", "1"), 1),
					Group: ParseInt(Get("Group", "-1"), -1),
					Full: GetBool("Full", false),
					Loadable: GetBool("Loadable", false),
					Reinforce: GetBool("Reinforce", false),
					Autocreate: GetBool("Autocreate", false),
					Prebuild: GetBool("Prebuild", false),
					Recruiter: GetBool("Recruiter", false),
					LooseRecruit: GetBool("LooseRecruit", false),
					Aggressive: GetBool("Aggressive", false),
					Suicide: GetBool("Suicide", false),
					Droppod: GetBool("Droppod", false),
					OnTransOnly: GetBool("OnTransOnly", false),
					TransportsReturnOnUnload: GetBool("TransportsReturnOnUnload", false),
					AreTeamMembersRecruitable: GetBool("AreTeamMembersRecruitable", false),
					IsBaseDefense: GetBool("IsBaseDefense", false),
					OnlyTargetHouseEnemy: GetBool("OnlyTargetHouseEnemy", false),
					UseTransportOrigin: GetBool("UseTransportOrigin", false),
					MindControlDecision: ParseInt(Get("MindControlDecision", "0"), 0),
					AvoidThreats: GetBool("AvoidThreats", false),
					GuardSlower: GetBool("GuardSlower", false),
					Whiner: GetBool("Whiner", false),
					Annoyance: GetBool("Annoyance", false));
			}

			return (builder.ToImmutable(), ordered.ToImmutableArray());
		}

		internal static ImmutableArray<CampaignAITriggerDef> ParseAITriggers(IniFile ini)
		{
			var list = new List<CampaignAITriggerDef>();
			var sec = ini.GetSection("AITriggerTypes", true);
			if (sec == null || !sec.Any())
				return [];

			var enableSec = ini.GetSection("AITriggerTypesEnable", true);

			foreach (var kv in sec)
			{
				var id = kv.Key.Trim();
				var parts = RA2CampaignRetailTables.StripInlineComment(kv.Value).Split(',');
				if (parts.Length < 18)
					continue;

				var name = parts[0].Trim();
				var team1 = NormalizeToken(parts[1]);
				var ownerHouse = parts[2].Trim();
				var techLevel = ParseInt(parts[3], 0);
				var condType = ParseInt(parts[4], -1);
				var compObj = NormalizeToken(parts[5])?.ToLowerInvariant();
				var (threshold, comparator) = ParseAITriggerConditionHex(parts[6].Trim());
				var weight = ParseDouble(parts[7], 50.0);
				var minWeight = ParseDouble(parts[8], 10.0);
				var maxWeight = ParseDouble(parts[9], 100.0);
				var isBaseDefense = ParseInt(parts[12], 0) != 0;
				var side = ParseInt(parts[13], 0);
				var team2 = NormalizeToken(parts[14]);
				var easy = ParseInt(parts[15], 1) != 0;
				var normal = ParseInt(parts[16], 1) != 0;
				var hard = ParseInt(parts[17], 1) != 0;

				var enabled = true;
				if (enableSec != null && enableSec.Contains(id))
					enabled = ParseIniBool(enableSec.GetValue(id, "yes"), true);

				list.Add(new CampaignAITriggerDef(
					id, name, team1, ownerHouse, techLevel, condType, compObj, comparator, threshold,
					weight, minWeight, maxWeight, side, isBaseDefense, team2, easy, normal, hard, enabled));
			}

			return list.ToImmutableArray();
		}

		static ImmutableDictionary<string, T> MergeDictionaries<T>(
			ImmutableDictionary<string, T> baseMap,
			ImmutableDictionary<string, T> localMap)
		{
			if (baseMap == null || baseMap.IsEmpty)
				return localMap ?? [];
			if (localMap == null || localMap.IsEmpty)
				return baseMap;

			var builder = ImmutableDictionary.CreateBuilder<string, T>(StringComparer.OrdinalIgnoreCase);
			foreach (var kv in baseMap)
				builder[kv.Key] = kv.Value;
			foreach (var kv in localMap)
				builder[kv.Key] = kv.Value;

			return builder.ToImmutable();
		}

		static ImmutableArray<string> MergeOrderedIds(
			ImmutableArray<string> baseIds,
			ImmutableArray<string> localIds)
		{
			if (baseIds.IsDefaultOrEmpty)
				return localIds.IsDefault ? [] : localIds;
			if (localIds.IsDefaultOrEmpty)
				return baseIds;

			var list = new List<string>(baseIds.Length + localIds.Length);
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var id in baseIds)
			{
				if (seen.Add(id))
					list.Add(id);
			}

			foreach (var id in localIds)
			{
				if (seen.Add(id))
					list.Add(id);
			}

			return list.ToImmutableArray();
		}

		static ImmutableArray<CampaignAITriggerDef> MergeAITriggers(
			IniFile mapIni,
			bool ignoreGlobal,
			ImmutableArray<CampaignAITriggerDef> globalTriggers,
			ImmutableArray<CampaignAITriggerDef> localTriggers)
		{
			if (ignoreGlobal || globalTriggers.IsDefaultOrEmpty)
				return localTriggers.IsDefault ? [] : localTriggers;

			var enableSec = mapIni?.GetSection("AITriggerTypesEnable", true);
			var localById = new Dictionary<string, CampaignAITriggerDef>(StringComparer.OrdinalIgnoreCase);
			foreach (var t in localTriggers)
				localById[t.Id] = t;

			var merged = new List<CampaignAITriggerDef>(globalTriggers.Length + localTriggers.Length);
			foreach (var gt in globalTriggers)
			{
				if (localById.Remove(gt.Id, out var overrideDef))
				{
					merged.Add(overrideDef);
					continue;
				}

				var enabled = gt.InitiallyEnabled;
				if (enableSec != null && enableSec.Contains(gt.Id))
					enabled = ParseIniBool(enableSec.GetValue(gt.Id, "yes"), enabled);

				merged.Add(enabled == gt.InitiallyEnabled ? gt : gt with { InitiallyEnabled = enabled });
			}

			foreach (var lt in localTriggers)
			{
				if (localById.ContainsKey(lt.Id))
					merged.Add(lt);
			}

			return merged.ToImmutableArray();
		}

		static (int Threshold, int Comparator) ParseAITriggerConditionHex(string hex)
		{
			// 64 hex chars = 32 bytes: bytes 0..3 = int32 Threshold (LE), bytes 4..7 = int32 Comparator (LE)
			// Comparator: 0 = '<', 1 = '<=', 2 = '==', 3 = '>=', 4 = '>', 5 = '!='
			if (string.IsNullOrEmpty(hex) || hex.Length < 16)
				return (0, 3);

			try
			{
				Span<byte> bytes = stackalloc byte[8];
				for (var i = 0; i < 8; i++)
					bytes[i] = byte.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

				var threshold = BitConverter.ToInt32(bytes[..4]);
				var comparator = BitConverter.ToInt32(bytes[4..8]);
				return (threshold, comparator);
			}
			catch
			{
				return (0, 3);
			}
		}

		static string NormalizeToken(string raw)
		{
			var t = raw?.Trim();
			if (string.IsNullOrEmpty(t)
				|| t.Equals("<none>", StringComparison.OrdinalIgnoreCase)
				|| t.Equals("none", StringComparison.OrdinalIgnoreCase))
				return null;
			return t;
		}

		static int[] ParseIntList(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return [];

			var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
			var result = new int[parts.Length];
			for (var i = 0; i < parts.Length; i++)
			{
				if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result[i]))
					return [];
			}

			return result;
		}

		public static bool ParseIniBool(string value, bool defaultValue = false)
		{
			if (string.IsNullOrWhiteSpace(value))
				return defaultValue;

			var v = RA2CampaignRetailTables.StripInlineComment(value).ToLowerInvariant();
			return v switch
			{
				"yes" or "true" or "1" => true,
				"no" or "false" or "0" => false,
				_ => defaultValue
			};
		}

		static int ParseInt(string value, int defaultValue)
		{
			return int.TryParse(RA2CampaignRetailTables.StripInlineComment(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
				? parsed
				: defaultValue;
		}

		static double ParseDouble(string value, double defaultValue)
		{
			return double.TryParse(RA2CampaignRetailTables.StripInlineComment(value), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
				? parsed
				: defaultValue;
		}
	}
}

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
using System.Linq;
using System.Threading.Tasks;
using OpenRA.FileSystem;
using OpenRA.GameRules;
using OpenRA.Traits;

namespace OpenRA
{
	public class Ruleset
	{
		public readonly ActorInfoDictionary Actors;
		public readonly IReadOnlyDictionary<string, WeaponInfo> Weapons;
		public readonly IReadOnlyDictionary<string, SoundInfo> Voices;
		public readonly IReadOnlyDictionary<string, SoundInfo> Notifications;
		public readonly IReadOnlyDictionary<string, MusicInfo> Music;
		public readonly ITerrainInfo TerrainInfo;
		public readonly IReadOnlyDictionary<string, MiniYamlNode> ModelSequences;

		public Ruleset(
			IReadOnlyDictionary<string, ActorInfo> actors,
			IReadOnlyDictionary<string, WeaponInfo> weapons,
			IReadOnlyDictionary<string, SoundInfo> voices,
			IReadOnlyDictionary<string, SoundInfo> notifications,
			IReadOnlyDictionary<string, MusicInfo> music,
			ITerrainInfo terrainInfo,
			IReadOnlyDictionary<string, MiniYamlNode> modelSequences)
		{
			Actors = new ActorInfoDictionary(actors);
			Weapons = weapons;
			Voices = voices;
			Notifications = notifications;
			Music = music;
			TerrainInfo = terrainInfo;
			ModelSequences = modelSequences;

			foreach (var a in Actors.Values)
			{
				foreach (var t in a.TraitInfos<IRulesetLoaded>())
				{
					try
					{
						t.RulesetLoaded(this, a);
					}
					catch (YamlException e)
					{
						throw new YamlException($"Actor type {a.Name}: {e.Message}");
					}
				}
			}

			foreach (var weapon in Weapons)
			{
				if (weapon.Value.Projectile is IRulesetLoaded<WeaponInfo> projectileLoaded)
				{
					try
					{
						projectileLoaded.RulesetLoaded(this, weapon.Value);
					}
					catch (YamlException e)
					{
						throw new YamlException($"Projectile type {weapon.Key}: {e.Message}");
					}
				}

				foreach (var warhead in weapon.Value.Warheads)
				{
					if (warhead is IRulesetLoaded<WeaponInfo> cacher)
					{
						try
						{
							cacher.RulesetLoaded(this, weapon.Value);
						}
						catch (YamlException e)
						{
							throw new YamlException($"Weapon type {weapon.Key}: {e.Message}");
						}
					}
				}
			}
		}

		public IEnumerable<KeyValuePair<string, MusicInfo>> InstalledMusic { get { return Music.Where(m => m.Value.Exists); } }

		static IReadOnlyDictionary<string, T> MergeOrDefault<T>(string name,
			ModData modData,
			IReadOnlyFileSystem fileSystem,
			ImmutableArray<string> files,
			MiniYaml additional,
			IReadOnlyDictionary<string, T> defaults,
			Func<MiniYamlNode, T> makeObject,
			Func<MiniYamlNode, bool> filterNode = null)
		{
			if (additional == null && defaults != null)
				return defaults;

			var useCachedBase = modData != null && (fileSystem == modData.DefaultFileSystem || fileSystem is Map);
			IEnumerable<MiniYamlNode> yamlNodes = useCachedBase
				? MiniYaml.LoadWithCachedBase(modData.GetDefaultYaml(files), fileSystem, additional)
				: MiniYaml.Load(fileSystem, files, additional);

			// Optionally, the caller can filter out elements from the loaded set of nodes. Default behavior is unfiltered.
			if (filterNode != null)
				yamlNodes = yamlNodes.Where(k => !filterNode(k));

			return yamlNodes.ToDictionaryWithConflictLog(k => k.Key.ToLowerInvariant(), makeObject, "LoadFromManifest<" + name + ">");
		}

		static IReadOnlyDictionary<string, ActorInfo> MergeActorsOrDefault(
			ModData modData,
			IReadOnlyFileSystem fileSystem,
			ImmutableArray<string> files,
			MiniYaml additional,
			IReadOnlyDictionary<string, ActorInfo> defaults)
		{
			if (additional == null && defaults != null)
				return defaults;

			var baseYaml = modData.GetDefaultYaml(files);
			List<MiniYamlNode> yamlNodes;
			List<List<MiniYamlNode>> customSources = null;

			if (additional != null)
			{
				customSources = [];
				if (additional.Value != null)
				{
					var stringPool = new HashSet<string>();
					var mapFiles = FieldLoader.GetValue<ImmutableArray<string>>("value", additional.Value);
					foreach (var s in mapFiles)
					{
						using var stream = fileSystem.Open(s);
						customSources.Add([.. MiniYaml.FromStream(stream, s, stringPool: stringPool)]);
					}
				}

				if (additional.Nodes.Length > 0)
					customSources.Add([.. additional.Nodes]);

				var sources = new IEnumerable<MiniYamlNode>[baseYaml.Length + customSources.Count];
				for (var i = 0; i < baseYaml.Length; i++)
					sources[i] = baseYaml[i];
				for (var i = 0; i < customSources.Count; i++)
					sources[baseYaml.Length + i] = customSources[i];

				yamlNodes = MiniYaml.Merge(sources);
			}
			else
				yamlNodes = MiniYaml.Merge(baseYaml);

			// When a map only overrides non-inherited concrete actors (e.g. World/Player) without modifying abstract
			// templates or removals, reuse unmodified default ActorInfo instances instead of reflecting all 400+ actors from scratch.
			if (defaults != null && customSources != null)
			{
				HashSet<string> modifiedActors = null;
				var canReuseUnmodified = true;

				var inheritedParents = GetInheritedParentNames(baseYaml);
				foreach (var source in customSources)
				{
					foreach (var n in source)
					{
						if (string.IsNullOrEmpty(n.Key) || n.Key.StartsWith('-') || n.Key.StartsWith(ActorInfo.AbstractActorPrefix) || inheritedParents.Contains(n.Key))
						{
							canReuseUnmodified = false;
							break;
						}

						modifiedActors ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
						modifiedActors.Add(n.Key);
					}

					if (!canReuseUnmodified)
						break;
				}

				if (canReuseUnmodified)
				{
					if (modifiedActors == null)
						return defaults;

					var dict = new Dictionary<string, ActorInfo>(defaults.Count);
					foreach (var node in yamlNodes)
					{
						if (node.Key.StartsWith(ActorInfo.AbstractActorPrefix))
							continue;

						var key = node.Key.ToLowerInvariant();
						var actorInfo = !modifiedActors.Contains(node.Key) && defaults.TryGetValue(key, out var existing)
							? existing
							: new ActorInfo(modData.ObjectCreator, key, node.Value);

						if (!dict.TryAdd(key, actorInfo))
							throw new YamlException($"LoadFromManifest<Rules>: Duplicate key '{key}'");
					}

					return dict;
				}
			}

			var result = new Dictionary<string, ActorInfo>(yamlNodes.Count);
			foreach (var node in yamlNodes)
			{
				if (node.Key.StartsWith(ActorInfo.AbstractActorPrefix))
					continue;

				var key = node.Key.ToLowerInvariant();
				if (!result.TryAdd(key, new ActorInfo(modData.ObjectCreator, key, node.Value)))
					throw new YamlException($"LoadFromManifest<Rules>: Duplicate key '{key}'");
			}

			return result;
		}

		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MiniYamlNode[][], HashSet<string>> InheritedParentNamesCache = [];

		static HashSet<string> GetInheritedParentNames(MiniYamlNode[][] baseYaml)
		{
			return InheritedParentNamesCache.GetValue(baseYaml, static yamlFiles =>
			{
				var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (var file in yamlFiles)
				{
					foreach (var topNode in file)
					{
						foreach (var child in topNode.Value.Nodes)
						{
							if ((child.Key == "Inherits" || child.Key.StartsWith("Inherits@", StringComparison.Ordinal)) &&
								!string.IsNullOrEmpty(child.Value.Value))
								parents.Add(child.Value.Value);
						}
					}
				}

				return parents;
			});
		}

		public static Ruleset LoadDefaults(ModData modData)
		{
			var m = modData.Manifest;
			var fs = modData.DefaultFileSystem;

			Ruleset ruleset = null;
			void LoadRuleset()
			{
				var actors = MergeActorsOrDefault(modData, fs, m.Rules, null, null);

				var weapons = MergeOrDefault("Manifest,Weapons", modData, fs, m.Weapons, null, null,
					k => new WeaponInfo(k.Value));

				var voices = MergeOrDefault("Manifest,Voices", modData, fs, m.Voices, null, null,
					k => new SoundInfo(k.Value));

				var notifications = MergeOrDefault("Manifest,Notifications", modData, fs, m.Notifications, null, null,
					k => new SoundInfo(k.Value));

				var music = MergeOrDefault("Manifest,Music", modData, fs, m.Music, null, null,
					k => new MusicInfo(k.Key, k.Value));

				var modelSequences = MergeOrDefault("Manifest,ModelSequences", modData, fs, m.ModelSequences, null, null,
					k => k);

				// The default ruleset does not include a preferred tileset
				ruleset = new Ruleset(actors, weapons, voices, notifications, music, null, modelSequences);
			}

			if (modData.IsOnMainThread)
			{
				modData.HandleLoadingProgress();

				var loader = new Task(LoadRuleset);
				loader.Start();

				// Animate the loadscreen while we wait
				while (!loader.Wait(40))
					modData.HandleLoadingProgress();
			}
			else
				LoadRuleset();

			return ruleset;
		}

		public static Ruleset LoadDefaultsForTileSet(ModData modData, string tileSet)
		{
			var dr = modData.DefaultRules;
			var terrainInfo = modData.DefaultTerrainInfo[tileSet];

			return new Ruleset(dr.Actors, dr.Weapons, dr.Voices, dr.Notifications, dr.Music, terrainInfo, dr.ModelSequences);
		}

		public static Ruleset Load(ModData modData, IReadOnlyFileSystem fileSystem, string tileSet,
			MiniYaml mapRules, MiniYaml mapWeapons, MiniYaml mapVoices, MiniYaml mapNotifications,
			MiniYaml mapMusic, MiniYaml mapModelSequences)
		{
			var m = modData.Manifest;
			var dr = modData.DefaultRules;

			Ruleset ruleset = null;
			void LoadRuleset()
			{
				var actors = MergeActorsOrDefault(modData, fileSystem, m.Rules, mapRules, mapWeapons == null ? dr.Actors : null);

				var weapons = MergeOrDefault("Weapons", modData, fileSystem, m.Weapons, mapWeapons, dr.Weapons,
					k => new WeaponInfo(k.Value));

				var voices = MergeOrDefault("Voices", modData, fileSystem, m.Voices, mapVoices, dr.Voices,
					k => new SoundInfo(k.Value));

				var notifications = MergeOrDefault("Notifications", modData, fileSystem, m.Notifications, mapNotifications, dr.Notifications,
					k => new SoundInfo(k.Value));

				var music = MergeOrDefault("Music", modData, fileSystem, m.Music, mapMusic, dr.Music,
					k => new MusicInfo(k.Key, k.Value));

				// TODO: Add support for merging custom terrain modifications
				var terrainInfo = modData.DefaultTerrainInfo[tileSet];

				var modelSequences = dr.ModelSequences;
				if (mapModelSequences != null)
					modelSequences = MergeOrDefault("ModelSequences", modData, fileSystem, m.ModelSequences, mapModelSequences, dr.ModelSequences,
						k => k);

				ruleset = new Ruleset(actors, weapons, voices, notifications, music, terrainInfo, modelSequences);
			}

			if (modData.IsOnMainThread)
			{
				modData.HandleLoadingProgress();

				var loader = new Task(LoadRuleset);
				loader.Start();

				// Animate the loadscreen while we wait
				while (!loader.Wait(40))
					modData.HandleLoadingProgress();
			}
			else
				LoadRuleset();

			return ruleset;
		}

		static bool AnyCustomYaml(MiniYaml yaml)
		{
			return yaml != null && (yaml.Value != null || yaml.Nodes.Length > 0);
		}

		static bool AnyFlaggedTraits(ModData modData, IEnumerable<MiniYamlNode> actors)
		{
			foreach (var actorNode in actors)
			{
				foreach (var traitNode in actorNode.Value.Nodes)
				{
					try
					{
						var traitName = traitNode.Key.Split('@')[0];
						var traitType = modData.ObjectCreator.FindType(traitName + "Info");
						if (traitType != null && traitType.GetInterface(nameof(ILobbyCustomRulesIgnore)) == null)
							return true;
					}
					catch (Exception ex)
					{
						Log.Write("debug", "Error in AnyFlaggedTraits\n" + ex.ToString());
					}
				}
			}

			return false;
		}

		public static bool DefinesUnsafeCustomRules(ModData modData, IReadOnlyFileSystem fileSystem,
			MiniYaml mapRules, MiniYaml mapWeapons, MiniYaml mapVoices, MiniYaml mapNotifications, MiniYaml mapSequences)
		{
			// Maps that define any weapon, voice, notification, or sequence overrides are always flagged
			if (AnyCustomYaml(mapWeapons) || AnyCustomYaml(mapVoices) || AnyCustomYaml(mapNotifications) || AnyCustomYaml(mapSequences))
				return true;

			// Any trait overrides that aren't explicitly whitelisted are flagged
			if (mapRules == null)
				return false;

			if (AnyFlaggedTraits(modData, mapRules.Nodes))
				return true;

			if (mapRules.Value != null)
			{
				var mapFiles = FieldLoader.GetValue<ImmutableArray<string>>("value", mapRules.Value);
				foreach (var f in mapFiles)
					if (AnyFlaggedTraits(modData, MiniYaml.FromStream(fileSystem.Open(f), f)))
						return true;
			}

			return false;
		}
	}
}

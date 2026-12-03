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
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Video;
using OpenRA.Widgets;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA
{
	public interface IGlobalModData { }

	public sealed class ModData : IDisposable
	{
		public readonly Manifest Manifest;
		public readonly ObjectCreator ObjectCreator;
		public readonly WidgetLoader WidgetLoader;
		public readonly MapCache MapCache;
		public readonly IPackageLoader[] PackageLoaders;
		public readonly ISoundLoader[] SoundLoaders;
		public readonly ISpriteLoader[] SpriteLoaders;
		public readonly ISpriteSequenceLoader SpriteSequenceLoader;
		public readonly IVideoLoader[] VideoLoaders;
		public readonly HotkeyManager Hotkeys;
		public readonly IFileSystemLoader FileSystemLoader;
		public readonly FrozenDictionary<string, CursorSequence> Cursors;

		public ILoadScreen LoadScreen { get; }
		public FS ModFiles;
		public IReadOnlyFileSystem DefaultFileSystem => ModFiles;

		readonly Lazy<Ruleset> defaultRules;
		public Ruleset DefaultRules => defaultRules.Value;

		readonly Lazy<IReadOnlyDictionary<string, ITerrainInfo>> defaultTerrainInfo;
		public IReadOnlyDictionary<string, ITerrainInfo> DefaultTerrainInfo => defaultTerrainInfo.Value;

		readonly System.Threading.Lock modulesLock = new();
		readonly TypeDictionary modules = [];

		public ModData(Manifest mod, InstalledMods mods, bool useLoadScreen = false)
		{
			Languages = [];

			// Take a local copy of the manifest
			Manifest = new Manifest(mod.Id, mod.Package);
			ObjectCreator = new ObjectCreator(Manifest, mods);
			PackageLoaders = ObjectCreator.GetLoaders<IPackageLoader>(Manifest.PackageFormats, "package");
			ModFiles = new FS(mod.Id, mods, PackageLoaders);

			FileSystemLoader = ObjectCreator.GetLoader<IFileSystemLoader>(Manifest.FileSystem.Value, "filesystem");
			FieldLoader.Load(FileSystemLoader, Manifest.FileSystem);
			FileSystemLoader.Mount(Manifest, ModFiles, ObjectCreator);
			ModFiles.TrimExcess();

			foreach (var kv in Manifest.GlobalModData)
			{
				var t = ObjectCreator.FindType(kv.Key);
				if (t == null || !typeof(IGlobalModData).IsAssignableFrom(t))
					throw new InvalidDataException($"`{kv.Key}` is not a valid mod manifest entry.");

				IGlobalModData module;
				var ctor = t.GetConstructor([typeof(MiniYaml)]);
				if (ctor != null)
				{
					// Class has opted-in to DIY initialization
					module = (IGlobalModData)ctor.Invoke([kv.Value]);
				}
				else
				{
					// Automatically load the child nodes using FieldLoader
					module = ObjectCreator.CreateObject<IGlobalModData>(kv.Key);
					FieldLoader.Load(module, kv.Value);
				}

				modules.Add(module);
			}

			FluentProvider.Initialize(Manifest, DefaultFileSystem);

			if (useLoadScreen)
			{
				LoadScreen = ObjectCreator.CreateObject<ILoadScreen>(Manifest.LoadScreen.Value);
				LoadScreen.Init(Manifest, DefaultFileSystem);
				LoadScreen.Display();
			}

			WidgetLoader = new WidgetLoader(Manifest, DefaultFileSystem);
			MapCache = new MapCache(Manifest, ModFiles);

			SoundLoaders = ObjectCreator.GetLoaders<ISoundLoader>(Manifest.SoundFormats, "sound");
			SpriteLoaders = ObjectCreator.GetLoaders<ISpriteLoader>(Manifest.SpriteFormats, "sprite");
			VideoLoaders = ObjectCreator.GetLoaders<IVideoLoader>(Manifest.VideoFormats, "video");
			SpriteSequenceLoader = ObjectCreator.GetLoader<ISpriteSequenceLoader>(Manifest.SpriteSequenceFormat, "sequence");
			Hotkeys = new HotkeyManager(ModFiles, ObjectCreator, Manifest);
			Cursors = ParseCursors(Manifest, DefaultFileSystem);

			defaultRules = Exts.Lazy(() => Ruleset.LoadDefaults(this));
			defaultTerrainInfo = Exts.Lazy(() =>
			{
				var terrainType = ObjectCreator.FindType(Manifest.TerrainFormat + "Loader");
				var terrainCtor = terrainType?.GetConstructor([typeof(ModData)]);
				if (terrainType == null || !terrainType.GetInterfaces().Contains(typeof(ITerrainLoader)) || terrainCtor == null)
					throw new InvalidOperationException($"Unable to find a terrain loader for type '{Manifest.TerrainFormat}'.");

				var terrainLoader = (ITerrainLoader)terrainCtor.Invoke([this]);
				return (IReadOnlyDictionary<string, ITerrainInfo>)new LazyTerrainDictionary(DefaultFileSystem, terrainLoader, Manifest.TileSets);
			});

			initialThreadId = Environment.CurrentManagedThreadId;
		}

		static FrozenDictionary<string, CursorSequence> ParseCursors(Manifest manifest, IReadOnlyFileSystem fileSystem)
		{
			var stringPool = new HashSet<string>(); // Reuse common strings in YAML
			var sequenceYaml = MiniYaml.Merge(manifest.Cursors.Select(
				s => MiniYaml.FromStream(fileSystem.Open(s), s, stringPool: stringPool)));

			var cursors = new Dictionary<string, CursorSequence>();
			foreach (var node in sequenceYaml)
				if (node.Key == "Cursors")
					foreach (var fileNode in node.Value.Nodes)
						foreach (var sequenceNode in fileNode.Value.Nodes)
							cursors.Add(sequenceNode.Key, new CursorSequence(
								sequenceNode.Key, fileNode.Key, fileNode.Value.Value, sequenceNode.Value));

			return cursors.ToFrozenDictionary();
		}

		// HACK: Only update the loading screen if we're in the main thread.
		readonly int initialThreadId;
		internal void HandleLoadingProgress()
		{
			if (LoadScreen != null && IsOnMainThread)
				LoadScreen.Display();
		}

		internal bool IsOnMainThread => Environment.CurrentManagedThreadId == initialThreadId;

		public void InitializeLoaders(IReadOnlyFileSystem fileSystem)
		{
			// all this manipulation of static crap here is nasty and breaks
			// horribly when you use ModData in unexpected ways.
			ChromeMetrics.Initialize(this);
			ChromeProvider.Initialize(this);
			Ui.Initialize(this);
			FluentProvider.Initialize(Manifest, fileSystem);

			Game.Sound.Initialize(SoundLoaders, fileSystem);
		}

		public IEnumerable<string> Languages { get; }

		readonly System.Threading.Lock defaultYamlCacheLock = new();
		readonly Dictionary<ImmutableArray<string>, MiniYamlNode[][]> defaultYamlCache = [];
		List<MiniYamlNode> defaultMergedSequences;

		internal MiniYamlNode[][] GetDefaultYaml(ImmutableArray<string> files)
		{
			lock (defaultYamlCacheLock)
			{
				if (defaultYamlCache.TryGetValue(files, out var cached))
					return cached;

				var stringPool = new HashSet<string>();
				var parsed = new MiniYamlNode[files.Length][];
				for (var i = 0; i < files.Length; i++)
				{
					using var stream = DefaultFileSystem.Open(files[i]);
					parsed[i] = MiniYaml.FromStream(stream, files[i], stringPool: stringPool).ToArray();
				}

				defaultYamlCache[files] = parsed;
				return parsed;
			}
		}

		internal List<MiniYamlNode> GetDefaultMergedSequences()
		{
			lock (defaultYamlCacheLock)
			{
				defaultMergedSequences ??= MiniYaml.Merge(GetDefaultYaml(Manifest.Sequences));
				return defaultMergedSequences;
			}
		}

		public void PrepareMap(Map map)
		{
			LoadScreen?.Display();

			// Reinitialize map-scoped assets without tearing down unchanged mod-only chrome assets
			if (!ChromeMetrics.IsInitializedFor(this) || !ChromeProvider.IsInitializedFor(this))
				InitializeLoaders(map);
			else
			{
				FluentProvider.Initialize(Manifest, map);
				Game.Sound.Initialize(SoundLoaders, map);
			}

			map.Sequences.LoadSprites();

			// Load music with map assets mounted
			using (new Support.PerfTimer("Map.Music"))
				foreach (var entry in map.Rules.Music)
					entry.Value.Load(map);
		}

		public MiniYamlNode[][] GetRulesYaml()
		{
			return GetDefaultYaml(Manifest.Rules);
		}

		/// <summary>Load a cached IGlobalModData instance.</summary>
		public T GetOrCreate<T>() where T : IGlobalModData
		{
			lock (modulesLock)
			{
				var module = modules.GetOrDefault<T>();

				// Lazily create the default values if not explicitly defined.
				if (module == null)
				{
					module = (T)ObjectCreator.CreateBasic(typeof(T));
					modules.Add(module);
				}

				return module;
			}
		}

		public T GetOrNull<T>() where T : IGlobalModData
		{
			lock (modulesLock)
				return modules.GetOrDefault<T>();
		}

		public IEnumerable<T> GetAll<T>() where T : IGlobalModData
		{
			lock (modulesLock)
				return modules.WithInterface<T>().ToArray();
		}

		public T GetSettings<T>() where T : SettingsModule
		{
			return Game.Settings.GetOrCreate<T>(ObjectCreator, Manifest.Id);
		}

		bool disposed;

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;

			LoadScreen?.Dispose();
			MapCache?.Dispose();

			ObjectCreator?.Dispose();

			foreach (var module in modules)
			{
				var disposableModule = module as IDisposable;
				disposableModule?.Dispose();
			}

			ModFiles?.UnmountAll();
		}

		sealed class LazyTerrainDictionary : IReadOnlyDictionary<string, ITerrainInfo>
		{
			readonly Dictionary<string, Lazy<ITerrainInfo>> entries = [];

			public LazyTerrainDictionary(IReadOnlyFileSystem fileSystem, ITerrainLoader terrainLoader, ImmutableArray<string> tileSetFiles)
			{
				foreach (var file in tileSetFiles)
				{
					var id = TryReadTilesetId(fileSystem, file);
					if (id != null)
					{
						var path = file;
						entries.Add(id, new Lazy<ITerrainInfo>(() => terrainLoader.ParseTerrain(fileSystem, path), LazyThreadSafetyMode.ExecutionAndPublication));
					}
					else
					{
						var parsed = terrainLoader.ParseTerrain(fileSystem, file);
						entries.Add(parsed.Id, new Lazy<ITerrainInfo>(() => parsed, LazyThreadSafetyMode.None));
					}
				}
			}

			static string TryReadTilesetId(IReadOnlyFileSystem fileSystem, string file)
			{
				if (!fileSystem.TryOpen(file, out var stream))
					return null;

				using (stream)
				using (var reader = new StreamReader(stream))
				{
					var inGeneral = false;
					string line;
					while ((line = reader.ReadLine()) != null)
					{
						var span = line.AsSpan();
						if (span.IsEmpty || span[0] == '#')
							continue;

						if (!char.IsWhiteSpace(span[0]))
						{
							if (inGeneral)
								break;

							inGeneral = span.TrimEnd().Equals("General:", StringComparison.Ordinal);
							continue;
						}

						if (!inGeneral)
							continue;

						var trimmed = span.Trim();
						if (trimmed.StartsWith("Id:", StringComparison.Ordinal))
						{
							var value = trimmed[3..].Trim();
							var commentIdx = value.IndexOf('#');
							if (commentIdx >= 0)
								value = value[..commentIdx].TrimEnd();

							if (!value.IsEmpty)
								return value.ToString();
						}
					}
				}

				return null;
			}

			public ITerrainInfo this[string key] => entries[key].Value;
			public IEnumerable<string> Keys => entries.Keys;
			public IEnumerable<ITerrainInfo> Values => entries.Values.Select(v => v.Value);
			public int Count => entries.Count;
			public bool ContainsKey(string key) => entries.ContainsKey(key);

			public bool TryGetValue(string key, out ITerrainInfo value)
			{
				if (entries.TryGetValue(key, out var lazy))
				{
					value = lazy.Value;
					return true;
				}

				value = null;
				return false;
			}

			public IEnumerator<KeyValuePair<string, ITerrainInfo>> GetEnumerator()
			{
				foreach (var kv in entries)
					yield return new KeyValuePair<string, ITerrainInfo>(kv.Key, kv.Value.Value);
			}

			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}
	}

	public interface ILoadScreen : IDisposable
	{
		/// <summary>Initializes the loadscreen with yaml data from the LoadScreen block in mod.yaml.</summary>
		void Init(Manifest manifest, IReadOnlyFileSystem fileSystem);

		/// <summary>Called at arbitrary times during mod load to rerender the loadscreen.</summary>
		void Display();

		/// <summary>
		/// Called before loading the mod assets.
		/// Returns false if mod loading should be aborted (e.g. switching to another mod instead).
		/// </summary>
		bool BeforeLoad(ModData modData);

		/// <summary>Called when the engine expects to connect to a server/replay or load the shellmap.</summary>
		void StartGame(Arguments args);
	}

	public interface IFileSystemLoader
	{
		void Mount(Manifest manifest, FS fileSystem, ObjectCreator objectCreator);
	}
}

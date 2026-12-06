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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public readonly record struct RA2SmudgeTypeDefinition(string Name, int Width, int Height, bool Burn, bool Crater);

	public readonly record struct RA2PlacedSmudge(CPos Origin, RA2SmudgeTypeDefinition Definition);

	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Unified Red Alert 2 and Yuri's Revenge scorch mark and crater layer matching retail SmudgeTypeClass/SmudgeClass behavior.",
		"Attach to ^BaseWorld before ResourceRenderer so smudges render beneath resources and inside the map editor.")]
	public class RA2SmudgeLayerInfo : TraitInfo
	{
		static readonly ImmutableArray<RA2SmudgeTypeDefinition> DefaultSmudgeDefinitions =
		[
			new("burnt01", 1, 1, true, false),
			new("burnt02", 1, 1, true, false),
			new("burnt03", 1, 1, true, false),
			new("burnt04", 1, 1, true, false),
			new("burnt05", 1, 1, true, false),
			new("burnt06", 1, 1, true, false),
			new("burnt07", 2, 1, true, false),
			new("burnt08", 2, 1, true, false),
			new("burnt09", 1, 2, true, false),
			new("burnt10", 1, 2, true, false),
			new("burnt11", 2, 2, true, false),
			new("burnt12", 2, 2, true, false),
			new("crater01", 1, 1, false, true),
			new("crater02", 1, 1, false, true),
			new("crater03", 1, 1, false, true),
			new("crater04", 1, 1, false, true),
			new("crater05", 1, 1, false, true),
			new("crater06", 1, 1, false, true),
			new("crater07", 1, 1, false, true),
			new("crater08", 1, 1, false, true),
			new("crater09", 1, 1, false, true),
			new("crater10", 1, 1, false, true),
			new("crater11", 2, 2, false, true),
			new("crater12", 2, 2, false, true),
		];

		static readonly FrozenDictionary<string, RA2SmudgeTypeDefinition> DefaultDefinitionsByName =
			DefaultSmudgeDefinitions.ToFrozenDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);

		[Desc("Sprite image name containing all scorch and crater sequences.")]
		public readonly string Sequence = "smudges";

		[PaletteReference]
		[Desc("Palette used to render smudges.")]
		public readonly string Palette = TileSet.TerrainPaletteInternalName;

		[Desc("Maximum height above terrain for an animation's middle frame to spawn a smudge (retail: 30 leptons = 120 WDist).")]
		public readonly WDist MaxAnimationAltitude = new(120);

		[Desc("Minimum animation middle-frame width (in pixels) required to allow multi-cell smudges (retail: > 60).")]
		public readonly int BigSmudgeWidthThreshold = 60;

		[Desc("Minimum animation middle-frame height (in pixels) required to allow multi-cell smudges (retail: > 50).")]
		public readonly int BigSmudgeHeightThreshold = 50;

		[Desc("Require terrain template Morphable=true (retail IsoTileType->Morphable) to allow smudge placement.")]
		public readonly bool RequireMorphableTerrain = true;

		[Desc("Terrain type name treated as a bridge overlay that blocks smudge placement.")]
		public readonly string BridgeTerrainType = "Bridge";

		[FieldLoader.LoadUsing(nameof(LoadInitialSmudges))]
		[Desc("Pre-placed map smudges (imported from retail [Smudge] sections).")]
		public readonly FrozenDictionary<CPos, string> InitialSmudges;

		public static bool IsKnownSmudgeType(string name)
		{
			return !string.IsNullOrEmpty(name) && DefaultDefinitionsByName.ContainsKey(name);
		}

		public static bool TryGetDefaultDefinition(string name, out RA2SmudgeTypeDefinition definition)
		{
			if (string.IsNullOrEmpty(name))
			{
				definition = default;
				return false;
			}

			return DefaultDefinitionsByName.TryGetValue(name, out definition);
		}

		public static ImmutableArray<RA2SmudgeTypeDefinition> GetDefaultDefinitions()
		{
			return DefaultSmudgeDefinitions;
		}

		public static object LoadInitialSmudges(MiniYaml yaml)
		{
			var smudges = new Dictionary<CPos, string>();
			var smudgeYaml = yaml.NodeWithKeyOrDefault("InitialSmudges");
			if (smudgeYaml != null)
			{
				foreach (var node in smudgeYaml.Value.Nodes)
				{
					try
					{
						var cell = FieldLoader.GetValue<CPos>("key", node.Key);
						var type = node.Value.Value?.Trim().ToLowerInvariant();
						if (!string.IsNullOrEmpty(type))
							smudges[cell] = type;
					}
					catch
					{
						// Ignore malformed smudge entries.
					}
				}
			}

			return smudges.ToFrozenDictionary();
		}

		public override object Create(ActorInitializer init) { return new RA2SmudgeLayer(init.Self, this); }
	}

	public class RA2SmudgeLayer : ISmudgeLayer, IAnimSmudgeLayer, IRenderOverlay, IWorldLoaded, ITickRender, INotifyActorDisposing
	{
		// Retail 2x2 smudges anchored at (x, y) extend down 2 isometric rows to (x+1, y+1).
		const int MultiCellExtraTopRows = 2;

		sealed class SmudgeInstance
		{
			public readonly CPos Origin;
			public readonly RA2SmudgeTypeDefinition Definition;
			public readonly ISpriteSequence Sequence;
			public readonly bool IsInitial;

			public SmudgeInstance(CPos origin, RA2SmudgeTypeDefinition definition, ISpriteSequence sequence, bool isInitial)
			{
				Origin = origin;
				Definition = definition;
				Sequence = sequence;
				IsInitial = isInitial;
			}
		}

		public readonly RA2SmudgeLayerInfo Info;

		readonly World world;
		readonly MersenneTwister random;
		readonly ITemplatedTerrainInfo templatedTerrain;
		readonly byte bridgeTerrainIndex;
		readonly Dictionary<string, (RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> definitionsByName = new(StringComparer.OrdinalIgnoreCase);
		readonly List<(RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> burnDefinitions = [];
		readonly List<(RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> craterDefinitions = [];

		// Authoritative logical occupancy across all footprint cells (for CanPlace and multi-cell RemoveSmudge).
		readonly Dictionary<CPos, SmudgeInstance> occupiedCells = [];
		readonly Dictionary<CPos, SmudgeInstance> activeOrigins = [];

		// Presentation-side GPU layer state (fog-synchronized).
		readonly Dictionary<CPos, SmudgeInstance> renderedOrigins = [];
		readonly HashSet<CPos> dirtyOrigins = [];
		readonly List<CPos> syncBuffer = [];

		// Reusable selection buffers.
		readonly List<(RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> candidateBuffer = [];
		readonly List<(RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> preferredBuffer = [];

		IResourceLayer resourceLayer;
		BuildingInfluence buildingInfluence;
		TerrainSpriteLayer render;
		PaletteReference paletteReference;
		Player lastRenderPlayer;
		bool disposed;

		public int ActiveSmudgeCount => activeOrigins.Count;

		public RA2SmudgeLayer(Actor self, RA2SmudgeLayerInfo info)
		{
			Info = info;
			world = self.World;

			// Strictly presentation-side RNG seeded independently so smudge selection never perturbs World.SharedRandom.
			var seed = (world.LobbyInfo?.GlobalSettings.RandomSeed ?? 0) ^ 0x534D4447;
			random = new MersenneTwister(seed);

			templatedTerrain = world.Map.Rules.TerrainInfo as ITemplatedTerrainInfo;
			bridgeTerrainIndex = ResolveTerrainIndex(world.Map.Rules.TerrainInfo, info.BridgeTerrainType);

			LoadDefinitions();

			// Retail SmudgeClass::Read_INI places map smudges directly without calling CanPlace.
			if (Info.InitialSmudges != null)
			{
				foreach (var kv in Info.InitialSmudges)
					PlaceInitialSmudge(kv.Key, kv.Value);
			}

			world.Map.Tiles.CellEntryChanged += OnCellChanged;
			world.Map.CustomTerrain.CellEntryChanged += OnCellChanged;
			world.Map.Ramp.CellEntryChanged += OnCellChanged;
			world.Map.Height.CellEntryChanged += OnCellChanged;
		}

		static byte ResolveTerrainIndex(ITerrainInfo terrainInfo, string terrainType)
		{
			if (string.IsNullOrEmpty(terrainType))
				return byte.MaxValue;

			for (byte i = 0; i < terrainInfo.TerrainTypes.Length; i++)
			{
				if (terrainInfo.TerrainTypes[i].Type == terrainType)
					return i;
			}

			return byte.MaxValue;
		}

		void LoadDefinitions()
		{
			var sequences = world.Map.Sequences;
			var hasSequenceImage = sequences != null && sequences.HasImage(Info.Sequence);

			foreach (var def in RA2SmudgeLayerInfo.GetDefaultDefinitions())
			{
				ISpriteSequence seq = null;
				if (hasSequenceImage && sequences.HasSequence(Info.Sequence, def.Name))
					seq = sequences.GetSequence(Info.Sequence, def.Name);
				else if (hasSequenceImage)
					continue;

				var entry = (def, seq);
				definitionsByName[def.Name] = entry;
				if (def.Burn)
					burnDefinitions.Add(entry);
				if (def.Crater)
					craterDefinitions.Add(entry);
			}
		}

		public void WorldLoaded(World w, WorldRenderer wr)
		{
			resourceLayer = w.WorldActor.TraitOrDefault<IResourceLayer>();
			buildingInfluence = w.WorldActor.TraitOrDefault<BuildingInfluence>();
			lastRenderPlayer = w.RenderPlayer;

			if (wr != null)
			{
				Sprite firstSprite = null;
				foreach (var (_, sequence) in definitionsByName.Values)
				{
					if (sequence == null || sequence.Length == 0)
						continue;

					var sprite = sequence.GetSprite(0);
					if (firstSprite == null)
						firstSprite = sprite;
					else if (sprite.BlendMode != firstSprite.BlendMode)
						throw new InvalidDataException("Smudges specify different blend modes.");
				}

				if (firstSprite != null)
				{
					var emptySprite = new Sprite(firstSprite.Sheet, Rectangle.Empty, TextureChannel.Alpha);
					paletteReference = wr.Palette(Info.Palette);
					render = new TerrainSpriteLayer(w, wr, emptySprite, firstSprite.BlendMode, true);

					foreach (var kv in activeOrigins)
					{
						if (kv.Value.IsInitial && kv.Value.Sequence != null)
						{
							render.Update(kv.Key, kv.Value.Sequence, paletteReference, 0);
							renderedOrigins[kv.Key] = kv.Value;
						}
					}
				}
			}
		}

		void PlaceInitialSmudge(CPos origin, string typeName)
		{
			if (!world.Map.Contains(origin) || !definitionsByName.TryGetValue(typeName, out var entry))
				return;

			// Clear any overlapping existing initial smudge before registering this footprint.
			for (var dy = 0; dy < entry.Definition.Height; dy++)
			{
				for (var dx = 0; dx < entry.Definition.Width; dx++)
				{
					var c = origin + new CVec(dx, dy);
					if (occupiedCells.TryGetValue(c, out var existing))
						ClearImmediate(existing);
				}
			}

			var instance = new SmudgeInstance(origin, entry.Definition, entry.Sequence, isInitial: true);
			RegisterInstance(instance);

			if (render != null && instance.Sequence != null)
			{
				render.Update(origin, instance.Sequence, paletteReference, 0);
				renderedOrigins[origin] = instance;
			}
		}

		void ClearImmediate(SmudgeInstance instance)
		{
			UnregisterInstance(instance);
			if (renderedOrigins.Remove(instance.Origin))
				render?.Clear(instance.Origin);
			dirtyOrigins.Remove(instance.Origin);
		}

		public bool TryGetSmudgeAt(CPos cell, out RA2PlacedSmudge smudge)
		{
			if (occupiedCells.TryGetValue(cell, out var instance))
			{
				smudge = new RA2PlacedSmudge(instance.Origin, instance.Definition);
				return true;
			}

			smudge = default;
			return false;
		}

		public IEnumerable<RA2PlacedSmudge> GetAllSmudges()
		{
			return activeOrigins.Values.Select(i => new RA2PlacedSmudge(i.Origin, i.Definition));
		}

		public bool CanPlace(CPos origin, int width, int height, bool ignoreBuildings = false, Actor ignoredBuilding = null)
		{
			if (!world.Map.Contains(origin))
				return false;

			var originHeight = world.Map.Height[origin];
			var rl = resourceLayer ?? world.WorldActor.TraitOrDefault<IResourceLayer>();
			var bi = buildingInfluence ?? world.WorldActor.TraitOrDefault<BuildingInfluence>();

			for (var dy = 0; dy < height; dy++)
			{
				for (var dx = 0; dx < width; dx++)
				{
					var cell = origin + new CVec(dx, dy);
					if (!world.Map.Contains(cell))
						return false;

					// Flat terrain only (retail cell->SlopeIndex == 0) and uniform elevation across footprint.
					if (world.Map.Ramp[cell] != 0 || world.Map.Height[cell] != originHeight)
						return false;

					// Never overwrite or stack on an existing smudge (scorch or crater).
					if (occupiedCells.ContainsKey(cell))
						return false;

					// Retail cell->OverlayTypeIndex == -1: block resources (Ore/Gems) and bridges.
					if (rl != null && !string.IsNullOrEmpty(rl.GetResource(cell).Type))
						return false;

					if (bridgeTerrainIndex != byte.MaxValue && world.Map.CustomTerrain[cell] == bridgeTerrainIndex)
						return false;

					if (!IsMorphableTerrain(cell))
						return false;

					if (HasBlockingActorAt(cell, bi, ignoreBuildings, ignoredBuilding))
						return false;
				}
			}

			return true;
		}

		bool IsMorphableTerrain(CPos cell)
		{
			if (!Info.RequireMorphableTerrain)
				return true;

			if (templatedTerrain != null)
			{
				var tile = world.Map.Tiles[cell];
				return templatedTerrain.Templates.TryGetValue(tile.Type, out var template) && template.Morphable;
			}

			return true;
		}

		bool HasBlockingActorAt(CPos cell, BuildingInfluence bi, bool ignoreBuildings, Actor ignoredBuilding)
		{
			if (bi != null)
			{
				foreach (var b in bi.GetBuildingsAt(cell))
				{
					if (b == ignoredBuilding || b.Disposed)
						continue;

					var blocker = b.TraitOrDefault<RA2SmudgeBlocker>();
					var blockType = blocker != null ? blocker.Info.Type : SmudgeBlockType.Building;
					if (blockType == SmudgeBlockType.Overlay)
						return true;

					if (blockType == SmudgeBlockType.Building && !ignoreBuildings)
						return true;
				}
			}

			foreach (var a in world.ActorMap.GetActorsAt(cell))
			{
				if (a == ignoredBuilding || a.Disposed)
					continue;

				var blocker = a.TraitOrDefault<RA2SmudgeBlocker>();
				if (blocker != null && blocker.Info.Type == SmudgeBlockType.Overlay)
					return true;
			}

			return false;
		}

		public bool CreateRandomBurn(CPos cell, int widthPx, int heightPx, bool forceBig = false, Actor ignoredBuilding = null)
		{
			return CreateRandomSmudge(cell, burnDefinitions, widthPx, heightPx, forceBig, ignoredBuilding);
		}

		public bool CreateRandomCrater(CPos cell, int widthPx, int heightPx, bool forceBig = false, Actor ignoredBuilding = null)
		{
			return CreateRandomSmudge(cell, craterDefinitions, widthPx, heightPx, forceBig, ignoredBuilding);
		}

		public bool CreateRandomBurnOrCrater(CPos cell, int widthPx, int heightPx, bool forceBig = false, Actor ignoredBuilding = null)
		{
			return random.Next(2) == 0
				? CreateRandomBurn(cell, widthPx, heightPx, forceBig, ignoredBuilding)
				: CreateRandomCrater(cell, widthPx, heightPx, forceBig, ignoredBuilding);
		}

		public int NextRandomRange(int minInclusive, int maxExclusive)
		{
			return random.Next(minInclusive, maxExclusive);
		}

		bool CreateRandomSmudge(
			CPos cell,
			List<(RA2SmudgeTypeDefinition Definition, ISpriteSequence Sequence)> pool,
			int widthPx,
			int heightPx,
			bool forceBig,
			Actor ignoredBuilding)
		{
			if (pool.Count == 0)
				return false;

			candidateBuffer.Clear();
			preferredBuffer.Clear();

			// Retail CreateRandomBurn / CreateRandomCrater pass 1: all placeable smudge types.
			// Note: retail forwards forceBig as ignoreBuildings to CanPlace.
			// Cache the 4 standard footprints (1x1, 2x1, 1x2, 2x2) to avoid re-running CanPlace 10-12x on the same cell.
			if (!CanPlace(cell, 1, 1, ignoreBuildings: forceBig, ignoredBuilding: ignoredBuilding))
				return false;

			bool? can2x1 = null;
			bool? can1x2 = null;
			bool? can2x2 = null;
			for (var i = 0; i < pool.Count; i++)
			{
				var entry = pool[i];
				var w = entry.Definition.Width;
				var h = entry.Definition.Height;
				bool canPlace;
				if (w == 1 && h == 1)
					canPlace = true;
				else if (w == 2 && h == 1)
					canPlace = can2x1 ??= CanPlace(cell, 2, 1, ignoreBuildings: forceBig, ignoredBuilding: ignoredBuilding);
				else if (w == 1 && h == 2)
					canPlace = can1x2 ??= CanPlace(cell, 1, 2, ignoreBuildings: forceBig, ignoredBuilding: ignoredBuilding);
				else if (w == 2 && h == 2)
					canPlace = can2x2 ??= CanPlace(cell, 2, 2, ignoreBuildings: forceBig, ignoredBuilding: ignoredBuilding);
				else
					canPlace = CanPlace(cell, w, h, ignoreBuildings: forceBig, ignoredBuilding: ignoredBuilding);

				if (canPlace)
					candidateBuffer.Add(entry);
			}

			if (candidateBuffer.Count == 0)
				return false;

			// Pass 2: retail size filter.
			var allowMultiCell = widthPx > Info.BigSmudgeWidthThreshold && heightPx > Info.BigSmudgeHeightThreshold;
			for (var i = 0; i < candidateBuffer.Count; i++)
			{
				var entry = candidateBuffer[i];
				var def = entry.Definition;
				if (!forceBig)
				{
					if ((def.Width == 1 && def.Height == 1) || allowMultiCell)
						preferredBuffer.Add(entry);
				}
				else
				{
					if (def.Width > 1 && def.Height > 1)
						preferredBuffer.Add(entry);
				}
			}

			var selection = preferredBuffer.Count > 0 ? preferredBuffer : candidateBuffer;
			var (chosenDef, chosenSeq) = selection[random.Next(selection.Count)];
			PlaceSmudgeInternal(cell, chosenDef, chosenSeq);
			return true;
		}

		public bool TryPlaceSpecific(CPos origin, string typeName, bool checkPlacement = true, bool ignoreBuildings = false, Actor ignoredBuilding = null)
		{
			if (!definitionsByName.TryGetValue(typeName, out var entry))
				return false;

			if (checkPlacement && !CanPlace(origin, entry.Definition.Width, entry.Definition.Height, ignoreBuildings, ignoredBuilding))
				return false;

			if (!checkPlacement)
			{
				for (var dy = 0; dy < entry.Definition.Height; dy++)
				{
					for (var dx = 0; dx < entry.Definition.Width; dx++)
					{
						var c = origin + new CVec(dx, dy);
						if (occupiedCells.ContainsKey(c))
							RemoveSmudge(c);
					}
				}
			}

			PlaceSmudgeInternal(origin, entry.Definition, entry.Sequence);
			return true;
		}

		void PlaceSmudgeInternal(CPos origin, RA2SmudgeTypeDefinition definition, ISpriteSequence sequence)
		{
			var instance = new SmudgeInstance(origin, definition, sequence, isInitial: false);
			RegisterInstance(instance);
			dirtyOrigins.Add(origin);
			lastRenderSyncTick = -1;
		}

		void RegisterInstance(SmudgeInstance instance)
		{
			activeOrigins[instance.Origin] = instance;
			for (var dy = 0; dy < instance.Definition.Height; dy++)
			{
				for (var dx = 0; dx < instance.Definition.Width; dx++)
				{
					var cell = instance.Origin + new CVec(dx, dy);
					if (world.Map.Contains(cell))
						occupiedCells[cell] = instance;
				}
			}
		}

		void UnregisterInstance(SmudgeInstance instance)
		{
			activeOrigins.Remove(instance.Origin);
			for (var dy = 0; dy < instance.Definition.Height; dy++)
			{
				for (var dx = 0; dx < instance.Definition.Width; dx++)
				{
					var cell = instance.Origin + new CVec(dx, dy);
					if (occupiedCells.TryGetValue(cell, out var current) && current == instance)
						occupiedCells.Remove(cell);
				}
			}
		}

		public void OnAnimationMiddleFrame(WPos pos, ISpriteSequence sequence)
		{
			if (sequence is not ISmudgeSpawningSequence smudgeSeq || (!smudgeSeq.Scorch && !smudgeSeq.Crater))
				return;

			// Retail AnimClass::Middle skips smudges when altitude >= 30 leptons (120 WDist).
			if (world.Map.DistanceAboveTerrain(pos).Length >= Info.MaxAnimationAltitude.Length)
				return;

			var cell = world.Map.CellContaining(pos);
			var midFrame = sequence.Length > 0 ? sequence.Length / 2 : 0;
			var midSprite = sequence.Length > 0 ? sequence.GetSprite(midFrame) : null;
			var widthPx = midSprite?.Bounds.Width ?? 0;
			var heightPx = midSprite?.Bounds.Height ?? 0;

			if (smudgeSeq.Scorch && smudgeSeq.Crater)
			{
				CreateRandomBurnOrCrater(cell, widthPx, heightPx, forceBig: false);
			}
			else if (smudgeSeq.Scorch)
			{
				CreateRandomBurn(cell, widthPx, heightPx, forceBig: false);
			}
			else if (smudgeSeq.Crater)
			{
				if (smudgeSeq.ForceBigCraters)
					CreateRandomCrater(cell, 300, 300, forceBig: true);
				else
					CreateRandomCrater(cell, widthPx, heightPx, forceBig: false);
			}
		}

		public void RemoveSmudge(CPos loc)
		{
			if (!occupiedCells.TryGetValue(loc, out var instance))
				return;

			UnregisterInstance(instance);
			dirtyOrigins.Add(instance.Origin);
			lastRenderSyncTick = -1;
		}

		void OnCellChanged(CPos cell)
		{
			if (!occupiedCells.TryGetValue(cell, out var instance))
				return;

			if (!world.Map.Contains(cell)
				|| world.Map.Ramp[cell] != 0
				|| world.Map.Height[cell] != world.Map.Height[instance.Origin]
				|| (bridgeTerrainIndex != byte.MaxValue && world.Map.CustomTerrain[cell] == bridgeTerrainIndex)
				|| !IsMorphableTerrain(cell))
			{
				RemoveSmudge(cell);
			}
		}

		bool IsFootprintVisible(CPos origin, RA2SmudgeTypeDefinition def)
		{
			for (var dy = 0; dy < def.Height; dy++)
			{
				for (var dx = 0; dx < def.Width; dx++)
				{
					var cell = origin + new CVec(dx, dy);
					if (world.Map.Contains(cell) && !world.FogObscures(cell))
						return true;
				}
			}

			return false;
		}

		int lastRenderSyncTick = -1;

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			if (render == null)
				return;

			var renderPlayerChanged = lastRenderPlayer != world.RenderPlayer;
			if (renderPlayerChanged)
			{
				lastRenderPlayer = world.RenderPlayer;

				foreach (var origin in renderedOrigins.Keys)
					render.Clear(origin);

				renderedOrigins.Clear();
				dirtyOrigins.Clear();

				foreach (var kv in activeOrigins)
				{
					if (kv.Value.IsInitial)
					{
						if (kv.Value.Sequence != null)
						{
							render.Update(kv.Key, kv.Value.Sequence, paletteReference, 0);
							renderedOrigins[kv.Key] = kv.Value;
						}
					}
					else
					{
						dirtyOrigins.Add(kv.Key);
					}
				}
			}

			if (dirtyOrigins.Count == 0)
				return;

			if (!renderPlayerChanged && lastRenderSyncTick == world.WorldTick)
				return;

			lastRenderSyncTick = world.WorldTick;

			syncBuffer.Clear();
			foreach (var origin in dirtyOrigins)
			{
				var hasActive = activeOrigins.TryGetValue(origin, out var active);
				var hasRendered = renderedOrigins.TryGetValue(origin, out var rendered);

				if (!hasActive && !hasRendered)
				{
					syncBuffer.Add(origin);
					continue;
				}

				var def = hasActive ? active.Definition : rendered.Definition;
				if (!IsFootprintVisible(origin, def))
					continue;

				if (hasActive && active.Sequence != null)
				{
					render.Update(origin, active.Sequence, paletteReference, 0);
					renderedOrigins[origin] = active;
				}
				else
				{
					render.Clear(origin);
					renderedOrigins.Remove(origin);
				}

				syncBuffer.Add(origin);
			}

			for (var i = 0; i < syncBuffer.Count; i++)
				dirtyOrigins.Remove(syncBuffer[i]);
		}

		void IRenderOverlay.Render(WorldRenderer wr)
		{
			render?.Draw(wr.Viewport, MultiCellExtraTopRows);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed)
				return;

			world.Map.Tiles.CellEntryChanged -= OnCellChanged;
			world.Map.CustomTerrain.CellEntryChanged -= OnCellChanged;
			world.Map.Ramp.CellEntryChanged -= OnCellChanged;
			world.Map.Height.CellEntryChanged -= OnCellChanged;

			render?.Dispose();
			disposed = true;
		}
	}
}

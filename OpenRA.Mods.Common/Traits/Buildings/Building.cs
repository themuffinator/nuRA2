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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public enum FootprintCellType
	{
		Empty = '_',
		OccupiedPassable = '=',
		Occupied = 'x',
		OccupiedUntargetable = 'X',
		OccupiedPassableTransitOnly = '+'
	}

	public class BuildingInfo : TraitInfo, IOccupySpaceInfo, IPlaceBuildingDecorationInfo
	{
		[Desc("Where you are allowed to place the building (Water, Clear, ...)")]
		public readonly FrozenSet<string> TerrainTypes = [];

		[Desc("x means cell is blocked, capital X means blocked but not counting as targetable, ",
			"= means part of the footprint but passable, _ means completely empty.")]
		[FieldLoader.LoadUsing(nameof(LoadFootprint))]
		public readonly FrozenDictionary<CVec, FootprintCellType> Footprint;

		public readonly CVec Dimensions = new(1, 1);

		[Desc("Shift center of the actor by this offset.")]
		public readonly WVec LocalCenterOffset = WVec.Zero;

		public readonly bool RequiresBaseProvider = false;

		public readonly bool AllowInvalidPlacement = false;

		[Desc("Clear smudges from underneath the building footprint.")]
		public readonly bool RemoveSmudgesOnBuild = true;

		[Desc("Clear smudges from underneath the building footprint on sell.")]
		public readonly bool RemoveSmudgesOnSell = true;

		[Desc("Clear smudges from underneath the building footprint on transform.")]
		public readonly bool RemoveSmudgesOnTransform = true;

		public readonly ImmutableArray<string> BuildSounds = [];

		public readonly ImmutableArray<string> UndeploySounds = [];

		CVec[] cachedTiles;
		CVec[] cachedFrozenUnderFogTiles;
		CVec[] cachedOccupiedTiles;
		CVec[] cachedPathableTiles;
		CVec[] cachedTransitOnlyTiles;

		public override object Create(ActorInitializer init) { return new Building(init, this); }

		protected static object LoadFootprint(MiniYaml yaml)
		{
			var footprintYaml = yaml.NodeWithKeyOrDefault("Footprint");
			var footprintChars = footprintYaml?.Value.Value.Where(x => !char.IsWhiteSpace(x)).ToArray() ?? ['x'];

			var dimensionsYaml = yaml.NodeWithKeyOrDefault("Dimensions");
			var dim = dimensionsYaml != null ? FieldLoader.GetValue<CVec>("Dimensions", dimensionsYaml.Value.Value) : new CVec(1, 1);

			if (footprintChars.Length != dim.X * dim.Y)
			{
				var fp = footprintYaml?.Value.Value ?? "x";
				var dims = dim.X + "x" + dim.Y;
				throw new YamlException($"Invalid footprint: {fp} does not match dimensions {dims}");
			}

			var index = 0;
			var ret = new Dictionary<CVec, FootprintCellType>(dim.X * dim.Y);
			for (var y = 0; y < dim.Y; y++)
			{
				for (var x = 0; x < dim.X; x++)
				{
					var c = footprintChars[index++];
					if (!Enum.IsDefined(typeof(FootprintCellType), (FootprintCellType)c))
						throw new YamlException($"Invalid footprint cell type '{c}'");

					ret[new CVec(x, y)] = (FootprintCellType)c;
				}
			}

			return ret.ToFrozenDictionary();
		}

		void EnsureFootprintCaches()
		{
			if (cachedTiles != null)
				return;

			var empty = new List<CVec>();
			var passable = new List<CVec>();
			var occupied = new List<CVec>();
			var untargetable = new List<CVec>();
			var transitOnly = new List<CVec>();
			foreach (var kv in Footprint)
			{
				switch (kv.Value)
				{
					case FootprintCellType.Empty: empty.Add(kv.Key); break;
					case FootprintCellType.OccupiedPassable: passable.Add(kv.Key); break;
					case FootprintCellType.Occupied: occupied.Add(kv.Key); break;
					case FootprintCellType.OccupiedUntargetable: untargetable.Add(kv.Key); break;
					case FootprintCellType.OccupiedPassableTransitOnly: transitOnly.Add(kv.Key); break;
				}
			}

			var tiles = new CVec[passable.Count + occupied.Count + untargetable.Count + transitOnly.Count];
			var idx = 0;
			passable.CopyTo(tiles, idx); idx += passable.Count;
			occupied.CopyTo(tiles, idx); idx += occupied.Count;
			untargetable.CopyTo(tiles, idx); idx += untargetable.Count;
			transitOnly.CopyTo(tiles, idx);

			var frozen = new CVec[empty.Count + tiles.Length];
			empty.CopyTo(frozen, 0);
			tiles.CopyTo(frozen, empty.Count);

			var occupiedAll = new CVec[occupied.Count + untargetable.Count + transitOnly.Count];
			idx = 0;
			occupied.CopyTo(occupiedAll, idx); idx += occupied.Count;
			untargetable.CopyTo(occupiedAll, idx); idx += untargetable.Count;
			transitOnly.CopyTo(occupiedAll, idx);

			var pathable = new CVec[empty.Count + passable.Count];
			empty.CopyTo(pathable, 0);
			passable.CopyTo(pathable, empty.Count);

			cachedFrozenUnderFogTiles = frozen;
			cachedOccupiedTiles = occupiedAll;
			cachedPathableTiles = pathable;
			cachedTransitOnlyTiles = transitOnly.ToArray();
			cachedTiles = tiles;
		}

		static IEnumerable<CPos> OffsetTiles(CPos location, CVec[] offsets)
		{
			for (var i = 0; i < offsets.Length; i++)
				yield return location + offsets[i];
		}

		public IEnumerable<CPos> FootprintTiles(CPos location, FootprintCellType type)
		{
			foreach (var kv in Footprint)
				if (kv.Value == type)
					yield return location + kv.Key;
		}

		public IEnumerable<CPos> Tiles(CPos location)
		{
			EnsureFootprintCaches();
			return OffsetTiles(location, cachedTiles);
		}

		public IEnumerable<CPos> FrozenUnderFogTiles(CPos location)
		{
			EnsureFootprintCaches();
			return OffsetTiles(location, cachedFrozenUnderFogTiles);
		}

		public IEnumerable<CPos> OccupiedTiles(CPos location)
		{
			EnsureFootprintCaches();
			return OffsetTiles(location, cachedOccupiedTiles);
		}

		public IEnumerable<CPos> PathableTiles(CPos location)
		{
			EnsureFootprintCaches();
			return OffsetTiles(location, cachedPathableTiles);
		}

		public IEnumerable<CPos> TransitOnlyTiles(CPos location)
		{
			EnsureFootprintCaches();
			return OffsetTiles(location, cachedTransitOnlyTiles);
		}

		public WVec CenterOffset(World w)
		{
			var off = (w.Map.CenterOfCell(new CPos(Dimensions.X, Dimensions.Y)) - w.Map.CenterOfCell(new CPos(1, 1))) / 2;
			return off - new WVec(0, 0, off.Z) + LocalCenterOffset;
		}

		public BaseProvider FindBaseProvider(World world, Player p, CPos topLeft)
		{
			var center = world.Map.CenterOfCell(topLeft) + CenterOffset(world);
			var mapBuildRadius = world.WorldActor.TraitOrDefault<MapBuildRadius>();
			var allyBuildEnabled = mapBuildRadius != null && mapBuildRadius.AllyBuildRadiusEnabled;

			if (mapBuildRadius == null || !mapBuildRadius.BuildRadiusEnabled)
				return null;

			foreach (var bp in world.ActorsWithTrait<BaseProvider>())
			{
				var validOwner = bp.Actor.Owner == p || (allyBuildEnabled && bp.Actor.Owner.RelationshipWith(p) == PlayerRelationship.Ally);
				if (!validOwner || !bp.Trait.Ready())
					continue;

				// Range is counted from the center of the actor, not from each cell.
				var target = Target.FromPos(bp.Actor.CenterPosition);
				if (target.IsInRange(center, bp.Trait.Info.Range))
					return bp.Trait;
			}

			return null;
		}

		static bool AnyGivesBuildableArea(IEnumerable<Actor> actors, Player p, bool allyBuildEnabled, RequiresBuildableAreaInfo rba)
		{
			foreach (var a in actors)
			{
				if (!a.IsInWorld)
					continue;

				if (a.Owner != p && (!allyBuildEnabled || a.Owner.RelationshipWith(p) != PlayerRelationship.Ally))
					continue;

				foreach (var gba in a.TraitsImplementing<GivesBuildableArea>())
					if (rba.AreaTypes.Overlaps(gba.AreaTypes))
						return true;
			}

			return false;
		}

		bool IsWithinAdjacentOfTiles(CPos topLeft, CPos candidate, int adjacent)
		{
			for (var i = 0; i < cachedTiles.Length; i++)
			{
				var tile = topLeft + cachedTiles[i];
				if (Math.Abs(candidate.X - tile.X) <= adjacent && Math.Abs(candidate.Y - tile.Y) <= adjacent)
					return true;
			}

			return false;
		}

		public virtual bool IsCloseEnoughToBase(World world, Player p, ActorInfo ai, CPos topLeft)
		{
			var requiresBuildableArea = ai.TraitInfoOrDefault<RequiresBuildableAreaInfo>();
			var mapBuildRadius = world.WorldActor.TraitOrDefault<MapBuildRadius>();

			if (requiresBuildableArea == null || p.PlayerActor.Trait<DeveloperMode>().BuildAnywhere)
				return true;

			if (mapBuildRadius != null && mapBuildRadius.BuildRadiusEnabled && RequiresBaseProvider && FindBaseProvider(world, p, topLeft) == null)
				return false;

			EnsureFootprintCaches();
			if (cachedTiles.Length == 0)
				return false;

			var adjacent = requiresBuildableArea.Adjacent;
			var buildingMaxBounds = Dimensions;

			var scanStart = world.Map.Clamp(topLeft - new CVec(adjacent, adjacent));
			var scanEnd = world.Map.Clamp(topLeft + buildingMaxBounds + new CVec(adjacent, adjacent));

			var bi = world.WorldActor.Trait<BuildingInfluence>();
			var allyBuildEnabled = mapBuildRadius != null && mapBuildRadius.AllyBuildRadiusEnabled;

			for (var y = scanStart.Y; y < scanEnd.Y; y++)
			{
				for (var x = scanStart.X; x < scanEnd.X; x++)
				{
					var c = new CPos(x, y);
					if (!IsWithinAdjacentOfTiles(topLeft, c, adjacent))
						continue;

					if (AnyGivesBuildableArea(world.ActorMap.GetActorsAt(c), p, allyBuildEnabled, requiresBuildableArea))
						return true;

					// Building bibs and pathable footprint cells are not included in the ActorMap
					// TODO: Allow ActorMap to track these and finally remove the BuildingInfluence layer completely
					if (AnyGivesBuildableArea(bi.GetBuildingsAt(c), p, allyBuildEnabled, requiresBuildableArea))
						return true;
				}
			}

			return false;
		}

		public IReadOnlyDictionary<CPos, SubCell> OccupiedCells(ActorInfo info, CPos topLeft, SubCell subCell = SubCell.Any)
		{
			return OccupiedTiles(topLeft)
				.ToDictionary(c => c, c => SubCell.FullCell);
		}

		bool IOccupySpaceInfo.SharesCell => false;

		public IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World w, ActorInfo ai, WPos centerPosition)
		{
			if (!RequiresBaseProvider)
				return SpriteRenderable.None;

			return w.ActorsWithTrait<BaseProvider>().SelectMany(a => a.Trait.RangeCircleRenderables());
		}
	}

	public class Building : IOccupySpace, ITargetableCells, INotifySold, INotifyTransform, ISync,
		INotifyAddedToWorld, INotifyRemovedFromWorld
	{
		public readonly BuildingInfo Info;

		readonly Actor self;
		readonly BuildingInfluence influence;

		readonly (CPos, SubCell)[] occupiedCells;
		readonly (CPos, SubCell)[] targetableCells;
		readonly CPos[] transitOnlyCells;

		[VerifySync]
		public CPos TopLeft { get; }
		public WPos CenterPosition { get; }

		public Building(ActorInitializer init, BuildingInfo info)
		{
			self = init.Self;
			TopLeft = init.GetValue<LocationInit, CPos>();
			Info = info;
			influence = self.World.WorldActor.Trait<BuildingInfluence>();

			occupiedCells = Info.OccupiedTiles(TopLeft)
				.Select(c => (c, SubCell.FullCell)).ToArray();

			targetableCells = Info.FootprintTiles(TopLeft, FootprintCellType.Occupied)
				.Select(c => (c, SubCell.FullCell)).ToArray();

			transitOnlyCells = Info.TransitOnlyTiles(TopLeft).ToArray();

			CenterPosition = init.World.Map.CenterOfCell(TopLeft) + Info.CenterOffset(init.World);
		}

		public (CPos, SubCell)[] OccupiedCells() { return occupiedCells; }

		public CPos[] TransitOnlyCells() { return transitOnlyCells; }

		(CPos, SubCell)[] ITargetableCells.TargetableCells() { return targetableCells; }

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			AddedToWorld(self);
		}

		protected virtual void AddedToWorld(Actor self)
		{
			if (Info.RemoveSmudgesOnBuild)
				RemoveSmudges();

			self.World.AddToMaps(self, this);
			influence.AddInfluence(self, Info.Tiles(self.Location));
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			self.World.RemoveFromMaps(self, this);
			influence.RemoveInfluence(self, Info.Tiles(self.Location));
		}

		void INotifySold.Selling(Actor self)
		{
			if (Info.RemoveSmudgesOnSell)
				RemoveSmudges();
		}

		void INotifySold.Sold(Actor self) { }

		void INotifyTransform.BeforeTransform(Actor self)
		{
			if (Info.RemoveSmudgesOnTransform)
				RemoveSmudges();

			foreach (var s in Info.UndeploySounds)
				Game.Sound.PlayToPlayer(SoundType.World, self.Owner, s, self.CenterPosition);
		}

		void INotifyTransform.OnTransform(Actor self) { }
		void INotifyTransform.AfterTransform(Actor self) { }

		public void RemoveSmudges()
		{
			var smudgeLayers = self.World.WorldActor.TraitsImplementing<ISmudgeLayer>();

			foreach (var smudgeLayer in smudgeLayers)
				foreach (var footprintTile in Info.Tiles(self.Location))
					smudgeLayer.RemoveSmudge(footprintTile);
		}
	}
}

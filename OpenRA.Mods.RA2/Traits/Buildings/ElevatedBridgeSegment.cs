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

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Elevated bridge segment supporting destruction and BridgeHut repair without obstructing the ground/water layer underneath.")]
	public sealed class ElevatedBridgeSegmentInfo : TraitInfo, IRulesetLoaded, IMapPreviewSignatureInfo, IOccupySpaceInfo
	{
		[Desc("Bridge type identifier matched by BridgeHut and WithBridgeSpriteBody.")]
		public readonly string Type = "ElevatedBridge";

		[Desc("Terrain type used for map preview and radar colors.")]
		public readonly string TerrainType = "Bridge";

		[Desc("Offsets relative to this actor's Location covered by this bridge slice on BridgeLayer and ElevatedBridgeLayer.")]
		public readonly ImmutableArray<CVec> FootprintOffsets = [];

		[Desc("Offsets to adjacent elevated bridge segments along the span.")]
		public readonly ImmutableArray<CVec> NeighbourOffsets = [];

		[Desc("True if this actor represents a destroyed elevated bridge gap awaiting repair.")]
		public readonly bool IsDead = false;

		[ActorReference]
		[Desc("Live bridge segment actor to spawn when repairing a destroyed segment.")]
		public readonly string ReplaceWithActor = null;

		[WeaponReference]
		[Desc("Weapon fired when this segment is demolished via a BridgeHut.")]
		public readonly string DemolishWeapon = "BridgeExplode";

		[Desc("Damage types inflicted on units falling off this bridge segment when destroyed.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		public WeaponInfo DemolishWeaponInfo { get; private set; }
		public string ReplaceWithActorName { get; private set; }

		public void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (!IsDead && !string.IsNullOrEmpty(DemolishWeapon))
			{
				var weaponToLower = DemolishWeapon.ToLowerInvariant();
				if (!rules.Weapons.TryGetValue(weaponToLower, out var weapon))
					throw new YamlException($"Weapons Ruleset does not contain an entry '{weaponToLower}'");

				DemolishWeaponInfo = weapon;
			}

			if (!string.IsNullOrEmpty(ReplaceWithActor))
			{
				var replaceKey = ReplaceWithActor.ToLowerInvariant();
				if (!rules.Actors.ContainsKey(replaceKey))
					throw new YamlException($"Actors Ruleset does not contain an entry '{replaceKey}'");

				ReplaceWithActorName = replaceKey;
			}
		}

		public IReadOnlyDictionary<CPos, SubCell> OccupiedCells(ActorInfo info, CPos location, SubCell subCell = SubCell.Any)
		{
			return new Dictionary<CPos, SubCell>();
		}

		bool IOccupySpaceInfo.SharesCell => false;

		void IMapPreviewSignatureInfo.PopulateMapPreviewSignatureCells(Map map, ActorInfo ai, ActorReference s, List<(MPos Uv, Color Color)> destinationBuffer)
		{
			if (IsDead)
				return;

			var terrainInfo = map.Rules.TerrainInfo;
			var color = terrainInfo.TerrainTypes[terrainInfo.GetTerrainIndex(TerrainType)].Color;
			var location = s.Get<LocationInit>().Value;
			if (FootprintOffsets.Length > 0)
			{
				foreach (var offset in FootprintOffsets)
					destinationBuffer.Add(((location + offset).ToMPos(map), color));
			}
			else
				destinationBuffer.Add((location.ToMPos(map), color));
		}

		public override object Create(ActorInitializer init) { return new ElevatedBridgeSegment(init, this); }
	}

	public sealed class ElevatedBridgeSegment : IBridgeSegment, IOccupySpace, ISync, IRadarSignature, INotifyAddedToWorld, INotifyRemovedFromWorld
	{
		static readonly (CPos, SubCell)[] EmptyOccupied = [];

		public readonly ElevatedBridgeSegmentInfo Info;
		readonly Actor self;
		readonly BridgeLayer bridgeLayer;
		readonly ElevatedBridgeLayer elevatedBridgeLayer;
		readonly IHealth health;
		readonly CPos[] cells;
		bool repairQueued;

		[VerifySync]
		public CPos TopLeft { get; }

		[VerifySync]
		public WPos CenterPosition { get; private set; }

		public ElevatedBridgeSegment(ActorInitializer init, ElevatedBridgeSegmentInfo info)
		{
			Info = info;
			self = init.Self;
			TopLeft = init.GetValue<LocationInit, CPos>();
			health = self.TraitOrDefault<IHealth>();

			if (!self.World.Disposing && self.World.WorldActor != null && !self.World.WorldActor.Disposed)
			{
				bridgeLayer = self.World.WorldActor.TraitOrDefault<BridgeLayer>();
				elevatedBridgeLayer = self.World.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
			}

			CenterPosition = ResolveDeckPosition(self.World.Map, TopLeft, elevatedBridgeLayer);

			cells = info.FootprintOffsets.Length > 0
				? info.FootprintOffsets.Select(o => TopLeft + o).ToArray()
				: [TopLeft];
		}

		static WPos ResolveDeckPosition(Map map, CPos location, ElevatedBridgeLayer elevatedLayer)
		{
			if (elevatedLayer != null && elevatedLayer.TryGetCellCenter(location, out var deckCenter))
				return deckCenter;

			var groundCenter = map.CenterOfCell(location);
			return groundCenter + new WVec(0, 0, 4 * map.CellHeightStep.Length);
		}

		public (CPos, SubCell)[] OccupiedCells() { return EmptyOccupied; }

		void NotifyNeighbours()
		{
			if (bridgeLayer == null)
				return;

			foreach (var offset in Info.NeighbourOffsets)
			{
				var neighbour = bridgeLayer[TopLeft + offset];
				neighbour?.TraitOrDefault<WithBridgeSpriteBody>()?.SetDirty();
			}
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			if (self.World.Disposing)
				return;

			CenterPosition = ResolveDeckPosition(self.World.Map, TopLeft, elevatedBridgeLayer);
			self.World.AddToMaps(self, this);

			bridgeLayer?.Add(self, cells);
			elevatedBridgeLayer?.SetCellsDestroyed(cells, Info.IsDead);
			NotifyNeighbours();
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			self.World.RemoveFromMaps(self, this);
			bridgeLayer?.Remove(self, cells);

			if (!Info.IsDead && !self.World.Disposing)
				elevatedBridgeLayer?.SetCellsDestroyed(cells, true, self, Info.DamageTypes);

			if (!self.World.Disposing)
				NotifyNeighbours();
		}

		void IBridgeSegment.Repair(Actor repairer)
		{
			if (Info.IsDead)
			{
				var replaceActor = Info.ReplaceWithActorName ?? Info.ReplaceWithActor?.ToLowerInvariant();
				if (string.IsNullOrEmpty(replaceActor) || repairQueued)
					return;

				repairQueued = true;
				var location = TopLeft;
				var owner = self.Owner;
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing || self.Disposed || self.WillDispose)
						return;

					self.Dispose();
					w.CreateActor(replaceActor,
					[
						new LocationInit(location),
						new OwnerInit(owner),
					]);
				});

				return;
			}

			health?.InflictDamage(self, repairer, new Damage(-health.MaxHP), true);
		}

		void IBridgeSegment.Demolish(Actor saboteur, BitSet<DamageType> damageTypes)
		{
			if (Info.IsDead)
				return;

			var protection = self.World.WorldActor.TraitOrDefault<DestroyableBridges>();
			if (protection != null && !protection.Enabled)
				return;

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || self.IsDead || self.Disposed)
					return;

				var source = saboteur != null && !saboteur.Disposed ? saboteur : self;
				Info.DemolishWeaponInfo?.Impact(Target.FromPos(CenterPosition), source);
				self.Kill(source, damageTypes);
			});
		}

		string IBridgeSegment.Type => Info.Type;
		DamageState IBridgeSegment.DamageState => Info.IsDead ? DamageState.Dead : self.GetDamageState();
		bool IBridgeSegment.Valid => self.IsInWorld;
		ImmutableArray<CVec> IBridgeSegment.NeighbourOffsets => Info.NeighbourOffsets;
		CPos IBridgeSegment.Location => TopLeft;
		public IReadOnlyList<CPos> FootprintCells => cells;

		void IRadarSignature.PopulateRadarSignatureCells(Actor self, List<(CPos Cell, Color Color)> destinationBuffer)
		{
			if (Info.IsDead)
				return;

			var terrainInfo = self.World.Map.Rules.TerrainInfo;
			var color = terrainInfo.TerrainTypes[terrainInfo.GetTerrainIndex(Info.TerrainType)].Color;
			foreach (var cell in cells)
				destinationBuffer.Add((cell, color));
		}
	}
}

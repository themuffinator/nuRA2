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

using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Retail Red Alert 2 / Yuri's Revenge Unit crate action: supports FreeMCV when baseless with cash > 1500, " +
		"free harvester when owning a refinery with no harvesters, and cross-faction CrateGoodie=yes random vehicle drops.")]
	public sealed class RA2GiveUnitCrateActionInfo : CrateActionInfo
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("Pool of CrateGoodie=yes vehicles eligible for random cross-faction unit crate drops.")]
		public readonly ImmutableArray<string> Units = [];

		[ActorReference]
		[Desc("Base builder (MCV) unit types. Allowed in random rolls for human players; excluded from random rolls for AI.")]
		public readonly FrozenSet<string> BaseUnits = [];

		[Desc("Faction internal name to BaseUnit (MCV) mapping used for FreeMCV when baseless.")]
		public readonly FrozenDictionary<string, string> FactionBaseUnits = FrozenDictionary<string, string>.Empty;

		[ActorReference]
		[Desc("Refinery building types checked for the retail free-harvester rule.")]
		public readonly FrozenSet<string> RefineryBuildings = [];

		[ActorReference]
		[Desc("Harvester unit types checked for the retail free-harvester rule.")]
		public readonly FrozenSet<string> HarvesterUnits = [];

		[Desc("Faction internal name to Harvester unit mapping used for the retail free-harvester rule.")]
		public readonly FrozenDictionary<string, string> FactionHarvesters = FrozenDictionary<string, string>.Empty;

		[Desc("Refinery actor name to Harvester unit fallback mapping if the player's faction has no default harvester.")]
		public readonly FrozenDictionary<string, string> RefineryHarvesters = FrozenDictionary<string, string>.Empty;

		[ActorReference]
		[Desc("Unit types excluded from random rolls when Megawealth mode is active.")]
		public readonly FrozenSet<string> MegawealthExcludedUnits = [];

		[Desc("Prerequisite indicating Megawealth game mode is active.")]
		public readonly string MegawealthPrerequisite = "mode.megawealth";

		[Desc("Terrain types on which unit crates cannot trigger (retail Water and Beach fall back to Money).")]
		public readonly FrozenSet<string> DisallowedTerrainTypes = new HashSet<string> { "Water", "Beach" }.ToFrozenSet();

		[Desc("Enable retail FreeMCV=yes: force an MCV when player has 0 buildings, > FreeMcvMinCash credits, and 0 MCVs.")]
		public readonly bool FreeMcv = true;

		[Desc("Cash+resources threshold required for FreeMCV (retail: > 1500).")]
		public readonly int FreeMcvMinCash = 1500;

		[Desc("Maximum owned vehicles allowed before Unit crates fall back to Money (retail: 50).")]
		public readonly int MaxOwnedVehicles = 50;

		public override object Create(ActorInitializer init) { return new RA2GiveUnitCrateAction(init.Self, this); }
	}

	public sealed class RA2GiveUnitCrateAction : CrateAction
	{
		readonly Actor self;
		readonly RA2GiveUnitCrateActionInfo info;

		public RA2GiveUnitCrateAction(Actor self, RA2GiveUnitCrateActionInfo info)
			: base(self, info)
		{
			this.self = self;
			this.info = info;
			if (info.Units.Length == 0)
				throw new YamlException("RA2GiveUnitCrateAction requires at least one actor in Units.");
		}

		bool IsDisallowedTerrain()
		{
			if (!self.World.Map.Contains(self.Location))
				return true;

			var terrainType = self.World.Map.GetTerrainInfo(self.Location).Type;
			return info.DisallowedTerrainTypes.Contains(terrainType);
		}

		static bool HasAnyBuilding(Player owner)
		{
			return owner.World.Actors.Any(a =>
				!a.IsDead && !a.Disposed && a.IsInWorld && a.Owner == owner &&
				a.Info.HasTraitInfo<BuildingInfo>() && !a.Info.HasTraitInfo<LineBuildInfo>());
		}

		bool HasAnyBaseUnit(Player owner)
		{
			return info.BaseUnits.Count > 0 && owner.World.Actors.Any(a =>
				!a.IsDead && !a.Disposed && a.IsInWorld && a.Owner == owner &&
				info.BaseUnits.Contains(a.Info.Name));
		}

		static int CountOwnedVehicles(Player owner)
		{
			return owner.World.Actors.Count(a =>
				!a.IsDead && !a.Disposed && a.IsInWorld && a.Owner == owner &&
				a.Info.HasTraitInfo<MobileInfo>() && !a.GetEnabledTargetTypes().Contains("Infantry"));
		}

		bool IsMegawealth(Actor collector)
		{
			if (string.IsNullOrEmpty(info.MegawealthPrerequisite))
				return false;

			var techTree = collector.Owner.PlayerActor.TraitOrDefault<TechTree>();
			return techTree != null && techTree.HasPrerequisites([info.MegawealthPrerequisite]);
		}

		public override bool ShouldForce(Actor collector)
		{
			if (!info.FreeMcv || collector.Owner.NonCombatant)
				return false;

			if (IsDisallowedTerrain())
				return false;

			if (CountOwnedVehicles(collector.Owner) > info.MaxOwnedVehicles)
				return false;

			if (!info.FactionBaseUnits.ContainsKey(collector.Owner.Faction.InternalName))
				return false;

			var resources = collector.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			if (resources == null || resources.GetCashAndResources() <= info.FreeMcvMinCash)
				return false;

			return !HasAnyBuilding(collector.Owner) && !HasAnyBaseUnit(collector.Owner);
		}

		public override bool CanActivate(Actor collector)
		{
			if (collector.Owner.NonCombatant)
				return false;

			if (IsDisallowedTerrain())
				return false;

			if (CountOwnedVehicles(collector.Owner) > info.MaxOwnedVehicles)
				return false;

			return true;
		}

		public override int GetSelectionShares(Actor collector)
		{
			return CanActivate(collector) ? base.GetSelectionShares(collector) : 0;
		}

		public override bool TryActivate(Actor collector)
		{
			if (!CanActivate(collector))
				return false;

			var pathFinder = collector.World.WorldActor.TraitOrDefault<IPathFinder>();
			var locomotorsByName = collector.World.WorldActor.TraitsImplementing<Locomotor>().ToDictionary(l => l.Info.Name);

			var chosenUnit = ChooseUnit(collector, pathFinder, locomotorsByName, out var spawnCell);
			if (chosenUnit == null || spawnCell == null)
				return false;

			var unitToSpawn = chosenUnit;
			var targetCell = spawnCell.Value;
			collector.World.AddFrameEndTask(w =>
			{
				var actor = w.CreateActor(unitToSpawn,
				[
					new LocationInit(targetCell),
					new OwnerInit(collector.Owner.InternalName)
				]);

				if (actor.OccupiesSpace is IPositionable positionable)
					positionable.SetPosition(actor, targetCell, positionable.GetAvailableSubCell(targetCell, ignoreActor: actor));
			});

			base.Activate(collector);
			return true;
		}

		public override void Activate(Actor collector)
		{
			TryActivate(collector);
		}

		string ChooseUnit(Actor collector, IPathFinder pathFinder, Dictionary<string, Locomotor> locomotorsByName, out CPos? spawnCell)
		{
			spawnCell = null;

			// Priority 1: Retail FreeMCV when baseless with > 1500 cash and no MCV.
			if (ShouldForce(collector) && info.FactionBaseUnits.TryGetValue(collector.Owner.Faction.InternalName, out var freeMcv))
			{
				spawnCell = ChooseEmptyCellNear(freeMcv, pathFinder, locomotorsByName);
				if (spawnCell != null)
					return freeMcv;

				return null;
			}

			// Priority 2: Retail free Harvester when player owns a refinery (GAREFN/NAREFN) and 0 harvesters (CMIN/HARV).
			if (!IsMegawealth(collector) && info.RefineryBuildings.Count > 0 && info.HarvesterUnits.Count > 0)
			{
				var ownedRefinery = collector.World.Actors.FirstOrDefault(a =>
					!a.IsDead && !a.Disposed && a.IsInWorld && a.Owner == collector.Owner &&
					info.RefineryBuildings.Contains(a.Info.Name));
				if (ownedRefinery != null)
				{
					var hasHarvester = collector.World.Actors.Any(a =>
						!a.IsDead && !a.Disposed && a.IsInWorld && a.Owner == collector.Owner &&
						info.HarvesterUnits.Contains(a.Info.Name));
					if (!hasHarvester)
					{
						if (!info.FactionHarvesters.TryGetValue(collector.Owner.Faction.InternalName, out var freeHarvester))
							info.RefineryHarvesters.TryGetValue(ownedRefinery.Info.Name, out freeHarvester);

						if (freeHarvester != null)
						{
							spawnCell = ChooseEmptyCellNear(freeHarvester, pathFinder, locomotorsByName);
							if (spawnCell != null)
								return freeHarvester;

							return null;
						}
					}
				}
			}

			// Priority 3: Uniform random roll across all CrateGoodie=yes vehicles (cross-faction).
			// Retail allows BaseUnit (MCVs) in random rolls for human players and skips them for AI.
			var megawealth = IsMegawealth(collector);
			var candidates = new List<string>(info.Units.Length);
			foreach (var unit in info.Units)
			{
				if (collector.Owner.IsBot && info.BaseUnits.Contains(unit))
					continue;

				if (megawealth && info.MegawealthExcludedUnits.Contains(unit))
					continue;

				if (!self.World.Map.Rules.Actors.ContainsKey(unit))
					continue;

				candidates.Add(unit);
			}

			while (candidates.Count > 0)
			{
				var idx = self.World.SharedRandom.Next(candidates.Count);
				var candidate = candidates[idx];
				candidates.RemoveAt(idx);

				var cell = ChooseEmptyCellNear(candidate, pathFinder, locomotorsByName);
				if (cell != null)
				{
					spawnCell = cell;
					return candidate;
				}
			}

			return null;
		}

		IEnumerable<CPos> GetSuitableCells(
			CPos near, string unitName, IPathFinder pathFinder, Dictionary<string, Locomotor> locomotorsByName, int radius)
		{
			var actorRules = self.World.Map.Rules.Actors[unitName];

			Locomotor locomotor = null;
			var subCell = SubCell.FullCell;
			var mobileInfo = actorRules.TraitInfoOrDefault<MobileInfo>();
			if (mobileInfo != null)
			{
				if (pathFinder != null)
					locomotor = locomotorsByName[mobileInfo.Locomotor];

				if (mobileInfo.LocomotorInfo.SharesCell)
					subCell = SubCell.Any;
			}

			var ip = actorRules.TraitInfo<IPositionableInfo>();
			for (var i = -radius; i <= radius; i++)
			{
				for (var j = -radius; j <= radius; j++)
				{
					if (i == 0 && j == 0)
						continue;

					if (radius > 1 && i > -radius && i < radius && j > -radius && j < radius)
						continue;

					var cell = near + new CVec(i, j);
					if (ip.CanEnterCell(self.World, self, cell, subCell) &&
						(locomotor == null || pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, cell, near)))
						yield return cell;
				}
			}
		}

		CPos? ChooseEmptyCellNear(string unit, IPathFinder pathFinder, Dictionary<string, Locomotor> locomotorsByName)
		{
			var near = self.Location;
			for (var radius = 1; radius <= 2; radius++)
			{
				var cell = GetSuitableCells(near, unit, pathFinder, locomotorsByName, radius)
					.Cast<CPos?>()
					.RandomOrDefault(self.World.SharedRandom);
				if (cell != null)
					return cell;
			}

			return null;
		}
	}
}

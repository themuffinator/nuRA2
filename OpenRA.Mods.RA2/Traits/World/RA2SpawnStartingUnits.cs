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
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Spawns RA2/YR starting units using the retail 0-10 Unit Count option and budget algorithm, " +
		"with mode-aware rules for Unholy Alliance (multi-MCV), Megawealth (Engineers), Naval War (no tanks), and Land Rush (Attack Dogs).")]
	public sealed class RA2SpawnStartingUnitsInfo : TraitInfo, Requires<StartingUnitsInfo>, NotBefore<PathFinderInfo>, ILobbyOptions
	{
		[Desc("Default retail Unit Count lobby option (0 = MCV Only, 1-10 = retail budget-based starting forces; retail default is 10).")]
		public readonly string StartingUnitsClass = "10";

		[Desc("Minimum selectable retail Unit Count in the lobby.")]
		public readonly int MinUnitCount = 0;

		[Desc("Maximum selectable retail Unit Count in the lobby.")]
		public readonly int MaxUnitCount = 10;

		[FluentReference]
		[Desc("Descriptive label for the starting units option in the lobby.")]
		public readonly string DropdownLabel = "dropdown-starting-units.label";

		[FluentReference]
		[Desc("Tooltip description for the starting units option in the lobby.")]
		public readonly string DropdownDescription = "dropdown-starting-units.description";

		[FluentReference]
		public readonly string Count0Label = "options-starting-units.count-0";

		[FluentReference]
		public readonly string Count1Label = "options-starting-units.count-1";

		[FluentReference]
		public readonly string Count2Label = "options-starting-units.count-2";

		[FluentReference]
		public readonly string Count3Label = "options-starting-units.count-3";

		[FluentReference]
		public readonly string Count4Label = "options-starting-units.count-4";

		[FluentReference]
		public readonly string Count5Label = "options-starting-units.count-5";

		[FluentReference]
		public readonly string Count6Label = "options-starting-units.count-6";

		[FluentReference]
		public readonly string Count7Label = "options-starting-units.count-7";

		[FluentReference]
		public readonly string Count8Label = "options-starting-units.count-8";

		[FluentReference]
		public readonly string Count9Label = "options-starting-units.count-9";

		[FluentReference]
		public readonly string Count10Label = "options-starting-units.count-10";

		[Desc("Prevent the starting units option from being changed in the lobby.")]
		public readonly bool DropdownLocked = false;

		[Desc("Whether to display the starting units option in the lobby.")]
		public readonly bool DropdownVisible = true;

		[Desc("Display order for the starting units option in the lobby.")]
		public readonly int DropdownDisplayOrder = 0;

		[ActorReference]
		[Desc("Allied MCV actor spawned as the secondary MCV for Soviet/Yuri players in Unholy Alliance.")]
		public readonly string AlliedMcvActor = "amcv";

		[ActorReference]
		[Desc("Soviet MCV actor spawned as the secondary MCV for Allied/Yuri players in Unholy Alliance.")]
		public readonly string SovietMcvActor = "smcv";

		[Desc("Optional Yuri MCV actor spawned in Yuri's Revenge Unholy Alliance (grants all 3 MCVs when present in the ruleset).")]
		public readonly string YuriMcvActor = "pcv";

		[Desc("Faction internal names considered Allied for starting unit selection and Unholy Alliance multi-MCV.")]
		public readonly FrozenSet<string> AlliedFactions = new HashSet<string>
		{
			"allies", "america", "germany", "england", "france", "korea"
		}.ToFrozenSet();

		[Desc("Faction internal names considered Yuri for starting unit selection and Unholy Alliance multi-MCV.")]
		public readonly FrozenSet<string> YuriFactions = new HashSet<string>
		{
			"yuri"
		}.ToFrozenSet();

		[ActorReference]
		[Desc("Allied vehicles eligible for retail multiplayer starting forces (retail AllowedToStartInMultiplayer=yes).")]
		public readonly string[] AlliedStartingVehicles = ["mtnk"];

		[ActorReference]
		[Desc("Soviet vehicles eligible for retail multiplayer starting forces (retail AllowedToStartInMultiplayer=yes).")]
		public readonly string[] SovietStartingVehicles = ["htnk"];

		[Desc("Optional Yuri vehicles eligible for retail multiplayer starting forces when present in the ruleset.")]
		public readonly string[] YuriStartingVehicles = ["ltnk"];

		[ActorReference]
		[Desc("Allied infantry eligible for retail multiplayer starting forces (retail AllowedToStartInMultiplayer=yes).")]
		public readonly string[] AlliedStartingInfantry = ["e1"];

		[ActorReference]
		[Desc("Soviet infantry eligible for retail multiplayer starting forces (retail AllowedToStartInMultiplayer=yes).")]
		public readonly string[] SovietStartingInfantry = ["e2"];

		[Desc("Optional Yuri infantry eligible for retail multiplayer starting forces when present in the ruleset.")]
		public readonly string[] YuriStartingInfantry = ["init"];

		[Desc("Minimum lobby Tech Level required for starting vehicles (retail MTNK/HTNK/LTNK are TechLevel=2).")]
		public readonly int VehicleMinTechLevel = 2;

		[ActorReference]
		[Desc("Engineer actor enabled in Megawealth starting forces for capturing Oil Derricks (retail mpmw.ini).")]
		public readonly string MegawealthEngineerActor = "engineer";

		[Desc("Optional Yuri Engineer actor enabled for Yuri faction in Megawealth mode when present in rules.")]
		public readonly string MegawealthYuriEngineerActor = "yengineer";

		[ActorReference]
		[Desc("Scout unit granted in Land Rush mode (matching retail mpduel.ini Attack Dogs).")]
		public readonly string LandRushScoutActor = "dog";

		string GetCountLabelKey(int count)
		{
			return count switch
			{
				0 => Count0Label,
				1 => Count1Label,
				2 => Count2Label,
				3 => Count3Label,
				4 => Count4Label,
				5 => Count5Label,
				6 => Count6Label,
				7 => Count7Label,
				8 => Count8Label,
				9 => Count9Label,
				10 => Count10Label,
				_ => null
			};
		}

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			var startingUnits = new Dictionary<string, string>();
			for (var count = MinUnitCount; count <= MaxUnitCount; count++)
			{
				var key = count.ToString(CultureInfo.InvariantCulture);
				var labelKey = GetCountLabelKey(count);
				startingUnits[key] = labelKey != null ? map.GetMessage(labelKey) : key;
			}

			foreach (var t in map.WorldActorInfo.TraitInfos<StartingUnitsInfo>())
			{
				if (!int.TryParse(t.Class, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) && !startingUnits.ContainsKey(t.Class))
					startingUnits[t.Class] = map.GetMessage(t.ClassName);
			}

			if (startingUnits.Count > 0)
			{
				var defaultVal = startingUnits.ContainsKey(StartingUnitsClass)
					? StartingUnitsClass
					: startingUnits.Keys.First();
				yield return new LobbyOption(map, "startingunits", DropdownLabel, DropdownDescription, DropdownVisible, DropdownDisplayOrder,
					startingUnits, defaultVal, DropdownLocked);
			}
		}

		public override object Create(ActorInitializer init) { return new RA2SpawnStartingUnits(this); }
	}

	public sealed class RA2SpawnStartingUnits : IWorldLoaded
	{
		readonly RA2SpawnStartingUnitsInfo info;

		public RA2SpawnStartingUnits(RA2SpawnStartingUnitsInfo info)
		{
			this.info = info;
		}

		void IWorldLoaded.WorldLoaded(World world, WorldRenderer wr)
		{
			var mode = world.WorldActor.TraitOrDefault<RA2GameMode>()?.Mode ?? RA2SkirmishMode.Battle;
			foreach (var p in world.Players)
				if (p.Playable)
					SpawnUnitsForPlayer(world, p, mode);
		}

		void SpawnUnitsForPlayer(World w, Player p, RA2SkirmishMode mode)
		{
			var spawnClass = p.PlayerReference.StartingUnitsClass ?? w.LobbyInfo.GlobalSettings
				.OptionOrDefault("startingunits", info.StartingUnitsClass);

			var allUnitGroups = w.Map.Rules.Actors[SystemActors.World].TraitInfos<StartingUnitsInfo>();
			var exactGroup = allUnitGroups
				.Where(g => g.Class == spawnClass && g.Factions != null && g.Factions.Contains(p.Faction.InternalName))
				.RandomOrDefault(w.SharedRandom);

			var isRetailCount = TryResolveRetailUnitCount(spawnClass, out var unitCount);
			var unitGroup = exactGroup ?? allUnitGroups
				.Where(g => g.Factions != null && g.Factions.Contains(p.Faction.InternalName))
				.RandomOrDefault(w.SharedRandom);

			if (unitGroup == null)
				throw new InvalidOperationException($"No starting units defined for faction {p.Faction.InternalName} with class {spawnClass}");

			var pathFinder = w.WorldActor.TraitOrDefault<IPathFinder>();
			var locomotorsByName = w.WorldActor.TraitsImplementing<Locomotor>().ToDictionary(l => l.Info.Name);

			CPos[] homeLocations;
			if (unitGroup.BaseActor != null)
			{
				var facing = unitGroup.BaseActorFacing ?? new WAngle(w.SharedRandom.Next(1024));
				var baseActor = w.CreateActor(unitGroup.BaseActor.ToLowerInvariant(),
				[
					new LocationInit(p.HomeLocation + unitGroup.BaseActorOffset),
					new OwnerInit(p),
					new SkipMakeAnimsInit(),
					new FacingInit(facing),
					new SpawnedByMapInit(),
				]);

				var baseActorIsMovable =
					baseActor.OccupiesSpace is Mobile mobile && !mobile.IsTraitDisabled && !mobile.IsTraitPaused && !mobile.IsImmovable;
				if (baseActorIsMovable)
					homeLocations = [baseActor.Location];
				else
				{
					var occupiedCells = baseActor.OccupiesSpace.OccupiedCells().Select(c => c.Cell).ToArray();
					homeLocations = Common.Util.ExpandFootprint(occupiedCells, true).Except(occupiedCells).ToArray();
				}
			}
			else
				homeLocations = [p.HomeLocation];

			// Unholy Alliance: spawn the other side(s)' MCVs on nearby deployable cells (2 MCVs in RA2, 3 MCVs in YR)
			if (mode == RA2SkirmishMode.UnholyAlliance)
			{
				var extraMcvs = new List<string>(2);
				var isAllied = info.AlliedFactions.Contains(p.Faction.InternalName);
				var isYuri = info.YuriFactions.Contains(p.Faction.InternalName);
				var hasYuriMcv = !string.IsNullOrEmpty(info.YuriMcvActor)
					&& w.Map.Rules.Actors.ContainsKey(info.YuriMcvActor.ToLowerInvariant());

				if (!isAllied && !string.IsNullOrEmpty(info.AlliedMcvActor))
					extraMcvs.Add(info.AlliedMcvActor);

				if ((isAllied || isYuri) && !string.IsNullOrEmpty(info.SovietMcvActor))
					extraMcvs.Add(info.SovietMcvActor);

				if (!isYuri && hasYuriMcv)
					extraMcvs.Add(info.YuriMcvActor);

				foreach (var extraMcv in extraMcvs)
					SpawnSecondaryMcv(w, p, extraMcv.ToLowerInvariant(), homeLocations, unitGroup.BaseActorFacing, pathFinder, locomotorsByName);
			}

			var supportActors = isRetailCount
				? BuildRetailSupportActorList(w, p, unitCount, mode)
				: [.. unitGroup.SupportActors];
			if (supportActors.Count == 0)
				return;

			var innerRadius = Math.Max(1, unitGroup.InnerSupportRadius + 1);
			var outerRadius = Math.Max(innerRadius + 2, unitGroup.OuterSupportRadius);
			var supportSpawnCells = w.Map
				.FindTilesInAnnulus(p.HomeLocation, innerRadius, outerRadius)
				.ToList();
			List<CPos> fallbackSpawnCells = null;

			// Cache immovable-only reachability per (Locomotor, Cell) across this player's support units.
			// Mobile support units do not affect BlockedByActor.Immovable, so results are identical while avoiding O(Units * Cells) path checks.
			var reachabilityCache = pathFinder != null ? new Dictionary<(Locomotor, CPos), bool>() : null;
			var validCellsBuffer = new List<CPos>(supportSpawnCells.Count);

			foreach (var s in supportActors)
			{
				var actorName = s.ToLowerInvariant();
				if (!w.Map.Rules.Actors.TryGetValue(actorName, out var actorRules))
					continue;

				var ip = actorRules.TraitInfo<IPositionableInfo>();
				Locomotor locomotor = null;
				if (pathFinder != null)
				{
					var locomotorName = actorRules.TraitInfoOrDefault<MobileInfo>()?.Locomotor;
					if (locomotorName != null)
						locomotorsByName.TryGetValue(locomotorName, out locomotor);
				}

				CollectValidCells(w, supportSpawnCells, ip, locomotor, homeLocations, pathFinder, reachabilityCache, validCellsBuffer);
				if (validCellsBuffer.Count == 0)
				{
					fallbackSpawnCells ??= w.Map
						.FindTilesInAnnulus(p.HomeLocation, innerRadius, outerRadius + 4)
						.ToList();
					CollectValidCells(w, fallbackSpawnCells, ip, locomotor, homeLocations, pathFinder, reachabilityCache, validCellsBuffer);
				}

				var validCell = validCellsBuffer.RandomOrDefault(w.SharedRandom);
				if (validCell == CPos.Zero)
				{
					Log.Write("debug", $"No cells available to spawn starting unit {actorName} for player {p}");
					continue;
				}

				var subCell = ip.SharesCell ? w.ActorMap.FreeSubCell(validCell) : 0;
				var facing = unitGroup.SupportActorsFacing ?? new WAngle(w.SharedRandom.Next(1024));

				w.CreateActor(actorName,
				[
					new OwnerInit(p),
					new LocationInit(validCell),
					new SubCellInit(subCell),
					new FacingInit(facing),
					new SpawnedByMapInit(),
				]);
			}
		}

		bool TryResolveRetailUnitCount(string spawnClass, out int unitCount)
		{
			if (int.TryParse(spawnClass, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
			{
				unitCount = Math.Clamp(parsed, info.MinUnitCount, info.MaxUnitCount);
				return true;
			}

			switch (spawnClass?.ToLowerInvariant())
			{
				case "none":
					unitCount = 0;
					return true;
				case "light":
					unitCount = Math.Clamp(2, info.MinUnitCount, info.MaxUnitCount);
					return true;
				case "medium":
					unitCount = Math.Clamp(5, info.MinUnitCount, info.MaxUnitCount);
					return true;
				case "heavy":
					unitCount = Math.Clamp(8, info.MinUnitCount, info.MaxUnitCount);
					return true;
				default:
					unitCount = 0;
					return false;
			}
		}

		static void CollectValidCells(
			World w,
			List<CPos> candidates,
			IPositionableInfo ip,
			Locomotor locomotor,
			CPos[] homeLocations,
			IPathFinder pathFinder,
			Dictionary<(Locomotor Locomotor, CPos Cell), bool> reachabilityCache,
			List<CPos> validCellsBuffer)
		{
			validCellsBuffer.Clear();
			for (var i = 0; i < candidates.Count; i++)
			{
				var c = candidates[i];
				if (!ip.CanEnterCell(w, null, c))
					continue;

				if (locomotor != null)
				{
					var cacheKey = (locomotor, c);
					if (!reachabilityCache.TryGetValue(cacheKey, out var reachable))
					{
						reachable = false;
						for (var h = 0; h < homeLocations.Length; h++)
						{
							if (pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, c, homeLocations[h]))
							{
								reachable = true;
								break;
							}
						}

						reachabilityCache[cacheKey] = reachable;
					}

					if (!reachable)
						continue;
				}

				validCellsBuffer.Add(c);
			}
		}

		List<string> BuildRetailSupportActorList(World w, Player p, int unitCount, RA2SkirmishMode mode)
		{
			var list = new List<string>();
			if (mode == RA2SkirmishMode.LandRush)
			{
				// Retail mpduel.ini ("Land Rush"): Attack Dogs replace starting combat infantry & tanks.
				if (unitCount > 0 && !string.IsNullOrEmpty(info.LandRushScoutActor))
				{
					for (var i = 0; i < unitCount; i++)
						list.Add(info.LandRushScoutActor);
				}

				return list;
			}

			var isAllied = info.AlliedFactions.Contains(p.Faction.InternalName);
			var isYuri = info.YuriFactions.Contains(p.Faction.InternalName);
			var engineerActor = isYuri && !string.IsNullOrEmpty(info.MegawealthYuriEngineerActor)
				&& HasActorRule(w, info.MegawealthYuriEngineerActor)
				? info.MegawealthYuriEngineerActor
				: info.MegawealthEngineerActor;

			if (unitCount > 0)
			{
				var techLevel = GetLobbyTechLevel(w);
				var allowVehicles = mode != RA2SkirmishMode.NavalWar;

				// Retail Scenario.cpp (0x6886B0): compute average cost across all AllowedToStartInMultiplayer
				// non-base vehicle and infantry types present in the ruleset, then multiply by UnitCount.
				var totalCost = 0;
				var typeCount = 0;

				void AccumulatePool(IEnumerable<string> actors)
				{
					foreach (var actor in actors)
					{
						if (!HasActorRule(w, actor))
							continue;

						totalCost += GetActorCost(w, actor);
						typeCount++;
					}
				}

				if (allowVehicles)
				{
					AccumulatePool(info.AlliedStartingVehicles);
					AccumulatePool(info.SovietStartingVehicles);
					AccumulatePool(info.YuriStartingVehicles);
				}

				AccumulatePool(info.AlliedStartingInfantry);
				AccumulatePool(info.SovietStartingInfantry);
				AccumulatePool(info.YuriStartingInfantry);

				if (mode == RA2SkirmishMode.Megawealth)
				{
					if (!string.IsNullOrEmpty(info.MegawealthEngineerActor))
						AccumulatePool([info.MegawealthEngineerActor]);
					if (!string.IsNullOrEmpty(info.MegawealthYuriEngineerActor))
						AccumulatePool([info.MegawealthYuriEngineerActor]);
				}

				if (typeCount > 0)
				{
					var budget = totalCost / typeCount * unitCount;
					var eligibleVehicles = new List<string>();
					var eligibleInfantry = new List<string>();

					var factionVehicles = isAllied ? info.AlliedStartingVehicles
						: isYuri ? info.YuriStartingVehicles
						: info.SovietStartingVehicles;
					var factionInfantry = isAllied ? info.AlliedStartingInfantry
						: isYuri ? info.YuriStartingInfantry
						: info.SovietStartingInfantry;

					if (allowVehicles && techLevel >= info.VehicleMinTechLevel)
					{
						foreach (var v in factionVehicles)
							if (HasActorRule(w, v))
								eligibleVehicles.Add(v);
					}

					foreach (var inf in factionInfantry)
						if (HasActorRule(w, inf))
							eligibleInfantry.Add(inf);

					if (mode == RA2SkirmishMode.Megawealth && !string.IsNullOrEmpty(engineerActor) && HasActorRule(w, engineerActor))
						eligibleInfantry.Add(engineerActor);

					// Retail MultiplayerGameMode (0x5D70F0): spend first two-thirds of the budget on tanks,
					// then spend the remaining third on infantry.
					var spent = 0;
					while (spent < budget)
					{
						string chosen;
						if (spent < budget * 2 / 3 && eligibleVehicles.Count > 0)
							chosen = eligibleVehicles.Random(w.SharedRandom);
						else if (eligibleInfantry.Count > 0)
							chosen = eligibleInfantry.Random(w.SharedRandom);
						else if (eligibleVehicles.Count > 0)
							chosen = eligibleVehicles.Random(w.SharedRandom);
						else
							break;

						list.Add(chosen);
						spent += GetActorCost(w, chosen);
					}
				}
			}

			if (mode == RA2SkirmishMode.Megawealth && !string.IsNullOrEmpty(engineerActor) && HasActorRule(w, engineerActor))
			{
				// Guarantee at least one Engineer for Oil Derrick capture in Megawealth even at Unit Count 0.
				var hasEngineer = list.Any(a =>
					(!string.IsNullOrEmpty(info.MegawealthEngineerActor) && a.Equals(info.MegawealthEngineerActor, StringComparison.OrdinalIgnoreCase))
					|| (!string.IsNullOrEmpty(info.MegawealthYuriEngineerActor) && a.Equals(info.MegawealthYuriEngineerActor, StringComparison.OrdinalIgnoreCase)));
				if (!hasEngineer)
					list.Add(engineerActor);
			}

			return list;
		}

		static int GetLobbyTechLevel(World w)
		{
			var raw = w.LobbyInfo.GlobalSettings.OptionOrDefault("techlevel", "unrestricted");
			if (string.Equals(raw, "unrestricted", StringComparison.OrdinalIgnoreCase))
				return 10;

			return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
				? parsed
				: 10;
		}

		static bool HasActorRule(World w, string actorName)
		{
			return !string.IsNullOrEmpty(actorName) && w.Map.Rules.Actors.ContainsKey(actorName.ToLowerInvariant());
		}

		static int GetActorCost(World w, string actorName)
		{
			if (!w.Map.Rules.Actors.TryGetValue(actorName.ToLowerInvariant(), out var actorRules))
				return 100;

			var cost = actorRules.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
			return cost > 0 ? cost : 100;
		}

		static void SpawnSecondaryMcv(
			World w,
			Player p,
			string mcvActorName,
			CPos[] homeLocations,
			WAngle? preferredFacing,
			IPathFinder pathFinder,
			Dictionary<string, Locomotor> locomotorsByName)
		{
			if (!w.Map.Rules.Actors.TryGetValue(mcvActorName, out var mcvRules))
				return;

			var ip = mcvRules.TraitInfo<IPositionableInfo>();
			var locomotorName = mcvRules.TraitInfoOrDefault<MobileInfo>()?.Locomotor;
			var locomotor = locomotorName != null && locomotorsByName.TryGetValue(locomotorName, out var loc) ? loc : null;
			var transformsInfo = mcvRules.TraitInfoOrDefault<TransformsInfo>();
			var conyardRules = transformsInfo != null && w.Map.Rules.Actors.TryGetValue(transformsInfo.IntoActor.ToLowerInvariant(), out var cy)
				? cy
				: null;
			var conyardBuilding = conyardRules?.TraitInfoOrDefault<BuildingInfo>();

			// Prefer a spot 5-8 cells away where the secondary MCV can deploy cleanly without overlapping the primary ConYard.
			CPos? chosen = null;
			var deployOffset = transformsInfo?.Offset ?? CVec.Zero;
			if (conyardBuilding != null)
			{
				foreach (var cell in w.Map.FindTilesInAnnulus(p.HomeLocation, 5, 9))
				{
					if (!ip.CanEnterCell(w, null, cell))
						continue;

					if (pathFinder != null && locomotor != null &&
						!homeLocations.Any(h => pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, cell, h)))
						continue;

					if (w.CanPlaceBuilding(cell + deployOffset, conyardRules, conyardBuilding, null))
					{
						chosen = cell;
						break;
					}
				}
			}

			// Fallback: any nearby reachable passable cell.
			if (chosen == null)
			{
				foreach (var cell in w.Map.FindTilesInAnnulus(p.HomeLocation, 2, 10))
				{
					if (!ip.CanEnterCell(w, null, cell))
						continue;

					if (pathFinder != null && locomotor != null &&
						!homeLocations.Any(h => pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, cell, h)))
						continue;

					chosen = cell;
					break;
				}
			}

			if (chosen == null)
			{
				Log.Write("debug", $"No cell available to spawn secondary Unholy Alliance MCV '{mcvActorName}' for player {p}");
				return;
			}

			var facing = preferredFacing ?? new WAngle(w.SharedRandom.Next(1024));
			w.CreateActor(mcvActorName,
			[
				new OwnerInit(p),
				new LocationInit(chosen.Value),
				new FacingInit(facing),
				new SkipMakeAnimsInit(),
				new SpawnedByMapInit(),
			]);
		}
	}
}

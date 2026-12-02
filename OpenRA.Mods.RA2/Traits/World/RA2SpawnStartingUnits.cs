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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Spawns RA2 starting units with mode-aware rules for Unholy Alliance (dual MCVs), " +
		"Megawealth (starting Engineers), and Land Rush (scouting Attack Dogs).")]
	public sealed class RA2SpawnStartingUnitsInfo : TraitInfo, Requires<StartingUnitsInfo>, NotBefore<PathFinderInfo>, ILobbyOptions
	{
		public readonly string StartingUnitsClass = "none";

		[FluentReference]
		[Desc("Descriptive label for the starting units option in the lobby.")]
		public readonly string DropdownLabel = "dropdown-starting-units.label";

		[FluentReference]
		[Desc("Tooltip description for the starting units option in the lobby.")]
		public readonly string DropdownDescription = "dropdown-starting-units.description";

		[Desc("Prevent the starting units option from being changed in the lobby.")]
		public readonly bool DropdownLocked = false;

		[Desc("Whether to display the starting units option in the lobby.")]
		public readonly bool DropdownVisible = true;

		[Desc("Display order for the starting units option in the lobby.")]
		public readonly int DropdownDisplayOrder = 0;

		[ActorReference]
		[Desc("Allied MCV actor spawned as the secondary MCV for Soviet players in Unholy Alliance.")]
		public readonly string AlliedMcvActor = "amcv";

		[ActorReference]
		[Desc("Soviet MCV actor spawned as the secondary MCV for Allied players in Unholy Alliance.")]
		public readonly string SovietMcvActor = "smcv";

		[Desc("Optional Yuri MCV actor spawned in Yuri's Revenge Unholy Alliance (grants all 3 MCVs when present in the ruleset).")]
		public readonly string YuriMcvActor = "pcv";

		[Desc("Faction internal names considered Allied for Unholy Alliance multi-MCV selection.")]
		public readonly FrozenSet<string> AlliedFactions = new HashSet<string>
		{
			"allies", "america", "germany", "england", "france", "korea"
		}.ToFrozenSet();

		[Desc("Faction internal names considered Yuri for Unholy Alliance multi-MCV selection.")]
		public readonly FrozenSet<string> YuriFactions = new HashSet<string>
		{
			"yuri"
		}.ToFrozenSet();

		[ActorReference]
		[Desc("Engineer actor granted for capturing Oil Derricks in Megawealth mode.")]
		public readonly string MegawealthEngineerActor = "engineer";

		[Desc("Optional Yuri Engineer actor granted for Yuri faction in Megawealth mode when present in rules.")]
		public readonly string MegawealthYuriEngineerActor = "yengineer";

		[ActorReference]
		[Desc("Scout unit granted in Land Rush mode (matching retail mpduel.ini Attack Dogs).")]
		public readonly string LandRushScoutActor = "dog";

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			var startingUnits = new Dictionary<string, string>();
			foreach (var t in map.WorldActorInfo.TraitInfos<StartingUnitsInfo>())
				startingUnits[t.Class] = map.GetMessage(t.ClassName);

			if (startingUnits.Count > 0)
				yield return new LobbyOption(map, "startingunits", DropdownLabel, DropdownDescription, DropdownVisible, DropdownDisplayOrder,
					startingUnits, StartingUnitsClass, DropdownLocked);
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

			var unitGroup = w.Map.Rules.Actors[SystemActors.World].TraitInfos<StartingUnitsInfo>()
				.Where(g => g.Class == spawnClass && g.Factions != null && g.Factions.Contains(p.Faction.InternalName))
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

			var supportActors = BuildSupportActorList(w, p, unitGroup, spawnClass, mode);
			if (supportActors.Count == 0)
				return;

			var innerRadius = Math.Max(1, unitGroup.InnerSupportRadius + 1);
			var outerRadius = Math.Max(innerRadius + 2, unitGroup.OuterSupportRadius);
			var supportSpawnCells = w.Map
				.FindTilesInAnnulus(p.HomeLocation, innerRadius, outerRadius)
				.ToList();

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

				validCellsBuffer.Clear();
				for (var i = 0; i < supportSpawnCells.Count; i++)
				{
					var c = supportSpawnCells[i];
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

		List<string> BuildSupportActorList(World w, Player p, StartingUnitsInfo unitGroup, string spawnClass, RA2SkirmishMode mode)
		{
			if (mode == RA2SkirmishMode.LandRush)
			{
				// Retail mpduel.ini ("Land Rush"): Attack Dogs replace starting combat infantry & tanks.
				var dogCount = spawnClass.ToLowerInvariant() switch
				{
					"light" => 2,
					"medium" => 4,
					"heavy" => 6,
					_ => 0
				};

				var dogs = new List<string>(dogCount);
				for (var i = 0; i < dogCount; i++)
					dogs.Add(info.LandRushScoutActor);
				return dogs;
			}

			var list = new List<string>(unitGroup.SupportActors);

			var isYuri = info.YuriFactions.Contains(p.Faction.InternalName);
			var engineerActor = isYuri && !string.IsNullOrEmpty(info.MegawealthYuriEngineerActor)
				&& w.Map.Rules.Actors.ContainsKey(info.MegawealthYuriEngineerActor.ToLowerInvariant())
				? info.MegawealthYuriEngineerActor
				: info.MegawealthEngineerActor;

			if (mode == RA2SkirmishMode.Megawealth && !string.IsNullOrEmpty(engineerActor))
			{
				// Retail mpmw.ini: Engineers are enabled in multiplayer starting forces for Oil Derrick capture.
				var desiredEngineers = spawnClass.ToLowerInvariant() switch
				{
					"heavy" => 3,
					"medium" => 2,
					"light" => 2,
					_ => 1
				};

				var existingEngineers = list.Count(a =>
					(!string.IsNullOrEmpty(info.MegawealthEngineerActor) && a.Equals(info.MegawealthEngineerActor, StringComparison.OrdinalIgnoreCase))
					|| (!string.IsNullOrEmpty(info.MegawealthYuriEngineerActor) && a.Equals(info.MegawealthYuriEngineerActor, StringComparison.OrdinalIgnoreCase)));
				for (var i = existingEngineers; i < desiredEngineers; i++)
					list.Add(engineerActor);
			}

			return list;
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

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
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Directs RA2 and Yuri's Revenge AI superweapon and support power usage: Nuclear Missile, Lightning Storm, " +
		"Psychic Dominator, Genetic Mutator, Chronosphere (2-point warp & lethal shifts), Iron Curtain, Force Shield, " +
		"Recon powers (Spy Plane / Psychic Reveal), and Paratroopers.")]
	public sealed class RA2SuperweaponBotModuleInfo : ConditionalTraitInfo, Requires<SupportPowerManagerInfo>
	{
		[Desc("Ticks between superweapon readiness scans.")]
		public readonly int ScanInterval = 50;

		[Desc("Cooldown in ticks after attempting a support power before rescanning it.")]
		public readonly int RetryInterval = 125;

		[Desc("Minimum enemy cluster value before firing Nuke, Lightning Storm, or Psychic Dominator.")]
		public readonly int MinimumOffenseValue = 1500;

		[Desc("Minimum combined value of own armored units before activating Iron Curtain.")]
		public readonly int MinimumIronCurtainValue = 1400;

		[Desc("Minimum combined value of endangered friendly structures before activating Force Shield.")]
		public readonly int MinimumForceShieldValue = 1500;

		[Desc("Minimum number of own armored vehicles in a 3x3 area before offensive Chronoshift.")]
		public readonly int MinimumChronoshiftUnits = 2;

		[Desc("Allow firing Nuclear Missile, Lightning Storm, Psychic Dominator, and Genetic Mutator.")]
		public readonly bool EnableOffensiveSuperweapons = true;

		[Desc("Allow firing American, Allied, Soviet, and Yuri Paratroopers.")]
		public readonly bool EnableParatroopers = true;

		[Desc("Allow activating Iron Curtain on friendly armored squads or critical endangered structures.")]
		public readonly bool EnableIronCurtain = true;

		[Desc("Allow activating Force Shield on critically endangered friendly base structures.")]
		public readonly bool EnableForceShield = true;

		[Desc("Allow firing Spy Plane and Psychic Reveal recon powers into shrouded enemy areas.")]
		public readonly bool EnableReconPowers = true;

		[Desc("Allow activating Chronosphere to warp friendly armor into enemy bases.")]
		public readonly bool EnableChronosphere = true;

		[Desc("Allow activating Chronosphere to drop enemy armor into water or enemy ships onto land.")]
		public readonly bool EnableLethalChronoshift = true;

		[Desc("Order names treated as offensive area superweapons (Nuke, Crate Nuke, Lightning Storm, Psychic Dominator, Genetic Mutator).")]
		public readonly FrozenSet<string> OffensiveOrderNames = new HashSet<string>
		{
			"NukePowerInfoOrder",
			"CrateNukePower",
			"WeatherControlDevice",
			"PsychicDominator",
			"GeneticMutator"
		}.ToFrozenSet();

		[Desc("Order names treated as map-scouting recon powers (Spy Plane, Psychic Reveal).")]
		public readonly FrozenSet<string> ReconOrderNames = new HashSet<string>
		{
			"SpyPlane",
			"PsychicReveal"
		}.ToFrozenSet();

		[Desc("Order names treated as paratrooper drops.")]
		public readonly FrozenSet<string> ParatrooperOrderNames = new HashSet<string>
		{
			"AmericanParatroopers",
			"AlliedParatroopers",
			"SovietParatroopers",
			"YuriParatroopers"
		}.ToFrozenSet();

		[Desc("Order name for Iron Curtain support power.")]
		public readonly string IronCurtainOrderName = "IronCurtainPowerInfoOrder";

		[Desc("Order name for Yuri's Revenge Force Shield support power.")]
		public readonly string ForceShieldOrderName = "ForceShield";

		[Desc("Order name for RA2 Chronosphere support power.")]
		public readonly string ChronosphereOrderName = "Chronoshift";

		[Desc("Actor types never selected as friendly Chronoshift assault units.")]
		public readonly FrozenSet<string> ExcludedChronoshiftActors = new HashSet<string>
		{
			"amcv", "smcv", "pcv", "cmin", "harv", "smin"
		}.ToFrozenSet();

		[Desc("Target types that must NEVER be inside a friendly Iron Curtain or Chronoshift footprint.")]
		public readonly BitSet<TargetableType> OrganicTargetTypes = new("Infantry", "Organic");

		public override object Create(ActorInitializer init) { return new RA2SuperweaponBotModule(init.Self, this); }
	}

	public sealed class RA2SuperweaponBotModule : ConditionalTrait<RA2SuperweaponBotModuleInfo>, IBotTick
	{
		readonly World world;
		readonly Player player;
		readonly Dictionary<string, int> powerCooldowns = [];
		readonly HashSet<Actor> seenActors = [];
		readonly HashSet<CPos> evaluatedCells = [];
		readonly List<Actor> enemyBuildingsBuffer = [];
		readonly List<Actor> candidateActorsBuffer = [];
		readonly List<Actor> currentClusterBuffer = [];
		readonly List<Actor> bestClusterBuffer = [];
		readonly List<Actor> enemyAnchorsBuffer = [];
		readonly List<CPos> annulusCellsBuffer = [];

		SupportPowerManager supportPowerManager;
		PowerManager powerManager;
		int scanTicks;

		public RA2SuperweaponBotModule(Actor self, RA2SuperweaponBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			supportPowerManager = self.Owner.PlayerActor.Trait<SupportPowerManager>();
			powerManager = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined)
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);

			foreach (var sp in supportPowerManager.Powers.Values)
			{
				if (sp.Disabled || !sp.Ready)
					continue;

				if (powerCooldowns.TryGetValue(sp.Key, out var cooldownUntil) && world.WorldTick < cooldownUntil)
					continue;

				var orderName = sp.Info.OrderName;
				var fired = false;

				if (Info.EnableOffensiveSuperweapons && orderName == "GeneticMutator")
					fired = TryFireGeneticMutator(bot, sp);
				else if (Info.EnableOffensiveSuperweapons && orderName == "PsychicDominator")
					fired = TryFirePsychicDominator(bot, sp);
				else if (Info.EnableReconPowers && Info.ReconOrderNames.Contains(orderName))
					fired = TryFireReconPower(bot, sp);
				else if (Info.EnableOffensiveSuperweapons && Info.OffensiveOrderNames.Contains(orderName))
					fired = TryFireOffensiveSuperweapon(bot, sp);
				else if (Info.EnableParatroopers && Info.ParatrooperOrderNames.Contains(orderName))
					fired = TryFireParatroopers(bot, sp);
				else if (Info.EnableIronCurtain && orderName == Info.IronCurtainOrderName)
					fired = TryFireIronCurtain(bot, sp);
				else if (Info.EnableForceShield && orderName == Info.ForceShieldOrderName)
					fired = TryFireForceShield(bot, sp);
				else if (Info.EnableChronosphere && orderName == Info.ChronosphereOrderName)
					fired = TryFireChronosphere(bot, sp);

				powerCooldowns[sp.Key] = world.WorldTick + (fired ? 30 : Info.RetryInterval);
			}
		}

		static readonly Damage ProbeDamage = new(1);

		static bool IsActorProtectedFromSuperweapon(Actor actor, Actor source)
		{
			var temporal = actor.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return true;

			foreach (var mod in actor.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(source, ProbeDamage) <= 0)
					return true;

			return false;
		}

		bool TryFireReconPower(IBot bot, SupportPowerInstance sp)
		{
			// Prefer unexplored high-value enemy structures so Spy Plane / Psychic Reveal actively unlocks targets.
			Actor bestUnexplored = null;
			var bestUnexploredScore = int.MinValue;
			Actor bestFogged = null;
			var bestFoggedScore = int.MinValue;

			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (a.IsDead || !a.IsInWorld || !a.AppearsHostileTo(player.PlayerActor))
					continue;

				var score = GetTargetPriorityValue(a);
				if (!player.Shroud.IsExplored(a.Location))
				{
					if (score > bestUnexploredScore)
					{
						bestUnexploredScore = score;
						bestUnexplored = a;
					}
				}
				else if (!player.Shroud.IsVisible(a.Location))
				{
					if (score > bestFoggedScore)
					{
						bestFoggedScore = score;
						bestFogged = a;
					}
				}
			}

			var targetCell = bestUnexplored?.Location ?? bestFogged?.Location;
			if (targetCell == null)
			{
				// Fallback: scout an unexplored enemy spawn area.
				foreach (var p in world.Players)
				{
					if (p.Spectating || p.NonCombatant || player.RelationshipWith(p) != PlayerRelationship.Enemy)
						continue;

					if (world.Map.Contains(p.HomeLocation) && !player.Shroud.IsExplored(p.HomeLocation))
					{
						targetCell = p.HomeLocation;
						break;
					}
				}
			}

			if (targetCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, targetCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		bool IsEnemyOffensiveSuperweaponImminent()
		{
			foreach (var p in world.Players)
			{
				if (p == player || p.Spectating || p.NonCombatant || player.RelationshipWith(p) != PlayerRelationship.Enemy)
					continue;

				var spm = p.PlayerActor.TraitOrDefault<SupportPowerManager>();
				if (spm == null)
					continue;

				foreach (var sp in spm.Powers.Values)
				{
					if (!sp.Active || !Info.OffensiveOrderNames.Contains(sp.Info.OrderName))
						continue;

					if (sp.Ready || sp.RemainingTicks <= 150)
						return true;
				}
			}

			return false;
		}

		bool TryFireForceShield(IBot bot, SupportPowerInstance sp)
		{
			// Avoid stacking Force Shield during an active blackout.
			if (powerManager != null && powerManager.PowerOutageRemainingTicks > 0)
				return false;

			var shieldInfo = sp.Info as ForceShieldPowerInfo;
			var radius = shieldInfo?.Radius ?? WDist.FromCells(4);
			var condition = shieldInfo?.Condition ?? "forceshield";
			var superweaponImminent = IsEnemyOffensiveSuperweaponImminent();
			var hpThresholdPct = superweaponImminent ? 85 : 75;
			var threatRadius = WDist.FromCells(20);

			CPos? bestCell = null;
			var bestScore = Info.MinimumForceShieldValue - 1;
			evaluatedCells.Clear();

			foreach (var b in world.ActorsHavingTrait<Building>())
			{
				if (b.Owner != player || b.IsDead || !b.IsInWorld || !evaluatedCells.Add(b.Location))
					continue;

				var health = b.TraitOrDefault<IHealth>();
				if (health == null || health.MaxHP <= 0 || health.HP * 100 >= health.MaxHP * hpThresholdPct)
					continue;

				if (IsActorProtectedFromSuperweapon(b, supportPowerManager.Self))
					continue;

				// Only expend the blackout tradeoff when enemies (or an imminent enemy superweapon) threaten the structure.
				var enemyThreatening = superweaponImminent
					&& (b.Info.HasTraitInfo<BaseBuildingInfo>() || b.Info.HasTraitInfo<SupportPowerInfo>());
				if (!enemyThreatening)
				{
					foreach (var nearby in world.FindActorsInCircle(b.CenterPosition, threatRadius))
					{
						if (!nearby.IsDead && nearby.AppearsHostileTo(player.PlayerActor) && nearby.Info.HasTraitInfo<AttackBaseInfo>())
						{
							enemyThreatening = true;
							break;
						}
					}
				}

				if (!enemyThreatening)
					continue;

				var score = 0;
				foreach (var friendly in world.FindActorsInCircle(b.CenterPosition, radius))
				{
					if (friendly.Owner != player || friendly.IsDead || !friendly.IsInWorld)
						continue;

					var fh = friendly.TraitOrDefault<IHealth>();
					if (fh == null || fh.MaxHP <= 0 || (!superweaponImminent && fh.HP * 100 >= fh.MaxHP * 85))
						continue;

					var canShield = false;
					foreach (var ext in friendly.TraitsImplementing<ExternalCondition>())
					{
						if (ext.Info.Condition == condition)
						{
							canShield = true;
							break;
						}
					}

					if (canShield)
						score += GetTargetPriorityValue(friendly);
				}

				if (score > bestScore)
				{
					bestScore = score;
					bestCell = world.Map.CellContaining(b.CenterPosition);
				}
			}

			if (bestCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, bestCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		bool TryFireGeneticMutator(IBot bot, SupportPowerInstance sp)
		{
			var mutatorInfo = sp.Info as GeneticMutatorPowerInfo;
			var immuneActors = mutatorInfo?.ImmuneActors;
			var validTypes = mutatorInfo?.ValidTargetTypes ?? new BitSet<TargetableType>("Infantry");
			var radius = WDist.FromCells(2);
			if (mutatorInfo != null)
			{
				if (mutatorInfo.Radius > WDist.Zero)
					radius = mutatorInfo.Radius;
				else
				{
					var maxDim = Math.Max(mutatorInfo.Dimensions.X, mutatorInfo.Dimensions.Y);
					radius = WDist.FromCells(Math.Max(2, (maxDim + 1) / 2));
				}
			}

			CPos? bestCell = null;
			var bestScore = Math.Max(400, Info.MinimumOffenseValue / 3) - 1;
			evaluatedCells.Clear();

			foreach (var anchor in world.ActorsHavingTrait<ITargetable>())
			{
				if (anchor.IsDead || anchor.Disposed || !anchor.IsInWorld)
					continue;

				if (!anchor.AppearsHostileTo(player.PlayerActor))
					continue;

				if (!player.Shroud.IsExplored(anchor.Location))
					continue;

				if (!validTypes.IsEmpty && !anchor.GetEnabledTargetTypes().Overlaps(validTypes))
					continue;

				if (immuneActors != null && immuneActors.Contains(anchor.Info.Name))
					continue;

				if (IsActorProtectedFromSuperweapon(anchor, supportPowerManager.Self))
					continue;

				if (!evaluatedCells.Add(anchor.Location))
					continue;

				var score = 0;
				foreach (var nearby in world.FindActorsInCircle(anchor.CenterPosition, radius))
				{
					if (nearby.IsDead || nearby.Disposed || !nearby.IsInWorld)
						continue;

					if (!validTypes.IsEmpty && !nearby.GetEnabledTargetTypes().Overlaps(validTypes))
						continue;

					if (immuneActors != null && immuneActors.Contains(nearby.Info.Name))
						continue;

					if (IsActorProtectedFromSuperweapon(nearby, supportPowerManager.Self))
						continue;

					var val = nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
					if (nearby.AppearsHostileTo(player.PlayerActor))
						score += val;
					else if (nearby.AppearsFriendlyTo(player.PlayerActor))
						score -= val * 3;
				}

				if (score > bestScore)
				{
					bestScore = score;
					bestCell = anchor.Location;
				}
			}

			if (bestCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, bestCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		bool TryFirePsychicDominator(IBot bot, SupportPowerInstance sp)
		{
			// Psychic Dominator permanently captures eligible non-structure units in the inner 3x3
			// (a 2x net army swing!) and inflicts heavy blast damage to structures around the impact.
			CPos? bestCell = null;
			var bestScore = Info.MinimumOffenseValue - 1;
			evaluatedCells.Clear();
			var blastRadius = WDist.FromCells(5);

			foreach (var anchor in world.ActorsHavingTrait<ITargetable>())
			{
				if (anchor.IsDead || anchor.Disposed || !anchor.IsInWorld || !anchor.AppearsHostileTo(player.PlayerActor))
					continue;

				if (!player.Shroud.IsExplored(anchor.Location) || !evaluatedCells.Add(anchor.Location))
					continue;

				var score = 0;
				foreach (var nearby in world.FindActorsInCircle(anchor.CenterPosition, blastRadius))
				{
					if (nearby.IsDead || nearby.Disposed || !nearby.IsInWorld)
						continue;

					var dx = Math.Abs(nearby.Location.X - anchor.Location.X);
					var dy = Math.Abs(nearby.Location.Y - anchor.Location.Y);
					var inCaptureCore = dx <= 1 && dy <= 1;

					if (nearby.AppearsHostileTo(player.PlayerActor))
					{
						if (inCaptureCore && !nearby.Info.HasTraitInfo<BuildingInfo>() && !nearby.Info.HasTraitInfo<AircraftInfo>()
							&& nearby.Info.HasTraitInfo<MindControllableInfo>() && !IsActorProtectedFromSuperweapon(nearby, supportPowerManager.Self))
						{
							score += (nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 400) * 2;
						}
						else
							score += GetTargetPriorityValue(nearby);
					}
					else if (nearby.AppearsFriendlyTo(player.PlayerActor))
					{
						score -= (nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 500) * 4;
					}
				}

				if (score > bestScore)
				{
					bestScore = score;
					bestCell = anchor.Location;
				}
			}

			bestCell ??= FindBestEnemyClusterCell(blastRadius, Info.MinimumOffenseValue, preferStructures: true, requireExplored: false);
			if (bestCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, bestCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		bool TryFireOffensiveSuperweapon(IBot bot, SupportPowerInstance sp)
		{
			var bestCell = FindBestEnemyClusterCell(WDist.FromCells(6), Info.MinimumOffenseValue, preferStructures: true, requireExplored: true)
				?? FindBestEnemyClusterCell(WDist.FromCells(6), Info.MinimumOffenseValue, preferStructures: true, requireExplored: false);
			if (bestCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, bestCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		bool TryFireParatroopers(IBot bot, SupportPowerInstance sp)
		{
			enemyBuildingsBuffer.Clear();
			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (!a.IsDead && a.IsInWorld && a.AppearsHostileTo(player.PlayerActor))
					enemyBuildingsBuffer.Add(a);
			}

			if (enemyBuildingsBuffer.Count == 0)
				return false;

			// Pick a land cell near a high-value enemy building while steering away from dense enemy base defenses.
			enemyBuildingsBuffer.Sort((a, b) => GetTargetPriorityValue(b).CompareTo(GetTargetPriorityValue(a)));
			var topCount = Math.Min(6, enemyBuildingsBuffer.Count);
			for (var i = topCount - 1; i > 0; i--)
			{
				var j = world.LocalRandom.Next(i + 1);
				(enemyBuildingsBuffer[i], enemyBuildingsBuffer[j]) = (enemyBuildingsBuffer[j], enemyBuildingsBuffer[i]);
			}

			for (var t = 0; t < topCount; t++)
			{
				var target = enemyBuildingsBuffer[t];
				CPos? safestCell = null;
				var lowestThreat = int.MaxValue;
				annulusCellsBuffer.Clear();
				annulusCellsBuffer.AddRange(world.Map.FindTilesInAnnulus(target.Location, 2, 7));

				for (var i = annulusCellsBuffer.Count - 1; i > 0; i--)
				{
					var j = world.LocalRandom.Next(i + 1);
					(annulusCellsBuffer[i], annulusCellsBuffer[j]) = (annulusCellsBuffer[j], annulusCellsBuffer[i]);
				}

				var evaluated = 0;
				for (var c = 0; c < annulusCellsBuffer.Count; c++)
				{
					var cell = annulusCellsBuffer[c];
					if (!world.Map.Contains(cell))
						continue;

					var terrain = world.Map.GetTerrainInfo(cell).Type;
					if (terrain == "Water" || terrain == "Cliff" || terrain == "Impassable")
						continue;

					var threat = 0;
					foreach (var nearby in world.FindActorsInCircle(world.Map.CenterOfCell(cell), WDist.FromCells(7)))
					{
						if (!nearby.IsDead && nearby.AppearsHostileTo(player.PlayerActor)
							&& nearby.Info.HasTraitInfo<BuildingInfo>() && nearby.Info.HasTraitInfo<AttackBaseInfo>())
							threat++;
					}

					if (threat < lowestThreat)
					{
						lowestThreat = threat;
						safestCell = cell;
						if (threat == 0)
							break;
					}

					if (++evaluated >= 18)
						break;
				}

				if (safestCell != null)
				{
					bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, safestCell.Value), false)
					{
						SuppressVisualFeedback = true,
						ExtraData = uint.MaxValue
					});

					return true;
				}
			}

			return false;
		}

		bool TryFireIronCurtain(IBot bot, SupportPowerInstance sp)
		{
			candidateActorsBuffer.Clear();
			seenActors.Clear();
			foreach (var tp in world.ActorsWithTrait<ExternalCondition>())
			{
				if (tp.Trait.Info.Condition != "invulnerability"
					|| tp.Actor.Owner != player
					|| tp.Actor.IsDead
					|| !tp.Actor.IsInWorld
					|| !tp.Actor.Info.HasTraitInfo<MobileInfo>()
					|| tp.Actor.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes)
					|| !seenActors.Add(tp.Actor)
					|| IsActorProtectedFromSuperweapon(tp.Actor, supportPowerManager.Self))
					continue;

				candidateActorsBuffer.Add(tp.Actor);
			}

			CPos? bestCell = null;
			var bestScore = 0;
			evaluatedCells.Clear();

			for (var i = 0; i < candidateActorsBuffer.Count; i++)
			{
				var unit = candidateActorsBuffer[i];
				var cell = unit.Location;
				if (!evaluatedCells.Add(cell))
					continue;

				// Prefer armored squads actively engaged or close to enemy threats
				var nearbyEnemy = false;
				foreach (var a in world.FindActorsInCircle(unit.CenterPosition, WDist.FromCells(12)))
				{
					if (!a.IsDead && a.AppearsHostileTo(unit) && a.Info.HasTraitInfo<ITargetableInfo>())
					{
						nearbyEnemy = true;
						break;
					}
				}

				if (!nearbyEnemy)
					continue;

				var score = EvaluateIronCurtainFootprint(cell);
				if (score >= Info.MinimumIronCurtainValue && score > bestScore)
				{
					bestScore = score;
					bestCell = cell;
				}
			}

			// Fallback: defensively Iron Curtain a critically endangered high-value base structure (ConYard / Superweapon),
			// or protect key structures when an enemy offensive superweapon is imminent (<= 150 ticks).
			if (bestCell == null)
			{
				var superweaponImminent = IsEnemyOffensiveSuperweaponImminent();
				foreach (var b in world.ActorsHavingTrait<Building>())
				{
					if (b.Owner != player || b.IsDead || !b.IsInWorld)
						continue;

					var centerCell = world.Map.CellContaining(b.CenterPosition);
					if (!evaluatedCells.Add(centerCell))
						continue;

					var isCoreStructure = b.Info.HasTraitInfo<BaseBuildingInfo>() || b.Info.HasTraitInfo<SupportPowerInfo>();
					var h = b.TraitOrDefault<IHealth>();
					if (h == null || h.MaxHP <= 0)
						continue;

					var protectFromImminentSuperweapon = superweaponImminent && isCoreStructure;
					if (!protectFromImminentSuperweapon && h.HP * 100 >= h.MaxHP * 55)
						continue;

					if (IsActorProtectedFromSuperweapon(b, supportPowerManager.Self))
						continue;

					var enemyNearby = protectFromImminentSuperweapon;
					if (!enemyNearby)
					{
						foreach (var a in world.FindActorsInCircle(b.CenterPosition, WDist.FromCells(14)))
						{
							if (!a.IsDead && a.AppearsHostileTo(player.PlayerActor) && a.Info.HasTraitInfo<AttackBaseInfo>())
							{
								enemyNearby = true;
								break;
							}
						}
					}

					if (!enemyNearby)
						continue;

					var score = EvaluateIronCurtainFootprint(centerCell);
					if (score >= Info.MinimumIronCurtainValue && score > bestScore)
					{
						bestScore = score;
						bestCell = centerCell;
					}
				}
			}

			if (bestCell == null)
				return false;

			bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, bestCell.Value), false)
			{
				SuppressVisualFeedback = true,
				ExtraData = uint.MaxValue
			});

			return true;
		}

		int EvaluateIronCurtainFootprint(CPos cell)
		{
			var score = 0;
			seenActors.Clear();

			for (var dx = -1; dx <= 1; dx++)
			{
				for (var dy = -1; dy <= 1; dy++)
				{
					var c = cell + new CVec(dx, dy);
					if (!world.Map.Contains(c))
						continue;

					foreach (var a in world.ActorMap.GetActorsAt(c))
					{
						if (a.IsDead || a.Disposed || !seenActors.Add(a))
							continue;

						if (a.Owner.IsAlliedWith(player))
						{
							if (a.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes))
								return 0;

							if (IsActorProtectedFromSuperweapon(a, supportPowerManager.Self))
								continue;

							foreach (var ec in a.TraitsImplementing<ExternalCondition>())
							{
								if (ec.Info.Condition == "invulnerability")
								{
									score += a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 500;
									break;
								}
							}
						}
					}
				}
			}

			return score;
		}

		bool TryFireChronosphere(IBot bot, SupportPowerInstance sp)
		{
			// Strategy 1: Offensive armor warp into enemy base
			if (TryOffensiveChronoshift(bot, sp))
				return true;

			// Strategy 2: Lethal Chronoshift (drop enemy armor in water or enemy ships onto land)
			if (Info.EnableLethalChronoshift && TryLethalChronoshift(bot, sp))
				return true;

			return false;
		}

		bool TryOffensiveChronoshift(IBot bot, SupportPowerInstance sp)
		{
			candidateActorsBuffer.Clear();
			foreach (var tp in world.ActorsWithTrait<Chronoshiftable>())
			{
				if (tp.Trait.IsTraitDisabled
					|| tp.Trait.Info.ExplodeInstead
					|| tp.Actor.Owner != player
					|| tp.Actor.IsDead
					|| !tp.Actor.IsInWorld
					|| !tp.Actor.Info.HasTraitInfo<AttackBaseInfo>()
					|| Info.ExcludedChronoshiftActors.Contains(tp.Actor.Info.Name)
					|| tp.Actor.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes)
					|| tp.Actor.TraitOrDefault<Mobile>()?.Locomotor.Info.Name == "naval")
					continue;

				candidateActorsBuffer.Add(tp.Actor);
			}

			if (candidateActorsBuffer.Count < Info.MinimumChronoshiftUnits)
				return false;

			// Find densest 3x3 cluster of own armor without friendly organic units
			CPos? sourceCell = null;
			bestClusterBuffer.Clear();
			var bestScore = 0;
			evaluatedCells.Clear();

			for (var idx = 0; idx < candidateActorsBuffer.Count; idx++)
			{
				var anchor = candidateActorsBuffer[idx];
				if (!evaluatedCells.Add(anchor.Location))
					continue;

				currentClusterBuffer.Clear();
				seenActors.Clear();
				var score = 0;
				var hasUnsafeUnit = false;

				for (var dx = -1; dx <= 1 && !hasUnsafeUnit; dx++)
				{
					for (var dy = -1; dy <= 1 && !hasUnsafeUnit; dy++)
					{
						var c = anchor.Location + new CVec(dx, dy);
						if (!world.Map.Contains(c))
							continue;

						foreach (var a in world.ActorMap.GetActorsAt(c))
						{
							if (a.IsDead || a.Disposed || !seenActors.Add(a))
								continue;

							var cs = a.TraitsImplementing<Chronoshiftable>().FirstEnabledConditionalTraitOrDefault();
							if (cs == null)
								continue;

							if (a.Owner.IsAlliedWith(player))
							{
								if (cs.Info.ExplodeInstead || a.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes))
								{
									hasUnsafeUnit = true;
									break;
								}

								// Never warp own/allied MCVs, harvesters, or naval units into an inland enemy base
								if (Info.ExcludedChronoshiftActors.Contains(a.Info.Name)
									|| a.TraitOrDefault<Mobile>()?.Locomotor.Info.Name == "naval")
								{
									hasUnsafeUnit = true;
									break;
								}

								if (a.Owner == player && a.Info.HasTraitInfo<AttackBaseInfo>())
								{
									currentClusterBuffer.Add(a);
									score += a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 700;
								}
							}
						}
					}
				}

				if (hasUnsafeUnit || currentClusterBuffer.Count < Info.MinimumChronoshiftUnits)
					continue;

				if (score > bestScore)
				{
					bestScore = score;
					sourceCell = anchor.Location;
					bestClusterBuffer.Clear();
					bestClusterBuffer.AddRange(currentClusterBuffer);
				}
			}

			if (sourceCell == null || bestClusterBuffer.Count == 0)
				return false;

			// Try top explored high-value enemy buildings in case the #1 building has no open adjacent 3x3 warp space.
			enemyBuildingsBuffer.Clear();
			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (!a.IsDead && a.IsInWorld && a.AppearsHostileTo(player.PlayerActor) && player.Shroud.IsExplored(a.Location))
					enemyBuildingsBuffer.Add(a);
			}

			enemyBuildingsBuffer.Sort((a, b) => GetTargetPriorityValue(b).CompareTo(GetTargetPriorityValue(a)));
			var topCount = Math.Min(5, enemyBuildingsBuffer.Count);

			for (var t = 0; t < topCount; t++)
			{
				var enemyTarget = enemyBuildingsBuffer[t];
				annulusCellsBuffer.Clear();
				annulusCellsBuffer.AddRange(world.Map.FindTilesInAnnulus(enemyTarget.Location, 2, 7));

				for (var i = annulusCellsBuffer.Count - 1; i > 0; i--)
				{
					var j = world.LocalRandom.Next(i + 1);
					(annulusCellsBuffer[i], annulusCellsBuffer[j]) = (annulusCellsBuffer[j], annulusCellsBuffer[i]);
				}

				for (var c = 0; c < annulusCellsBuffer.Count; c++)
				{
					var candidateDest = annulusCellsBuffer[c];
					if (!world.Map.Contains(candidateDest) || !player.Shroud.IsExplored(candidateDest))
						continue;

					var delta = candidateDest - sourceCell.Value;
					var allSafe = true;
					for (var uIdx = 0; uIdx < bestClusterBuffer.Count; uIdx++)
					{
						var u = bestClusterBuffer[uIdx];
						var targetCell = u.Location + delta;
						var cs = u.TraitsImplementing<Chronoshiftable>().FirstEnabledConditionalTraitOrDefault();
						if (!world.Map.Contains(targetCell) || !player.Shroud.IsExplored(targetCell) || cs == null || !cs.CanChronoshiftTo(u, targetCell))
						{
							allSafe = false;
							break;
						}
					}

					if (!allSafe)
						continue;

					bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, candidateDest), false)
					{
						ExtraLocation = sourceCell.Value,
						SuppressVisualFeedback = true
					});

					return true;
				}
			}

			return false;
		}

		bool TryLethalChronoshift(IBot bot, SupportPowerInstance sp)
		{
			candidateActorsBuffer.Clear();
			foreach (var tp in world.ActorsWithTrait<Chronoshiftable>())
			{
				if (tp.Trait.IsTraitDisabled
					|| tp.Trait.Info.ExplodeInstead
					|| !tp.Actor.AppearsHostileTo(player.PlayerActor)
					|| tp.Actor.IsDead
					|| !tp.Actor.IsInWorld
					|| !tp.Actor.CanBeViewedByPlayer(player)
					|| IsActorProtectedFromSuperweapon(tp.Actor, supportPowerManager.Self))
					continue;

				var cost = tp.Actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
				if (cost < 900)
					continue;

				candidateActorsBuffer.Add(tp.Actor);
			}

			if (candidateActorsBuffer.Count == 0)
				return false;

			candidateActorsBuffer.Sort((a, b) =>
				(b.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0).CompareTo(a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0));

			var maxCheck = Math.Min(8, candidateActorsBuffer.Count);
			for (var i = 0; i < maxCheck; i++)
			{
				var enemyActor = candidateActorsBuffer[i];
				var enemyCs = enemyActor.TraitsImplementing<Chronoshiftable>().FirstEnabledConditionalTraitOrDefault();
				if (enemyCs == null)
					continue;

				var mobile = enemyActor.TraitOrDefault<Mobile>();
				if (mobile == null)
					continue;

				var isNaval = mobile.Locomotor.Info.Name == "naval";

				// Ensure no friendly or allied chronoshiftable units are caught in the 3x3 lethal footprint
				var hasFriendlyInFootprint = false;
				for (var dx = -1; dx <= 1 && !hasFriendlyInFootprint; dx++)
				{
					for (var dy = -1; dy <= 1 && !hasFriendlyInFootprint; dy++)
					{
						var c = enemyActor.Location + new CVec(dx, dy);
						if (!world.Map.Contains(c))
							continue;

						foreach (var a in world.ActorMap.GetActorsAt(c))
						{
							if (a.IsDead || a.Disposed || !a.Owner.IsAlliedWith(player))
								continue;

							foreach (var cs in a.TraitsImplementing<Chronoshiftable>())
							{
								if (!cs.IsTraitDisabled)
								{
									hasFriendlyInFootprint = true;
									break;
								}
							}

							if (hasFriendlyInFootprint)
								break;
						}
					}
				}

				if (hasFriendlyInFootprint)
					continue;

				var lethalCell = FindExploredTerrainCell(isNaval ? "Clear" : "Water");
				if (lethalCell == null)
					continue;

				if (enemyCs.CanChronoshiftTo(enemyActor, lethalCell.Value))
					continue;

				bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, lethalCell.Value), false)
				{
					ExtraLocation = enemyActor.Location,
					SuppressVisualFeedback = true
				});

				return true;
			}

			return false;
		}

		CPos? FindExploredTerrainCell(string desiredTerrain)
		{
			// Sample deterministically via LocalRandom first, then fall back to a coarse stride sweep
			// so small lakes or beaches on large maps are reliably found.
			var bounds = world.Map.Bounds;
			for (var attempt = 0; attempt < 64; attempt++)
			{
				var u = bounds.Left + world.LocalRandom.Next(bounds.Width);
				var v = bounds.Top + world.LocalRandom.Next(bounds.Height);
				var cell = new MPos(u, v).ToCPos(world.Map);
				if (!world.Map.Contains(cell) || !player.Shroud.IsExplored(cell))
					continue;

				if (world.Map.GetTerrainInfo(cell).Type == desiredTerrain)
					return cell;
			}

			var stride = Math.Max(2, Math.Min(bounds.Width, bounds.Height) / 16);
			for (var v = bounds.Top; v < bounds.Bottom; v += stride)
			{
				for (var u = bounds.Left; u < bounds.Right; u += stride)
				{
					var cell = new MPos(u, v).ToCPos(world.Map);
					if (!world.Map.Contains(cell) || !player.Shroud.IsExplored(cell))
						continue;

					if (world.Map.GetTerrainInfo(cell).Type == desiredTerrain)
						return cell;
				}
			}

			return null;
		}

		CPos? FindBestEnemyClusterCell(WDist radius, int minValue, bool preferStructures, bool requireExplored = true)
		{
			enemyAnchorsBuffer.Clear();
			foreach (var a in world.ActorsHavingTrait<ITargetable>())
			{
				if (!a.IsDead && a.IsInWorld
					&& a.AppearsHostileTo(player.PlayerActor)
					&& (!preferStructures || a.Info.HasTraitInfo<BuildingInfo>()))
					enemyAnchorsBuffer.Add(a);
			}

			if (enemyAnchorsBuffer.Count == 0 && preferStructures)
			{
				foreach (var a in world.ActorsHavingTrait<ITargetable>())
				{
					if (!a.IsDead && a.IsInWorld && a.AppearsHostileTo(player.PlayerActor))
						enemyAnchorsBuffer.Add(a);
				}
			}

			CPos? bestCell = null;
			var bestScore = minValue - 1;
			evaluatedCells.Clear();

			for (var i = 0; i < enemyAnchorsBuffer.Count; i++)
			{
				var anchor = enemyAnchorsBuffer[i];
				if ((requireExplored && !player.Shroud.IsExplored(anchor.Location)) || !evaluatedCells.Add(anchor.Location))
					continue;

				var score = 0;
				foreach (var nearby in world.FindActorsInCircle(anchor.CenterPosition, radius))
				{
					if (nearby.IsDead || nearby.Disposed)
						continue;

					if (nearby.AppearsHostileTo(player.PlayerActor))
						score += GetTargetPriorityValue(nearby);
					else if (nearby.AppearsFriendlyTo(player.PlayerActor))
						score -= (nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 500) * 4;
				}

				if (score > bestScore)
				{
					bestScore = score;
					bestCell = anchor.Location;
				}
			}

			return bestCell;
		}

		int GetTargetPriorityValue(Actor actor)
		{
			var cost = actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
			var baseScore = actor.Info.Name switch
			{
				"gaweat" or "gacsph" or "nairon" or "namisl" or "yagntc" or "yappet" => cost + 3000,
				"gatech" or "natech" or "yatech" or "gacnst" or "nacnst" or "yacnst" => cost + 1500,
				"gaweap" or "naweap" or "yaweap" or "garefn" or "narefn" or "yarefn" => cost + 1000,
				"gapowr" or "napowr" or "nanrct" or "yapowr" => cost + 600,
				_ => cost
			};

			// Prioritize neutralizing enemy superweapon buildings that are charged or nearly charged.
			if (actor.Info.HasTraitInfo<SupportPowerInfo>() && actor.Owner != player && !actor.Owner.NonCombatant)
			{
				var enemySpm = actor.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
				if (enemySpm != null)
				{
					foreach (var sp in enemySpm.GetPowersForActor(actor))
					{
						if (sp.Active && (sp.Ready || sp.RemainingTicks <= 1500))
						{
							baseScore += Info.OffensiveOrderNames.Contains(sp.Info.OrderName) ? 5000 : 2500;
							break;
						}
					}
				}
			}

			return baseScore;
		}
	}
}

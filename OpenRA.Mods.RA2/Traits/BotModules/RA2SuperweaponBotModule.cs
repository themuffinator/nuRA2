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
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Directs RA2 AI superweapon and support power usage: Nuclear Missile, Lightning Storm, " +
		"Chronosphere (2-point warp & lethal shifts), Iron Curtain (safe armored buff), and Paratroopers.")]
	public sealed class RA2SuperweaponBotModuleInfo : ConditionalTraitInfo, Requires<SupportPowerManagerInfo>
	{
		[Desc("Ticks between superweapon readiness scans.")]
		public readonly int ScanInterval = 50;

		[Desc("Cooldown in ticks after attempting a support power before rescanning it.")]
		public readonly int RetryInterval = 125;

		[Desc("Minimum enemy cluster value before firing Nuke or Lightning Storm.")]
		public readonly int MinimumOffenseValue = 1500;

		[Desc("Minimum combined value of own armored units before activating Iron Curtain.")]
		public readonly int MinimumIronCurtainValue = 1400;

		[Desc("Minimum number of own armored vehicles in a 3x3 area before offensive Chronoshift.")]
		public readonly int MinimumChronoshiftUnits = 2;

		[Desc("Allow firing Nuclear Missile and Lightning Storm.")]
		public readonly bool EnableOffensiveSuperweapons = true;

		[Desc("Allow firing American, Allied, and Soviet Paratroopers.")]
		public readonly bool EnableParatroopers = true;

		[Desc("Allow activating Iron Curtain on friendly armored squads.")]
		public readonly bool EnableIronCurtain = true;

		[Desc("Allow activating Chronosphere to warp friendly armor into enemy bases.")]
		public readonly bool EnableChronosphere = true;

		[Desc("Allow activating Chronosphere to drop enemy armor into water or enemy ships onto land.")]
		public readonly bool EnableLethalChronoshift = true;

		[Desc("Order names treated as offensive area superweapons (Nuke, Lightning Storm, Psychic Dominator, Genetic Mutator, Spy Plane, Psychic Reveal).")]
		public readonly FrozenSet<string> OffensiveOrderNames = new HashSet<string>
		{
			"NukePowerInfoOrder",
			"WeatherControlDevice",
			"PsychicDominator",
			"GeneticMutator",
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

		SupportPowerManager supportPowerManager;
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
				else if (Info.EnableOffensiveSuperweapons && Info.OffensiveOrderNames.Contains(orderName))
					fired = TryFireOffensiveSuperweapon(bot, sp);
				else if (Info.EnableParatroopers && Info.ParatrooperOrderNames.Contains(orderName))
					fired = TryFireParatroopers(bot, sp);
				else if (Info.EnableIronCurtain && orderName == Info.IronCurtainOrderName)
					fired = TryFireIronCurtain(bot, sp);
				else if (Info.EnableChronosphere && orderName == Info.ChronosphereOrderName)
					fired = TryFireChronosphere(bot, sp);

				powerCooldowns[sp.Key] = world.WorldTick + (fired ? 30 : Info.RetryInterval);
			}
		}

		bool TryFireGeneticMutator(IBot bot, SupportPowerInstance sp)
		{
			var mutatorInfo = sp.Info as GeneticMutatorPowerInfo;
			var immuneActors = mutatorInfo?.ImmuneActors;
			var validTypes = mutatorInfo?.ValidTargetTypes ?? new BitSet<TargetableType>("Infantry");

			CPos? bestCell = null;
			var bestScore = Math.Max(400, Info.MinimumOffenseValue / 3) - 1;
			evaluatedCells.Clear();
			var radius = WDist.FromCells(2);

			foreach (var anchor in world.ActorsHavingTrait<ITargetable>())
			{
				if (anchor.IsDead || anchor.Disposed || !anchor.IsInWorld)
					continue;

				if (player.RelationshipWith(anchor.Owner) != PlayerRelationship.Enemy)
					continue;

				if (!player.Shroud.IsExplored(anchor.Location))
					continue;

				if (!validTypes.IsEmpty && !anchor.GetEnabledTargetTypes().Overlaps(validTypes))
					continue;

				if (immuneActors != null && immuneActors.Contains(anchor.Info.Name))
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

					var val = nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
					var rel = player.RelationshipWith(nearby.Owner);
					if (rel == PlayerRelationship.Enemy)
						score += val;
					else if (rel == PlayerRelationship.Ally)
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
			var enemyStructures = world.ActorsHavingTrait<Building>()
				.Where(a => !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy)
				.ToList();

			if (enemyStructures.Count == 0)
				return false;

			// Pick a land cell near a high-value enemy building (preferring backline power/refinery/conyard)
			var ordered = enemyStructures
				.OrderByDescending(GetTargetPriorityValue)
				.Take(6)
				.Shuffle(world.LocalRandom);

			foreach (var target in ordered)
			{
				var candidates = world.Map.FindTilesInAnnulus(target.Location, 2, 6).Shuffle(world.LocalRandom);
				foreach (var cell in candidates)
				{
					if (!world.Map.Contains(cell))
						continue;

					var terrain = world.Map.GetTerrainInfo(cell).Type;
					if (terrain == "Water" || terrain == "Cliff" || terrain == "Impassable")
						continue;

					bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, cell), false)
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
			var candidates = world.ActorsWithTrait<ExternalCondition>()
				.Where(tp => tp.Trait.Info.Condition == "invulnerability"
					&& tp.Actor.Owner == player
					&& !tp.Actor.IsDead
					&& tp.Actor.IsInWorld
					&& tp.Actor.Info.HasTraitInfo<MobileInfo>()
					&& !tp.Actor.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes))
				.Select(tp => tp.Actor)
				.Distinct()
				.ToList();

			if (candidates.Count == 0)
				return false;

			CPos? bestCell = null;
			var bestScore = 0;
			evaluatedCells.Clear();

			foreach (var unit in candidates)
			{
				var cell = unit.Location;
				if (!evaluatedCells.Add(cell))
					continue;

				// Prefer armored squads actively engaged or close to enemy threats
				var nearbyEnemy = world.FindActorsInCircle(unit.CenterPosition, WDist.FromCells(12))
					.Any(a => !a.IsDead && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.Info.HasTraitInfo<ITargetableInfo>());

				if (!nearbyEnemy)
					continue;

				var score = 0;
				var wouldFryFriendlyOrganic = false;
				seenActors.Clear();

				for (var dx = -1; dx <= 1 && !wouldFryFriendlyOrganic; dx++)
				{
					for (var dy = -1; dy <= 1 && !wouldFryFriendlyOrganic; dy++)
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
								{
									wouldFryFriendlyOrganic = true;
									break;
								}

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

				if (wouldFryFriendlyOrganic || score < Info.MinimumIronCurtainValue)
					continue;

				if (score > bestScore)
				{
					bestScore = score;
					bestCell = cell;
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
			var ownArmor = world.ActorsWithTrait<Chronoshiftable>()
				.Where(tp => !tp.Trait.IsTraitDisabled
					&& !tp.Trait.Info.ExplodeInstead
					&& tp.Actor.Owner == player
					&& !tp.Actor.IsDead
					&& tp.Actor.IsInWorld
					&& tp.Actor.Info.HasTraitInfo<AttackBaseInfo>()
					&& !Info.ExcludedChronoshiftActors.Contains(tp.Actor.Info.Name)
					&& !tp.Actor.GetEnabledTargetTypes().Overlaps(Info.OrganicTargetTypes)
					&& tp.Actor.TraitOrDefault<Mobile>()?.Locomotor.Info.Name != "naval")
				.Select(tp => tp.Actor)
				.ToList();

			if (ownArmor.Count < Info.MinimumChronoshiftUnits)
				return false;

			// Find densest 3x3 cluster of own armor without friendly organic units
			CPos? sourceCell = null;
			List<Actor> bestCluster = null;
			var bestScore = 0;
			evaluatedCells.Clear();

			foreach (var anchor in ownArmor)
			{
				if (!evaluatedCells.Add(anchor.Location))
					continue;

				var cluster = new List<Actor>();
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
									cluster.Add(a);
									score += a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 700;
								}
							}
						}
					}
				}

				if (hasUnsafeUnit || cluster.Count < Info.MinimumChronoshiftUnits)
					continue;

				if (score > bestScore)
				{
					bestScore = score;
					sourceCell = anchor.Location;
					bestCluster = cluster;
				}
			}

			if (sourceCell == null || bestCluster == null)
				return false;

			// Pick an explored land destination next to a high-value enemy building
			var enemyTarget = world.ActorsHavingTrait<Building>()
				.Where(a => !a.IsDead && a.IsInWorld
					&& player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
					&& player.Shroud.IsExplored(a.Location))
				.OrderByDescending(GetTargetPriorityValue)
				.FirstOrDefault();

			if (enemyTarget == null)
				return false;

			foreach (var candidateDest in world.Map.FindTilesInAnnulus(enemyTarget.Location, 2, 7).Shuffle(world.LocalRandom))
			{
				if (!world.Map.Contains(candidateDest) || !player.Shroud.IsExplored(candidateDest))
					continue;

				var delta = candidateDest - sourceCell.Value;
				var allSafe = true;
				foreach (var u in bestCluster)
				{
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

			return false;
		}

		bool TryLethalChronoshift(IBot bot, SupportPowerInstance sp)
		{
			var enemyVehicles = world.ActorsWithTrait<Chronoshiftable>()
				.Where(tp => !tp.Trait.IsTraitDisabled
					&& !tp.Trait.Info.ExplodeInstead
					&& player.RelationshipWith(tp.Actor.Owner) == PlayerRelationship.Enemy
					&& !tp.Actor.IsDead
					&& tp.Actor.IsInWorld
					&& tp.Actor.CanBeViewedByPlayer(player))
				.OrderByDescending(tp => tp.Actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0)
				.Take(8)
				.ToList();

			foreach (var enemy in enemyVehicles)
			{
				var cost = enemy.Actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
				if (cost < 900)
					continue;

				var mobile = enemy.Actor.TraitOrDefault<Mobile>();
				if (mobile == null)
					continue;

				var isNaval = mobile.Locomotor.Info.Name == "naval";

				// Ensure no friendly or allied chronoshiftable units are caught in the 3x3 lethal footprint
				var hasFriendlyInFootprint = false;
				for (var dx = -1; dx <= 1 && !hasFriendlyInFootprint; dx++)
				{
					for (var dy = -1; dy <= 1 && !hasFriendlyInFootprint; dy++)
					{
						var c = enemy.Actor.Location + new CVec(dx, dy);
						if (!world.Map.Contains(c))
							continue;

						foreach (var a in world.ActorMap.GetActorsAt(c))
						{
							if (!a.IsDead && !a.Disposed && a.Owner.IsAlliedWith(player)
								&& a.TraitsImplementing<Chronoshiftable>().Any(cs => !cs.IsTraitDisabled))
							{
								hasFriendlyInFootprint = true;
								break;
							}
						}
					}
				}

				if (hasFriendlyInFootprint)
					continue;

				var lethalCell = FindExploredTerrainCell(isNaval ? "Clear" : "Water");
				if (lethalCell == null)
					continue;

				if (enemy.Trait.CanChronoshiftTo(enemy.Actor, lethalCell.Value))
					continue;

				bot.QueueOrder(new Order(sp.Key, supportPowerManager.Self, Target.FromCell(world, lethalCell.Value), false)
				{
					ExtraLocation = enemy.Actor.Location,
					SuppressVisualFeedback = true
				});

				return true;
			}

			return false;
		}

		CPos? FindExploredTerrainCell(string desiredTerrain)
		{
			// Sample deterministically via LocalRandom (AI decisions only issue standard Orders)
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

			return null;
		}

		CPos? FindBestEnemyClusterCell(WDist radius, int minValue, bool preferStructures, bool requireExplored = true)
		{
			var enemies = world.ActorsHavingTrait<ITargetable>()
				.Where(a => !a.IsDead && a.IsInWorld
					&& player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
					&& (!preferStructures || a.Info.HasTraitInfo<BuildingInfo>()))
				.ToList();

			if (enemies.Count == 0 && preferStructures)
			{
				enemies = world.ActorsHavingTrait<ITargetable>()
					.Where(a => !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy)
					.ToList();
			}

			CPos? bestCell = null;
			var bestScore = minValue - 1;
			evaluatedCells.Clear();

			foreach (var anchor in enemies)
			{
				if ((requireExplored && !player.Shroud.IsExplored(anchor.Location)) || !evaluatedCells.Add(anchor.Location))
					continue;

				var score = 0;
				foreach (var nearby in world.FindActorsInCircle(anchor.CenterPosition, radius))
				{
					if (nearby.IsDead || nearby.Disposed)
						continue;

					var rel = player.RelationshipWith(nearby.Owner);
					if (rel == PlayerRelationship.Enemy)
						score += GetTargetPriorityValue(nearby);
					else if (rel == PlayerRelationship.Ally)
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

		static int GetTargetPriorityValue(Actor actor)
		{
			var cost = actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
			return actor.Info.Name switch
			{
				"gaweat" or "gacsph" or "nairon" or "namisl" or "yagntc" or "yappet" => cost + 3000,
				"gatech" or "natech" or "yatech" or "gacnst" or "nacnst" or "yacnst" => cost + 1500,
				"gaweap" or "naweap" or "yaweap" or "garefn" or "narefn" or "yarefn" => cost + 1000,
				"gapowr" or "napowr" or "nanrct" or "yapowr" => cost + 600,
				_ => cost
			};
		}
	}
}

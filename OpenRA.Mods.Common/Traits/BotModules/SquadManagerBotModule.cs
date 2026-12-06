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
using System.Linq;
using OpenRA.Mods.Common.Traits.BotModules.Squads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI squads.")]
	public class SquadManagerBotModuleInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Actor types that are valid for naval squads.")]
		public readonly FrozenSet<string> NavalUnitsTypes = [];

		[ActorReference]
		[Desc("Actor types that are excluded from ground attacks.")]
		public readonly FrozenSet<string> AirUnitsTypes = [];

		[ActorReference]
		[Desc("Actor types that should generally be excluded from attack squads.")]
		public readonly FrozenSet<string> ExcludeFromSquadsTypes = [];

		[ActorReference]
		[Desc("Actor types that are considered construction yards (base builders).")]
		public readonly FrozenSet<string> ConstructionYardTypes = [];

		[ActorReference]
		[Desc("Enemy building types around which to scan for targets for naval squads.")]
		public readonly FrozenSet<string> NavalProductionTypes = [];

		[ActorReference]
		[Desc("Own actor types that are prioritized when defending.")]
		public readonly FrozenSet<string> ProtectionTypes = [];

		[Desc("Target types are used for identifying aircraft.")]
		public readonly BitSet<TargetableType> AircraftTargetType = new("Air");

		[Desc("Minimum number of units AI must have before attacking.")]
		public readonly int SquadSize = 8;

		[Desc("Random number of up to this many units is added to squad size when creating an attack squad.")]
		public readonly int SquadSizeRandomBonus = 30;

		[Desc("Delay (in ticks) between giving out orders to units.")]
		public readonly int AssignRolesInterval = 50;

		[Desc("Delay (in ticks) between attempting rush attacks.")]
		public readonly int RushInterval = 600;

		[Desc("Delay (in ticks) between updating squads.")]
		public readonly int AttackForceInterval = 75;

		[Desc("Minimum delay (in ticks) between creating squads.")]
		public readonly int MinimumAttackForceDelay = 0;

		[Desc("Radius in cells around enemy BaseBuilder (Construction Yard) where AI scans for targets to rush.")]
		public readonly int RushAttackScanRadius = 15;

		[Desc("Radius in cells around the base that should be scanned for units to be protected.")]
		public readonly int ProtectUnitScanRadius = 15;

		[Desc("Maximum distance in cells from center of the base when checking for MCV deployment location.",
			"Only applies if RestrictMCVDeploymentFallbackToBase is enabled and there's at least one construction yard.")]
		public readonly int MaxBaseRadius = 20;

		[Desc("Radius in cells that squads should scan for enemies around their position while idle.")]
		public readonly int IdleScanRadius = 10;

		[Desc("Radius in cells that squads should scan for danger around their position to make flee decisions.")]
		public readonly int DangerScanRadius = 10;

		[Desc("Radius in cells that attack squads should scan for enemies around their position when trying to attack.")]
		public readonly int AttackScanRadius = 12;

		[Desc("Radius in cells that protecting squads should scan for enemies around their position.")]
		public readonly int ProtectionScanRadius = 8;

		[Desc("Enemy target types to never target.")]
		public readonly BitSet<TargetableType> IgnoredEnemyTargetTypes = default;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (DangerScanRadius <= 0)
				throw new YamlException("DangerScanRadius must be greater than zero.");
		}

		public override object Create(ActorInitializer init) { return new SquadManagerBotModule(init.Self, this); }
	}

	public class SquadManagerBotModule : ConditionalTrait<SquadManagerBotModuleInfo>,
		IBotEnabled, IBotTick, IBotRespondToAttack, IBotPositionsUpdated, IGameSaveTraitData, INotifyActorDisposing
	{
		public CPos GetRandomBaseCenter()
		{
			Actor chosen = null;
			var seen = 0;
			foreach (var a in constructionYardBuildings.Actors)
			{
				if (a.Owner != Player || a.IsDead)
					continue;

				if (World.LocalRandom.Next(++seen) == 0)
					chosen = a;
			}

			return chosen?.Location ?? initialBaseCenter;
		}

		const int MaxRespondToAttackCooldown = 30;
		static readonly BitSet<TargetableType> WallTargetType = new("Wall");

		public readonly World World;
		public readonly Player Player;

		readonly Predicate<Actor> unitCannotBeOrdered;

		// Units that the bot already knows about. Any unit not on this list needs to be given a role.
		readonly HashSet<Actor> activeUnits = [];

		public List<Squad> Squads = [];
		readonly Stack<Squad> squadsPendingUpdate = [];
		readonly List<(Actor Actor, long Score)> enemyCandidates = [];
		readonly List<AttackBase> activeAttackBasesBuffer = [];
		readonly List<Actor> availableUnitsBuffer = [];
		readonly List<Actor> unusedUnitsBuffer = [];
		readonly List<(Actor Actor, WVec Offset)> rushBaseBuildersBuffer = [];
		readonly List<(Actor Actor, WVec Offset)> rushEnemyEntriesBuffer = [];
		readonly List<Actor> rushEnemyActorsBuffer = [];
		readonly ActorIndex.NamesAndTrait<BuildingInfo> constructionYardBuildings;

		IBot bot;
		PathFinder pathFinder;
		IBotPositionsUpdated[] notifyPositionsUpdated;
		IBotNotifyIdleBaseUnits[] notifyIdleBaseUnits;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;

		internal bool IsLastStandActive
		{
			get
			{
				if (pauseBaseBuilding == null)
					return false;

				for (var i = 0; i < pauseBaseBuilding.Length; i++)
					if (pauseBaseBuilding[i].PauseBaseBuilding)
						return true;

				return false;
			}
		}

		readonly List<Actor> unitsHangingAroundTheBase = [];
		CPos initialBaseCenter;

		Actor protectFrom;
		int protectFromPriority;

		int rushTicks;
		int assignRolesTicks;
		int attackForceTicks;
		int minAttackForceDelayTicks;
		int respondToAttackCooldown = MaxRespondToAttackCooldown; // prevent too many responses to the same wave of attacks

		public SquadManagerBotModule(Actor self, SquadManagerBotModuleInfo info)
			: base(info)
		{
			World = self.World;
			Player = self.Owner;

			unitCannotBeOrdered = a => a == null || a.Owner != Player || a.IsDead || !a.IsInWorld;
			constructionYardBuildings = new ActorIndex.NamesAndTrait<BuildingInfo>(World, info.ConstructionYardTypes);
		}

		// Use for proactive targeting.
		public bool IsPreferredEnemyUnit(Actor a)
		{
			if (a == null || a.IsDead || !a.IsInWorld || a.OccupiesSpace == null
				|| !a.AppearsHostileTo(Player.PlayerActor) || AIUtils.GetActorMetadata(a.Info).IsHusk)
				return false;

			var targetTypes = a.GetEnabledTargetTypes();
			if (targetTypes.IsEmpty || targetTypes.Overlaps(Info.IgnoredEnemyTargetTypes))
				return false;

			return IsNotHiddenUnit(a);
		}

		bool IsNotHiddenUnit(Actor a)
		{
			foreach (var v in a.TraitsImplementing<IVisibilityModifier>())
				if (!v.IsVisible(a, Player))
					return false;

			return true;
		}

		protected override void Created(Actor self)
		{
			pathFinder = World.WorldActor.TraitOrDefault<PathFinder>();
			notifyPositionsUpdated = self.Owner.PlayerActor.TraitsImplementing<IBotPositionsUpdated>().ToArray();
			notifyIdleBaseUnits = self.Owner.PlayerActor.TraitsImplementing<IBotNotifyIdleBaseUnits>().ToArray();
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs trying to rush in the same tick, randomize their initial rush a little.
			var smallFractionOfRushInterval = Info.RushInterval / 20;
			rushTicks = World.LocalRandom.Next(Info.RushInterval - smallFractionOfRushInterval, Info.RushInterval + smallFractionOfRushInterval);

			// Avoid all AIs reevaluating assignments on the same tick, randomize their initial evaluation delay.
			assignRolesTicks = World.LocalRandom.Next(0, Info.AssignRolesInterval);
			attackForceTicks = World.LocalRandom.Next(0, Info.AttackForceInterval);
			minAttackForceDelayTicks = World.LocalRandom.Next(0, Info.MinimumAttackForceDelay);
		}

		void IBotEnabled.BotEnabled(IBot bot)
		{
			this.bot = bot;
		}

		void IBotTick.BotTick(IBot bot)
		{
			AssignRolesToIdleUnits(bot);
		}

		internal static Actor ClosestTo(IEnumerable<Actor> ownActors, Actor targetActor)
		{
			var world = targetActor.World;
			var pathFinder = world.WorldActor.TraitOrDefault<PathFinder>();
			var activeAttackBases = new List<AttackBase>();
			Actor closest = null;
			var bestDistSq = long.MaxValue;
			var targetPos = targetActor.CenterPosition;

			foreach (var a in ownActors)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				activeAttackBases.Clear();
				foreach (var ab in a.TraitsImplementing<AttackBase>())
					if (ab.IsTraitEnabled())
						activeAttackBases.Add(ab);

				if (activeAttackBases.Count == 0 || !TryGetMaxWeaponRange(targetActor, activeAttackBases, out var maxRange))
					continue;

				var isAircraft = AIUtils.GetActorMetadata(a.Info).IsAircraft;
				var mobile = isAircraft ? null : a.TraitOrDefault<Mobile>();
				if (!isAircraft && mobile == null)
					continue;

				if (!TryFindReachableOffset(world, a, mobile, isAircraft ? null : pathFinder, targetActor, maxRange, out _))
					continue;

				var distSq = (a.CenterPosition - targetPos).HorizontalLengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					closest = a;
				}
			}

			return closest;
		}

		internal static bool TryGetMaxWeaponRange(Actor targetActor, List<AttackBase> activeAttackBases, out WDist maxRange)
		{
			var target = Target.FromActor(targetActor);
			var found = false;
			maxRange = WDist.Zero;
			for (var i = 0; i < activeAttackBases.Count; i++)
			{
				var ab = activeAttackBases[i];
				if (!ab.HasAnyValidWeapons(target))
					continue;

				var r = ab.GetMaximumRangeVersusTarget(target);
				if (!found || r > maxRange)
				{
					maxRange = r;
					found = true;
				}
			}

			return found;
		}

		internal bool TryValidateTarget(Actor targetActor, Actor sourceActor, out WVec offset)
		{
			offset = WVec.Zero;
			if (!IsPreferredEnemyUnit(targetActor))
				return false;

			activeAttackBasesBuffer.Clear();
			foreach (var ab in sourceActor.TraitsImplementing<AttackBase>())
				if (ab.IsTraitEnabled())
					activeAttackBasesBuffer.Add(ab);

			if (activeAttackBasesBuffer.Count == 0)
				return false;

			var isAircraft = AIUtils.GetActorMetadata(sourceActor.Info).IsAircraft;
			var sourceMobile = isAircraft ? null : sourceActor.TraitOrDefault<Mobile>();
			if (!isAircraft && sourceMobile == null)
				return false;

			if (!TryGetMaxWeaponRange(targetActor, activeAttackBasesBuffer, out var maxRange))
				return false;

			return TryFindReachableOffset(World, sourceActor, sourceMobile, isAircraft ? null : pathFinder, targetActor, maxRange, out offset);
		}

		static bool TryFindReachableOffset(
			World world, Actor sourceActor, Mobile sourceMobile, PathFinder pathFinder,
			Actor targetActor, WDist maxRange, out WVec reachableOffset)
		{
			if (AIUtils.GetActorMetadata(sourceActor.Info).IsAircraft)
			{
				reachableOffset = WVec.Zero;
				return true;
			}

			if (sourceMobile == null || pathFinder == null)
			{
				reachableOffset = WVec.Zero;
				return false;
			}

			var map = world.Map;
			var locomotor = sourceMobile.Locomotor;
			var sourceCell = map.CellContaining(sourceActor.CenterPosition);
			var targetPos = targetActor.CenterPosition;
			var directCell = map.CellContaining(targetPos);

			// Fast path: check direct target cell first to avoid 8 redundant pathfinder checks and array allocations.
			if (map.Contains(directCell) && pathFinder.PathExistsForLocomotor(locomotor, sourceCell, directCell))
			{
				reachableOffset = WVec.Zero;
				return true;
			}

			var range = maxRange.Length;
			if (range <= 0)
			{
				reachableOffset = WVec.Zero;
				return false;
			}

			// Check perimeter offsets around weapon range (e.g. naval ships bombarding coastal structures).
			// For long-range units (Dreadnoughts, Carriers, Boomers, V3s), also sample 3/4 and 1/2 rings in case
			// max-range lands across a narrow sea or inland.
			if (TryFindPerimeterOffset(map, pathFinder, locomotor, sourceCell, targetPos, range, out reachableOffset))
				return true;

			if (range >= 8192 && TryFindPerimeterOffset(map, pathFinder, locomotor, sourceCell, targetPos, range * 3 / 4, out reachableOffset))
				return true;

			if (range >= 4096 && TryFindPerimeterOffset(map, pathFinder, locomotor, sourceCell, targetPos, range / 2, out reachableOffset))
				return true;

			reachableOffset = WVec.Zero;
			return false;
		}

		static bool TryFindPerimeterOffset(
			Map map, PathFinder pathFinder, Locomotor locomotor,
			CPos sourceCell, WPos targetPos, int range, out WVec reachableOffset)
		{
			var rangeDiag = Exts.MultiplyBySqrtTwoOverTwo(range);
			Span<WVec> offsets =
			[
				new(range, 0, 0),
				new(-range, 0, 0),
				new(0, range, 0),
				new(0, -range, 0),
				new(rangeDiag, rangeDiag, 0),
				new(-rangeDiag, rangeDiag, 0),
				new(-rangeDiag, -rangeDiag, 0),
				new(rangeDiag, -rangeDiag, 0),
			];

			for (var i = 0; i < offsets.Length; i++)
			{
				var cell = map.CellContaining(targetPos + offsets[i]);
				if (map.Contains(cell) && pathFinder.PathExistsForLocomotor(locomotor, sourceCell, cell))
				{
					reachableOffset = offsets[i];
					return true;
				}
			}

			reachableOffset = WVec.Zero;
			return false;
		}

		internal void PopulateEnemiesWithOffsets(IEnumerable<Actor> actors, Actor sourceActor, List<(Actor Actor, WVec Offset)> destination)
		{
			destination.Clear();
			activeAttackBasesBuffer.Clear();
			foreach (var ab in sourceActor.TraitsImplementing<AttackBase>())
				if (ab.IsTraitEnabled())
					activeAttackBasesBuffer.Add(ab);

			if (activeAttackBasesBuffer.Count == 0)
				return;

			var isAircraft = AIUtils.GetActorMetadata(sourceActor.Info).IsAircraft;
			var sourceMobile = isAircraft ? null : sourceActor.TraitOrDefault<Mobile>();
			if (!isAircraft && sourceMobile == null)
				return;

			var pf = isAircraft ? null : pathFinder;

			foreach (var a in actors)
			{
				if (!IsPreferredEnemyUnit(a))
					continue;

				if (!TryGetMaxWeaponRange(a, activeAttackBasesBuffer, out var maxRange))
					continue;

				if (TryFindReachableOffset(World, sourceActor, sourceMobile, pf, a, maxRange, out var offset))
					destination.Add((a, offset));
			}
		}

		internal void PopulateEnemies(IEnumerable<Actor> actors, Actor sourceActor, List<Actor> destination)
		{
			destination.Clear();
			activeAttackBasesBuffer.Clear();
			foreach (var ab in sourceActor.TraitsImplementing<AttackBase>())
				if (ab.IsTraitEnabled())
					activeAttackBasesBuffer.Add(ab);

			if (activeAttackBasesBuffer.Count == 0)
				return;

			var isAircraft = AIUtils.GetActorMetadata(sourceActor.Info).IsAircraft;
			var sourceMobile = isAircraft ? null : sourceActor.TraitOrDefault<Mobile>();
			if (!isAircraft && sourceMobile == null)
				return;

			var pf = isAircraft ? null : pathFinder;

			foreach (var a in actors)
			{
				if (!IsPreferredEnemyUnit(a))
					continue;

				if (!TryGetMaxWeaponRange(a, activeAttackBasesBuffer, out var maxRange))
					continue;

				if (TryFindReachableOffset(World, sourceActor, sourceMobile, pf, a, maxRange, out _))
					destination.Add(a);
			}
		}

		internal (Actor Actor, WVec Offset) FindClosestEnemy(Actor sourceActor)
		{
			return FindClosestEnemy(World.Actors, sourceActor);
		}

		internal (Actor Actor, WVec Offset) FindClosestEnemy(Actor sourceActor, WDist radius)
		{
			return FindClosestEnemy(World.FindActorsInCircle(sourceActor.CenterPosition, radius), sourceActor);
		}

		long ComputeTargetPriorityBias(Actor candidate, bool isNavalAttacker, WPos baseCenterPos, bool hasBaseCenter)
		{
			const long CellSq = 1024L * 1024L;
			const long BasePerimeterSq = 16L * 16L * CellSq;
			var meta = AIUtils.GetActorMetadata(candidate.Info);
			var cost = meta.Cost;
			var isBuilding = meta.IsBuilding;
			var hasWeapon = meta.HasWeapon;

			// Strongly deprioritize Iron Curtained, Force Shielded, or Temporally Frozen enemies so squads
			// immediately focus vulnerable threats instead of wasting fire on invulnerable targets.
			if (AIUtils.IsInvulnerableToDamage(candidate, Player.PlayerActor))
				return 96L * CellSq;

			// Deprioritize walls, fences, and cheap unarmed filler structures when combat threats or key buildings are nearby.
			if (candidate.GetEnabledTargetTypes().Overlaps(WallTargetType)
				|| (isBuilding && !hasWeapon && cost <= 150
					&& !meta.IsCoreStructure
					&& !meta.IsEconOrProd))
				return 64L * CellSq;

			var bias = 0L;

			// Strongly prioritize enemy raiders actively invading our base perimeter.
			if (hasBaseCenter && !isBuilding && (hasWeapon || meta.IsCapturer)
				&& (candidate.CenterPosition - baseCenterPos).HorizontalLengthSquared <= BasePerimeterSq)
				bias -= 32L * CellSq;

			if (isNavalAttacker)
			{
				if (Info.NavalProductionTypes.Contains(candidate.Info.Name))
					bias -= 45L * CellSq;
				else if (Info.NavalUnitsTypes.Contains(candidate.Info.Name))
					bias -= 30L * CellSq;
			}

			if (meta.IsCoreStructure)
				bias -= 36L * CellSq;
			else if (meta.IsEconOrProd || candidate.Info.Name is "garobo" or "gaorep" or "naindp" or "naclon" or "yagrnd")
				bias -= 22L * CellSq;

			if (hasWeapon)
			{
				// Prioritize active garrisoned civilian structures (armed buildings with Cost == 0) and expensive threats.
				var isArmedGarrison = isBuilding && cost == 0;
				bias -= cost >= 1000 ? 25L * CellSq : (isArmedGarrison ? 22L * CellSq : 12L * CellSq);

				var health = candidate.TraitOrDefault<IHealth>();
				if (health != null && health.MaxHP > 0 && health.HP * 2 < health.MaxHP)
					bias -= 16L * CellSq;
			}

			return bias;
		}

		(Actor Actor, WVec Offset) FindClosestEnemy(IEnumerable<Actor> actors, Actor sourceActor)
		{
			activeAttackBasesBuffer.Clear();
			foreach (var ab in sourceActor.TraitsImplementing<AttackBase>())
				if (ab.IsTraitEnabled())
					activeAttackBasesBuffer.Add(ab);

			if (activeAttackBasesBuffer.Count == 0)
				return default;

			var isAircraft = AIUtils.GetActorMetadata(sourceActor.Info).IsAircraft;
			var sourceMobile = isAircraft ? null : sourceActor.TraitOrDefault<Mobile>();
			if (!isAircraft && sourceMobile == null)
				return default;

			var isNavalAttacker = Info.NavalUnitsTypes.Contains(sourceActor.Info.Name);
			var pf = isAircraft ? null : pathFinder;
			var sourcePos = sourceActor.CenterPosition;
			var hasBaseCenter = initialBaseCenter != CPos.Zero;
			var baseCenterPos = hasBaseCenter ? World.Map.CenterOfCell(initialBaseCenter) : WPos.Zero;
			enemyCandidates.Clear();

			foreach (var a in actors)
			{
				if (!IsPreferredEnemyUnit(a))
					continue;

				var distSq = (a.CenterPosition - sourcePos).LengthSquared;
				var score = distSq + ComputeTargetPriorityBias(a, isNavalAttacker, baseCenterPos, hasBaseCenter);
				enemyCandidates.Add((a, score));
			}

			if (enemyCandidates.Count == 0)
				return default;

			enemyCandidates.Sort((a, b) => a.Score.CompareTo(b.Score));

			for (var i = 0; i < enemyCandidates.Count; i++)
			{
				var candidate = enemyCandidates[i].Actor;
				if (!TryGetMaxWeaponRange(candidate, activeAttackBasesBuffer, out var maxRange))
					continue;

				if (TryFindReachableOffset(World, sourceActor, sourceMobile, pf, candidate, maxRange, out var offset))
					return (candidate, offset);
			}

			return default;
		}

		void CleanSquads()
		{
			foreach (var s in Squads)
				s.Units.RemoveWhere(unitCannotBeOrdered);
			Squads.RemoveAll(s => !s.IsValid);
		}

		// HACK: Use of this function requires that there is one squad of this type.
		Squad GetSquadOfType(SquadType type)
		{
			return Squads.FirstOrDefault(s => s.Type == type);
		}

		Squad RegisterNewSquad(IBot bot, SquadType type, (Actor Actor, WVec Offset) target = default)
		{
			var ret = new Squad(bot, this, type, target);
			Squads.Add(ret);
			return ret;
		}

		internal void UnregisterSquad(Squad squad)
		{
			activeUnits.ExceptWith(squad.Units);
			squad.Units.Clear();

			// CleanSquads will remove the squad from the Squads list.
			// We can't do that here as this is designed to be called from within Squad.Update
			// and thus would mutate the Squads list we are iterating over.
		}

		void AssignRolesToIdleUnits(IBot bot)
		{
			CleanSquads();

			activeUnits.RemoveWhere(unitCannotBeOrdered);
			if (unitsHangingAroundTheBase.RemoveAll(unitCannotBeOrdered) > 0)
			{
				for (var i = 0; i < notifyIdleBaseUnits.Length; i++)
					notifyIdleBaseUnits[i].UpdatedIdleBaseUnits(unitsHangingAroundTheBase);
			}

			if (--rushTicks <= 0)
			{
				rushTicks = Info.RushInterval;
				TryToRushAttack(bot);
			}

			if (--attackForceTicks <= 0)
			{
				attackForceTicks = Info.AttackForceInterval;
				foreach (var s in Squads)
					squadsPendingUpdate.Push(s);
			}

			// PERF: Spread out squad updates across multiple ticks.
			var updateCount = Exts.IntegerDivisionRoundingAwayFromZero(squadsPendingUpdate.Count, Math.Max(1, attackForceTicks));
			for (var i = 0; i < updateCount; i++)
			{
				var squadPendingUpdate = squadsPendingUpdate.Pop();
				if (squadPendingUpdate.IsValid)
					squadPendingUpdate.Update();
			}

			if (--assignRolesTicks <= 0)
			{
				assignRolesTicks = Info.AssignRolesInterval;
				FindNewUnits(bot);
			}

			if (--minAttackForceDelayTicks <= 0)
			{
				// Only apply the full MinimumAttackForceDelay cooldown after an attack squad is actually launched;
				// if we are still assembling units, recheck promptly on the next role-assignment cycle.
				minAttackForceDelayTicks = CreateAttackForce(bot)
					? Info.MinimumAttackForceDelay
					: Math.Min(Math.Max(1, Info.AssignRolesInterval), Math.Max(1, Info.MinimumAttackForceDelay));
			}

			if (respondToAttackCooldown > 0 && respondToAttackCooldown-- == MaxRespondToAttackCooldown)
			{
				ProtectOwn(bot, protectFrom);
				protectFromPriority = 0;
			}
		}

		void FindNewUnits(IBot bot)
		{
			foreach (var a in World.ActorsHavingTrait<IPositionable>())
			{
				if (a.Owner != Player || a.IsDead || !a.IsInWorld
					|| Info.ExcludeFromSquadsTypes.Contains(a.Info.Name)
					|| activeUnits.Contains(a)
					|| !a.Info.HasTraitInfo<AttackBaseInfo>()
					|| !(a.AcceptsOrder("AttackMove") || a.AcceptsOrder("Move")))
					continue;

				if (Info.AirUnitsTypes.Contains(a.Info.Name))
				{
					var air = GetSquadOfType(SquadType.Air);
					air ??= RegisterNewSquad(bot, SquadType.Air);

					air.Units.Add(a);
				}
				else if (Info.NavalUnitsTypes.Contains(a.Info.Name))
				{
					var ships = GetSquadOfType(SquadType.Naval);
					ships ??= RegisterNewSquad(bot, SquadType.Naval);

					ships.Units.Add(a);
				}
				else
					unitsHangingAroundTheBase.Add(a);

				activeUnits.Add(a);
			}

			// Notifying here rather than inside the loop, should be fine and saves a bunch of notification calls
			foreach (var n in notifyIdleBaseUnits)
				n.UpdatedIdleBaseUnits(unitsHangingAroundTheBase);
		}

		bool CreateAttackForce(IBot bot)
		{
			// Create an attack force when we have enough available units around our base
			// (or immediately during a Last Stand so Fire Sale survivors join the final push).
			var randomizedSquadSize = IsLastStandActive ? 1 : Info.SquadSize + World.LocalRandom.Next(Info.SquadSizeRandomBonus);
			availableUnitsBuffer.Clear();
			for (var i = 0; i < unitsHangingAroundTheBase.Count; i++)
			{
				var a = unitsHangingAroundTheBase[i];
				if (!StateBase.IsExecutingDedicatedTask(a))
					availableUnitsBuffer.Add(a);
			}

			if (availableUnitsBuffer.Count >= randomizedSquadSize)
			{
				var attackForce = RegisterNewSquad(bot, SquadType.Assault);
				attackForce.Units.UnionWith(availableUnitsBuffer);

				unitsHangingAroundTheBase.RemoveAll(attackForce.Units.Contains);
				foreach (var n in notifyIdleBaseUnits)
					n.UpdatedIdleBaseUnits(unitsHangingAroundTheBase);

				return true;
			}

			return false;
		}

		void TryToRushAttack(IBot bot)
		{
			availableUnitsBuffer.Clear();
			for (var i = 0; i < unitsHangingAroundTheBase.Count; i++)
			{
				var a = unitsHangingAroundTheBase[i];
				if (!StateBase.IsExecutingDedicatedTask(a))
					availableUnitsBuffer.Add(a);
			}

			var groundTroopNum = availableUnitsBuffer.Count;
			for (var i = 0; i < Squads.Count; i++)
			{
				var s = Squads[i];
				if (s.IsValid && s.Type != SquadType.Air && s.Type != SquadType.Naval)
					groundTroopNum += s.Units.Count;
			}

			if (groundTroopNum < Info.SquadSize || availableUnitsBuffer.Count == 0)
				return;

			Actor randomStructureAttacker = null;
			var structureAttackerSeen = 0;
			Actor randomAnyAttacker = null;
			var anyAttackerSeen = 0;
			for (var i = 0; i < availableUnitsBuffer.Count; i++)
			{
				var u = availableUnitsBuffer[i];
				if (StateBase.CanAttackStructures(u) && World.LocalRandom.Next(++structureAttackerSeen) == 0)
					randomStructureAttacker = u;

				if (u.Info.HasTraitInfo<AttackBaseInfo>() && World.LocalRandom.Next(++anyAttackerSeen) == 0)
					randomAnyAttacker = u;
			}

			var randomAttackableUnit = randomStructureAttacker ?? randomAnyAttacker;
			if (randomAttackableUnit == null)
				return;

			PopulateEnemiesWithOffsets(constructionYardBuildings.Actors, randomAttackableUnit, rushBaseBuildersBuffer);

			if (rushBaseBuildersBuffer.Count == 0)
				return;

			var rushRadius = WDist.FromCells(Info.RushAttackScanRadius);
			for (var b = 0; b < rushBaseBuildersBuffer.Count; b++)
			{
				var enemyBaseBuilder = rushBaseBuildersBuffer[b];
				rushEnemyEntriesBuffer.Clear();
				rushEnemyActorsBuffer.Clear();

				// Don't rush enemy aircraft or naval vessels!
				foreach (var candidate in World.FindActorsInCircle(enemyBaseBuilder.Actor.CenterPosition, rushRadius))
				{
					if (!candidate.Info.HasTraitInfo<AttackBaseInfo>()
						|| Info.AirUnitsTypes.Contains(candidate.Info.Name)
						|| Info.NavalUnitsTypes.Contains(candidate.Info.Name))
						continue;

					if (TryValidateTarget(candidate, randomAttackableUnit, out var offset))
					{
						rushEnemyEntriesBuffer.Add((candidate, offset));
						rushEnemyActorsBuffer.Add(candidate);
					}
				}

				if (AttackOrFleeFuzzy.Rush.CanAttack(availableUnitsBuffer, rushEnemyActorsBuffer))
				{
					var target = rushEnemyEntriesBuffer.Count > 0
						? rushEnemyEntriesBuffer[World.LocalRandom.Next(rushEnemyEntriesBuffer.Count)]
						: enemyBaseBuilder;
					for (var sIdx = 0; sIdx < Squads.Count; sIdx++)
					{
						var s = Squads[sIdx];
						if (s.IsValid && (s.Type == SquadType.Assault || s.Type == SquadType.Rush))
							s.SetActorToTarget(target);
					}

					var rush = GetSquadOfType(SquadType.Rush);
					rush ??= RegisterNewSquad(bot, SquadType.Rush, target);

					rush.Units.UnionWith(availableUnitsBuffer);
					unitsHangingAroundTheBase.RemoveAll(rush.Units.Contains);
					for (var n = 0; n < notifyIdleBaseUnits.Length; n++)
						notifyIdleBaseUnits[n].UpdatedIdleBaseUnits(unitsHangingAroundTheBase);

					return;
				}
			}
		}

		void ProtectOwn(IBot bot, Actor attacker)
		{
			if (!IsPreferredEnemyUnit(attacker))
				return;

			var protectRadiusSq = Info.ProtectUnitScanRadius * Info.ProtectUnitScanRadius;
			for (var i = 0; i < Squads.Count; i++)
			{
				var s = Squads[i];
				if (!s.IsValid)
					continue;

				var inProtectRange = (s.CenterUnit().Location - attacker.Location).LengthSquared <= protectRadiusSq;
				if (!inProtectRange && s.Type != SquadType.Air)
					continue;

				foreach (var u in s.Units)
				{
					if (TryValidateTarget(attacker, u, out var offset))
					{
						s.SetActorToTarget((attacker, offset));
						break;
					}
				}
			}

			var protectSq = GetSquadOfType(SquadType.Protection);
			protectSq ??= RegisterNewSquad(bot, SquadType.Protection, (attacker, WVec.Zero));

			if (unitsHangingAroundTheBase.Count > 0)
			{
				unusedUnitsBuffer.Clear();
				for (var i = 0; i < unitsHangingAroundTheBase.Count; i++)
				{
					var a = unitsHangingAroundTheBase[i];
					if (StateBase.IsExecutingDedicatedTask(a))
					{
						unusedUnitsBuffer.Add(a);
						continue;
					}

					if (a.Info.HasTraitInfo<AircraftInfo>() && !Info.AirUnitsTypes.Contains(a.Info.Name))
					{
						protectSq.Units.Add(a);
						continue;
					}

					var mobile = a.TraitOrDefault<Mobile>();
					if (mobile == null)
					{
						unusedUnitsBuffer.Add(a);
						continue;
					}

					if (TryValidateTarget(attacker, a, out _))
						protectSq.Units.Add(a);
					else
						unusedUnitsBuffer.Add(a);
				}

				unitsHangingAroundTheBase.Clear();
				unitsHangingAroundTheBase.AddRange(unusedUnitsBuffer);
				for (var n = 0; n < notifyIdleBaseUnits.Length; n++)
					notifyIdleBaseUnits[n].UpdatedIdleBaseUnits(unitsHangingAroundTheBase);
			}

			if (protectSq.IsValid)
			{
				var anyValid = false;
				foreach (var u in protectSq.Units)
				{
					if (protectSq.IsTargetValid(u))
					{
						anyValid = true;
						break;
					}
				}

				if (!anyValid)
					protectSq.SetActorToTarget((attacker, WVec.Zero));
			}
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			initialBaseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		static int ComputeProtectPriority(Actor victim, Actor attacker)
		{
			var vMeta = AIUtils.GetActorMetadata(victim.Info);
			var aMeta = AIUtils.GetActorMetadata(attacker.Info);
			var score = 1;
			if (vMeta.IsCoreStructure)
				score += 4;
			else if (vMeta.IsEconOrProd || victim.Info.Name is "garobo" or "gaorep" or "naindp")
				score += 2;

			if (aMeta.IsAircraft || aMeta.IsCapturer || aMeta.IsDemolisher)
				score += 3;
			else if (aMeta.Cost >= 1200)
				score += 2;

			return score;
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (!Info.ProtectionTypes.Contains(self.Info.Name))
				return;

			var attacker = AIUtils.ResolveSpatialAttacker(e.Attacker);
			if (!IsPreferredEnemyUnit(attacker))
				return;

			var priority = ComputeProtectPriority(self, attacker);
			if (respondToAttackCooldown > 0 && priority <= protectFromPriority)
				return;

			respondToAttackCooldown = MaxRespondToAttackCooldown;
			protectFromPriority = priority;
			for (var i = 0; i < notifyPositionsUpdated.Length; i++)
				notifyPositionsUpdated[i].UpdatedDefenseCenter(attacker.Location);

			protectFrom = attacker;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("Squads", "", Squads.ConvertAll(s => new MiniYamlNode("Squad", s.Serialize()))),
				new("InitialBaseCenter", FieldSaver.FormatValue(initialBaseCenter)),
				new("UnitsHangingAroundTheBase", FieldSaver.FormatValue(unitsHangingAroundTheBase
					.Where(a => !unitCannotBeOrdered(a))
					.Select(a => a.ActorID)
					.ToArray())),
				new("ActiveUnits", FieldSaver.FormatValue(activeUnits
					.Where(a => !unitCannotBeOrdered(a))
					.Select(a => a.ActorID)
					.ToArray())),
				new("RushTicks", FieldSaver.FormatValue(rushTicks)),
				new("AssignRolesTicks", FieldSaver.FormatValue(assignRolesTicks)),
				new("AttackForceTicks", FieldSaver.FormatValue(attackForceTicks)),
				new("MinAttackForceDelayTicks", FieldSaver.FormatValue(minAttackForceDelayTicks)),
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var nodes = data.ToDictionary();

			if (nodes.TryGetValue("InitialBaseCenter", out var initialBaseCenterNode))
				initialBaseCenter = FieldLoader.GetValue<CPos>("InitialBaseCenter", initialBaseCenterNode.Value);

			if (nodes.TryGetValue("UnitsHangingAroundTheBase", out var unitsHangingAroundTheBaseNode))
			{
				unitsHangingAroundTheBase.Clear();
				unitsHangingAroundTheBase.AddRange(FieldLoader.GetValue<uint[]>("UnitsHangingAroundTheBase", unitsHangingAroundTheBaseNode.Value)
					.Select(self.World.GetActorById).Where(a => a != null));
			}

			if (nodes.TryGetValue("ActiveUnits", out var activeUnitsNode))
			{
				activeUnits.Clear();
				activeUnits.UnionWith(FieldLoader.GetValue<uint[]>("ActiveUnits", activeUnitsNode.Value)
					.Select(self.World.GetActorById).Where(a => a != null));
			}

			if (nodes.TryGetValue("RushTicks", out var rushTicksNode))
				rushTicks = FieldLoader.GetValue<int>("RushTicks", rushTicksNode.Value);

			if (nodes.TryGetValue("AssignRolesTicks", out var assignRolesTicksNode))
				assignRolesTicks = FieldLoader.GetValue<int>("AssignRolesTicks", assignRolesTicksNode.Value);

			if (nodes.TryGetValue("AttackForceTicks", out var attackForceTicksNode))
				attackForceTicks = FieldLoader.GetValue<int>("AttackForceTicks", attackForceTicksNode.Value);

			if (nodes.TryGetValue("MinAttackForceDelayTicks", out var minAttackForceDelayTicksNode))
				minAttackForceDelayTicks = FieldLoader.GetValue<int>("MinAttackForceDelayTicks", minAttackForceDelayTicksNode.Value);

			if (nodes.TryGetValue("Squads", out var squadsNode))
			{
				Squads.Clear();
				foreach (var n in squadsNode.Nodes)
					Squads.Add(Squad.Deserialize(bot, this, n.Value));
			}
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			constructionYardBuildings.Dispose();
		}
	}
}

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
using System.Collections.Generic;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor can spawn actors.")]
	public class CarrierParentInfo : BaseSpawnerParentInfo
	{
		[Desc("Spawn rearm delay, in ticks")]
		public readonly int RearmTicks = 150;

		[GrantedConditionReference]
		[Desc("The condition to grant to self right after launching a spawned unit.")]
		public readonly string LaunchingCondition = null;

		[Desc("After this many ticks, we remove the condition.")]
		public readonly int LaunchingTicks = 15;

		[Desc("Instantly repair children when they return?")]
		public readonly bool InstantRepair = true;

		[Desc("Propagate parent veterancy levels to spawned children (true for Carrier Hornets, false for Destroyer Ospreys).")]
		public readonly bool PropagateRankToChildren = true;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while spawned units are loaded.",
			"Condition can stack with multiple spawns.")]
		public readonly string LoadedCondition = null;

		public override object Create(ActorInitializer init) { return new CarrierParent(init, this); }
	}

	public class CarrierParent : BaseSpawnerParent, ITick, INotifyAttack, INotifyBecomingIdle, ISync
	{
		sealed class CarrierChildEntry : BaseSpawnerChildEntry
		{
			public int RearmTicks = 0;
			public bool IsLaunched = false;
			public new CarrierChild SpawnerChild;
			public GainsExperience Experience;
		}

		readonly CarrierParentInfo info;
		readonly Stack<int> loadedTokens = new();

		CarrierChildEntry[] childEntries;
		GainsExperience parentExperience;

		[VerifySync]
		int respawnTicks = 0;

		int launchCondition = Actor.InvalidConditionToken;

		[VerifySync]
		int launchConditionTicks;

		public CarrierParent(ActorInitializer init, CarrierParentInfo info)
			: base(init, info)
		{
			this.info = info;
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			parentExperience = self.TraitOrDefault<GainsExperience>();

			var burst = Info.InitialActorCount == -1 ? Info.Actors.Length : Info.InitialActorCount;
			for (var i = 0; i < burst; i++)
				Replenish(self, ChildEntries);

			if (!Info.NoRegeneration && HasMissingEntry(childEntries))
				respawnTicks = ComputeRespawnTicks();
		}

		int ApplyReloadModifiers(int baseTicks, int minTicks)
		{
			if (reloadModifiers == null || reloadModifiers.Length == 0)
				return Math.Max(minTicks, baseTicks);

			var mods = new int[reloadModifiers.Length];
			for (var i = 0; i < reloadModifiers.Length; i++)
				mods[i] = reloadModifiers[i].GetReloadModifier();

			return Math.Max(minTicks, Util.ApplyPercentageModifiers(baseTicks, mods));
		}

		int ComputeRespawnTicks()
		{
			return ApplyReloadModifiers(Info.RespawnTicks, 1);
		}

		public override BaseSpawnerChildEntry[] CreateChildEntries(BaseSpawnerParentInfo info)
		{
			childEntries = new CarrierChildEntry[info.Actors.Length];

			for (var i = 0; i < childEntries.Length; i++)
				childEntries[i] = new CarrierChildEntry();

			return childEntries;
		}

		public override void InitializeChildEntry(Actor child, BaseSpawnerChildEntry entry)
		{
			var carrierChildEntry = entry as CarrierChildEntry;
			base.InitializeChildEntry(child, carrierChildEntry);

			carrierChildEntry.RearmTicks = 0;
			carrierChildEntry.IsLaunched = false;
			carrierChildEntry.SpawnerChild = child.Trait<CarrierChild>();
			carrierChildEntry.Experience = child.TraitOrDefault<GainsExperience>();
			SyncChildRank(carrierChildEntry);
		}

		int lastSyncedParentLevel = -1;

		void SyncChildRank(CarrierChildEntry entry)
		{
			if (!info.PropagateRankToChildren || parentExperience == null || !entry.IsValid)
				return;

			var childExp = entry.Experience;
			if (childExp == null)
				return;

			// Propagate parent carrier veterancy rank to its spawned aircraft (e.g. Elite Hornets)
			if (childExp.Level < parentExperience.Level)
				childExp.GiveLevels(parentExperience.Level - childExp.Level, silent: true);
		}

		public int GetChildrenInsideCount()
		{
			var count = 0;
			for (var i = 0; i < childEntries.Length; i++)
			{
				var entry = childEntries[i];
				if (entry.IsValid && !entry.IsLaunched)
					count++;
			}

			return count;
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled)
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			// Issue retarget order for already launched ones
			foreach (var child in childEntries)
				if (child.IsLaunched && child.IsValid)
					child.SpawnerChild.Attack(child.Actor, target);

			var carrierChildEntry = GetLaunchable();
			if (carrierChildEntry == null)
				return;

			carrierChildEntry.IsLaunched = true;

			if (info.LaunchingCondition != null)
			{
				if (launchCondition == Actor.InvalidConditionToken)
					launchCondition = self.GrantCondition(info.LaunchingCondition);

				launchConditionTicks = info.LaunchingTicks;
			}

			SpawnIntoWorld(self, carrierChildEntry.Actor, self.CenterPosition);

			if (loadedTokens.Count != 0)
				self.RevokeCondition(loadedTokens.Pop());

			var localTarget = target;
			self.World.AddFrameEndTask(w =>
			{
				if (self.IsDead || self.Disposed || !carrierChildEntry.IsLaunched || !carrierChildEntry.IsValid || !carrierChildEntry.Actor.IsInWorld)
					return;

				// The actor might had been trying to do something before entering the carrier.
				// Cancel whatever it was trying to do.
				carrierChildEntry.SpawnerChild.Stop(carrierChildEntry.Actor);

				carrierChildEntry.SpawnerChild.Attack(carrierChildEntry.Actor, localTarget);
			});
		}

		void INotifyBecomingIdle.OnBecomingIdle(Actor self)
		{
			Recall();
		}

		void Recall()
		{
			foreach (var carrierChildEntry in childEntries)
				if (carrierChildEntry.IsLaunched && carrierChildEntry.IsValid)
					carrierChildEntry.SpawnerChild.EnterSpawner(carrierChildEntry.Actor);
		}

		public override void OnChildKilled(Actor self, Actor child)
		{
			for (var i = 0; i < childEntries.Length; i++)
			{
				var entry = childEntries[i];
				if (entry.Actor == child)
				{
					if (!entry.IsLaunched && loadedTokens.Count != 0)
						self.RevokeCondition(loadedTokens.Pop());

					entry.IsLaunched = false;
					break;
				}
			}

			if (Info.NoRegeneration)
				return;

			// Set clock so that regeneration happens.
			if (respawnTicks <= 0)
				respawnTicks = ComputeRespawnTicks();
		}

		CarrierChildEntry GetLaunchable()
		{
			foreach (var carrierChildEntry in childEntries)
				if (carrierChildEntry.RearmTicks <= 0 && !carrierChildEntry.IsLaunched && carrierChildEntry.IsValid)
					return carrierChildEntry;

			return null;
		}

		public void PickupChild(Actor self, Actor child)
		{
			if (self.IsDead || self.Disposed || child == null || child.IsDead || child.Disposed)
				return;

			CarrierChildEntry childEntry = null;
			foreach (var carrierChildEntry in childEntries)
			{
				if (carrierChildEntry.Actor == child)
				{
					childEntry = carrierChildEntry;
					break;
				}
			}

			if (childEntry == null)
				return;

			if (!childEntry.IsLaunched)
				return;

			if (info.InstantRepair)
			{
				var health = child.TraitOrDefault<Health>();
				if (health != null && health.MaxHP > 0)
					child.InflictDamage(child, new Damage(-health.MaxHP));
			}

			childEntry.IsLaunched = false;

			childEntry.RearmTicks = ApplyReloadModifiers(info.RearmTicks, 0);

			if (!string.IsNullOrEmpty(info.LoadedCondition))
				loadedTokens.Push(self.GrantCondition(info.LoadedCondition));
		}

		public override void Replenish(Actor self, BaseSpawnerChildEntry entry)
		{
			base.Replenish(self, entry);

			if (!string.IsNullOrEmpty(info.LoadedCondition))
				loadedTokens.Push(self.GrantCondition(info.LoadedCondition));
		}

		void ITick.Tick(Actor self)
		{
			if (launchCondition != Actor.InvalidConditionToken && --launchConditionTicks < 0)
				launchCondition = self.RevokeCondition(launchCondition);

			if (IsTraitDisabled)
				return;

			if (respawnTicks > 0)
			{
				respawnTicks--;

				if (respawnTicks <= 0)
				{
					Replenish(self, childEntries);

					// If there's something left to spawn, restart the timer.
					if (HasMissingEntry(childEntries))
						respawnTicks = ComputeRespawnTicks();
				}
			}

			var parentLevel = parentExperience?.Level ?? -1;
			var syncRank = parentLevel != lastSyncedParentLevel;
			for (var i = 0; i < childEntries.Length; i++)
			{
				var carrierChildEntry = childEntries[i];
				if (carrierChildEntry.RearmTicks > 0)
					carrierChildEntry.RearmTicks--;

				if (syncRank)
					SyncChildRank(carrierChildEntry);
			}

			lastSyncedParentLevel = parentLevel;
		}
	}
}

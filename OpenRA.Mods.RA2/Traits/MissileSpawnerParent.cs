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
using System.Collections.Generic;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Spawns interceptable ballistic missiles (V3, Dreadnought, Boomer) with post-impact slot regeneration and elite upgrade.")]
	public class MissileSpawnerParentInfo : ConditionalTraitInfo, IRulesetLoaded
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("Actor type of the interceptable ballistic missile to spawn.")]
		public readonly string MissileActor = null;

		[WeaponReference]
		[FieldLoader.Require]
		[Desc("Weapon detonated by the spawned missile upon reaching its target.")]
		public readonly string ImpactWeapon = null;

		[WeaponReference]
		[Desc("Upgraded weapon detonated when this launcher is Elite rank.")]
		public readonly string EliteImpactWeapon = null;

		[Desc("Maximum number of missile slots held by this launcher.")]
		public readonly int MaxMissiles = 1;

		[Desc("Ticks required to regenerate one missile slot after its spawned missile detonates or is destroyed.")]
		public readonly int RegenTicks = 400;

		[Desc("Whether IReloadModifier traits (such as veterancy ROF) scale RegenTicks. Retail RA2/YR SpawnRegenRate is fixed and unaffected by VeteranROF.")]
		public readonly bool ApplyReloadModifiersToRegen = false;

		[Desc("Armament names that trigger missile launches.")]
		public readonly HashSet<string> ArmamentNames = ["primary"];

		[Desc("Local spawn offsets rotated by launcher facing.")]
		public readonly WVec[] LaunchOffsets = [new WVec(0, 0, 512)];

		[Desc("Sound played when a missile ignites and lifts off.")]
		public readonly string LaunchSound = null;

		[GrantedConditionReference]
		[Desc("Condition granted while at least one missile slot is ready to launch.")]
		public readonly string LoadedCondition = "loaded";

		[GrantedConditionReference]
		[Desc("Optional condition granted while any spawned missile is preparing/tilting on the launcher before liftoff.")]
		public readonly string PreparingCondition = null;

		public WeaponInfo ImpactWeaponInfo { get; private set; }
		public WeaponInfo EliteImpactWeaponInfo { get; private set; }

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			var key = ImpactWeapon.ToLowerInvariant();
			if (!rules.Weapons.TryGetValue(key, out var weapon))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{key}'");

			ImpactWeaponInfo = weapon;

			if (!string.IsNullOrEmpty(EliteImpactWeapon))
			{
				var eliteKey = EliteImpactWeapon.ToLowerInvariant();
				if (!rules.Weapons.TryGetValue(eliteKey, out var eliteWeapon))
					throw new YamlException($"Weapons Ruleset does not contain an entry '{eliteKey}'");

				EliteImpactWeaponInfo = eliteWeapon;
			}
		}

		public override object Create(ActorInitializer init) { return new MissileSpawnerParent(init.Self, this); }
	}

	public class MissileSpawnerParent : ConditionalTrait<MissileSpawnerParentInfo>,
		INotifyAttack, INotifyKilled, INotifyActorDisposing, ITick, ISync, ISelectionBar
	{
		enum SlotState
		{
			Ready = 0,
			PendingLaunch = 1,
			Active = 2,
			Regenerating = 3
		}

		sealed class MissileSlot
		{
			public SlotState State = SlotState.Ready;
			public Actor Missile;
			public SpawnedBallisticMissile Ballistic;
			public int RegenCountdown;
			public int RegenDuration;
		}

		readonly MissileSlot[] slots;

		IFacing facing;
		BodyOrientation bodyOrientation;
		GainsExperience experience;
		IReloadModifier[] reloadModifiers;
		IFirepowerModifier[] firepowerModifiers;
		int loadedToken = Actor.InvalidConditionToken;
		int preparingToken = Actor.InvalidConditionToken;

		[VerifySync]
		int nextOffsetIndex;

		[VerifySync]
		public int LoadedMissiles { get; private set; }

		[VerifySync]
		public int ActiveMissiles { get; private set; }

		[VerifySync]
		public int SlotSyncHash { get; private set; }

		public int MaxMissiles => Info.MaxMissiles;

		public bool HasPreparingMissiles
		{
			get
			{
				for (var i = 0; i < slots.Length; i++)
				{
					var slot = slots[i];
					if (slot.State == SlotState.PendingLaunch)
						return true;

					if (slot.State == SlotState.Active && slot.Missile != null && !slot.Missile.IsDead && !slot.Missile.Disposed
						&& slot.Ballistic != null && slot.Ballistic.IsPreparingLaunch)
						return true;
				}

				return false;
			}
		}

		public MissileSpawnerParent(Actor self, MissileSpawnerParentInfo info)
			: base(info)
		{
			var count = Math.Max(1, info.MaxMissiles);
			slots = new MissileSlot[count];
			for (var i = 0; i < count; i++)
				slots[i] = new MissileSlot();

			LoadedMissiles = count;
		}

		protected override void Created(Actor self)
		{
			facing = self.TraitOrDefault<IFacing>();
			bodyOrientation = self.TraitOrDefault<BodyOrientation>();
			experience = self.TraitOrDefault<GainsExperience>();
			reloadModifiers = self.TraitsImplementing<IReloadModifier>().ToArray();
			firepowerModifiers = self.TraitsImplementing<IFirepowerModifier>().ToArray();

			base.Created(self);

			if (!IsTraitDisabled && LoadedMissiles > 0 && loadedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.LoadedCondition))
				loadedToken = self.GrantCondition(Info.LoadedCondition);
		}

		protected override void TraitEnabled(Actor self)
		{
			if (LoadedMissiles > 0 && loadedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.LoadedCondition))
				loadedToken = self.GrantCondition(Info.LoadedCondition);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (loadedToken != Actor.InvalidConditionToken)
				loadedToken = self.RevokeCondition(loadedToken);

			if (preparingToken != Actor.InvalidConditionToken)
				preparingToken = self.RevokeCondition(preparingToken);
		}

		void UpdatePreparingCondition(Actor self)
		{
			if (string.IsNullOrEmpty(Info.PreparingCondition))
				return;

			var preparing = !IsTraitDisabled && !self.IsDead && !self.Disposed && HasPreparingMissiles;
			if (preparing && preparingToken == Actor.InvalidConditionToken)
				preparingToken = self.GrantCondition(Info.PreparingCondition);
			else if (!preparing && preparingToken != Actor.InvalidConditionToken)
				preparingToken = self.RevokeCondition(preparingToken);
		}

		int ComputeRegenDuration()
		{
			if (!Info.ApplyReloadModifiersToRegen || reloadModifiers == null || reloadModifiers.Length == 0)
				return Math.Max(1, Info.RegenTicks);

			var mods = new int[reloadModifiers.Length];
			for (var i = 0; i < reloadModifiers.Length; i++)
				mods[i] = reloadModifiers[i].GetReloadModifier();

			return Math.Max(1, Util.ApplyPercentageModifiers(Info.RegenTicks, mods));
		}

		int[] SnapshotFirepowerModifiers()
		{
			if (firepowerModifiers == null || firepowerModifiers.Length == 0)
				return [];

			var mods = new int[firepowerModifiers.Length];
			for (var i = 0; i < firepowerModifiers.Length; i++)
				mods[i] = firepowerModifiers[i].GetFirepowerModifier();

			return mods;
		}

		void UpdateSyncHash()
		{
			var hash = 0;
			for (var i = 0; i < slots.Length; i++)
				hash = (hash * 31) ^ ((int)slots[i].State << 16) ^ slots[i].RegenCountdown;

			SlotSyncHash = hash;
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || LoadedMissiles <= 0 || !Info.ArmamentNames.Contains(a.Info.Name) || !target.IsValidFor(self))
				return;

			MissileSlot readySlot = null;
			for (var i = 0; i < slots.Length; i++)
			{
				if (slots[i].State == SlotState.Ready)
				{
					readySlot = slots[i];
					break;
				}
			}

			if (readySlot == null)
				return;

			readySlot.State = SlotState.PendingLaunch;
			LoadedMissiles--;
			ActiveMissiles++;
			if (LoadedMissiles == 0 && loadedToken != Actor.InvalidConditionToken)
				loadedToken = self.RevokeCondition(loadedToken);

			var launcherFacing = facing?.Facing ?? WAngle.Zero;
			var localOffset = WVec.Zero;
			if (Info.LaunchOffsets.Length > 0)
			{
				localOffset = Info.LaunchOffsets[nextOffsetIndex];
				nextOffsetIndex = (nextOffsetIndex + 1) % Info.LaunchOffsets.Length;
			}

			var worldLocal = bodyOrientation != null
				? bodyOrientation.LocalToWorld(localOffset)
				: new WVec(localOffset.Y, -localOffset.X, localOffset.Z);
			var spawnPos = self.CenterPosition + worldLocal.Rotate(WRot.FromYaw(launcherFacing));
			var targetPos = target.CenterPosition;
			var launchOwner = self.Owner;
			var launchModifiers = SnapshotFirepowerModifiers();
			var isElite = experience != null && experience.MaxLevel > 0 && experience.Level >= experience.MaxLevel;
			var impactWeapon = isElite && Info.EliteImpactWeaponInfo != null
				? Info.EliteImpactWeaponInfo
				: Info.ImpactWeaponInfo;

			var missileActorName = Info.MissileActor.ToLowerInvariant();
			var launchSound = Info.LaunchSound;
			UpdatePreparingCondition(self);
			UpdateSyncHash();

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || self.IsDead || self.Disposed)
				{
					if (readySlot.State == SlotState.PendingLaunch)
					{
						ActiveMissiles = Math.Max(0, ActiveMissiles - 1);
						readySlot.State = SlotState.Regenerating;
						readySlot.RegenDuration = ComputeRegenDuration();
						readySlot.RegenCountdown = readySlot.RegenDuration;
						UpdateSyncHash();
					}

					return;
				}

				var td = new TypeDictionary
				{
					new OwnerInit(launchOwner),
					new CenterPositionInit(spawnPos),
					new FacingInit(launcherFacing)
				};

				var missile = w.CreateActor(missileActorName, td);
				var ballistic = missile.TraitOrDefault<SpawnedBallisticMissile>();
				readySlot.Missile = missile;
				readySlot.Ballistic = ballistic;
				readySlot.State = SlotState.Active;
				ballistic?.Launch(missile, self, localOffset, spawnPos, targetPos, impactWeapon, launchModifiers, launchSound);
				UpdateSyncHash();
			});
		}

		void ITick.Tick(Actor self)
		{
			var changed = false;
			for (var i = 0; i < slots.Length; i++)
			{
				var slot = slots[i];
				if (slot.State == SlotState.Active)
				{
					// Retail RA2 SpawnManagerClass::UnlinkPointer starts RegenRate only after the spawned missile dies or detonates.
					if (slot.Missile == null || slot.Missile.IsDead || slot.Missile.Disposed)
					{
						ActiveMissiles = Math.Max(0, ActiveMissiles - 1);
						slot.Missile = null;
						slot.Ballistic = null;
						slot.State = SlotState.Regenerating;
						slot.RegenDuration = ComputeRegenDuration();
						slot.RegenCountdown = slot.RegenDuration;
						changed = true;
					}
				}
				else if (slot.State == SlotState.Regenerating && !IsTraitDisabled)
				{
					if (--slot.RegenCountdown <= 0)
					{
						slot.State = SlotState.Ready;
						slot.RegenCountdown = 0;
						slot.RegenDuration = 0;
						LoadedMissiles++;
						if (loadedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.LoadedCondition))
							loadedToken = self.GrantCondition(Info.LoadedCondition);
					}

					changed = true;
				}
			}

			if (changed)
				UpdateSyncHash();

			UpdatePreparingCondition(self);
		}

		void AbortUnlaunchedMissiles()
		{
			// Retail SpawnManagerClass::KillNodes removes missiles still preparing on deck,
			// while already-airborne missiles continue on their kamikaze trajectory.
			for (var i = 0; i < slots.Length; i++)
			{
				var slot = slots[i];
				if (slot.State == SlotState.Active && slot.Missile != null && !slot.Missile.IsDead && !slot.Missile.Disposed
					&& slot.Ballistic != null && slot.Ballistic.IsPreparingLaunch)
				{
					slot.Ballistic.AbortOnParentDeath(slot.Missile);
				}
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			AbortUnlaunchedMissiles();
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			AbortUnlaunchedMissiles();
		}

		float ISelectionBar.GetValue()
		{
			var bestProgress = 0f;
			for (var i = 0; i < slots.Length; i++)
			{
				var slot = slots[i];
				if (slot.State == SlotState.Regenerating && slot.RegenDuration > 0)
				{
					var progress = (float)(slot.RegenDuration - slot.RegenCountdown) / slot.RegenDuration;
					if (progress > bestProgress)
						bestProgress = progress;
				}
			}

			return bestProgress;
		}

		Color ISelectionBar.GetColor() { return Color.FromArgb(255, 255, 192, 64); }
		bool ISelectionBar.DisplayWhenEmpty => false;
	}
}

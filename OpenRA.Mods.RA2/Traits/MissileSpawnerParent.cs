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
	[Desc("Spawns interceptable ballistic missile actors (V3 Rocket, Dreadnought Missile) when attacking, with regeneration and elite warhead upgrade.")]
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

		[Desc("Maximum number of ready missiles held by this launcher.")]
		public readonly int MaxMissiles = 1;

		[Desc("Ticks required to regenerate one expended missile.")]
		public readonly int RegenTicks = 400;

		[Desc("Armament names that trigger missile launches.")]
		public readonly HashSet<string> ArmamentNames = ["primary"];

		[Desc("Local spawn offsets rotated by launcher facing.")]
		public readonly WVec[] LaunchOffsets = [new WVec(0, 0, 512)];

		[Desc("Sound played when launching a missile.")]
		public readonly string LaunchSound = null;

		[GrantedConditionReference]
		[Desc("Condition granted while at least one missile is ready to launch.")]
		public readonly string LoadedCondition = "loaded";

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
		INotifyAttack, ITick, ISync, ISelectionBar
	{
		IFacing facing;
		GainsExperience experience;
		IReloadModifier[] reloadModifiers;
		IFirepowerModifier[] firepowerModifiers;
		int loadedToken = Actor.InvalidConditionToken;

		[VerifySync]
		int nextOffsetIndex;

		[VerifySync]
		public int LoadedMissiles { get; private set; }

		[VerifySync]
		int regenCountdown;

		[VerifySync]
		int currentRegenDuration;

		public int MaxMissiles => Info.MaxMissiles;

		public MissileSpawnerParent(Actor self, MissileSpawnerParentInfo info)
			: base(info)
		{
			LoadedMissiles = info.MaxMissiles;
		}

		protected override void Created(Actor self)
		{
			facing = self.TraitOrDefault<IFacing>();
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
		}

		int ComputeRegenDuration()
		{
			if (reloadModifiers == null || reloadModifiers.Length == 0)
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

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || LoadedMissiles <= 0 || !Info.ArmamentNames.Contains(a.Info.Name) || !target.IsValidFor(self))
				return;

			LoadedMissiles--;
			if (LoadedMissiles == 0 && loadedToken != Actor.InvalidConditionToken)
				loadedToken = self.RevokeCondition(loadedToken);

			if (regenCountdown <= 0)
			{
				currentRegenDuration = ComputeRegenDuration();
				regenCountdown = currentRegenDuration;
			}

			var launcherFacing = facing?.Facing ?? WAngle.Zero;
			var offset = WVec.Zero;
			if (Info.LaunchOffsets.Length > 0)
			{
				offset = Info.LaunchOffsets[nextOffsetIndex].Rotate(WRot.FromYaw(launcherFacing));
				nextOffsetIndex = (nextOffsetIndex + 1) % Info.LaunchOffsets.Length;
			}

			var spawnPos = self.CenterPosition + offset;
			var targetPos = target.CenterPosition;
			var launchOwner = self.Owner;
			var launchModifiers = SnapshotFirepowerModifiers();
			var isElite = experience != null && experience.Level >= 2;
			var impactWeapon = isElite && Info.EliteImpactWeaponInfo != null
				? Info.EliteImpactWeaponInfo
				: Info.ImpactWeaponInfo;

			if (!string.IsNullOrEmpty(Info.LaunchSound))
				Game.Sound.Play(SoundType.World, Info.LaunchSound, self.CenterPosition);

			var missileActorName = Info.MissileActor.ToLowerInvariant();
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || self.IsDead || self.Disposed)
					return;

				var td = new TypeDictionary
				{
					new OwnerInit(launchOwner),
					new CenterPositionInit(spawnPos),
					new FacingInit(launcherFacing)
				};

				var missile = w.CreateActor(missileActorName, td);
				var ballistic = missile.TraitOrDefault<SpawnedBallisticMissile>();
				ballistic?.Launch(missile, self, spawnPos, targetPos, impactWeapon, launchModifiers);
			});
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || LoadedMissiles >= Info.MaxMissiles)
				return;

			if (--regenCountdown <= 0)
			{
				LoadedMissiles++;
				if (loadedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.LoadedCondition))
					loadedToken = self.GrantCondition(Info.LoadedCondition);

				if (LoadedMissiles < Info.MaxMissiles)
				{
					currentRegenDuration = ComputeRegenDuration();
					regenCountdown = currentRegenDuration;
				}
				else
				{
					currentRegenDuration = 0;
				}
			}
		}

		float ISelectionBar.GetValue()
		{
			if (LoadedMissiles >= Info.MaxMissiles || currentRegenDuration <= 0)
				return 0f;

			return (float)(currentRegenDuration - regenCountdown) / currentRegenDuration;
		}

		Color ISelectionBar.GetColor() { return Color.FromArgb(255, 255, 192, 64); }
		bool ISelectionBar.DisplayWhenEmpty => false;
	}
}

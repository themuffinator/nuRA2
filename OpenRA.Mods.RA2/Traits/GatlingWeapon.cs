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
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri Gatling ramp-up controller: tracks continuous firing heat and grants stage conditions matching retail Stage1/Stage2/Stage3.")]
	public sealed class GatlingWeaponInfo : ConditionalTraitInfo
	{
		[Desc("Heat threshold for Stage 1 -> Stage 2 ramp-up (retail Stage1 = 200).")]
		public readonly int Stage1Threshold = 200;

		[Desc("Heat threshold for Stage 2 -> Stage 3 maximum fire rate (retail Stage2 = 400).")]
		public readonly int Stage2Threshold = 400;

		[Desc("Maximum heat cap (retail Stage3 = 600).")]
		public readonly int MaxHeat = 600;

		[Desc("Elite rank Stage 1 -> Stage 2 threshold (retail EliteStage1 = 100).")]
		public readonly int EliteStage1Threshold = 100;

		[Desc("Elite rank Stage 2 -> Stage 3 threshold (retail EliteStage2 = 200).")]
		public readonly int EliteStage2Threshold = 200;

		[Desc("Elite rank maximum heat cap (retail EliteStage3 = 300).")]
		public readonly int EliteMaxHeat = 300;

		[Desc("Heat added each time a shot is fired (scaled so sustained fire crosses stages naturally).")]
		public readonly int HeatPerShot = 20;

		[Desc("Heat added per tick while actively firing.")]
		public readonly int RateUp = 1;

		[Desc("Heat removed per tick while idle after firing stops (retail RateDown = 50).")]
		public readonly int RateDown = 50;

		[Desc("Ticks after the last shot before spin-down begins.")]
		public readonly int SpinDownDelay = 25;

		[GrantedConditionReference]
		public readonly string Stage2Condition = "gatling-stage-2";

		[GrantedConditionReference]
		public readonly string Stage3Condition = "gatling-stage-3";

		public override object Create(ActorInitializer init) { return new GatlingWeapon(this); }
	}

	public sealed class GatlingWeapon : ConditionalTrait<GatlingWeaponInfo>, ITick, INotifyAttack, ISync
	{
		[VerifySync]
		public int Heat { get; private set; }

		[VerifySync]
		public int CurrentStage { get; private set; } = 1;

		[VerifySync]
		int ticksSinceLastShot;

		int stage2Token = Actor.InvalidConditionToken;
		int stage3Token = Actor.InvalidConditionToken;
		GainsExperience experience;
		TemporalErasable temporal;
		Armament[] armaments;
		IReloadModifier[] reloadModifiers;

		public GatlingWeapon(GatlingWeaponInfo info)
			: base(info)
		{
			ticksSinceLastShot = info.SpinDownDelay;
		}

		protected override void Created(Actor self)
		{
			experience = self.TraitOrDefault<GainsExperience>();
			temporal = self.TraitOrDefault<TemporalErasable>();
			armaments = self.TraitsImplementing<Armament>().ToArray();
			reloadModifiers = self.TraitsImplementing<IReloadModifier>().ToArray();
			base.Created(self);
		}

		bool IsElite => experience != null && experience.MaxLevel > 0 && experience.Level >= experience.MaxLevel;

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled)
				return;

			var previousStage = CurrentStage;
			var maxHeat = IsElite ? Info.EliteMaxHeat : Info.MaxHeat;
			ticksSinceLastShot = 0;
			Heat = Math.Min(maxHeat, Heat + Info.HeatPerShot);
			UpdateStage(self);

			if (CurrentStage != previousStage && a != null)
				CarryOverFireDelay(a);
		}

		void CarryOverFireDelay(Armament firedArmament)
		{
			var nextDelay = 0;
			if (firedArmament.Burst > 1 && firedArmament.Weapon.BurstDelays.Length > 0)
			{
				var burstDelays = firedArmament.Weapon.BurstDelays;
				nextDelay = burstDelays.Length == 1
					? burstDelays[0]
					: burstDelays[Math.Clamp(firedArmament.Weapon.Burst - firedArmament.Burst, 0, burstDelays.Length - 1)];
			}

			foreach (var arm in armaments)
			{
				if (arm == firedArmament || arm.IsTraitDisabled || arm.Info.Name != firedArmament.Info.Name)
					continue;

				var delay = nextDelay;
				if (delay <= 0)
				{
					var reload = (decimal)arm.Weapon.ReloadDelay;
					for (var i = 0; i < reloadModifiers.Length; i++)
						reload = reload * reloadModifiers[i].GetReloadModifier() / 100M;

					delay = Math.Max(1, (int)reload);
				}

				arm.SetMinimumFireDelay(delay);
			}
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead)
			{
				Heat = 0;
				ticksSinceLastShot = Info.SpinDownDelay;
				UpdateStage(self);
				return;
			}

			if (temporal != null && temporal.IsFrozen)
				return;

			var maxHeat = IsElite ? Info.EliteMaxHeat : Info.MaxHeat;
			if (ticksSinceLastShot < Info.SpinDownDelay)
			{
				ticksSinceLastShot++;
				Heat = Math.Min(maxHeat, Heat + Info.RateUp);
			}
			else if (Heat > 0)
			{
				Heat = Math.Max(0, Heat - Info.RateDown);
			}

			UpdateStage(self);
		}

		void UpdateStage(Actor self)
		{
			var s1 = IsElite ? Info.EliteStage1Threshold : Info.Stage1Threshold;
			var s2 = IsElite ? Info.EliteStage2Threshold : Info.Stage2Threshold;
			var nextStage = Heat >= s2 ? 3 : Heat >= s1 ? 2 : 1;
			if (nextStage == CurrentStage)
				return;

			CurrentStage = nextStage;

			if (!string.IsNullOrEmpty(Info.Stage2Condition))
			{
				var wantStage2 = CurrentStage == 2;
				if (wantStage2 && stage2Token == Actor.InvalidConditionToken)
					stage2Token = self.GrantCondition(Info.Stage2Condition);
				else if (!wantStage2 && stage2Token != Actor.InvalidConditionToken)
					stage2Token = self.RevokeCondition(stage2Token);
			}

			if (!string.IsNullOrEmpty(Info.Stage3Condition))
			{
				var wantStage3 = CurrentStage == 3;
				if (wantStage3 && stage3Token == Actor.InvalidConditionToken)
					stage3Token = self.GrantCondition(Info.Stage3Condition);
				else if (!wantStage3 && stage3Token != Actor.InvalidConditionToken)
					stage3Token = self.RevokeCondition(stage3Token);
			}
		}

		protected override void TraitDisabled(Actor self)
		{
			Heat = 0;
			ticksSinceLastShot = Info.SpinDownDelay;
			UpdateStage(self);
		}
	}
}

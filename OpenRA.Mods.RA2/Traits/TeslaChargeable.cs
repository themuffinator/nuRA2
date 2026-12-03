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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Retail Red Alert 2 Tesla Coil charging logic: active allied Tesla Troopers (AssaultBolt) boost or externally power the coil.")]
	public sealed class TeslaChargeableInfo : PausableConditionalTraitInfo
	{
		[Desc("Distinct active chargers required to power an offline (low-power) Tesla Coil (retail RA2: 2).")]
		public readonly int ChargersToPower = 2;

		[Desc("Distinct active chargers required to overcharge an online (powered) Tesla Coil (retail RA2: 1).")]
		public readonly int ChargersToOverchargeOnline = 1;

		[Desc("Distinct active chargers required to overcharge an offline (low-power) Tesla Coil (retail RA2: 3).")]
		public readonly int ChargersToOverchargeOffline = 3;

		[GrantedConditionReference]
		[Desc("Condition granted while enough active chargers are powering this coil through low power.")]
		public readonly string PoweredCondition = "tesla-powered";

		[GrantedConditionReference]
		[Desc("Condition granted while enough active chargers are overcharging this coil (switches to OPCoilBolt).")]
		public readonly string OverchargedCondition = "tesla-overcharged";

		public override object Create(ActorInitializer init) { return new TeslaChargeable(init.Self, this); }
	}

	public sealed class TeslaChargeable : PausableConditionalTrait<TeslaChargeableInfo>, ITick, ISync
	{
		sealed class ChargerEntry
		{
			public Actor Charger;
			public int RemainingTicks;
		}

		readonly Actor self;
		readonly List<ChargerEntry> activeChargers = [];

		int poweredToken = Actor.InvalidConditionToken;
		int overchargedToken = Actor.InvalidConditionToken;

		[VerifySync]
		public int ActiveChargerCount => activeChargers.Count;

		[VerifySync]
		public bool IsExternallyPowered => poweredToken != Actor.InvalidConditionToken;

		[VerifySync]
		public bool IsOvercharged => overchargedToken != Actor.InvalidConditionToken;

		public TeslaChargeable(Actor self, TeslaChargeableInfo info)
			: base(info)
		{
			this.self = self;
		}

		public void ApplyCharge(Actor charger, int holdTicks)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (charger == null || charger.IsDead || charger.Disposed || !charger.IsInWorld || holdTicks <= 0)
				return;

			if (!self.Owner.IsAlliedWith(charger.Owner))
				return;

			for (var i = 0; i < activeChargers.Count; i++)
			{
				if (activeChargers[i].Charger == charger)
				{
					activeChargers[i].RemainingTicks = Math.Max(activeChargers[i].RemainingTicks, holdTicks);
					UpdateConditions();
					return;
				}
			}

			activeChargers.Add(new ChargerEntry
			{
				Charger = charger,
				RemainingTicks = holdTicks
			});

			UpdateConditions();
		}

		void ITick.Tick(Actor self)
		{
			if (self.IsDead || self.Disposed)
				return;

			if (IsTraitDisabled || IsTraitPaused || !self.IsInWorld)
			{
				if (activeChargers.Count > 0)
					activeChargers.Clear();

				RevokeConditions();
				return;
			}

			for (var i = activeChargers.Count - 1; i >= 0; i--)
			{
				var entry = activeChargers[i];
				var charger = entry.Charger;
				if (charger == null || charger.IsDead || charger.Disposed || !charger.IsInWorld
					|| !self.Owner.IsAlliedWith(charger.Owner) || --entry.RemainingTicks <= 0)
				{
					activeChargers.RemoveAt(i);
				}
			}

			UpdateConditions();
		}

		void UpdateConditions()
		{
			var count = activeChargers.Count;
			var pm = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			var isLowPower = pm != null && pm.PowerState != PowerState.Normal;

			var wantPowered = count >= Info.ChargersToPower;
			var wantOvercharged = isLowPower
				? count >= Info.ChargersToOverchargeOffline
				: count >= Info.ChargersToOverchargeOnline;

			if (!string.IsNullOrEmpty(Info.PoweredCondition))
			{
				if (wantPowered && poweredToken == Actor.InvalidConditionToken)
					poweredToken = self.GrantCondition(Info.PoweredCondition);
				else if (!wantPowered && poweredToken != Actor.InvalidConditionToken)
					poweredToken = self.RevokeCondition(poweredToken);
			}

			if (!string.IsNullOrEmpty(Info.OverchargedCondition))
			{
				if (wantOvercharged && overchargedToken == Actor.InvalidConditionToken)
					overchargedToken = self.GrantCondition(Info.OverchargedCondition);
				else if (!wantOvercharged && overchargedToken != Actor.InvalidConditionToken)
					overchargedToken = self.RevokeCondition(overchargedToken);
			}
		}

		void RevokeConditions()
		{
			if (poweredToken != Actor.InvalidConditionToken)
				poweredToken = self.RevokeCondition(poweredToken);

			if (overchargedToken != Actor.InvalidConditionToken)
				overchargedToken = self.RevokeCondition(overchargedToken);
		}

		protected override void TraitPaused(Actor self)
		{
			activeChargers.Clear();
			RevokeConditions();
		}

		protected override void TraitDisabled(Actor self)
		{
			activeChargers.Clear();
			RevokeConditions();
		}
	}
}

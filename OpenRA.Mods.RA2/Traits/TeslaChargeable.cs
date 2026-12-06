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

		[Desc("Allow combatant Tesla Troopers to charge this structure even while owned by a Neutral non-combatant player (e.g. Eiffel Tower).")]
		public readonly bool AllowNeutralCharging = false;

		[Desc("Temporarily transfer a Neutral structure to the charging player while powered (and revert to Neutral when charging stops).")]
		public readonly bool CaptureNeutralWhenPowered = false;

		public override object Create(ActorInitializer init) { return new TeslaChargeable(init.Self, this); }
	}

	public sealed class TeslaChargeable : PausableConditionalTrait<TeslaChargeableInfo>, ITick, INotifyOwnerChanged, ISync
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
		Player originalNeutralOwner;
		Player pendingOwner;
		bool capturedFromNeutral;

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

			var canChargeNeutral = Info.AllowNeutralCharging && self.Owner.NonCombatant && !charger.Owner.NonCombatant;
			if (!canChargeNeutral && !self.Owner.IsAlliedWith(charger.Owner))
				return;

			if (canChargeNeutral)
				originalNeutralOwner ??= self.Owner;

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
				RevertNeutralOwnerIfCaptured();
				return;
			}

			if (activeChargers.Count == 0 && !capturedFromNeutral
				&& poweredToken == Actor.InvalidConditionToken && overchargedToken == Actor.InvalidConditionToken)
				return;

			for (var i = activeChargers.Count - 1; i >= 0; i--)
			{
				var entry = activeChargers[i];
				var charger = entry.Charger;
				var relationshipValid = (Info.AllowNeutralCharging && self.Owner.NonCombatant && charger != null && !charger.Owner.NonCombatant)
					|| (charger != null && self.Owner.IsAlliedWith(charger.Owner));
				if (charger == null || charger.IsDead || charger.Disposed || !charger.IsInWorld
					|| !relationshipValid || --entry.RemainingTicks <= 0)
				{
					activeChargers.RemoveAt(i);
				}
			}

			UpdateConditions();
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (pendingOwner == newOwner)
				pendingOwner = null;
		}

		void RevertNeutralOwnerIfCaptured()
		{
			if (!capturedFromNeutral)
				return;

			capturedFromNeutral = false;
			if (originalNeutralOwner != null && !self.IsDead && !self.Disposed && self.Owner != originalNeutralOwner && pendingOwner != originalNeutralOwner)
			{
				pendingOwner = originalNeutralOwner;
				self.ChangeOwner(originalNeutralOwner);
			}
		}

		void UpdateConditions()
		{
			var count = activeChargers.Count;
			var isNeutral = self.Owner.NonCombatant;

			if (Info.AllowNeutralCharging && isNeutral)
			{
				Player bestOwner = null;
				var bestCount = 0;
				for (var i = 0; i < activeChargers.Count; i++)
				{
					var candidate = activeChargers[i].Charger.Owner;
					var alliedCount = 0;
					for (var j = 0; j < activeChargers.Count; j++)
						if (activeChargers[j].Charger.Owner.IsAlliedWith(candidate))
							alliedCount++;

					if (alliedCount > bestCount)
					{
						bestCount = alliedCount;
						bestOwner = candidate;
					}
				}

				count = bestCount;
				if (Info.CaptureNeutralWhenPowered && bestOwner != null && bestCount >= Info.ChargersToPower)
				{
					originalNeutralOwner ??= self.Owner;
					capturedFromNeutral = true;
					for (var i = activeChargers.Count - 1; i >= 0; i--)
						if (!activeChargers[i].Charger.Owner.IsAlliedWith(bestOwner))
							activeChargers.RemoveAt(i);

					if (pendingOwner != bestOwner)
					{
						pendingOwner = bestOwner;
						self.ChangeOwner(bestOwner);
					}
				}
			}
			else if (capturedFromNeutral && count < Info.ChargersToPower)
			{
				RevertNeutralOwnerIfCaptured();
			}

			var pm = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			var isLowPower = isNeutral || (pm != null && pm.PowerState != PowerState.Normal);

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
			RevertNeutralOwnerIfCaptured();
		}

		protected override void TraitDisabled(Actor self)
		{
			activeChargers.Clear();
			RevokeConditions();
			RevertNeutralOwnerIfCaptured();
		}
	}
}

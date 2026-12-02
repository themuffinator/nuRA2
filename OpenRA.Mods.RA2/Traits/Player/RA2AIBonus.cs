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

using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Applies classic Red Alert 2 AI difficulty economy modifiers (retail AIVirtualPurifiers and MultiplayerAICM) deterministically.")]
	public sealed class RA2AIBonusInfo : ConditionalTraitInfo
	{
		[Desc("Percentage bonus cash granted whenever a harvester unloads at a refinery (retail AIVirtualPurifiers: 0 Easy, 50 Medium, 100 Brutal).")]
		public readonly int RefineryBonusPercent = 0;

		[Desc("Periodic bonus credits granted to the AI (retail MultiplayerAICM: 0 Easy/Medium, 400 Brutal).")]
		public readonly int PeriodicBonusCash = 0;

		[Desc("Ticks between periodic bonus cash grants.")]
		public readonly int PeriodicBonusInterval = 1500;

		public override object Create(ActorInitializer init) { return new RA2AIBonus(init.Self, this); }
	}

	public sealed class RA2AIBonus : ConditionalTrait<RA2AIBonusInfo>, INotifyResourceAccepted, ITick, ISync
	{
		readonly int[] refineryBonusModifier;
		PlayerResources playerResources;

		[VerifySync]
		int periodicTicks;

		public RA2AIBonus(Actor self, RA2AIBonusInfo info)
			: base(info)
		{
			refineryBonusModifier = [info.RefineryBonusPercent];
			periodicTicks = info.PeriodicBonusInterval;
		}

		protected override void Created(Actor self)
		{
			playerResources = self.Owner.PlayerActor.Trait<PlayerResources>();
			base.Created(self);
		}

		void INotifyResourceAccepted.OnResourceAccepted(Actor self, Actor refinery, string resourceType, int count, int value)
		{
			if (IsTraitDisabled || Info.RefineryBonusPercent <= 0 || value <= 0)
				return;

			var bonus = Util.ApplyPercentageModifiers(value, refineryBonusModifier);
			if (bonus > 0)
				playerResources.GiveCash(bonus);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || Info.PeriodicBonusCash <= 0 || Info.PeriodicBonusInterval <= 0)
				return;

			if (self.Owner.WinState != WinState.Undefined || self.Owner.NonCombatant)
				return;

			if (--periodicTicks > 0)
				return;

			periodicTicks = Info.PeriodicBonusInterval;

			// Only grant periodic funds while the AI still holds at least one base structure
			var hasBaseBuilding = false;
			foreach (var a in self.World.ActorsHavingTrait<BaseBuilding>())
			{
				if (a.Owner == self.Owner && !a.IsDead && !a.Disposed && a.IsInWorld)
				{
					hasBaseBuilding = true;
					break;
				}
			}

			if (hasBaseBuilding)
				playerResources.GiveCash(Info.PeriodicBonusCash);
		}
	}
}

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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Uncloaks the actor when firing specific armaments (retail per-weapon DecloakToFire=yes/no parity, e.g. Boomer CruiseLauncher vs BoomerTorpedo).")]
	public class DecloakOnAttackInfo : ConditionalTraitInfo, Requires<CloakInfo>
	{
		[FieldLoader.Require]
		[Desc("Armament names whose firing forces the actor to uncloak/surface.")]
		public readonly HashSet<string> Armaments = [];

		[Desc("Optional override duration in ticks before recloaking. 0 uses each Cloak trait's CloakDelay.")]
		public readonly int UncloakTicks = 0;

		public override object Create(ActorInitializer init) { return new DecloakOnAttack(this); }
	}

	public class DecloakOnAttack : ConditionalTrait<DecloakOnAttackInfo>, INotifyAttack, ITick
	{
		Cloak[] cloaks = [];
		MissileSpawnerParent[] missileSpawners = [];

		public DecloakOnAttack(DecloakOnAttackInfo info)
			: base(info)
		{ }

		protected override void Created(Actor self)
		{
			base.Created(self);
			cloaks = self.TraitsImplementing<Cloak>().ToArray();
			missileSpawners = self.TraitsImplementing<MissileSpawnerParent>()
				.Where(s => s.Info.ArmamentNames.Overlaps(Info.Armaments))
				.ToArray();
		}

		void UncloakAll()
		{
			for (var i = 0; i < cloaks.Length; i++)
			{
				if (Info.UncloakTicks > 0)
					cloaks[i].Uncloak(Info.UncloakTicks);
				else
					cloaks[i].Uncloak();
			}
		}

		void TriggerDecloak(Armament a)
		{
			if (IsTraitDisabled || a == null || !Info.Armaments.Contains(a.Info.Name))
				return;

			UncloakAll();
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || missileSpawners.Length == 0)
				return;

			for (var i = 0; i < missileSpawners.Length; i++)
			{
				if (missileSpawners[i].HasPreparingMissiles)
				{
					UncloakAll();
					return;
				}
			}
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel)
		{
			TriggerDecloak(a);
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			TriggerDecloak(a);
		}
	}
}

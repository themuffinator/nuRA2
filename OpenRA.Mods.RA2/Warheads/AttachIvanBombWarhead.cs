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

using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Attaches a live ticking Crazy Ivan bomb to the target actor.")]
	public class AttachIvanBombWarhead : Warhead, IRulesetLoaded<WeaponInfo>
	{
		[WeaponReference]
		[FieldLoader.Require]
		[Desc("Weapon fired when the attached bomb detonates.")]
		public readonly string ExplosionWeapon = null;

		[Desc("Fuse delay in ticks before detonation (retail RA2 IvanTimedDelay = 450).")]
		public readonly int FuseDelay = 450;

		[Desc("Fallback radius when impacting a position instead of a direct actor target.")]
		public readonly WDist Range = new(256);

		WeaponInfo explosionWeaponInfo;

		public void RulesetLoaded(Ruleset rules, WeaponInfo info)
		{
			var key = ExplosionWeapon.ToLowerInvariant();
			if (!rules.Weapons.TryGetValue(key, out explosionWeaponInfo))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{key}'");
		}

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type == TargetType.Invalid)
				return;

			if (target.Type == TargetType.Actor)
			{
				TryAttach(target.Actor, firedBy);
				return;
			}

			foreach (var victim in firedBy.World.FindActorsInCircle(target.CenterPosition, Range))
				if (TryAttach(victim, firedBy))
					return;
		}

		static readonly Damage AttachProbeDamage = new(1);

		bool TryAttach(Actor victim, Actor firedBy)
		{
			if (victim == null || victim == firedBy || victim.IsDead || victim.Disposed || !victim.IsInWorld)
				return false;

			if (!IsValidAgainst(victim, firedBy))
				return false;

			var temporal = victim.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return false;

			foreach (var mod in victim.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(firedBy, AttachProbeDamage) <= 0)
					return false;

			var bombable = victim.TraitsImplementing<IvanBombable>()
				.FirstEnabledConditionalTraitOrDefault();

			return bombable != null && bombable.AttachBomb(firedBy, explosionWeaponInfo, FuseDelay);
		}
	}
}

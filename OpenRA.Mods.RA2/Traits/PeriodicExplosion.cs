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
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Explodes a weapon at the actor's position when enabled."
		+ "Reload/BurstDelays are used as explosion intervals.")]
	public class PeriodicExplosionInfo : ConditionalTraitInfo, IRulesetLoaded
	{
		[WeaponReference]
		[FieldLoader.Require]
		[Desc("Weapon to be used for explosion.")]
		public readonly string Weapon = null;

		public readonly bool ResetReloadWhenEnabled = true;

		[Desc("Which limited ammo pool should this weapon be assigned to.")]
		public readonly string AmmoPoolName = "";

		public WeaponInfo WeaponInfo { get; private set; }

		[Desc("Explosion offset relative to actor's position.")]
		public readonly WVec LocalOffset = WVec.Zero;

		[SequenceReference]
		[Desc("Optional sprite sequence played on a matching WithSpriteBody when the periodic explosion fires.")]
		public readonly string AttackSequence = null;

		[Desc("Name of the WithSpriteBody to play AttackSequence on.")]
		public readonly string BodyName = "body";

		public override object Create(ActorInitializer init) { return new PeriodicExplosion(init.Self, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo info)
		{
			base.RulesetLoaded(rules, info);

			var weaponToLower = Weapon.ToLowerInvariant();
			if (!rules.Weapons.TryGetValue(weaponToLower, out var weaponInfo))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{weaponToLower}'");

			WeaponInfo = weaponInfo;
		}
	}

	public class PeriodicExplosion : ConditionalTrait<PeriodicExplosionInfo>, ITick, ISync
	{
		readonly PeriodicExplosionInfo info;
		readonly WeaponInfo weapon;
		readonly BodyOrientation body;
		readonly List<(int Ticks, Action Action)> delayedActions = [];

		[VerifySync]
		int fireDelay;

		[VerifySync]
		int burst;

		AmmoPool ammoPool;
		TemporalErasable temporal;
		IFirepowerModifier[] firepowerModifiers;
		IReloadModifier[] reloadModifiers;
		int[] reloadModifierValues;
		WithSpriteBody[] spriteBodies;

		public PeriodicExplosion(Actor self, PeriodicExplosionInfo info)
			: base(info)
		{
			this.info = info;

			weapon = info.WeaponInfo;
			burst = weapon.Burst;
			body = self.TraitOrDefault<BodyOrientation>();
		}

		protected override void Created(Actor self)
		{
			ammoPool = self.TraitsImplementing<AmmoPool>().FirstOrDefault(la => la.Info.Name == Info.AmmoPoolName);
			temporal = self.TraitOrDefault<TemporalErasable>();
			firepowerModifiers = self.TraitsImplementing<IFirepowerModifier>().ToArray();
			reloadModifiers = self.TraitsImplementing<IReloadModifier>().ToArray();
			reloadModifierValues = reloadModifiers.Length > 0 ? new int[reloadModifiers.Length] : [];
			if (!string.IsNullOrEmpty(info.AttackSequence))
				spriteBodies = self.TraitsImplementing<WithSpriteBody>().Where(b => b.Info.Name == info.BodyName).ToArray();
			base.Created(self);
		}

		int[] GetFirepowerModifiers()
		{
			if (firepowerModifiers == null || firepowerModifiers.Length == 0)
				return [];

			var mods = new int[firepowerModifiers.Length];
			for (var i = 0; i < firepowerModifiers.Length; i++)
				mods[i] = firepowerModifiers[i].GetFirepowerModifier();

			return mods;
		}

		int ApplyReloadModifiers(int baseDelay)
		{
			if (reloadModifiers == null || reloadModifiers.Length == 0)
				return baseDelay;

			for (var i = 0; i < reloadModifiers.Length; i++)
				reloadModifierValues[i] = reloadModifiers[i].GetReloadModifier();

			return Util.ApplyPercentageModifiers(baseDelay, reloadModifierValues);
		}

		void ITick.Tick(Actor self)
		{
			if (temporal?.IsFrozen == true)
				return;

			if (delayedActions.Count > 0)
			{
				for (var i = 0; i < delayedActions.Count; i++)
				{
					var x = delayedActions[i];
					if (--x.Ticks <= 0 && !IsTraitDisabled && !self.IsDead && !self.Disposed)
						x.Action();

					delayedActions[i] = x;
				}

				delayedActions.RemoveAll(a => a.Ticks <= 0);
			}

			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (fireDelay > 0)
			{
				fireDelay--;
				return;
			}

			if (ammoPool != null && !ammoPool.TakeAmmo(self, 1))
				return;

			var localoffset = body != null && info.LocalOffset != WVec.Zero
				? body.LocalToWorld(info.LocalOffset.Rotate(body.QuantizeOrientation(self.Orientation)))
				: info.LocalOffset;

			var impactPos = self.CenterPosition + localoffset;
			var args = new WarheadArgs
			{
				Weapon = weapon,
				DamageModifiers = GetFirepowerModifiers(),
				Source = self.CenterPosition,
				SourceActor = self,
				WeaponTarget = Target.FromPos(impactPos),
				ImpactPosition = impactPos
			};

			weapon.Impact(args.WeaponTarget, args);

			if (spriteBodies != null && !string.IsNullOrEmpty(info.AttackSequence))
			{
				for (var i = 0; i < spriteBodies.Length; i++)
				{
					var sb = spriteBodies[i];
					if (!sb.IsTraitDisabled && sb.DefaultAnimation.HasSequence(info.AttackSequence))
						sb.PlayCustomAnimation(self, info.AttackSequence);
				}
			}

			if (weapon.Report != null && weapon.Report.Length != 0)
				Game.Sound.Play(SoundType.World, weapon.Report.Random(Game.CosmeticRandom), self.CenterPosition);

			if (burst == weapon.Burst && weapon.StartBurstReport != null && weapon.StartBurstReport.Length != 0)
				Game.Sound.Play(SoundType.World, weapon.StartBurstReport.Random(Game.CosmeticRandom), self.CenterPosition);

			if (--burst > 0)
			{
				if (weapon.BurstDelays.Length == 0)
					fireDelay = 0;
				else if (weapon.BurstDelays.Length == 1)
					fireDelay = weapon.BurstDelays[0];
				else
					fireDelay = weapon.BurstDelays[Math.Min(weapon.Burst - (burst + 1), weapon.BurstDelays.Length - 1)];
			}
			else
			{
				fireDelay = Math.Max(0, ApplyReloadModifiers(weapon.ReloadDelay));
				burst = weapon.Burst;

				if (weapon.AfterFireSound != null && weapon.AfterFireSound.Length != 0)
					ScheduleDelayedAction(weapon.AfterFireSoundDelay, () =>
						Game.Sound.Play(SoundType.World, weapon.AfterFireSound.Random(Game.CosmeticRandom), self.CenterPosition));
			}
		}

		protected override void TraitEnabled(Actor self)
		{
			if (info.ResetReloadWhenEnabled)
			{
				burst = weapon.Burst;
				fireDelay = 0;
			}
		}

		protected void ScheduleDelayedAction(int t, Action a)
		{
			if (t > 0)
				delayedActions.Add((t, a));
			else
				a();
		}
	}
}

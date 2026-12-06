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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri Floating Disc continuous building drain link: hovers over enemy power plants, refineries, and defenses",
		"with an attached vertical DISKRAY beam, looping steal audio, continuous blackout/disable, and periodic credit theft.")]
	public sealed class FloatingDiscDrainInfo : ConditionalTraitInfo
	{
		[Desc("Armament names that initiate draining when firing.")]
		public readonly HashSet<string> ArmamentNames = ["secondary"];

		[Desc("Target types that trigger the drain command voice and can be continuously drained.")]
		public readonly BitSet<TargetableType> DrainTargetTypes = new("Drainable", "DrainDisable", "DrainCash");

		[Desc("Target types identifying structures whose owner loses credits while drained.")]
		public readonly BitSet<TargetableType> CashDrainTargetTypes = new("Refinery", "DrainCash");

		[Desc("Target types identifying defenses and support structures disabled while drained.")]
		public readonly BitSet<TargetableType> DefenseTargetTypes = new("Defense", "DrainDisable");

		[Desc("Credits stolen every CashDrainInterval ticks while draining an enemy refinery (retail DrainMoneyAmount = 30).")]
		public readonly int CashDrainAmount = 30;

		[Desc("Ticks between credit drain ticks (retail DrainMoneyFrameDelay = 30).")]
		public readonly int CashDrainInterval = 30;

		[Desc("External condition held on a drained enemy base defense/support building until the Disc stops draining.")]
		public readonly string DefenseDisableCondition = "disk-disabled";

		[Desc("Rolling power outage pulse in ticks refreshed while draining a power plant (cleared on stop unless a longer Spy outage is active).")]
		public readonly int PowerOutagePulseTicks = 5;

		[Desc("Maximum horizontal distance from the target structure's center to maintain the drain link.")]
		public readonly WDist MaxDrainDistance = new(2816);

		[Desc("Sprite image for the vertical tractor beam rendered underneath the Disc while draining (retail DrainAnimationType = DISKRAY).")]
		public readonly string BeamImage = "diskray";

		[SequenceReference(nameof(BeamImage), allowNullImage: true)]
		[Desc("Looping sprite sequence for the vertical tractor beam.")]
		public readonly string BeamSequence = "idle";

		[PaletteReference]
		[Desc("Palette used to render the tractor beam.")]
		public readonly string BeamPalette = "effect";

		[Desc("Local world offset of the tractor beam relative to the Disc's center position.")]
		public readonly WVec BeamOffset = new(0, 0, -256);

		[Desc("ZOffset adjustment for the tractor beam relative to the Disc.")]
		public readonly int BeamZOffset = -64;

		[Desc("Looping world sounds played while actively draining (retail FloatingDiscStealLoop).")]
		public readonly string[] DrainLoopSounds = ["vflolo4a.wav", "vflolo5a.wav", "vflolo5b.wav", "vflolo6a.wav"];

		[Desc("Ticks between playing DrainLoopSounds while draining.")]
		public readonly int DrainSoundInterval = 28;

		[VoiceReference]
		[Desc("Voice phrase played when ordered to drain an enemy building (retail VoiceSecondaryWeaponAttack = FloatingDiscSteal).")]
		public readonly string DrainVoice = "Action";

		[GrantedConditionReference]
		[Desc("Condition granted to the Disc while actively draining a building (suppresses auto-target and opportunity fire like retail IsDraining).")]
		public readonly string DrainingCondition = "draining";

		public override object Create(ActorInitializer init) { return new FloatingDiscDrain(this); }
	}

	public sealed class FloatingDiscDrain : ConditionalTrait<FloatingDiscDrainInfo>,
		ITick, INotifyAttack, INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged, IResolveOrder, IOrderVoice,
		IBotDedicatedTask, IBotExclusiveTargetClaim, ISync
	{
		static readonly Damage ProbeDamage = new(1);

		Animation beamAnim;
		AttackAircraft attackAircraft;
		int disabledToken = Actor.InvalidConditionToken;
		int drainingConditionToken = Actor.InvalidConditionToken;
		ExternalCondition disabledExternalCondition;
		Player drainedPowerOwner;
		ISound activeDrainSound;

		[VerifySync]
		public Actor DrainingTarget { get; private set; }

		[VerifySync]
		int cashDrainTicks;

		[VerifySync]
		int soundTicks;

		[VerifySync]
		bool drainingPowerPlant;

		[VerifySync]
		bool drainingCash;

		TemporalErasable selfTemporal;
		IHealth selfHealth;
		TemporalErasable drainingTemporal;
		IDamageModifier[] drainingDamageModifiers;

		public bool IsDraining => DrainingTarget != null && !IsTraitDisabled;
		bool IBotDedicatedTask.IsExecutingDedicatedTask => IsDraining && (selfHealth == null || selfHealth.MaxHP <= 0 || selfHealth.HP * 4 > selfHealth.MaxHP);
		Actor IBotExclusiveTargetClaim.ClaimedTarget => IsDraining ? DrainingTarget : null;

		public FloatingDiscDrain(FloatingDiscDrainInfo info)
			: base(info)
		{ }

		protected override void Created(Actor self)
		{
			attackAircraft = self.TraitOrDefault<AttackAircraft>();
			selfTemporal = self.TraitOrDefault<TemporalErasable>();
			selfHealth = self.TraitOrDefault<IHealth>();

			var rs = self.TraitOrDefault<RenderSprites>();
			if (rs != null && !string.IsNullOrEmpty(Info.BeamImage) && !string.IsNullOrEmpty(Info.BeamSequence)
				&& self.World.Map.Sequences.HasImage(Info.BeamImage)
				&& self.World.Map.Sequences.HasSequence(Info.BeamImage, Info.BeamSequence))
			{
				beamAnim = new Animation(self.World, Info.BeamImage);
				beamAnim.PlayRepeating(Info.BeamSequence);
				rs.Add(new AnimationWithOffset(
					beamAnim,
					() => Info.BeamOffset,
					() => !IsDraining,
					p => RenderUtils.ZOffsetFromCenter(self, p, Info.BeamZOffset)),
					Info.BeamPalette,
					false);
			}

			base.Created(self);
		}

		public static bool IsBeingDrainedByOther(World world, Actor self, Actor victim)
		{
			if (victim == null)
				return false;

			foreach (var other in world.ActorsWithTrait<FloatingDiscDrain>())
			{
				if (other.Actor != self && other.Trait.IsDraining && other.Trait.DrainingTarget == victim)
					return true;
			}

			return false;
		}

		bool IsValidDrainTarget(Actor self, Actor victim, bool checkOtherDrainers = true)
		{
			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld)
				return false;

			if (self.Owner.RelationshipWith(victim.Owner) == PlayerRelationship.Ally)
				return false;

			var targetTypes = victim.GetEnabledTargetTypes();
			if (!targetTypes.Overlaps(Info.DrainTargetTypes))
				return false;

			var temporal = victim == DrainingTarget ? drainingTemporal : victim.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return false;

			if (victim == DrainingTarget && drainingDamageModifiers != null)
			{
				for (var i = 0; i < drainingDamageModifiers.Length; i++)
					if (drainingDamageModifiers[i].GetDamageModifier(self, ProbeDamage) <= 0)
						return false;
			}
			else
			{
				foreach (var mod in victim.TraitsImplementing<IDamageModifier>())
					if (mod.GetDamageModifier(self, ProbeDamage) <= 0)
						return false;
			}

			// Retail TechnoClass::Can_Fire (0x6FB884): only one Floating Disc may drain a building at a time.
			if (checkOtherDrainers && IsBeingDrainedByOther(self.World, self, victim))
				return false;

			return true;
		}

		bool IsMovingPastTarget(Actor self, Actor victim)
		{
			if (self.CurrentActivity == null)
				return false;

			if (attackAircraft != null && attackAircraft.RequestedTarget.Type == TargetType.Actor
				&& attackAircraft.RequestedTarget.Actor == victim)
				return false;

			return self.CurrentActivity is Fly;
		}

		static bool IsPowerPlant(Actor victim)
		{
			foreach (var p in victim.TraitsImplementing<Power>())
				if (p.Info.Amount > 0)
					return true;

			return false;
		}

		static bool IsWithinDrainDistance(Actor self, Actor victim, WDist maxDistance)
		{
			var maxSq = (long)maxDistance.Length * maxDistance.Length;
			if ((victim.CenterPosition - self.CenterPosition).HorizontalLengthSquared <= maxSq)
				return true;

			foreach (var pos in victim.GetTargetablePositions())
				if ((pos - self.CenterPosition).HorizontalLengthSquared <= maxSq)
					return true;

			return false;
		}

		public void BeginOrRefreshDrain(Actor self, Actor victim)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || IsMovingPastTarget(self, victim) || !IsValidDrainTarget(self, victim))
				return;

			if (DrainingTarget == victim)
				return;

			StopDrain(self);

			DrainingTarget = victim;
			drainingTemporal = victim.TraitOrDefault<TemporalErasable>();
			drainingDamageModifiers = victim.TraitsImplementing<IDamageModifier>().ToArray();
			cashDrainTicks = 0;
			soundTicks = 0;

			if (drainingConditionToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.DrainingCondition))
				drainingConditionToken = self.GrantCondition(Info.DrainingCondition);

			var targetTypes = victim.GetEnabledTargetTypes();
			drainingPowerPlant = IsPowerPlant(victim);
			drainingCash = Info.CashDrainAmount > 0 && targetTypes.Overlaps(Info.CashDrainTargetTypes);

			if (drainingPowerPlant)
			{
				drainedPowerOwner = victim.Owner;
				RefreshPowerOutage(drainedPowerOwner);
			}

			if (drainingCash)
				StealCredits(self, victim);

			if (!string.IsNullOrEmpty(Info.DefenseDisableCondition) && targetTypes.Overlaps(Info.DefenseTargetTypes))
			{
				foreach (var ext in victim.TraitsImplementing<ExternalCondition>())
				{
					if (ext.Info.Condition == Info.DefenseDisableCondition && ext.CanGrantCondition(self))
					{
						disabledToken = ext.GrantCondition(victim, self, 0);
						disabledExternalCondition = ext;
						break;
					}
				}
			}

			PlayDrainSound(self);
		}

		public void StopDrain(Actor self)
		{
			var previousTarget = DrainingTarget;
			var previousPowerOwner = drainedPowerOwner;
			var wasPowerPlant = drainingPowerPlant;

			DrainingTarget = null;
			drainingTemporal = null;
			drainingDamageModifiers = null;
			drainedPowerOwner = null;
			drainingPowerPlant = false;
			drainingCash = false;
			cashDrainTicks = 0;
			soundTicks = 0;

			if (activeDrainSound != null)
			{
				Game.Sound.StopSound(activeDrainSound);
				activeDrainSound = null;
			}

			if (drainingConditionToken != Actor.InvalidConditionToken && !self.Disposed)
				drainingConditionToken = self.RevokeCondition(drainingConditionToken);

			if (disabledToken != Actor.InvalidConditionToken && disabledExternalCondition != null
				&& previousTarget != null && !previousTarget.Disposed)
			{
				disabledExternalCondition.TryRevokeCondition(previousTarget, self, disabledToken);
			}

			disabledToken = Actor.InvalidConditionToken;
			disabledExternalCondition = null;

			if (wasPowerPlant && previousPowerOwner != null && !self.World.Disposing)
				ClearPowerOutageIfUncontested(self, previousPowerOwner);
		}

		void RefreshPowerOutage(Player targetOwner)
		{
			if (targetOwner == null || Info.PowerOutagePulseTicks <= 0)
				return;

			var pm = targetOwner.PlayerActor.TraitOrDefault<PowerManager>();
			if (pm != null && Info.PowerOutagePulseTicks > pm.PowerOutageRemainingTicks)
				pm.TriggerPowerOutage(Info.PowerOutagePulseTicks);
		}

		void ClearPowerOutageIfUncontested(Actor self, Player targetOwner)
		{
			foreach (var other in self.World.ActorsWithTrait<FloatingDiscDrain>())
			{
				if (other.Actor != self && other.Trait.IsDraining && other.Trait.drainingPowerPlant
					&& other.Trait.drainedPowerOwner == targetOwner)
					return;
			}

			var pm = targetOwner.PlayerActor.TraitOrDefault<PowerManager>();
			if (pm != null && pm.PowerOutageRemainingTicks > 0 && pm.PowerOutageRemainingTicks <= Info.PowerOutagePulseTicks)
				pm.TriggerPowerOutage(0);
		}

		void StealCredits(Actor self, Actor victim)
		{
			var victimResources = victim.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			var attackerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			if (victimResources == null || attackerResources == null)
				return;

			var available = (long)victimResources.Cash + victimResources.Resources;
			var stolen = (int)Math.Min(Info.CashDrainAmount, Math.Max(0L, available));
			if (stolen > 0 && victimResources.TakeCash(stolen))
				attackerResources.GiveCash(stolen);
		}

		void PlayDrainSound(Actor self)
		{
			if (self.World.Disposing || Info.DrainLoopSounds.Length == 0)
				return;

			if (activeDrainSound != null)
			{
				Game.Sound.StopSound(activeDrainSound);
				activeDrainSound = null;
			}

			activeDrainSound = Game.Sound.Play(SoundType.World, Info.DrainLoopSounds.Random(Game.CosmeticRandom), self.CenterPosition);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || a == null || !Info.ArmamentNames.Contains(a.Info.Name))
				return;

			if (target.Type == TargetType.Actor)
				BeginOrRefreshDrain(self, target.Actor);
		}

		void ITick.Tick(Actor self)
		{
			if (DrainingTarget == null)
				return;

			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
			{
				StopDrain(self);
				return;
			}

			if (selfTemporal != null && selfTemporal.IsFrozen)
			{
				StopDrain(self);
				return;
			}

			if (!IsValidDrainTarget(self, DrainingTarget, checkOtherDrainers: false) || !IsWithinDrainDistance(self, DrainingTarget, Info.MaxDrainDistance))
			{
				StopDrain(self);
				return;
			}

			// Stop draining if AttackAircraft was explicitly retargeted to a different actor
			if (attackAircraft != null && attackAircraft.RequestedTarget.Type == TargetType.Actor
				&& attackAircraft.RequestedTarget.Actor != DrainingTarget)
			{
				StopDrain(self);
				return;
			}

			if (drainingPowerPlant)
			{
				if (drainedPowerOwner != DrainingTarget.Owner)
				{
					var oldOwner = drainedPowerOwner;
					drainedPowerOwner = DrainingTarget.Owner;
					ClearPowerOutageIfUncontested(self, oldOwner);
				}

				RefreshPowerOutage(drainedPowerOwner);
			}

			if (drainingCash && Info.CashDrainInterval > 0 && ++cashDrainTicks >= Info.CashDrainInterval)
			{
				cashDrainTicks = 0;
				StealCredits(self, DrainingTarget);
			}

			if (Info.DrainSoundInterval > 0 && ++soundTicks >= Info.DrainSoundInterval)
			{
				soundTicks = 0;
				PlayDrainSound(self);
			}
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (DrainingTarget == null)
				return;

			if (order.OrderString is "Move" or "Stop" or "AttackMove" or "Scatter" or "Guard")
			{
				StopDrain(self);
				return;
			}

			if (order.OrderString is "Attack" or "ForceAttack"
				&& (order.Target.Type != TargetType.Actor || order.Target.Actor != DrainingTarget))
			{
				StopDrain(self);
			}
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (IsTraitDisabled || string.IsNullOrEmpty(Info.DrainVoice))
				return null;

			if (order.OrderString is "Attack" or "ForceAttack" && order.Target.Type == TargetType.Actor
				&& IsValidDrainTarget(self, order.Target.Actor))
				return Info.DrainVoice;

			return null;
		}

		protected override void TraitDisabled(Actor self)
		{
			StopDrain(self);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			StopDrain(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			StopDrain(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			StopDrain(self);
		}
	}
}

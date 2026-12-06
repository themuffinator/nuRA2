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

using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri Magnetron telekinetic beam controller: manages single-target continuous vehicle lifting,",
		"live turret-to-target WaveClass magnetic beam rendering, immediate drop on move/stop/switch/death,",
		"and retail VoiceSecondaryWeaponAttack (MagnetronMagneShakeVoice) against buildings.")]
	public sealed class MagnetronControllerInfo : ConditionalTraitInfo
	{
		[GrantedConditionReference]
		[Desc("Condition granted while actively holding a lifted vehicle (prevents re-firing primary while holding).")]
		public readonly string HoldingCondition = "magnetron-holding";

		[Desc("Local muzzle offset on the turret where the magnetic beam originates (retail PrimaryFireFLH = 85,0,130 -> 340,0,520).")]
		public readonly WVec BeamMuzzleOffset = new(340, 0, 520);

		[Desc("Primary beam color (retail AudioVisual MagnaBeamColor = 255,200,255).")]
		public readonly Color BeamColor = Color.FromArgb(255, 255, 200, 255);

		[Desc("Core beam width in world units.")]
		public readonly WDist BeamWidth = new(64);

		[Desc("Magnetic wave amplitude in world units.")]
		public readonly WDist BeamAmplitude = new(144);

		[Desc("Magnetic wave crest spacing in world units.")]
		public readonly WDist BeamWavelength = new(1024);

		[Desc("Z-offset applied to the magnetic beam renderable.")]
		public readonly int BeamZOffset = 2047;

		[Desc("Ticks for the magnetic beam to retract when the target is dropped.")]
		public readonly int BeamRetractTicks = 6;

		[Desc("Target types that trigger the MagneShake secondary attack voice (retail VoiceSecondaryWeaponAttack).")]
		public readonly BitSet<TargetableType> StructureTargetTypes = new("Structure", "Wall");

		[VoiceReference]
		[Desc("Voice phrase played when ordered to attack a building with MagneShake.")]
		public readonly string SecondaryAttackVoice = "AttackSecondary";

		public override object Create(ActorInitializer init) => new MagnetronController(this);
	}

	public sealed class MagnetronController : ConditionalTrait<MagnetronControllerInfo>,
		ITick, IResolveOrder, IOrderVoice, INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged,
		IBotDedicatedTask, ISync
	{
		Turreted turreted;
		BodyOrientation bodyOrientation;
		TemporalErasable temporal;
		MagnetronLiftable selfLiftable;

		int holdingConditionToken = Actor.InvalidConditionToken;
		MagneticBeamEffect activeBeam;

		[VerifySync]
		public Actor HeldTarget { get; private set; }

		public bool IsHoldingTarget => HeldTarget != null && !IsTraitDisabled;
		bool IBotDedicatedTask.IsExecutingDedicatedTask => IsHoldingTarget;

		public MagnetronController(MagnetronControllerInfo info)
			: base(info)
		{
		}

		protected override void Created(Actor self)
		{
			turreted = self.TraitOrDefault<Turreted>();
			bodyOrientation = self.TraitOrDefault<BodyOrientation>();
			temporal = self.TraitOrDefault<TemporalErasable>();
			selfLiftable = self.TraitOrDefault<MagnetronLiftable>();
			base.Created(self);
		}

		public bool CaptureTarget(Actor self, Actor victim)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
				return false;

			if (temporal != null && temporal.IsFrozen)
				return false;

			if (selfLiftable != null && selfLiftable.IsLiftedOrFalling)
				return false;

			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld || victim == self)
				return false;

			if (HeldTarget == victim)
				return true;

			if (HeldTarget != null)
				ReleaseTarget(self);

			var liftable = victim.TraitOrDefault<MagnetronLiftable>();
			if (liftable == null || !liftable.BeginLift(victim, self))
				return false;

			HeldTarget = victim;

			// Replace any approach/attack activity with a hold activity so Stop(), CancelActivity(),
			// or any newly queued movement/attack activity immediately releases the lifted vehicle.
			self.QueueActivity(false, new MagnetronHoldActivity(this, victim));

			if (holdingConditionToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.HoldingCondition))
				holdingConditionToken = self.GrantCondition(Info.HoldingCondition);

			if (Game.Renderer != null)
			{
				var beam = new MagneticBeamEffect(
					self.World,
					self,
					() => GetMuzzleWorldPosition(self),
					victim,
					Info.BeamColor,
					Info.BeamWidth,
					Info.BeamAmplitude,
					Info.BeamWavelength,
					Info.BeamZOffset,
					Info.BeamRetractTicks);
				activeBeam = beam;
				self.World.AddFrameEndTask(w => w.Add(beam));
			}

			return true;
		}

		public void ReleaseTarget(Actor self, bool clearAttackOrder = false)
		{
			var victim = HeldTarget;
			HeldTarget = null;

			if (holdingConditionToken != Actor.InvalidConditionToken)
				holdingConditionToken = self.RevokeCondition(holdingConditionToken);

			activeBeam?.Release();
			activeBeam = null;

			if (victim != null && !victim.Disposed)
			{
				var liftable = victim.TraitOrDefault<MagnetronLiftable>();
				if (liftable != null && liftable.Controller == self)
					liftable.BeginDrop(victim);
			}

			if (clearAttackOrder && !self.IsDead && !self.Disposed && self.CurrentActivity != null)
				self.CancelActivity();
		}

		internal void OnHeldTargetLost(Actor self)
		{
			HeldTarget = null;

			if (holdingConditionToken != Actor.InvalidConditionToken)
				holdingConditionToken = self.RevokeCondition(holdingConditionToken);

			activeBeam?.Release();
			activeBeam = null;
		}

		WPos GetMuzzleWorldPosition(Actor self)
		{
			if (turreted != null && bodyOrientation != null)
			{
				var body = bodyOrientation.QuantizeOrientation(self.Orientation);
				var turretPos = self.CenterPosition + bodyOrientation.LocalToWorld(turreted.Position(self).Rotate(body));
				var turretOrient = turreted.WorldOrientation;
				return turretPos + bodyOrientation.LocalToWorld(Info.BeamMuzzleOffset.Rotate(turretOrient));
			}

			return self.CenterPosition + new WVec(0, 0, Info.BeamMuzzleOffset.Z);
		}

		void ITick.Tick(Actor self)
		{
			if (HeldTarget == null)
				return;

			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld
				|| (temporal != null && temporal.IsFrozen)
				|| (selfLiftable != null && selfLiftable.IsLiftedOrFalling))
			{
				ReleaseTarget(self);
				return;
			}

			// Retail FootClass::Assign_Destination (0x4D9417): if a new Move activity begins on the Magnetron, drop the lifted vehicle.
			if (self.CurrentActivity is Move && self.CurrentActivity.State != ActivityState.Canceling)
			{
				ReleaseTarget(self);
				return;
			}

			if (HeldTarget.IsDead || HeldTarget.Disposed || !HeldTarget.IsInWorld)
			{
				OnHeldTargetLost(self);
				return;
			}

			var liftable = HeldTarget.TraitOrDefault<MagnetronLiftable>();
			if (liftable == null || liftable.Controller != self || !liftable.IsLiftedOrFalling)
			{
				OnHeldTargetLost(self);
				return;
			}

			// Smoothly track turret toward the levitating vehicle.
			turreted?.FaceTarget(self, Target.FromActor(HeldTarget));
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (HeldTarget == null)
				return;

			switch (order.OrderString)
			{
				case "Move":
				case "AttackMove":
				case "AssaultMove":
				case "Stop":
				case "Scatter":
				case "Guard":
				case "EnterTransport":
				case "EnterGrinder":
				case "Repair":
					ReleaseTarget(self);
					break;

				case "Attack":
				case "ForceAttack":
					if (order.Target.Type != TargetType.Actor || order.Target.Actor != HeldTarget)
						ReleaseTarget(self);
					break;
			}
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (string.IsNullOrEmpty(Info.SecondaryAttackVoice))
				return null;

			if (order.OrderString != "Attack" && order.OrderString != "ForceAttack")
				return null;

			if (order.Target.Type == TargetType.Actor && order.Target.Actor != null && !order.Target.Actor.IsDead)
			{
				var targetTypes = order.Target.Actor.GetEnabledTargetTypes();
				if (targetTypes.Overlaps(Info.StructureTargetTypes))
					return Info.SecondaryAttackVoice;
			}

			return null;
		}

		protected override void TraitDisabled(Actor self)
		{
			if (HeldTarget != null)
				ReleaseTarget(self);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (HeldTarget != null)
				ReleaseTarget(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (HeldTarget != null)
				ReleaseTarget(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (HeldTarget != null)
				ReleaseTarget(self);
		}

		sealed class MagnetronHoldActivity : Activity
		{
			readonly MagnetronController controller;
			readonly Actor victim;

			public MagnetronHoldActivity(MagnetronController controller, Actor victim)
			{
				this.controller = controller;
				this.victim = victim;
			}

			public override bool Tick(Actor self)
			{
				if (IsCanceling)
				{
					if (controller.HeldTarget == victim)
						controller.ReleaseTarget(self);

					return true;
				}

				if (!controller.IsHoldingTarget || controller.HeldTarget != victim)
					return true;

				return false;
			}

			public override void Cancel(Actor self, bool keepQueue = false)
			{
				base.Cancel(self, keepQueue);

				if (controller.HeldTarget == victim)
					controller.ReleaseTarget(self);
			}
		}
	}
}

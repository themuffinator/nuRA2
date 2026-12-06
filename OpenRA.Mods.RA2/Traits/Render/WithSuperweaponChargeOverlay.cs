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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders Westwood's 4-stage retail SuperAnim lifecycle on superweapon structures: ",
		"idle while charging, opening at ChargedAnimTicks remaining, ready loop while charged, ",
		"firing/closing on activation, plus optional low-power frame and Spy-reset rollback.")]
	public sealed class WithSuperweaponChargeOverlayInfo : PausableConditionalTraitInfo, Requires<RenderSpritesInfo>
	{
		[FieldLoader.Require]
		[Desc("SupportPower OrderName monitored by this overlay.")]
		public readonly string OrderName = null;

		[Desc("Remaining ticks at which the opening animation begins (retail ChargedAnimTime = 1 minute = 1500 ticks).")]
		public readonly int ChargedAnimTicks = 1500;

		[SequenceReference]
		[Desc("Optional idle sequence while charging above ChargedAnimTicks. Omit to hide overlay during charging.")]
		public readonly string IdleSequence = null;

		[SequenceReference]
		[Desc("One-shot opening/arming sequence played when RemainingTicks drops to ChargedAnimTicks.")]
		public readonly string OpenSequence = "super-open";

		[SequenceReference]
		[Desc("Looping sequence played once opened and while ready.")]
		public readonly string ReadySequence = "super-ready";

		[SequenceReference]
		[Desc("One-shot firing/closing sequence played when the support power is activated.")]
		public readonly string FireSequence = "super-fire";

		[SequenceReference]
		[Desc("Optional low-power sequence displayed while paused (e.g. Yuri Genetic Mutator SuperLowPower).")]
		public readonly string LowPowerSequence = null;

		[Desc("Delay in ticks after activation before FireSequence starts (e.g. wait for Nuclear Missile takeoff before closing silo doors).")]
		public readonly int FireDelay = 0;

		[Desc("World sound played when the building begins opening (e.g. swearead.wav, schropen.wav, snukread.wav).")]
		public readonly string OpenSound = null;

		[Desc("Optional ambient sounds played while in the ready loop (e.g. ChronosphereReadyLoop schrlo5a..c.wav).")]
		public readonly string[] ReadyLoopSounds = [];

		[Desc("Ticks between periodic ready-loop ambient sound plays while armed/ready.")]
		public readonly int ReadyLoopInterval = 75;

		[Desc("ZOffset adjustment relative to actor center.")]
		public readonly int ZOffset = 1;

		public override object Create(ActorInitializer init) { return new WithSuperweaponChargeOverlay(init.Self, this); }
	}

	public sealed class WithSuperweaponChargeOverlay : PausableConditionalTrait<WithSuperweaponChargeOverlayInfo>,
		ITick, INotifySupportPower, INotifyDamageStateChanged, INotifyOwnerChanged
	{
		enum ChargeStage
		{
			Idle,
			Opening,
			Ready,
			Firing
		}

		readonly Animation overlay;
		SupportPowerManager manager;
		ChargeStage stage = ChargeStage.Idle;
		int pendingFireDelay = -1;
		int readySoundCooldown;
		bool showingLowPower;

		public WithSuperweaponChargeOverlay(Actor self, WithSuperweaponChargeOverlayInfo info)
			: base(info)
		{
			var rs = self.Trait<RenderSprites>();
			var image = rs.GetImage(self);
			overlay = new Animation(self.World, image, () => IsTraitPaused && string.IsNullOrEmpty(info.LowPowerSequence));

			var initialSeq = !string.IsNullOrEmpty(info.IdleSequence)
				? info.IdleSequence
				: info.ReadySequence ?? info.OpenSequence ?? info.FireSequence;

			if (!string.IsNullOrEmpty(initialSeq) && overlay.HasSequence(initialSeq))
				overlay.PlayRepeating(RenderSprites.NormalizeSequence(overlay, self.GetDamageState(), initialSeq));

			rs.Add(new AnimationWithOffset(
				overlay,
				null,
				() => IsHidden,
				p => RenderUtils.ZOffsetFromCenter(self, p, info.ZOffset)));
		}

		bool IsHidden => IsTraitDisabled || (stage == ChargeStage.Idle && !showingLowPower && string.IsNullOrEmpty(Info.IdleSequence));

		protected override void Created(Actor self)
		{
			manager = self.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
			base.Created(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			manager = newOwner.PlayerActor.TraitOrDefault<SupportPowerManager>();
			SetStage(self, ChargeStage.Idle, playSound: false);
		}

		void INotifySupportPower.Charged(Actor self) { }

		void INotifySupportPower.Activated(Actor self, string orderName)
		{
			if (IsTraitDisabled || !string.Equals(orderName, Info.OrderName, StringComparison.Ordinal))
				return;

			if (Info.FireDelay > 0)
				pendingFireDelay = Info.FireDelay;
			else
				TriggerFireAnimation(self);
		}

		void TriggerFireAnimation(Actor self)
		{
			pendingFireDelay = -1;
			showingLowPower = false;

			if (!string.IsNullOrEmpty(Info.FireSequence) && overlay.HasSequence(Info.FireSequence))
			{
				stage = ChargeStage.Firing;
				var seq = RenderSprites.NormalizeSequence(overlay, self.GetDamageState(), Info.FireSequence);
				overlay.PlayThen(seq, () => SetStage(self, ChargeStage.Idle, playSound: false));
			}
			else
			{
				SetStage(self, ChargeStage.Idle, playSound: false);
			}
		}

		void SetStage(Actor self, ChargeStage newStage, bool playSound)
		{
			stage = newStage;
			showingLowPower = false;
			var damageState = self.GetDamageState();

			switch (newStage)
			{
				case ChargeStage.Idle:
					if (!string.IsNullOrEmpty(Info.IdleSequence) && overlay.HasSequence(Info.IdleSequence))
						overlay.PlayRepeating(RenderSprites.NormalizeSequence(overlay, damageState, Info.IdleSequence));
					break;

				case ChargeStage.Opening:
					if (playSound && !string.IsNullOrEmpty(Info.OpenSound) && self.IsInWorld && !self.IsDead)
					{
						var localPlayer = self.World.LocalPlayer;
						if (localPlayer == null || !self.World.FogObscures(self))
							Game.Sound.Play(SoundType.World, Info.OpenSound, self.CenterPosition);
					}

					if (!string.IsNullOrEmpty(Info.OpenSequence) && overlay.HasSequence(Info.OpenSequence))
					{
						var openSeq = RenderSprites.NormalizeSequence(overlay, damageState, Info.OpenSequence);
						overlay.PlayThen(openSeq, () =>
						{
							if (stage == ChargeStage.Opening)
								SetStage(self, ChargeStage.Ready, playSound: false);
						});
					}
					else
					{
						SetStage(self, ChargeStage.Ready, playSound: false);
					}

					break;

				case ChargeStage.Ready:
					readySoundCooldown = 0;
					if (!string.IsNullOrEmpty(Info.ReadySequence) && overlay.HasSequence(Info.ReadySequence))
						overlay.PlayRepeating(RenderSprites.NormalizeSequence(overlay, damageState, Info.ReadySequence));
					break;
			}
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed)
				return;

			if (pendingFireDelay > 0)
			{
				pendingFireDelay--;
				if (pendingFireDelay == 0)
					TriggerFireAnimation(self);
				return;
			}

			if (stage == ChargeStage.Firing)
				return;

			if (IsTraitPaused)
			{
				if (!showingLowPower && !string.IsNullOrEmpty(Info.LowPowerSequence) && overlay.HasSequence(Info.LowPowerSequence))
				{
					showingLowPower = true;
					overlay.PlayRepeating(RenderSprites.NormalizeSequence(overlay, self.GetDamageState(), Info.LowPowerSequence));
				}

				return;
			}

			if (showingLowPower)
			{
				showingLowPower = false;
				SetStage(self, stage, playSound: false);
			}

			if (manager == null || !manager.Powers.TryGetValue(Info.OrderName, out var instance) || instance.Disabled)
			{
				if (stage != ChargeStage.Idle)
					SetStage(self, ChargeStage.Idle, playSound: false);
				return;
			}

			var shouldBeArmed = instance.Active && (instance.Ready || instance.RemainingTicks <= Info.ChargedAnimTicks);
			if (shouldBeArmed && stage == ChargeStage.Idle)
				SetStage(self, ChargeStage.Opening, playSound: true);
			else if (!shouldBeArmed && stage != ChargeStage.Idle)
				SetStage(self, ChargeStage.Idle, playSound: false);

			if (stage == ChargeStage.Ready && Info.ReadyLoopSounds.Length > 0 && Info.ReadyLoopInterval > 0)
			{
				if (readySoundCooldown > 0)
				{
					readySoundCooldown--;
				}
				else
				{
					readySoundCooldown = Info.ReadyLoopInterval;
					var localPlayer = self.World.LocalPlayer;
					if (localPlayer == null || !self.World.FogObscures(self))
						Game.Sound.Play(SoundType.World, Info.ReadyLoopSounds.Random(Game.CosmeticRandom), self.CenterPosition);
				}
			}
		}

		void INotifyDamageStateChanged.DamageStateChanged(Actor self, AttackInfo e)
		{
			if (overlay.CurrentSequence != null)
				overlay.ReplaceAnim(RenderSprites.NormalizeSequence(overlay, e.DamageState, overlay.CurrentSequence.Name));
		}
	}
}

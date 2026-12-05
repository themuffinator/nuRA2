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
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows Crazy Ivan / Chrono Ivan to attach a ticking timed bomb directly to this actor.")]
	public class IvanBombableInfo : ConditionalTraitInfo
	{
		[Desc("Sprite image rendered while a timed bomb is attached.")]
		public readonly string BombImage = "bombcurs";

		[SequenceReference(nameof(BombImage), allowNullImage: true)]
		[Desc("Sprite sequence rendered while a timed bomb is attached.")]
		public readonly string BombSequence = "idle";

		[PaletteReference]
		public readonly string BombPalette = "mouse";

		[Desc("World-space offset for the attached bomb icon.")]
		public readonly WVec BombOffset = new(0, 0, 512);

		[Desc("Sound played periodically while the bomb is ticking.")]
		public readonly string TickSound = "icraloop.wav";

		[Desc("Interval in ticks between bomb tick sounds during normal countdown.")]
		public readonly int TickSoundInterval = 30;

		[Desc("Remaining ticks threshold below which the bomb blinks and ticks rapidly.")]
		public readonly int FastTickThreshold = 100;

		[Desc("Sound played when an Engineer defuses the bomb.")]
		public readonly string DefuseSound = "gdefuse.wav";

		[Desc("Color of the bomb fuse countdown bar.")]
		public readonly Color FuseBarColor = Color.FromArgb(255, 255, 64, 32);

		public override object Create(ActorInitializer init) { return new IvanBombable(init.Self, this); }
	}

	public class IvanBombable : ConditionalTrait<IvanBombableInfo>,
		ITick, ISync, IRender, ISelectionBar, INotifyKilled
	{
		readonly Actor self;
		Animation bombAnim;
		WeaponInfo detonationWeapon;
		Player bomberOwner;
		int[] bomberDamageModifiers = [];
		TemporalErasable temporal;
		int soundCooldown;

		public Actor Bomber { get; private set; }

		[VerifySync]
		public int RemainingTicks { get; private set; }

		[VerifySync]
		int totalTicks;

		public bool HasBomb => RemainingTicks > 0 && detonationWeapon != null;

		public IvanBombable(Actor self, IvanBombableInfo info)
			: base(info)
		{
			this.self = self;
		}

		protected override void Created(Actor self)
		{
			temporal = self.TraitOrDefault<TemporalErasable>();
			base.Created(self);
		}

		public bool AttachBomb(Actor attacker, WeaponInfo explosionWeapon, int delay)
		{
			if (IsTraitDisabled || HasBomb || self.IsDead || self.Disposed || !self.IsInWorld || explosionWeapon == null || delay <= 0)
				return false;

			if (self.TraitOrDefault<BridgeHut>() is IDemolishable bridgeHutDemolishable && !bridgeHutDemolishable.IsValidTarget(self, attacker))
				return false;

			Bomber = attacker;
			bomberOwner = attacker?.Owner;
			bomberDamageModifiers = attacker != null && !attacker.Disposed
				? attacker.TraitsImplementing<IFirepowerModifier>().Select(m => m.GetFirepowerModifier()).ToArray()
				: [];
			detonationWeapon = explosionWeapon;
			totalTicks = delay;
			RemainingTicks = delay;
			soundCooldown = 0;

			if (Game.Renderer != null && !string.IsNullOrEmpty(Info.BombImage) && !string.IsNullOrEmpty(Info.BombSequence)
				&& self.World.Map.Sequences.Images.Contains(Info.BombImage)
				&& self.World.Map.Sequences.HasSequence(Info.BombImage, Info.BombSequence))
			{
				bombAnim = new Animation(self.World, Info.BombImage);
				bombAnim.PlayRepeating(Info.BombSequence);
			}

			return true;
		}

		public bool Defuse(Actor defuser)
		{
			if (!HasBomb)
				return false;

			ClearBomb();

			if (!string.IsNullOrEmpty(Info.DefuseSound))
				Game.Sound.Play(SoundType.World, Info.DefuseSound, self.CenterPosition);

			return true;
		}

		void ClearBomb()
		{
			RemainingTicks = 0;
			totalTicks = 0;
			detonationWeapon = null;
			Bomber = null;
			bomberOwner = null;
			bomberDamageModifiers = [];
			bombAnim = null;
		}

		void Detonate(Actor self)
		{
			if (detonationWeapon == null || self.World.Disposing)
				return;

			var weapon = detonationWeapon;
			var sourceActor = Bomber != null && !Bomber.Disposed && Bomber.Owner == bomberOwner ? Bomber : bomberOwner?.PlayerActor ?? self;
			var modifiers = bomberDamageModifiers;
			var pos = self.CenterPosition;

			// Clear before impact so detonation killing self cannot recurse
			ClearBomb();

			var target = Target.FromPos(pos);
			var args = new WarheadArgs
			{
				Weapon = weapon,
				Source = pos,
				SourceActor = sourceActor,
				WeaponTarget = target,
				ImpactPosition = pos,
				DamageModifiers = modifiers
			};

			weapon.Impact(target, args);

			if (self.TraitOrDefault<BridgeHut>() is IDemolishable bridgeHutDemolishable && bridgeHutDemolishable.IsValidTarget(self, sourceActor))
				bridgeHutDemolishable.Demolish(self, sourceActor, 0, default);
		}

		void ITick.Tick(Actor self)
		{
			if (!HasBomb)
				return;

			// Temporal stasis freezes the bomb timer just like retail RA2
			if (temporal != null && temporal.IsFrozen)
				return;

			if (bombAnim != null)
			{
				bombAnim.Tick();
				if (RemainingTicks <= Info.FastTickThreshold)
					bombAnim.Tick();
			}

			if (self.IsInWorld && !string.IsNullOrEmpty(Info.TickSound) && --soundCooldown <= 0)
			{
				Game.Sound.Play(SoundType.World, Info.TickSound, self.CenterPosition);
				soundCooldown = RemainingTicks <= Info.FastTickThreshold
					? Math.Max(1, Info.TickSoundInterval / 2)
					: Info.TickSoundInterval;
			}

			if (--RemainingTicks <= 0)
				Detonate(self);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (HasBomb)
				Detonate(self);
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (!HasBomb || bombAnim == null)
				return [];

			var palette = wr.Palette(Info.BombPalette);
			return bombAnim.Render(self.CenterPosition + Info.BombOffset, WVec.Zero, 2047, palette);
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			return [];
		}

		float ISelectionBar.GetValue()
		{
			if (!HasBomb || totalTicks <= 0)
				return 0f;

			return (float)RemainingTicks / totalTicks;
		}

		Color ISelectionBar.GetColor() { return Info.FuseBarColor; }
		bool ISelectionBar.DisplayWhenEmpty => false;
	}
}

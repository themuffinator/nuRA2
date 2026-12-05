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
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows parasites such as Terror Drones (vehicles) or Giant Squids (ships) to latch onto and damage this actor.")]
	public class ParasiteableInfo : ConditionalTraitInfo, Requires<HealthInfo>
	{
		[Desc("Parasite types accepted by this actor (e.g. TerrorDrone, GiantSquid).")]
		public readonly HashSet<string> AcceptedTypes = [];

		[GrantedConditionReference]
		[Desc("Condition granted while a parasite is attached to this actor.")]
		public readonly string ParasitizedCondition = "parasitized";

		[Desc("If true, healing this actor from an external repair source (Service Depot, Tech Outpost, Repair IFV) kills and purges the parasite.")]
		public readonly bool PurgeOnRepair = true;

		[Desc("Cumulative non-parasite external damage required to force a grappling parasite (Giant Squid) to release. 0 disables.")]
		public readonly int SuppressionThreshold = 0;

		[Desc("Color of the parasite status selection bar.")]
		public readonly Color BarColor = Color.FromArgb(255, 255, 140, 0);

		public override object Create(ActorInitializer init) { return new Parasiteable(init.Self, this); }
	}

	public class Parasiteable : ConditionalTrait<ParasiteableInfo>,
		ITick, ISync, ISpeedModifier, IRender, IVoxelOrientationModifier, INotifyDamage, INotifyKilled, INotifyActorDisposing
	{
		static readonly Damage ProbeDamage = new(1);

		readonly Actor self;
		int damagePerTick;
		int damageInterval;
		int speedModifier = 100;
		bool paralyze;
		bool surviveExternalKill;
		BitSet<DamageType> damageTypes;
		string tickSound;
		string tickEffectImage;
		string tickEffectSequence;
		string tickEffectPalette;
		string overlayImage;
		string overlaySequence;
		string overlayPullSequence;
		string overlayPalette;
		bool overlayIsPlayerPalette;
		bool rockHost;
		bool inPullPhase;
		int grappleTicks;
		Animation overlayAnim;
		TemporalErasable temporal;
		Health selfHealth;
		IFacing selfFacing;
		IPositionable parasitePositionable;

		int parasitizedToken = Actor.InvalidConditionToken;

		[VerifySync]
		int tickCountdown;

		[VerifySync]
		int suppressionDamage;

		[VerifySync]
		public bool IsParasitized => Parasite != null;

		public Actor Parasite { get; private set; }
		public string ParasiteType { get; private set; }

		public Parasiteable(Actor self, ParasiteableInfo info)
			: base(info)
		{
			this.self = self;
		}

		protected override void Created(Actor self)
		{
			temporal = self.TraitOrDefault<TemporalErasable>();
			selfHealth = self.TraitOrDefault<Health>();
			selfFacing = self.TraitOrDefault<IFacing>();
			base.Created(self);
		}

		public bool CanAcceptParasite(string type)
		{
			if (IsTraitDisabled || IsParasitized || self.IsDead || self.Disposed || !self.IsInWorld)
				return false;

			if (temporal != null && temporal.IsFrozen)
				return false;

			return Info.AcceptedTypes.Contains(type);
		}

		bool IsInvulnerableTo(Actor attacker)
		{
			foreach (var mod in self.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(attacker, ProbeDamage) <= 0)
					return true;

			return false;
		}

		public bool AttachParasite(
			Actor attacker,
			string type,
			int damage,
			int interval,
			int speedMod,
			bool paralyzeTarget,
			bool surviveHostExternalKill,
			BitSet<DamageType> dmgTypes,
			string sound,
			string effectImage,
			string effectSequence,
			string effectPalette,
			string attachOverlayImage,
			string attachOverlaySequence,
			string attachOverlayPalette,
			string attachOverlayGrabSequence = null,
			string attachOverlayPullSequence = null,
			bool attachOverlayIsPlayerPalette = false,
			bool rockHostShip = false)
		{
			if (!CanAcceptParasite(type) || attacker == null || attacker.IsDead || attacker.Disposed || !attacker.IsInWorld
				|| IsInvulnerableTo(attacker))
				return false;

			// Guard against same-tick double-attach before FrameEnd removes the parasite from the world.
			foreach (var tp in self.World.ActorsWithTrait<Parasiteable>())
			{
				if (tp.Trait.Parasite == attacker)
					return false;
			}

			Parasite = attacker;
			parasitePositionable = attacker.TraitOrDefault<IPositionable>();
			ParasiteType = type;
			damagePerTick = Math.Max(1, damage);
			damageInterval = Math.Max(1, interval);
			speedModifier = Math.Clamp(speedMod, 0, 100);
			paralyze = paralyzeTarget;
			surviveExternalKill = surviveHostExternalKill;
			damageTypes = dmgTypes;
			tickSound = sound;
			tickEffectImage = effectImage;
			tickEffectSequence = effectSequence;
			tickEffectPalette = effectPalette;
			overlayImage = attachOverlayImage;
			overlaySequence = attachOverlaySequence;
			overlayPullSequence = attachOverlayPullSequence;
			overlayPalette = attachOverlayPalette;
			overlayIsPlayerPalette = attachOverlayIsPlayerPalette;
			rockHost = rockHostShip;
			inPullPhase = false;
			grappleTicks = 0;
			tickCountdown = 1;
			suppressionDamage = 0;

			if (Game.Renderer != null && !string.IsNullOrEmpty(overlayImage)
				&& self.World.Map.Sequences.HasImage(overlayImage))
			{
				var hasGrab = !string.IsNullOrEmpty(attachOverlayGrabSequence)
					&& self.World.Map.Sequences.HasSequence(overlayImage, attachOverlayGrabSequence);
				var hasMain = !string.IsNullOrEmpty(overlaySequence)
					&& self.World.Map.Sequences.HasSequence(overlayImage, overlaySequence);

				if (hasGrab || hasMain)
				{
					overlayAnim = new Animation(self.World, overlayImage, () => selfFacing?.Facing ?? WAngle.Zero);
					if (hasGrab && hasMain)
					{
						var mainSeq = overlaySequence;
						overlayAnim.PlayThen(attachOverlayGrabSequence, () =>
						{
							if (overlayAnim != null && !string.IsNullOrEmpty(mainSeq))
								overlayAnim.PlayRepeating(mainSeq);
						});
					}
					else if (hasMain)
					{
						overlayAnim.PlayRepeating(overlaySequence);
					}
					else
					{
						overlayAnim.PlayRepeating(attachOverlayGrabSequence);
					}
				}
			}

			if (parasitizedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.ParasitizedCondition))
				parasitizedToken = self.GrantCondition(Info.ParasitizedCondition);

			if (paralyze)
				self.CancelActivity();

			attacker.CancelActivity();
			self.World.AddFrameEndTask(w =>
			{
				if (!w.Disposing && Parasite == attacker && !attacker.Disposed && !attacker.IsDead && attacker.IsInWorld)
					w.Remove(attacker);
			});

			return true;
		}

		public bool PurgeParasite(bool killParasite, Actor purgedBy, int releaseDamage = 0)
		{
			if (!IsParasitized)
				return false;

			var p = Parasite;
			ClearState();

			if (p == null || p.Disposed)
				return true;

			if (killParasite)
			{
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing && !p.Disposed && !p.IsDead)
						p.Kill(purgedBy ?? self);
				});
			}
			else
			{
				EmergeParasite(p, purgedBy, releaseDamage);
			}

			return true;
		}

		void EmergeParasite(Actor p, Actor damager = null, int damageOnRelease = 0)
		{
			if (p == null || p.Disposed || p.IsDead)
				return;

			var hostLocation = self.Location;
			var spawnPos = self.CenterPosition;

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || p.Disposed || p.IsDead)
					return;

				p.CancelActivity();
				var pos = p.TraitOrDefault<IPositionable>();
				var exitCell = ChooseExitCell(w, hostLocation, pos);
				if (pos != null && exitCell != null)
				{
					var sub = pos.GetAvailableSubCell(exitCell.Value);
					if (sub != SubCell.Invalid)
					{
						pos.SetPosition(p, exitCell.Value, sub);
						pos.SetCenterPosition(p, w.Map.CenterOfCell(exitCell.Value));
					}
					else
					{
						if (w.Map.Contains(hostLocation))
							pos.SetPosition(p, hostLocation, SubCell.Any);
						pos.SetCenterPosition(p, spawnPos);
					}
				}
				else if (pos != null)
				{
					if (w.Map.Contains(hostLocation))
						pos.SetPosition(p, hostLocation, SubCell.Any);
					pos.SetCenterPosition(p, spawnPos);
				}

				if (!p.IsInWorld)
					w.Add(p);

				if (damageOnRelease > 0)
					p.InflictDamage(damager ?? self, new Damage(damageOnRelease));
			});
		}

		static CPos? ChooseExitCell(World world, CPos hostLocation, IPositionable pos)
		{
			if (pos == null)
				return hostLocation;

			if (pos.CanEnterCell(hostLocation))
				return hostLocation;

			foreach (var cell in world.Map.FindTilesInAnnulus(hostLocation, 1, 4))
				if (pos.CanEnterCell(cell))
					return cell;

			return hostLocation;
		}

		void ClearState()
		{
			Parasite = null;
			parasitePositionable = null;
			ParasiteType = null;
			damagePerTick = 0;
			damageInterval = 0;
			speedModifier = 100;
			paralyze = false;
			surviveExternalKill = false;
			overlayAnim = null;
			overlayPullSequence = null;
			overlayIsPlayerPalette = false;
			rockHost = false;
			inPullPhase = false;
			grappleTicks = 0;
			tickCountdown = 0;
			suppressionDamage = 0;

			if (parasitizedToken != Actor.InvalidConditionToken)
				parasitizedToken = self.RevokeCondition(parasitizedToken);
		}

		void ITick.Tick(Actor self)
		{
			if (!IsParasitized || self.IsDead || self.Disposed)
				return;

			if (Parasite.IsDead || Parasite.Disposed)
			{
				ClearState();
				return;
			}

			// Keep parasite coordinates synchronized with host
			parasitePositionable?.SetCenterPosition(Parasite, self.CenterPosition);

			// Temporal stasis pauses parasite damage
			if (IsTraitDisabled || (temporal != null && temporal.IsFrozen))
				return;

			grappleTicks++;

			if (overlayAnim != null)
			{
				if (!inPullPhase && !string.IsNullOrEmpty(overlayPullSequence)
					&& selfHealth != null && selfHealth.MaxHP > 0 && selfHealth.HP * 100 <= selfHealth.MaxHP * 35
					&& self.World.Map.Sequences.HasSequence(overlayImage, overlayPullSequence))
				{
					overlayAnim.PlayRepeating(overlayPullSequence);
					inPullPhase = true;
				}

				overlayAnim.Tick();
			}

			if (paralyze && self.CurrentActivity != null)
				self.CancelActivity();

			if (--tickCountdown > 0)
				return;

			tickCountdown = damageInterval;

			if (!string.IsNullOrEmpty(tickSound))
				Game.Sound.Play(SoundType.World, tickSound, self.CenterPosition);

			if (Game.Renderer != null && !string.IsNullOrEmpty(tickEffectSequence)
				&& self.World.Map.Sequences.HasImage(tickEffectImage)
				&& self.World.Map.Sequences.HasSequence(tickEffectImage, tickEffectSequence))
			{
				var pos = self.CenterPosition;
				var img = tickEffectImage;
				var seq = tickEffectSequence;
				var pal = tickEffectPalette ?? "effect";
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(pos, w, img, seq, pal));
				});
			}

			self.InflictDamage(Parasite, new Damage(damagePerTick, damageTypes));
		}

		int ISpeedModifier.GetSpeedModifier()
		{
			if (!IsParasitized)
				return 100;

			return paralyze ? 0 : speedModifier;
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (!IsParasitized)
				return;

			// External repair (Service Depot, Tech Outpost, Repair IFV) kills and removes Terror Drones
			if (Info.PurgeOnRepair && e.Damage.Value < 0 && e.Attacker != null && e.Attacker != self)
			{
				PurgeParasite(killParasite: true, purgedBy: e.Attacker);
				return;
			}

			// Retail Giant Squid suppression: external non-parasite damage above SuppressionThreshold forces the squid to release its grip
			if (Info.SuppressionThreshold > 0 && paralyze && e.Damage.Value > 0 && e.Attacker != Parasite)
			{
				suppressionDamage += e.Damage.Value;
				if (suppressionDamage >= Info.SuppressionThreshold)
					PurgeParasite(killParasite: false, purgedBy: e.Attacker);
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (!IsParasitized)
				return;

			var p = Parasite;
			var killedByParasite = e.Attacker == p;
			var shouldSurvive = killedByParasite || surviveExternalKill;

			ClearState();

			if (shouldSurvive)
				EmergeParasite(p);
			else if (p != null && !p.Disposed && !p.IsDead)
				p.Kill(e.Attacker ?? self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (!IsParasitized)
				return;

			var p = Parasite;
			ClearState();
			if (p != null && !p.Disposed)
				p.Dispose();
		}

		WRot IVoxelOrientationModifier.ModifyVoxelOrientation(Actor self, in WRot orientation)
		{
			if (!IsParasitized || !rockHost)
				return orientation;

			var phase = new WAngle((grappleTicks * 1024 / 40) & 1023);
			var rollDelta = new WAngle(phase.Sin() * 48 / 1024);
			var pitchDelta = new WAngle((inPullPhase ? -40 : 0) + phase.Cos() * 18 / 1024);
			return new WRot(orientation.Roll + rollDelta, orientation.Pitch + pitchDelta, orientation.Yaw);
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (!IsParasitized || overlayAnim == null)
				return [];

			var paletteName = overlayIsPlayerPalette && Parasite != null
				? (string.IsNullOrEmpty(overlayPalette) ? "player" : overlayPalette) + Parasite.Owner.InternalName
				: (string.IsNullOrEmpty(overlayPalette) ? "effect" : overlayPalette);
			var palette = wr.Palette(paletteName);
			return overlayAnim.Render(self.CenterPosition, WVec.Zero, 1024, palette);
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			return [];
		}
	}
}

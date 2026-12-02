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

		[Desc("Color of the parasite status selection bar.")]
		public readonly Color BarColor = Color.FromArgb(255, 255, 140, 0);

		public override object Create(ActorInitializer init) { return new Parasiteable(init.Self, this); }
	}

	public class Parasiteable : ConditionalTrait<ParasiteableInfo>,
		ITick, ISync, ISpeedModifier, IRender, INotifyDamage, INotifyKilled, INotifyActorDisposing
	{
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
		string overlayPalette;
		Animation overlayAnim;
		TemporalErasable temporal;

		int parasitizedToken = Actor.InvalidConditionToken;

		[VerifySync]
		int tickCountdown;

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
			base.Created(self);
		}

		public bool CanAcceptParasite(string type)
		{
			if (IsTraitDisabled || IsParasitized || self.IsDead || self.Disposed)
				return false;

			return Info.AcceptedTypes.Contains(type);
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
			string attachOverlayPalette)
		{
			if (!CanAcceptParasite(type) || attacker == null || attacker.IsDead || attacker.Disposed)
				return false;

			Parasite = attacker;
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
			overlayPalette = attachOverlayPalette;
			tickCountdown = 1;

			if (!string.IsNullOrEmpty(overlayImage) && !string.IsNullOrEmpty(overlaySequence)
				&& self.World.Map.Sequences.HasSequence(overlayImage, overlaySequence))
			{
				overlayAnim = new Animation(self.World, overlayImage);
				overlayAnim.PlayRepeating(overlaySequence);
			}

			if (parasitizedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.ParasitizedCondition))
				parasitizedToken = self.GrantCondition(Info.ParasitizedCondition);

			if (paralyze)
				self.CancelActivity();

			attacker.CancelActivity();
			self.World.AddFrameEndTask(w =>
			{
				if (!attacker.Disposed && attacker.IsInWorld)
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
					if (!p.Disposed && !p.IsDead)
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

			var exitCell = ChooseExitCell(p);
			var spawnPos = self.CenterPosition;

			self.World.AddFrameEndTask(w =>
			{
				if (p.Disposed || p.IsDead)
					return;

				p.CancelActivity();
				var pos = p.TraitOrDefault<IPositionable>();
				if (pos != null && exitCell != null)
				{
					var sub = pos.GetAvailableSubCell(exitCell.Value);
					pos.SetPosition(p, exitCell.Value, sub);
					pos.SetCenterPosition(p, w.Map.CenterOfCell(exitCell.Value));
				}
				else
				{
					pos?.SetCenterPosition(p, spawnPos);
				}

				if (!p.IsInWorld)
					w.Add(p);

				if (damageOnRelease > 0)
					p.InflictDamage(damager ?? self, new Damage(damageOnRelease));
			});
		}

		CPos? ChooseExitCell(Actor p)
		{
			var pos = p.TraitOrDefault<IPositionable>();
			if (pos == null)
				return self.Location;

			if (pos.CanEnterCell(self.Location))
				return self.Location;

			foreach (var cell in self.World.Map.FindTilesInAnnulus(self.Location, 1, 4))
				if (pos.CanEnterCell(cell))
					return cell;

			return self.Location;
		}

		void ClearState()
		{
			Parasite = null;
			ParasiteType = null;
			damagePerTick = 0;
			damageInterval = 0;
			speedModifier = 100;
			paralyze = false;
			surviveExternalKill = false;
			overlayAnim = null;
			tickCountdown = 0;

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
			var pPos = Parasite.TraitOrDefault<IPositionable>();
			pPos?.SetCenterPosition(Parasite, self.CenterPosition);

			// Temporal stasis pauses parasite damage
			if (temporal != null && temporal.IsErasing)
				return;

			overlayAnim?.Tick();

			if (paralyze && self.CurrentActivity != null)
				self.CancelActivity();

			if (--tickCountdown > 0)
				return;

			tickCountdown = damageInterval;

			if (!string.IsNullOrEmpty(tickSound))
				Game.Sound.Play(SoundType.World, tickSound, self.CenterPosition);

			if (!string.IsNullOrEmpty(tickEffectImage) && !string.IsNullOrEmpty(tickEffectSequence)
				&& self.World.Map.Sequences.HasSequence(tickEffectImage, tickEffectSequence))
			{
				var pos = self.CenterPosition;
				var img = tickEffectImage;
				var seq = tickEffectSequence;
				var pal = tickEffectPalette ?? "effect";
				self.World.AddFrameEndTask(w => w.Add(new SpriteEffect(pos, w, img, seq, pal)));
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
				PurgeParasite(killParasite: true, purgedBy: e.Attacker);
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

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (!IsParasitized || overlayAnim == null)
				yield break;

			var palette = wr.Palette(string.IsNullOrEmpty(overlayPalette) ? "effect" : overlayPalette);
			foreach (var r in overlayAnim.Render(self.CenterPosition, WVec.Zero, 1024, palette))
				yield return r;
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			yield break;
		}
	}
}

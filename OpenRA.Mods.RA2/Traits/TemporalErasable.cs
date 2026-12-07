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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this actor to be frozen in time and erased from existence by temporal weapons such as the Chrono Legionnaire.")]
	public class TemporalErasableInfo : ConditionalTraitInfo, Requires<HealthInfo>
	{
		[GrantedConditionReference]
		[Desc("Optional condition granted while this actor is being temporally erased.")]
		public readonly string ErasingCondition = null;

		[GrantedConditionReference]
		[Desc("Optional additional freeze condition granted while erasing (e.g. chronodisable to pause Mobile/Attack).")]
		public readonly string FreezeCondition = null;

		[Desc("Multiplier applied to MaxHP to calculate total temporal warp resistance.")]
		public readonly int ScaleFactor = 10;

		[Desc("Warp points recovered per tick once all temporal beams stop hitting this actor. Set to 0 for instant reset.")]
		public readonly int RecoveryPerTick = 0;

		[Desc("Color tint rendered over the actor while it is being temporally erased.")]
		public readonly Color OverlayColor = Color.FromArgb(140, 128, 224, 255);

		[Desc("Color of the temporal erasure progress selection bar.")]
		public readonly Color BarColor = Color.FromArgb(255, 96, 224, 255);

		[Desc("Sound played when this actor is completely erased from time.")]
		public readonly string EraseSound = "ichrkill.wav";

		[Desc("Sprite image played when this actor is completely erased.")]
		public readonly string EraseEffectImage = "chrono";

		[SequenceReference(nameof(EraseEffectImage), allowNullImage: true)]
		[Desc("Sequence played when this actor is completely erased (retail WarpAway = WARPAWAY).")]
		public readonly string EraseEffectSequence = "warpaway";

		[SequenceReference(nameof(EraseEffectImage), allowNullImage: true)]
		[Desc("Fallback sequence played if EraseEffectSequence is unavailable.")]
		public readonly string FallbackEraseEffectSequence = "warpout";

		[PaletteReference]
		public readonly string EraseEffectPalette = "effect";

		[Desc("Maximum horizontal distance before a Chrono Legionnaire inside an open-topped transport",
			"(Battle Fortress) loses temporal lock (retail OpenToppedWarpDistance = 7).")]
		public readonly WDist OpenToppedWarpDistance = WDist.FromCells(7);

		[NotificationReference("Speech")]
		[Desc("EVA speech notification played when a harvester is temporally frozen by an enemy.")]
		public readonly string HarvesterAttackNotification = "OreMinerUnderAttack";

		[NotificationReference("Speech")]
		[Desc("EVA speech notification played when a building is temporally frozen by an enemy.")]
		public readonly string BuildingAttackNotification = "BaseAttack";

		[Desc("Cooldown in ticks between repeated temporal under-attack EVA notifications on this actor.")]
		public readonly int AttackNotificationCooldown = 250;

		public override object Create(ActorInitializer init) { return new TemporalErasable(init.Self, this); }
	}

	public class TemporalErasable : ConditionalTrait<TemporalErasableInfo>, ITick, ISync,
		IDamageModifier, ISpeedModifier, IRenderModifier, ISelectionBar
	{
		static readonly Damage ProbeDamage = new(1);

		sealed class BeamSource
		{
			public Actor Attacker;
			public TemporalErasable AttackerTemporal;
			public Passenger AttackerPassenger;
			public int PowerPerTick;
			public int RemainingHoldTicks;
		}

		readonly Actor self;
		readonly List<BeamSource> activeBeams = [];
		readonly Vector3 tint;
		readonly float alpha;

		IHealth health;
		int erasingToken = Actor.InvalidConditionToken;
		int freezeToken = Actor.InvalidConditionToken;
		int lastAttackNotificationTick = int.MinValue / 2;

		public int MaxWarp { get; private set; }

		[VerifySync]
		public int WarpRemaining { get; private set; }

		[VerifySync]
		public bool IsTemporallyErased { get; private set; }

		public bool IsErasing => activeBeams.Count > 0 && !IsTemporallyErased;
		public bool IsFrozen => IsErasing || IsTemporallyErased;

		public TemporalErasable(Actor self, TemporalErasableInfo info)
			: base(info)
		{
			this.self = self;
			var c = info.OverlayColor.ToVector4();
			tint = c.AsVector3();
			alpha = c.W;
		}

		protected override void Created(Actor self)
		{
			health = self.Trait<IHealth>();
			MaxWarp = Math.Max(1, health.MaxHP * Info.ScaleFactor);
			WarpRemaining = MaxWarp;
			base.Created(self);
		}

		bool IsExternallyInvulnerable(Actor attacker)
		{
			foreach (var mod in self.TraitsImplementing<IDamageModifier>())
			{
				if (ReferenceEquals(mod, this))
					continue;

				if (mod.GetDamageModifier(attacker, ProbeDamage) <= 0)
					return true;
			}

			return false;
		}

		public static void ReleaseBeamsFromAttacker(Actor attacker, Actor exceptVictim = null)
		{
			if (attacker == null || attacker.Disposed || attacker.World.Disposing)
				return;

			foreach (var tp in attacker.World.ActorsWithTrait<TemporalErasable>())
			{
				if (tp.Actor == exceptVictim || tp.Actor.Disposed)
					continue;

				tp.Trait.RemoveBeamFromAttacker(attacker);
			}
		}

		void RemoveBeamFromAttacker(Actor attacker)
		{
			if (activeBeams.Count == 0 || IsTemporallyErased)
				return;

			var removed = false;
			for (var i = activeBeams.Count - 1; i >= 0; i--)
			{
				if (activeBeams[i].Attacker == attacker)
				{
					activeBeams.RemoveAt(i);
					removed = true;
				}
			}

			if (removed && activeBeams.Count == 0)
			{
				ExitTemporalStasis();
				if (WarpRemaining < MaxWarp && Info.RecoveryPerTick <= 0)
					WarpRemaining = MaxWarp;
			}
		}

		public void ApplyTemporalBeam(Actor attacker, int powerPerTick, int holdTicks)
		{
			if (IsTraitDisabled || IsTemporallyErased || self.IsDead || self.Disposed || !self.IsInWorld
				|| attacker == null || attacker.Disposed || IsExternallyInvulnerable(attacker))
				return;

			if (powerPerTick <= 0 || holdTicks <= 0)
				return;

			// Retail TemporalClass::Fire: switching targets immediately releases any previous temporal lock held by this attacker.
			ReleaseBeamsFromAttacker(attacker, exceptVictim: self);

			var wasErasing = activeBeams.Count > 0;
			BeamSource existing = null;
			for (var i = 0; i < activeBeams.Count; i++)
			{
				if (activeBeams[i].Attacker == attacker)
				{
					existing = activeBeams[i];
					break;
				}
			}

			if (existing != null)
			{
				existing.PowerPerTick = Math.Max(existing.PowerPerTick, powerPerTick);
				existing.RemainingHoldTicks = Math.Max(existing.RemainingHoldTicks, holdTicks);
			}
			else
			{
				activeBeams.Add(new BeamSource
				{
					Attacker = attacker,
					AttackerTemporal = attacker.TraitOrDefault<TemporalErasable>(),
					AttackerPassenger = attacker.TraitOrDefault<Passenger>(),
					PowerPerTick = powerPerTick,
					RemainingHoldTicks = holdTicks
				});
			}

			EnterTemporalStasis(attacker, !wasErasing);
		}

		void EnterTemporalStasis(Actor attacker, bool isNewLock)
		{
			self.CancelActivity();

			if (erasingToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.ErasingCondition))
				erasingToken = self.GrantCondition(Info.ErasingCondition);

			if (freezeToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.FreezeCondition))
				freezeToken = self.GrantCondition(Info.FreezeCondition);

			if (!isNewLock)
				return;

			// Retail TemporalClass::Fire: freezing a mind controller immediately releases all mind-controlled slaves.
			self.TraitOrDefault<MindController>()?.ReleaseSlaves(self);

			// Retail TemporalClass::Fire: freezing a cloaked/submerged unit immediately decloaks it.
			self.TraitOrDefault<Cloak>()?.Uncloak();

			// Retail TemporalClass::Fire: freezing a Chrono Legionnaire immediately releases its own temporal target.
			ReleaseBeamsFromAttacker(self);

			// Retail TemporalClass::Fire: notify OreMinerUnderAttack / BaseAttack when an enemy locks a temporal beam on a harvester or building.
			if (attacker != null && !attacker.Disposed && self.Owner.RelationshipWith(attacker.Owner) == PlayerRelationship.Enemy
				&& self.World.WorldTick - lastAttackNotificationTick >= Info.AttackNotificationCooldown)
			{
				string notification = null;
				if (self.Info.HasTraitInfo<HarvesterInfo>() || self.Info.HasTraitInfo<SlaveMinerInfo>() || self.Info.HasTraitInfo<SlaveCarrierInfo>())
					notification = Info.HarvesterAttackNotification;
				else if (self.Info.HasTraitInfo<BuildingInfo>())
					notification = Info.BuildingAttackNotification;

				if (!string.IsNullOrEmpty(notification))
				{
					lastAttackNotificationTick = self.World.WorldTick;
					Game.Sound.PlayNotification(self.World.Map.Rules, self.Owner, "Speech", notification, self.Owner.Faction.InternalName);
				}
			}
		}

		void ExitTemporalStasis()
		{
			if (erasingToken != Actor.InvalidConditionToken)
				erasingToken = self.RevokeCondition(erasingToken);

			if (freezeToken != Actor.InvalidConditionToken)
				freezeToken = self.RevokeCondition(freezeToken);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTemporallyErased || self.IsDead || self.Disposed)
				return;

			if (IsTraitDisabled || !self.IsInWorld || (activeBeams.Count > 0 && IsExternallyInvulnerable(activeBeams[0].Attacker)))
			{
				if (activeBeams.Count > 0)
				{
					activeBeams.Clear();
					ExitTemporalStasis();
				}

				WarpRemaining = MaxWarp;
				return;
			}

			var totalPower = 0;
			for (var i = activeBeams.Count - 1; i >= 0; i--)
			{
				var beam = activeBeams[i];
				var attacker = beam.Attacker;
				var attackerActive = attacker != null && !attacker.IsDead && !attacker.Disposed
					&& (beam.AttackerTemporal == null || !beam.AttackerTemporal.IsFrozen);
				if (attackerActive && !attacker.IsInWorld)
				{
					// Support Chrono Legionnaires firing from inside an open-topped transport (e.g. Battle Fortress).
					// Retail YR OpenToppedWarpDistance = 7: break lock immediately if transport moves too far away.
					var transport = beam.AttackerPassenger?.Transport;
					var transportTemporal = transport != null && !transport.Disposed ? transport.TraitOrDefault<TemporalErasable>() : null;
					var withinOpenToppedRange = transport != null && (Info.OpenToppedWarpDistance <= WDist.Zero
						|| (transport.CenterPosition - self.CenterPosition).HorizontalLengthSquared <= Info.OpenToppedWarpDistance.LengthSquared);
					attackerActive = transport != null && !transport.IsDead && !transport.Disposed && transport.IsInWorld
						&& withinOpenToppedRange
						&& (transportTemporal == null || !transportTemporal.IsFrozen);
				}
				else if (attackerActive && attacker.IsInWorld)
				{
					var attackerMobile = attacker.TraitOrDefault<Mobile>();
					if (attackerMobile != null && attackerMobile.CurrentMovementTypes.HasMovementType(MovementType.Horizontal))
						attackerActive = false;
				}

				if (!attackerActive || beam.RemainingHoldTicks <= 0)
				{
					activeBeams.RemoveAt(i);
					continue;
				}

				beam.RemainingHoldTicks--;
				totalPower += beam.PowerPerTick;
			}

			var primaryKiller = activeBeams.Count > 0 ? activeBeams[0].Attacker : null;

			if (activeBeams.Count == 0)
			{
				ExitTemporalStasis();
				if (WarpRemaining < MaxWarp)
				{
					if (Info.RecoveryPerTick <= 0)
						WarpRemaining = MaxWarp;
					else
						WarpRemaining = Math.Min(MaxWarp, WarpRemaining + Info.RecoveryPerTick);
				}

				return;
			}

			// Keep target frozen while beams are active
			if (self.CurrentActivity != null)
				self.CancelActivity();

			WarpRemaining = Math.Max(0, WarpRemaining - totalPower);
			if (WarpRemaining <= 0)
				EraseFromTime(primaryKiller);
		}

		void EraseFromTime(Actor killer)
		{
			if (IsTemporallyErased)
				return;

			IsTemporallyErased = true;
			activeBeams.Clear();

			// Credit experience to the killer without invoking INotifyKilled death effects
			if (killer != null && !killer.Disposed && killer.Owner.RelationshipWith(self.Owner) != PlayerRelationship.Ally)
			{
				var valued = self.Info.TraitInfoOrDefault<ValuedInfo>();
				var givesExpInfo = self.Info.TraitInfoOrDefault<GivesExperienceInfo>();
				if (givesExpInfo != null)
				{
					var baseExp = givesExpInfo.Experience >= 0 ? givesExpInfo.Experience
						: valued != null ? valued.Cost : 0;

					if (baseExp > 0 && givesExpInfo.ValidRelationships.HasRelationship(killer.Owner.RelationshipWith(self.Owner)))
					{
						var victimMods = self.TraitsImplementing<IGivesExperienceModifier>().Select(m => m.GetGivesExperienceModifier());
						var scaledExp = Common.Util.ApplyPercentageModifiers(baseExp, victimMods);

						var recipient = GainsExperience.ResolveExperienceRecipient(killer);
						var killerExp = recipient?.TraitOrDefault<GainsExperience>();
						if (killerExp != null)
						{
							var killerMods = recipient.TraitsImplementing<IGainsExperienceModifier>()
								.Select(m => m.GetGainsExperienceModifier())
								.Append(givesExpInfo.ActorExperienceModifier);
							killerExp.GiveExperience(Common.Util.ApplyPercentageModifiers(scaledExp, killerMods));
						}

						killer.Owner.PlayerActor.TraitOrDefault<PlayerExperience>()
							?.GiveExperience(Common.Util.ApplyPercentageModifiers(scaledExp, [givesExpInfo.PlayerExperienceModifier]));
					}
				}
			}

			var pos = self.CenterPosition;
			if (!string.IsNullOrEmpty(Info.EraseSound))
				Game.Sound.Play(SoundType.World, Info.EraseSound, pos);

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				if (Game.Renderer != null && !string.IsNullOrEmpty(Info.EraseEffectImage)
					&& w.Map.Sequences.Images.Contains(Info.EraseEffectImage))
				{
					var eraseSeq = !string.IsNullOrEmpty(Info.EraseEffectSequence) && w.Map.Sequences.HasSequence(Info.EraseEffectImage, Info.EraseEffectSequence)
						? Info.EraseEffectSequence
						: Info.FallbackEraseEffectSequence;

					if (!string.IsNullOrEmpty(eraseSeq) && w.Map.Sequences.HasSequence(Info.EraseEffectImage, eraseSeq))
						w.Add(new SpriteEffect(pos, w, Info.EraseEffectImage, eraseSeq, Info.EraseEffectPalette));
				}

				if (!self.Disposed)
				{
					// Retail TemporalClass::Update: erasing a Slave Miner frees its active slaves to the erasing house.
					self.TraitOrDefault<SlaveMiner>()?.LiberateSlavesForTemporalErase(self, killer);
					self.TraitOrDefault<SlaveCarrier>()?.LiberateSlavesForTemporalErase(self, killer);

					// Dispose cargo and garrisoned occupants without dropping survivors or firing death warheads
					var cargo = self.TraitOrDefault<Cargo>();
					if (cargo != null)
					{
						while (!cargo.IsEmpty())
						{
							var passenger = cargo.Unload(self);
							passenger.Dispose();
						}
					}

					self.TraitOrDefault<Garrisonable>()?.DisposeOccupants();

					self.Dispose();
				}
			});
		}

		int IDamageModifier.GetDamageModifier(Actor attacker, Damage damage)
		{
			// Temporally frozen or erasing targets cannot be damaged, healed, or repaired
			if (IsFrozen && (damage == null || damage.Value != 0))
				return 0;

			return 100;
		}

		int ISpeedModifier.GetSpeedModifier()
		{
			return IsFrozen ? 0 : 100;
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (!IsErasing)
				return r;

			return RenderPhased(r);
		}

		IEnumerable<IRenderable> RenderPhased(IEnumerable<IRenderable> r)
		{
			var progress = 1f - (float)WarpRemaining / MaxWarp;
			var fadeAlpha = Math.Clamp(1f - progress * 0.65f, 0.25f, 1f);
			var overlayAlpha = Math.Clamp(alpha + progress * 0.35f, 0f, 0.9f);

			foreach (var a in r)
			{
				if (!a.IsDecoration && a is IModifyableRenderable ma)
				{
					yield return ma.WithAlpha(fadeAlpha);
					yield return ma.WithTint(tint, ma.TintModifiers | TintModifiers.ReplaceColor).WithAlpha(overlayAlpha);
				}
				else
				{
					yield return a;
				}
			}
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}

		float ISelectionBar.GetValue()
		{
			if (!IsErasing && WarpRemaining >= MaxWarp)
				return 0f;

			return (float)WarpRemaining / MaxWarp;
		}

		Color ISelectionBar.GetColor() { return Info.BarColor; }
		bool ISelectionBar.DisplayWhenEmpty => false;
	}
}

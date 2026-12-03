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
		[Desc("Sequence played when this actor is completely erased.")]
		public readonly string EraseEffectSequence = "warpout";

		[PaletteReference]
		public readonly string EraseEffectPalette = "effect";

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

		public void ApplyTemporalBeam(Actor attacker, int powerPerTick, int holdTicks)
		{
			if (IsTraitDisabled || IsTemporallyErased || self.IsDead || self.Disposed || !self.IsInWorld
				|| attacker == null || attacker.Disposed || IsExternallyInvulnerable(attacker))
				return;

			if (powerPerTick <= 0 || holdTicks <= 0)
				return;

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

			EnterTemporalStasis();
		}

		void EnterTemporalStasis()
		{
			self.CancelActivity();

			if (erasingToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.ErasingCondition))
				erasingToken = self.GrantCondition(Info.ErasingCondition);

			if (freezeToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.FreezeCondition))
				freezeToken = self.GrantCondition(Info.FreezeCondition);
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
					var transport = beam.AttackerPassenger?.Transport;
					var transportTemporal = transport != null && !transport.Disposed ? transport.TraitOrDefault<TemporalErasable>() : null;
					attackerActive = transport != null && !transport.IsDead && !transport.Disposed && transport.IsInWorld
						&& (transportTemporal == null || !transportTemporal.IsFrozen);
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

						var killerExp = killer.TraitOrDefault<GainsExperience>();
						if (killerExp != null)
						{
							var killerMods = killer.TraitsImplementing<IGainsExperienceModifier>()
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

				if (Game.Renderer != null && !string.IsNullOrEmpty(Info.EraseEffectImage) && !string.IsNullOrEmpty(Info.EraseEffectSequence)
					&& w.Map.Sequences.Images.Contains(Info.EraseEffectImage)
					&& w.Map.Sequences.HasSequence(Info.EraseEffectImage, Info.EraseEffectSequence))
					w.Add(new SpriteEffect(pos, w, Info.EraseEffectImage, Info.EraseEffectSequence, Info.EraseEffectPalette));

				if (!self.Disposed)
				{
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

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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	[Desc("Overrides the default Tooltip when this actor is disguised (aids in deceiving enemy players).")]
	sealed class DisguiseTooltipInfo : TooltipInfo, Requires<DisguiseInfo>
	{
		public override object Create(ActorInitializer init) { return new DisguiseTooltip(init.Self, this); }
	}

	sealed class DisguiseTooltip : ConditionalTrait<DisguiseTooltipInfo>, ITooltip
	{
		readonly Actor self;
		readonly Disguise disguise;

		public DisguiseTooltip(Actor self, DisguiseTooltipInfo info)
			: base(info)
		{
			this.self = self;
			disguise = self.Trait<Disguise>();
		}

		public ITooltipInfo TooltipInfo
		{
			get
			{
				var renderPlayer = self.World.RenderPlayer;
				var isAlliedViewer = renderPlayer == null || self.Owner.IsAlliedWith(renderPlayer);

				if (disguise.Disguised)
				{
					if (isAlliedViewer && disguise.ShowRealTooltipToAllies)
						return Info;

					return disguise.AsTooltipInfo ?? Info;
				}

				if (!isAlliedViewer && !disguise.IsRevealed && disguise.DefaultDisguiseTooltipInfo != null)
					return disguise.DefaultDisguiseTooltipInfo;

				return Info;
			}
		}

		public Player Owner
		{
			get
			{
				if (!disguise.Disguised || self.World.RenderPlayer == null || self.Owner.IsAlliedWith(self.World.RenderPlayer))
					return self.Owner;

				return disguise.AsPlayer;
			}
		}
	}

	[Flags]
	public enum RevealDisguiseType
	{
		None = 0,
		Attack = 1,
		Damaged = 2,
		Load = 4,
		Unload = 8,
		Infiltrate = 16,
		Demolish = 32,
		Move = 64,
	}

	[Desc("Provides access to the disguise command, which makes the actor appear to be another player's actor.")]
	public sealed class DisguiseInfo : TraitInfo
	{
		[VoiceReference]
		public readonly string Voice = "Action";

		[GrantedConditionReference]
		[Desc("The condition to grant to self while disguised.")]
		public readonly string DisguisedCondition = null;

		[Desc("Player relationships the owner of the disguise target needs.")]
		public readonly PlayerRelationship ValidRelationships = PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy;

		[Desc("Target types of actors that this actor disguise as.")]
		public readonly BitSet<TargetableType> TargetTypes = new("Disguise");

		[Desc("Triggers which cause the actor to drop it's disguise. Possible values: None, Attack, Damaged,",
			"Unload, Infiltrate, Demolish, Move.")]
		public readonly RevealDisguiseType RevealDisguiseOn = RevealDisguiseType.Attack;

		[ActorReference(dictionaryReference: LintDictionaryReference.Keys)]
		[Desc("Conditions to grant when disguised as specified actor.",
			"A dictionary of [actor id]: [condition].")]
		public readonly FrozenDictionary<string, string> DisguisedAsConditions = FrozenDictionary<string, string>.Empty;

		[CursorReference]
		[Desc("Cursor to display when hovering over a valid actor to disguise as.")]
		public readonly string Cursor = "ability";

		[Desc("World sounds played when this actor assumes a disguise.")]
		public readonly ImmutableArray<string> DisguiseSounds = [];

		[Desc("Allow enemy players hovering over this disguised actor to see an attack cursor (retail RA2=false, YR=true).")]
		public readonly bool AttackCursorOnDisguise = false;

		[Desc("Alpha applied to the disguised sprite when viewed by owners, allies, and observers (retail translucent Spy indicator).")]
		public readonly float DisguisedAlpha = 1f;

		[Desc("Show the actor's own tooltip name (e.g. Spy) instead of the disguised unit's name to owners, allies, and observers.")]
		public readonly bool ShowRealTooltipToAllies = false;

		[ActorReference(dictionaryReference: LintDictionaryReference.Values)]
		[Desc("Faction-keyed default disguise actor types shown to non-allies when not actively disguised (retail PermaDisguise).")]
		public readonly FrozenDictionary<string, string> DefaultDisguiseActors = FrozenDictionary<string, string>.Empty;

		[GrantedConditionReference]
		public IEnumerable<string> LinterConditions => DisguisedAsConditions.Values;

		public override object Create(ActorInitializer init) { return new Disguise(init.Self, this); }
	}

	public sealed class Disguise : IEffectiveOwner, IIssueOrder, IResolveOrder, IOrderVoice, INotifyAttack,
		INotifyDamage, INotifyLoadCargo, INotifyUnloadCargo, INotifyDemolition, INotifyInfiltration,
		INotifyOwnerChanged, ITick, ISync
	{
		public ActorInfo AsActor { get; private set; }
		public Player AsPlayer { get; private set; }
		public ITooltipInfo AsTooltipInfo { get; private set; }

		public bool Disguised => AsPlayer != null;
		public Player Owner => AsPlayer;
		bool IEffectiveOwner.AllowsManualAttackCursor => info.AttackCursorOnDisguise;
		bool IEffectiveOwner.PersistsManualAttackLock => info.AttackCursorOnDisguise;

		public float DisguisedAlpha => info.DisguisedAlpha;
		public bool ShowRealTooltipToAllies => info.ShowRealTooltipToAllies;
		public bool IsRevealed => revealedTicks > 0;
		public ActorInfo DefaultDisguiseActor { get; private set; }
		public ITooltipInfo DefaultDisguiseTooltipInfo { get; private set; }

		readonly Actor self;
		readonly DisguiseInfo info;

		int disguisedToken = Actor.InvalidConditionToken;
		int disguisedAsToken = Actor.InvalidConditionToken;
		CPos? lastPos;

		[VerifySync]
		int revealedTicks;

		public Disguise(Actor self, DisguiseInfo info)
		{
			this.self = self;
			this.info = info;

			AsActor = self.Info;
			RefreshDefaultDisguise();
		}

		void RefreshDefaultDisguise()
		{
			DefaultDisguiseActor = null;
			DefaultDisguiseTooltipInfo = null;

			if (info.DefaultDisguiseActors.Count == 0 || self.Owner?.Faction == null)
				return;

			if (!info.DefaultDisguiseActors.TryGetValue(self.Owner.Faction.InternalName, out var actorName)
				|| string.IsNullOrEmpty(actorName))
				return;

			if (!self.World.Map.Rules.Actors.TryGetValue(actorName.ToLowerInvariant(), out var actorInfo))
				return;

			DefaultDisguiseActor = actorInfo;
			DefaultDisguiseTooltipInfo = actorInfo.TraitInfos<ITooltipInfo>().FirstOrDefault(i => i is not ConditionalTraitInfo cti || cti.EnabledByDefault)
				?? actorInfo.TraitInfos<ITooltipInfo>().FirstOrDefault();
		}

		public bool CanDisguiseAs(Actor target)
		{
			return target != null && target != self && target.IsInWorld && !target.IsDead && !target.Disposed
				&& info.ValidRelationships.HasRelationship(self.Owner.RelationshipWith(target.Owner))
				&& info.TargetTypes.Overlaps(target.GetEnabledTargetTypes())
				&& target.TraitsImplementing<ITooltip>().FirstEnabledTraitOrDefault() != null;
		}

		public void Reveal(int duration)
		{
			if (Disguised)
				DisguiseAs(null);

			if (duration > revealedTicks)
				revealedTicks = duration;
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				yield return new DisguiseOrderTargeter(info);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == "Disguise")
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString == "Disguise")
			{
				var target = order.Target;
				if (target.Type == TargetType.Actor)
				{
					var targetActor = target.Actor;
					if (CanDisguiseAs(targetActor))
						DisguiseAs(targetActor);
					else
						DisguiseAs(null);
				}

				if (target.Type == TargetType.FrozenActor)
				{
					var frozen = target.FrozenActor;
					if (frozen != null
						&& info.ValidRelationships.HasRelationship(self.Owner.RelationshipWith(frozen.Owner))
						&& info.TargetTypes.Overlaps(frozen.Info.GetAllTargetTypes()))
						DisguiseAs(frozen.Info, frozen.Owner);
				}
			}
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == "Disguise" ? info.Voice : null;
		}

		public void DisguiseAs(Actor target)
		{
			var oldEffectiveActor = AsActor;
			var oldEffectiveOwner = AsPlayer;
			var oldDisguiseSetting = Disguised;

			if (target != null)
			{
				// Take the image of the target's disguise, if it exists.
				// E.g., SpyA is disguised as a rifle infantry. SpyB then targets SpyA. We should use the rifle infantry image.
				var targetDisguise = target.TraitOrDefault<Disguise>();
				if (targetDisguise != null && targetDisguise.Disguised)
				{
					// Don't disguise as yourself
					if (targetDisguise.AsActor.Name == self.Info.Name && targetDisguise.AsPlayer == self.Owner)
					{
						AsTooltipInfo = null;
						AsPlayer = null;
						AsActor = self.Info;
					}
					else
					{
						AsPlayer = targetDisguise.AsPlayer;
						AsActor = targetDisguise.AsActor;
						AsTooltipInfo = targetDisguise.AsTooltipInfo;
					}
				}
				else
				{
					// Don't disguise as yourself
					if (target.Info.Name == self.Info.Name && target.Owner == self.Owner)
					{
						AsTooltipInfo = null;
						AsPlayer = null;
						AsActor = self.Info;
					}
					else
					{
						var tooltip = target.TraitsImplementing<ITooltip>().FirstEnabledTraitOrDefault();
						if (tooltip == null)
							return;

						AsPlayer = tooltip.Owner;
						AsActor = target.Info;
						AsTooltipInfo = tooltip.TooltipInfo;
					}
				}
			}
			else
			{
				AsTooltipInfo = null;
				AsPlayer = null;
				AsActor = self.Info;
			}

			HandleDisguise(oldEffectiveActor, oldEffectiveOwner, oldDisguiseSetting);
		}

		public void DisguiseAs(ActorInfo actorInfo, Player newOwner)
		{
			var oldEffectiveActor = AsActor;
			var oldEffectiveOwner = AsPlayer;
			var oldDisguiseSetting = Disguised;

			if (actorInfo == null || newOwner == null || (actorInfo.Name == self.Info.Name && newOwner == self.Owner))
			{
				AsTooltipInfo = null;
				AsPlayer = null;
				AsActor = self.Info;
			}
			else
			{
				AsPlayer = newOwner;
				AsActor = actorInfo;
				AsTooltipInfo = actorInfo.TraitInfos<ITooltipInfo>().FirstOrDefault(i => i is not ConditionalTraitInfo cti || cti.EnabledByDefault)
					?? actorInfo.TraitInfos<ITooltipInfo>().FirstOrDefault();
			}

			HandleDisguise(oldEffectiveActor, oldEffectiveOwner, oldDisguiseSetting);
		}

		void HandleDisguise(ActorInfo oldEffectiveActor, Player oldEffectiveOwner, bool oldDisguiseSetting)
		{
			foreach (var t in self.TraitsImplementing<INotifyEffectiveOwnerChanged>())
				t.OnEffectiveOwnerChanged(self, oldEffectiveOwner, AsPlayer);

			if ((Disguised != oldDisguiseSetting || AsPlayer != oldEffectiveOwner) && self.IsInWorld && self.OccupiesSpace != null)
				self.World.ActorMap.UpdateOccupiedCells(self.OccupiesSpace);

			if (Disguised != oldDisguiseSetting)
			{
				if (Disguised && disguisedToken == Actor.InvalidConditionToken)
					disguisedToken = self.GrantCondition(info.DisguisedCondition);
				else if (!Disguised && disguisedToken != Actor.InvalidConditionToken)
					disguisedToken = self.RevokeCondition(disguisedToken);
			}

			if (Disguised && info.DisguiseSounds.Length > 0
				&& (AsActor != oldEffectiveActor || AsPlayer != oldEffectiveOwner)
				&& self.IsInWorld && !self.IsDead && !self.Disposed
				&& (self.Owner == self.World.LocalPlayer || !self.World.FogObscures(self)))
			{
				Game.Sound.Play(SoundType.World, info.DisguiseSounds.Random(Game.CosmeticRandom), self.CenterPosition);
			}

			if (AsActor != oldEffectiveActor)
			{
				if (disguisedAsToken != Actor.InvalidConditionToken)
					disguisedAsToken = self.RevokeCondition(disguisedAsToken);

				if (info.DisguisedAsConditions.TryGetValue(AsActor.Name, out var disguisedAsCondition))
					disguisedAsToken = self.GrantCondition(disguisedAsCondition);
			}
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			RefreshDefaultDisguise();

			// Avoid remaining disguised as the new owner (e.g. after being Mind Controlled by the faction we imitated).
			if (Disguised && AsPlayer == newOwner)
				DisguiseAs(null);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Attack))
				DisguiseAs(null);
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Damaged) && e.Damage.Value > 0)
				DisguiseAs(null);
		}

		void INotifyLoadCargo.Loading(Actor self)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Load))
				DisguiseAs(null);
		}

		void INotifyUnloadCargo.Unloading(Actor self)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Unload))
				DisguiseAs(null);
		}

		void INotifyDemolition.Demolishing(Actor self)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Demolish))
				DisguiseAs(null);
		}

		void INotifyInfiltration.Infiltrating(Actor self)
		{
			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Infiltrate))
				DisguiseAs(null);
		}

		void ITick.Tick(Actor self)
		{
			if (revealedTicks > 0)
				revealedTicks--;

			if (info.RevealDisguiseOn.HasFlag(RevealDisguiseType.Move) && lastPos != null && lastPos.Value != self.Location)
				DisguiseAs(null);

			lastPos = self.Location;
		}
	}

	sealed class DisguiseOrderTargeter : UnitOrderTargeter
	{
		readonly DisguiseInfo info;

		public DisguiseOrderTargeter(DisguiseInfo info)
			: base("Disguise", 7, info.Cursor, true, true)
		{
			this.info = info;
			ForceAttack = false;
		}

		public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
		{
			var relationship = self.Owner.RelationshipWith(target.Owner);
			if (!info.ValidRelationships.HasRelationship(relationship))
				return false;

			if (target.Equals(self))
				return false;

			if (target.TraitsImplementing<ITooltip>().FirstEnabledTraitOrDefault() == null)
				return false;

			return info.TargetTypes.Overlaps(target.GetEnabledTargetTypes());
		}

		public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
		{
			var relationship = self.Owner.RelationshipWith(target.Owner);
			if (!info.ValidRelationships.HasRelationship(relationship))
				return false;

			return info.TargetTypes.Overlaps(target.Info.GetAllTargetTypes());
		}
	}
}

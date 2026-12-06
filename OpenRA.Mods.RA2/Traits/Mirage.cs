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
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Tag trait for trees used as mirage.")]
	public class MirageTargetInfo : TraitInfo<MirageTarget> { }
	public class MirageTarget { }

	[Desc("Overrides the default Tooltip to aid in deceiving enemy players.")]
	sealed class MirageTooltipInfo : TooltipInfo, Requires<MirageInfo>
	{
		public override object Create(ActorInitializer init) { return new MirageTooltip(init.Self, this); }
	}

	sealed class MirageTooltip : ConditionalTrait<MirageTooltipInfo>, ITooltip
	{
		readonly Actor self;
		readonly Mirage mirage;

		public MirageTooltip(Actor self, MirageTooltipInfo info)
			: base(info)
		{
			this.self = self;
			mirage = self.Trait<Mirage>();
		}

		public ITooltipInfo TooltipInfo => Info;

		public Player Owner
		{
			get
			{
				if (!mirage.IsMirage || self.Owner.IsAlliedWith(self.World.RenderPlayer))
					return self.Owner;

				return mirage.EffectiveOwner ?? self.Owner;
			}
		}
	}

	[Flags]
	public enum MirageRevealType
	{
		None = 0,
		Attack = 1,
		Move = 2,
		Unload = 4,
		Infiltrate = 8,
		Demolish = 16,
		Damage = 32,
		Heal = 64,
		SelfHeal = 128,
		Dock = 256
	}

	[Desc("This actor can appear as a different actor in specific situations.")]
	public class MirageInfo : PausableConditionalTraitInfo
	{
		[Desc("Measured in game ticks.")]
		public readonly int InitialDelay = 25;

		[Desc("Measured in game ticks.")]
		public readonly int RevealDelay = 25;

		[Desc("Visual-only disguise blink duration (in ticks) when firing (retail MirageGun DisguiseFakeBlinkTime = 15).")]
		public readonly int FireBlinkTicks = 15;

		[Desc("Visual-only disguise blink duration (in ticks) when firing an elite weapon (retail MirageGunE DisguiseFakeBlinkTime = 5).")]
		public readonly int EliteFireBlinkTicks = 5;

		[Desc("Allow enemy players hovering over this disguised actor to see an attack cursor (retail RA2=false, YR=true).")]
		public readonly bool AttackCursorOnDisguise = false;

		[Desc("Range at which nearby hostile infantry expose a disguised Mirage Tank (retail InfantryBlinkDisguiseTime = 20).")]
		public readonly WDist InfantryBlinkRange = new(1536);

		[Desc("Duration in ticks that adjacent hostile infantry expose a disguised Mirage Tank.")]
		public readonly int InfantryBlinkTicks = 20;

		[Desc("Interval in ticks between proximity checks for adjacent hostile infantry.")]
		public readonly int InfantryScanInterval = 5;

		[Desc("Target types identifying infantry that expose adjacent Mirage Tanks.")]
		public readonly BitSet<TargetableType> InfantryTargetTypes = new("Infantry");

		[Desc("Events leading to the actor getting revealed. Possible values are: Attack, Move, Unload, Infiltrate, Demolish, Dock, Damage, Heal and SelfHeal.")]
		public readonly MirageRevealType RevealOn = MirageRevealType.Attack
			| MirageRevealType.Unload | MirageRevealType.Infiltrate | MirageRevealType.Demolish | MirageRevealType.Dock;

		[Desc("Map player to use as an effective owner when actor is a mirage.")]
		public readonly string EffectiveOwner = "Neutral";

		[GrantedConditionReference]
		[Desc("Granted when the mirage is active.")]
		public readonly string MirageCondition = null;

		[Desc("Backfall to these actors if none exist in the map.")]
		[ActorReference]
		public readonly string[] DefaultTargetTypes = null;

		public override object Create(ActorInitializer init) { return new Mirage(init, this); }
	}

	public class Mirage : PausableConditionalTrait<MirageInfo>, INotifyDamage, IEffectiveOwner, INotifyDemolition, INotifyInfiltration,
		INotifyAttack, ITick, INotifyCreated, ISync
	{
		readonly Actor self;
		INotifyEffectiveOwnerChanged[] notifyEffectiveOwnerChanged;

		[VerifySync]
		int remainingTime;

		[VerifySync]
		int visualBlinkTime;

		[VerifySync]
		int infantryScanTicks;

		CPos? lastPos;
		bool wasMirage;
		bool wasVisuallyMiraged;
		int mirageToken = Actor.InvalidConditionToken;

		public bool Disguised => IsMirage;

		bool IEffectiveOwner.AllowsManualAttackCursor => Info.AttackCursorOnDisguise || !IsVisuallyMiraged;

		bool IEffectiveOwner.PersistsManualAttackLock => true;

		public ActorInfo ActorType { get; }

		internal Player EffectiveOwner { get; }

		public Player Owner => IsMirage ? EffectiveOwner : null;

		public Mirage(ActorInitializer init, MirageInfo info)
			: base(info)
		{
			self = init.Self;
			remainingTime = info.InitialDelay;
			EffectiveOwner = self.World.Players.FirstOrDefault(p => p.InternalName == info.EffectiveOwner)
				?? self.World.Players.FirstOrDefault(p => p.NonCombatant);

			var targetTypes = self.World.ActorsWithTrait<MirageTarget>().Select(a => a.Actor.Info).ToArray();

			if (targetTypes.Length == 0 && info.DefaultTargetTypes != null)
			{
				var defaults = new List<ActorInfo>(info.DefaultTargetTypes.Length);
				foreach (var typeName in info.DefaultTargetTypes)
				{
					if (self.World.Map.Rules.Actors.TryGetValue(typeName.ToLowerInvariant(), out var actorInfo))
						defaults.Add(actorInfo);
				}

				targetTypes = defaults.ToArray();
			}

			ActorType = targetTypes.RandomOrDefault(self.World.SharedRandom);
		}

		protected override void Created(Actor self)
		{
			notifyEffectiveOwnerChanged = self.TraitsImplementing<INotifyEffectiveOwnerChanged>().ToArray();
			base.Created(self);

			if (IsMirage)
				wasMirage = true;

			if (IsVisuallyMiraged)
			{
				wasVisuallyMiraged = true;
				if (mirageToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.MirageCondition))
					mirageToken = self.GrantCondition(Info.MirageCondition);
			}
		}

		public bool IsMirage => ActorType != null && !IsTraitDisabled && !IsTraitPaused && remainingTime <= 0;
		public bool IsVisuallyMiraged => IsMirage && visualBlinkTime <= 0;

		public void Reveal() { Reveal(Info.RevealDelay); }

		public void Reveal(int time)
		{
			remainingTime = Math.Max(remainingTime, time);
		}

		public void VisualBlink(int time)
		{
			visualBlinkTime = Math.Max(visualBlinkTime, time);
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (!Info.RevealOn.HasFlag(MirageRevealType.Attack))
				return;

			// Retail MirageGun uses DisguiseFakeBlinkTime=15 (MirageGunE=5): briefly flashes out of disguise visually without breaking logical stealth.
			var isElite = a != null
				&& (string.Equals(a.Info.InstanceName, "elite", StringComparison.OrdinalIgnoreCase)
					|| string.Equals(a.Info.Name, "elite", StringComparison.OrdinalIgnoreCase));
			var blinkTicks = isElite ? Info.EliteFireBlinkTicks : Info.FireBlinkTicks;
			if (blinkTicks > 0)
				VisualBlink(blinkTicks);
			else
				Reveal();
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (e.Damage.Value == 0)
				return;

			var type = e.Damage.Value < 0
				? (e.Attacker == self ? MirageRevealType.SelfHeal : MirageRevealType.Heal)
				: MirageRevealType.Damage;
			if (Info.RevealOn.HasFlag(type))
				Reveal();
		}

		void NotifyEffectiveOwnerToggle(Actor self)
		{
			if (notifyEffectiveOwnerChanged != null)
				for (var i = 0; i < notifyEffectiveOwnerChanged.Length; i++)
					notifyEffectiveOwnerChanged[i].OnEffectiveOwnerChanged(self, EffectiveOwner, Owner);

			if (self.IsInWorld && !self.Disposed && self.OccupiesSpace != null)
				self.World.ActorMap.UpdateOccupiedCells(self.OccupiesSpace);
		}

		void ITick.Tick(Actor self)
		{
			if (!IsTraitDisabled && !IsTraitPaused)
			{
				if (remainingTime > 0)
					remainingTime--;

				if (visualBlinkTime > 0)
					visualBlinkTime--;

				if (Info.RevealOn.HasFlag(MirageRevealType.Move))
				{
					if (lastPos == null)
						lastPos = self.Location;
					else if (lastPos.Value != self.Location)
					{
						Reveal();
						lastPos = self.Location;
					}
				}

				if (Info.InfantryBlinkTicks > 0 && Info.InfantryBlinkRange > WDist.Zero && self.IsInWorld && --infantryScanTicks <= 0)
				{
					infantryScanTicks = Math.Max(1, Info.InfantryScanInterval);
					foreach (var nearby in self.World.FindActorsInCircle(self.CenterPosition, Info.InfantryBlinkRange))
					{
						if (nearby == self || nearby.IsDead || nearby.Disposed || !nearby.IsInWorld)
							continue;

						if (self.Owner.RelationshipWith(nearby.Owner) != PlayerRelationship.Enemy)
							continue;

						if (nearby.GetEnabledTargetTypes().Overlaps(Info.InfantryTargetTypes))
						{
							Reveal(Info.InfantryBlinkTicks);
							break;
						}
					}
				}
			}

			var isMirage = IsMirage;
			if (isMirage != wasMirage)
			{
				wasMirage = isMirage;
				NotifyEffectiveOwnerToggle(self);
			}

			var isVisuallyMiraged = IsVisuallyMiraged;
			if (isVisuallyMiraged != wasVisuallyMiraged)
			{
				if (isVisuallyMiraged)
				{
					if (mirageToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.MirageCondition))
						mirageToken = self.GrantCondition(Info.MirageCondition);
				}
				else if (mirageToken != Actor.InvalidConditionToken)
					mirageToken = self.RevokeCondition(mirageToken);

				wasVisuallyMiraged = isVisuallyMiraged;
				if (self.IsInWorld && !self.Disposed)
					self.World.ScreenMap.AddOrUpdate(self);
			}
		}

		protected override void TraitEnabled(Actor self)
		{
			remainingTime = Info.InitialDelay;
		}

		protected override void TraitPaused(Actor self)
		{
			var changed = wasMirage;
			var visualChanged = wasVisuallyMiraged;
			wasMirage = false;
			wasVisuallyMiraged = false;
			visualBlinkTime = 0;
			if (mirageToken != Actor.InvalidConditionToken)
				mirageToken = self.RevokeCondition(mirageToken);
			if (changed)
				NotifyEffectiveOwnerToggle(self);
			if (visualChanged && self.IsInWorld && !self.Disposed)
				self.World.ScreenMap.AddOrUpdate(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			Reveal();
			var changed = wasMirage;
			var visualChanged = wasVisuallyMiraged;
			wasMirage = false;
			wasVisuallyMiraged = false;
			visualBlinkTime = 0;
			if (mirageToken != Actor.InvalidConditionToken)
				mirageToken = self.RevokeCondition(mirageToken);
			if (changed)
				NotifyEffectiveOwnerToggle(self);
			if (visualChanged && self.IsInWorld && !self.Disposed)
				self.World.ScreenMap.AddOrUpdate(self);
		}

		void INotifyDemolition.Demolishing(Actor self)
		{
			if (Info.RevealOn.HasFlag(MirageRevealType.Demolish))
				Reveal();
		}

		void INotifyInfiltration.Infiltrating(Actor self)
		{
			if (Info.RevealOn.HasFlag(MirageRevealType.Infiltrate))
				Reveal();
		}
	}
}

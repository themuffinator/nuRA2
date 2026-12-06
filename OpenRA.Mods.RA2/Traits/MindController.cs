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

using System.Collections.Generic;
using System.Collections.Immutable;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor can mind control other actors.")]
	public class MindControllerInfo : PausableConditionalTraitInfo, Requires<ArmamentInfo>, Requires<HealthInfo>
	{
		[Desc("Name of the armaments that grant this condition.")]
		public readonly HashSet<string> ArmamentNames = ["primary"];

		[Desc("Up to how many units can this unit control?",
			"Use 0 or negative numbers for infinite.")]
		public readonly int Capacity = 1;

		[Desc("If the capacity is reached, discard the oldest mind controlled unit and control the new one",
			"If false, controlling new units is forbidden after capacity is reached.")]
		public readonly bool DiscardOldest = true;

		[Desc("Target types eligible to be mind controlled by this controller. Leave empty to allow all non-structure MindControllable actors.")]
		public readonly BitSet<TargetableType> ValidTargetTypes = default;

		[Desc("Target types that cannot be mind controlled by this controller.")]
		public readonly BitSet<TargetableType> InvalidTargetTypes = new("Structure");

		[Desc("Condition to grant to self when controlling actors. Can stack up by the number of enslaved actors.",
			"You can use this to forbid firing of the dummy MC weapon.")]
		[GrantedConditionReference]
		[FieldLoader.Require]
		public readonly string ControllingCondition = null;

		[Desc("Slave count thresholds for Mastermind-style psychic overload (e.g. 3, 6, 10). Leave empty to disable overload.")]
		public readonly ImmutableArray<int> OverloadCounts = [];

		[Desc("Self-damage applied at each overload tier matching OverloadCounts (e.g. 0, 50, 100).")]
		public readonly ImmutableArray<int> OverloadDamages = [];

		[Desc("Tick intervals between overload damage pulses at each tier matching OverloadCounts.")]
		public readonly ImmutableArray<int> OverloadIntervals = [];

		[Desc("Condition granted while the controller is actively suffering psychic overload.")]
		[GrantedConditionReference]
		public readonly string OverloadCondition = null;

		[Desc("Damage types used for psychic overload self-damage.")]
		public readonly BitSet<DamageType> OverloadDamageTypes = default;

		[Desc("The sound played when the unit is mindcontrolled.")]
		public readonly string[] Sounds = [];

		public override object Create(ActorInitializer init) { return new MindController(this); }
	}

	public class MindController : PausableConditionalTrait<MindControllerInfo>,
		ISync, ITick, INotifyAttack, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing
	{
		readonly List<Actor> slaves = [];

		readonly Stack<int> controllingTokens = new();

		int overloadToken = Actor.InvalidConditionToken;

		[VerifySync]
		int overloadTicks;

		public IEnumerable<Actor> Slaves => slaves;

		[VerifySync]
		public int SlaveCount => slaves.Count;

		public bool IsOverloaded => ResolveOverloadTier().Damage > 0;

		public MindController(MindControllerInfo info)
			: base(info) { }

		(int Damage, int Interval) ResolveOverloadTier()
		{
			if (Info.OverloadCounts.IsDefaultOrEmpty || Info.OverloadDamages.IsDefaultOrEmpty || Info.OverloadIntervals.IsDefaultOrEmpty)
				return (0, 0);

			var count = slaves.Count;
			var tierDamage = 0;
			var tierInterval = 0;
			var tiers = System.Math.Min(Info.OverloadCounts.Length, System.Math.Min(Info.OverloadDamages.Length, Info.OverloadIntervals.Length));
			for (var i = 0; i < tiers; i++)
			{
				if (count > Info.OverloadCounts[i])
				{
					tierDamage = Info.OverloadDamages[i];
					tierInterval = Info.OverloadIntervals[i];
				}
			}

			return (tierDamage, tierInterval);
		}

		void UpdateOverloadCondition(Actor self)
		{
			if (string.IsNullOrEmpty(Info.OverloadCondition))
				return;

			var overloaded = IsOverloaded;
			if (overloaded && overloadToken == Actor.InvalidConditionToken)
				overloadToken = self.GrantCondition(Info.OverloadCondition);
			else if (!overloaded && overloadToken != Actor.InvalidConditionToken)
				overloadToken = self.RevokeCondition(overloadToken);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead)
				return;

			var (damage, interval) = ResolveOverloadTier();
			UpdateOverloadCondition(self);
			if (damage <= 0 || interval <= 0)
			{
				overloadTicks = 0;
				return;
			}

			if (++overloadTicks >= interval)
			{
				overloadTicks = 0;
				self.InflictDamage(self, new Damage(damage, Info.OverloadDamageTypes));
			}
		}

		void StackControllingCondition(Actor self, string condition)
		{
			if (string.IsNullOrEmpty(condition))
				return;

			controllingTokens.Push(self.GrantCondition(condition));
		}

		void UnstackControllingCondition(Actor self, string condition)
		{
			if (string.IsNullOrEmpty(condition) || controllingTokens.Count == 0)
				return;

			self.RevokeCondition(controllingTokens.Pop());
		}

		public void UnlinkSlave(Actor self, Actor slave)
		{
			if (slaves.Remove(slave))
			{
				UnstackControllingCondition(self, Info.ControllingCondition);
				UpdateOverloadCondition(self);
			}
		}

		static readonly Damage ProbeDamage = new(1);

		static bool IsTargetInvulnerableOrFrozen(Actor target, Actor attacker)
		{
			var temporal = target.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return true;

			foreach (var mod in target.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(attacker, ProbeDamage) <= 0)
					return true;

			return false;
		}

		static bool TryResolveWorldAnchor(Actor self, out Actor worldAnchor)
		{
			if (self.IsInWorld)
			{
				worldAnchor = self;
				return true;
			}

			var transport = self.TraitOrDefault<Passenger>()?.Transport;
			if (transport != null && !transport.IsDead && !transport.Disposed && transport.IsInWorld)
			{
				var temporal = transport.TraitOrDefault<TemporalErasable>();
				if (temporal == null || !temporal.IsFrozen)
				{
					worldAnchor = transport;
					return true;
				}
			}

			worldAnchor = null;
			return false;
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead || self.Disposed || self.AreActionsBlocked()
				|| !TryResolveWorldAnchor(self, out var worldAnchor))
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			if (target.Actor == null || target.Actor == self || target.Actor == worldAnchor || target.Actor.IsDead || target.Actor.Disposed
				|| !target.Actor.IsInWorld || !target.IsValidFor(worldAnchor))
				return;

			if (self.Owner.RelationshipWith(target.Actor.Owner) == PlayerRelationship.Ally)
				return;

			if (IsTargetInvulnerableOrFrozen(target.Actor, self))
				return;

			var targetTypes = target.Actor.GetEnabledTargetTypes();
			if (!Info.ValidTargetTypes.IsEmpty && !targetTypes.Overlaps(Info.ValidTargetTypes))
				return;

			if (!Info.InvalidTargetTypes.IsEmpty && targetTypes.Overlaps(Info.InvalidTargetTypes))
				return;

			var mindControllable = target.Actor.TraitOrDefault<MindControllable>();
			if (mindControllable == null)
				return;

			if (mindControllable.IsTraitDisabled || mindControllable.IsTraitPaused || mindControllable.IsPermanentlyDominated)
				return;

			if (mindControllable.Master == self || slaves.Contains(target.Actor))
				return;

			var revertsToCreator = mindControllable.WillRevertToCreator(self.Owner);
			if (!revertsToCreator && Info.Capacity > 0 && !Info.DiscardOldest && slaves.Count >= Info.Capacity)
				return;

			if (!revertsToCreator)
			{
				slaves.Add(target.Actor);
				StackControllingCondition(self, Info.ControllingCondition);
				UpdateOverloadCondition(self);
			}

			mindControllable.LinkMaster(target.Actor, self);

			// Retail MindControlAttackLineFrames=20 visual capture pulse
			foreach (var arc in self.TraitsImplementing<WithMindControlArc>())
				arc.FlashCaptureArc(self, target.Actor);

			if (Info.Sounds.Length != 0)
				Game.Sound.Play(SoundType.World, Info.Sounds.Random(Game.CosmeticRandom), worldAnchor.CenterPosition);

			if (Info.Capacity > 0 && Info.DiscardOldest)
			{
				while (slaves.Count > Info.Capacity)
				{
					var oldest = slaves[0];
					if (oldest.IsDead || oldest.Disposed)
					{
						UnlinkSlave(self, oldest);
						continue;
					}

					var oldestMc = oldest.TraitOrDefault<MindControllable>();
					if (oldestMc != null && oldestMc.Master == self)
						oldestMc.RevokeMindControl(oldest);
					else
						UnlinkSlave(self, oldest);
				}
			}
		}

		internal void ReleaseSlaves(Actor self)
		{
			var currentSlaves = slaves.ToArray();
			slaves.Clear();
			overloadTicks = 0;
			while (controllingTokens.Count != 0)
				UnstackControllingCondition(self, Info.ControllingCondition);

			if (overloadToken != Actor.InvalidConditionToken)
				overloadToken = self.RevokeCondition(overloadToken);

			if (self.World.Disposing)
				return;

			foreach (var s in currentSlaves)
			{
				if (s.IsDead || s.Disposed)
					continue;

				var mc = s.TraitOrDefault<MindControllable>();
				if (mc != null && mc.Master == self)
					mc.RevokeMindControl(s);
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			ReleaseSlaves(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			ReleaseSlaves(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			ReleaseSlaves(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			ReleaseSlaves(self);
		}
	}
}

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
using OpenRA.Mods.Common.Traits;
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

		[Desc("Condition to grant to self when controlling actors. Can stack up by the number of enslaved actors.",
			"You can use this to forbid firing of the dummy MC weapon.")]
		[GrantedConditionReference]
		[FieldLoader.Require]
		public readonly string ControllingCondition = null;

		[Desc("The sound played when the unit is mindcontrolled.")]
		public readonly string[] Sounds = [];

		public override object Create(ActorInitializer init) { return new MindController(this); }
	}

	public class MindController : PausableConditionalTrait<MindControllerInfo>, ISync, INotifyAttack, INotifyKilled, INotifyActorDisposing
	{
		readonly List<Actor> slaves = [];

		readonly Stack<int> controllingTokens = new();

		public IEnumerable<Actor> Slaves => slaves;

		[VerifySync]
		public int SlaveCount => slaves.Count;

		public MindController(MindControllerInfo info)
			: base(info) { }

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
				UnstackControllingCondition(self, Info.ControllingCondition);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || IsTraitPaused)
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			if (target.Actor == null || !target.IsValidFor(self))
				return;

			if (self.Owner.RelationshipWith(target.Actor.Owner) == PlayerRelationship.Ally)
				return;

			var mindControllable = target.Actor.TraitOrDefault<MindControllable>();
			if (mindControllable == null)
				return;

			if (mindControllable.IsTraitDisabled || mindControllable.IsTraitPaused)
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
			}

			mindControllable.LinkMaster(target.Actor, self);

			if (Info.Sounds.Length != 0)
				Game.Sound.Play(SoundType.World, Info.Sounds.Random(self.World.SharedRandom), self.CenterPosition);

			if (Info.Capacity > 0 && Info.DiscardOldest && slaves.Count > Info.Capacity)
			{
				var oldest = slaves[0];
				oldest.Trait<MindControllable>().RevokeMindControl(oldest);
			}
		}

		void ReleaseSlaves(Actor self)
		{
			var currentSlaves = slaves.ToArray();
			slaves.Clear();
			while (controllingTokens.Count != 0)
				UnstackControllingCondition(self, Info.ControllingCondition);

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

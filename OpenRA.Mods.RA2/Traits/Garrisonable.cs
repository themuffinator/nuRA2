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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[RequireExplicitImplementation]
	public interface INotifyGarrisonChanged
	{
		void OnOccupantEntered(Actor self, Actor occupant);
		void OnOccupantExited(Actor self, Actor occupant);
	}

	[Desc("Allows eligible infantry to occupy this civilian structure, claim it while garrisoned, and fire out of it.")]
	public class GarrisonableInfo : ConditionalTraitInfo
	{
		[Desc("Maximum number of infantry occupants allowed inside this structure.")]
		public readonly int MaxOccupants = 10;

		[GrantedConditionReference]
		[Desc("Condition granted to this structure while at least one occupant is inside.")]
		public readonly string GarrisonedCondition = "garrisoned";

		[Desc("Sound played when an occupant enters the building.")]
		public readonly string EnterSound = "ugarris.wav";

		[Desc("Sound played when occupants evacuate the building.")]
		public readonly string ExitSound = "ugarris.wav";

		[CursorReference]
		[Desc("Cursor shown when hovering the occupied building to evacuate it.")]
		public readonly string EvacuateCursor = "deploy";

		[CursorReference]
		[Desc("Cursor shown when the occupied building cannot be evacuated.")]
		public readonly string EvacuateBlockedCursor = "deploy-blocked";

		[VoiceReference]
		[Desc("Voice played when evacuating the garrison.")]
		public readonly string EvacuateVoice = "Move";

		[Desc("Damage states that prevent new occupants from entering and automatically evacuate current occupants.")]
		public readonly DamageState EvacuateDamageStates = DamageState.Critical;

		[Desc("Damage types that clear (kill) occupants inside without destroying the structure.")]
		public readonly BitSet<DamageType> ClearDamageTypes = default;

		public override object Create(ActorInitializer init) { return new Garrisonable(init.Self, this); }
	}

	public class Garrisonable : ConditionalTrait<GarrisonableInfo>, ISync,
		IIssueOrder, IResolveOrder, IIssueDeployOrder, IOrderVoice,
		INotifyDamage, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing
	{
		public const string EvacuateOrderID = "EvacuateGarrison";

		readonly Actor self;
		readonly List<Actor> occupants = [];
		IHealth health;
		INotifyGarrisonChanged[] notifyGarrisonChanged;
		Player originalOwner;
		int garrisonedToken = Actor.InvalidConditionToken;
		bool changingOwner;

		[VerifySync]
		public int OccupantCount => occupants.Count;

		public IReadOnlyList<Actor> Occupants => occupants;
		public int MaxOccupants => Info.MaxOccupants;
		public bool IsEmpty => occupants.Count == 0;

		public Garrisonable(Actor self, GarrisonableInfo info)
			: base(info)
		{
			this.self = self;
		}

		protected override void Created(Actor self)
		{
			health = self.TraitOrDefault<IHealth>();
			notifyGarrisonChanged = self.TraitsImplementing<INotifyGarrisonChanged>().ToArray();
			originalOwner = self.Owner;

			base.Created(self);
		}

		public bool IsTooDamagedToOccupy()
		{
			return health != null && Info.EvacuateDamageStates.HasFlag(health.DamageState);
		}

		public bool CanTargetForGarrison(Actor unit)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || unit == null || unit.IsDead)
				return false;

			if (occupants.Count == 0)
				return self.Owner.NonCombatant || self.Owner == unit.Owner;

			return self.Owner == unit.Owner;
		}

		public bool CanEnter(Actor unit)
		{
			if (!CanTargetForGarrison(unit))
				return false;

			if (occupants.Count >= Info.MaxOccupants)
				return false;

			if (IsTooDamagedToOccupy())
				return false;

			return true;
		}

		public bool Enter(Actor unit)
		{
			if (!CanEnter(unit))
				return false;

			if (occupants.Count == 0)
			{
				originalOwner ??= self.Owner;
				if (self.Owner != unit.Owner)
				{
					changingOwner = true;
					self.ChangeOwner(unit.Owner);
					changingOwner = false;
				}

				if (garrisonedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.GarrisonedCondition))
					garrisonedToken = self.GrantCondition(Info.GarrisonedCondition);
			}

			occupants.Add(unit);

			var garrisoner = unit.TraitOrDefault<Garrisoner>();
			garrisoner?.OnEnteredGarrison(unit, self);

			var unitPos = unit.TraitOrDefault<IPositionable>();
			unitPos?.SetCenterPosition(unit, self.CenterPosition);

			foreach (var n in notifyGarrisonChanged)
				n.OnOccupantEntered(self, unit);

			if (!string.IsNullOrEmpty(Info.EnterSound))
				Game.Sound.Play(SoundType.World, Info.EnterSound, self.CenterPosition);

			return true;
		}

		public void Evacuate()
		{
			if (occupants.Count == 0)
				return;

			var exiting = occupants.ToArray();
			occupants.Clear();

			var adjacentCells = Util.AdjacentCells(self.World, Target.FromActor(self)).ToList();
			var spawnPos = self.CenterPosition;

			foreach (var unit in exiting)
			{
				foreach (var n in notifyGarrisonChanged)
					n.OnOccupantExited(self, unit);

				var garrisoner = unit.TraitOrDefault<Garrisoner>();
				garrisoner?.OnExitedGarrison(unit);

				if (unit.Disposed || unit.IsDead)
					continue;

				var pos = unit.TraitOrDefault<IPositionable>();
				var exitLocation = ChooseExitSubCell(pos, adjacentCells);

				self.World.AddFrameEndTask(w =>
				{
					if (unit.Disposed || unit.IsDead)
						return;

					unit.CancelActivity();

					if (pos != null && exitLocation != null)
					{
						pos.SetPosition(unit, exitLocation.Value.Cell, exitLocation.Value.SubCell);
						pos.SetCenterPosition(unit, spawnPos);
					}

					w.Add(unit);

					var move = unit.TraitOrDefault<IMove>();
					if (move != null)
						unit.QueueActivity(move.ReturnToCell(unit));
				});
			}

			ResetEmptyState();

			if (!string.IsNullOrEmpty(Info.ExitSound))
				Game.Sound.Play(SoundType.World, Info.ExitSound, self.CenterPosition);
		}

		public void KillOccupants(Actor attacker, BitSet<DamageType> damageTypes)
		{
			if (occupants.Count == 0)
				return;

			var victims = occupants.ToArray();
			occupants.Clear();

			foreach (var unit in victims)
			{
				foreach (var n in notifyGarrisonChanged)
					n.OnOccupantExited(self, unit);

				var garrisoner = unit.TraitOrDefault<Garrisoner>();
				garrisoner?.OnExitedGarrison(unit);

				if (!unit.Disposed && !unit.IsDead)
					unit.Kill(attacker ?? self, damageTypes);
			}

			ResetEmptyState();
		}

		void ResetEmptyState()
		{
			if (garrisonedToken != Actor.InvalidConditionToken)
				garrisonedToken = self.RevokeCondition(garrisonedToken);

			self.CancelActivity();

			if (!self.IsDead && !self.Disposed && originalOwner != null && self.Owner != originalOwner)
			{
				changingOwner = true;
				self.ChangeOwner(originalOwner);
				changingOwner = false;
			}
		}

		(CPos Cell, SubCell SubCell)? ChooseExitSubCell(IPositionable pos, List<CPos> adjacentCells)
		{
			if (pos == null)
				return null;

			foreach (var c in adjacentCells.Shuffle(self.World.SharedRandom))
			{
				var sub = pos.GetAvailableSubCell(c);
				if (sub != SubCell.Invalid)
					return (c, sub);
			}

			// Fallback: search a wider ring around the building if all adjacent tiles are occupied
			foreach (var c in self.World.Map.FindTilesInAnnulus(self.Location, 1, 6))
			{
				var sub = pos.GetAvailableSubCell(c);
				if (sub != SubCell.Invalid)
					return (c, sub);
			}

			return (self.Location, SubCell.Any);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (IsTraitDisabled || occupants.Count == 0)
					yield break;

				yield return new DeployOrderTargeter(EvacuateOrderID, 5, () => Info.EvacuateCursor);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == EvacuateOrderID)
				return new Order(order.OrderID, self, queued);

			return null;
		}

		Order IIssueDeployOrder.IssueDeployOrder(Actor self, bool queued)
		{
			if (IsTraitDisabled || occupants.Count == 0)
				return null;

			return new Order(EvacuateOrderID, self, queued);
		}

		bool IIssueDeployOrder.CanIssueDeployOrder(Actor self, bool queued)
		{
			return !IsTraitDisabled && occupants.Count > 0;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != EvacuateOrderID || IsTraitDisabled || occupants.Count == 0)
				return;

			Evacuate();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString != EvacuateOrderID || occupants.Count == 0)
				return null;

			return Info.EvacuateVoice;
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (occupants.Count == 0 || e.Damage.Value <= 0)
				return;

			if (!Info.ClearDamageTypes.IsEmpty && e.Damage.DamageTypes.Overlaps(Info.ClearDamageTypes))
			{
				KillOccupants(e.Attacker, e.Damage.DamageTypes);
				return;
			}

			if (!self.IsDead && IsTooDamagedToOccupy())
				Evacuate();
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			KillOccupants(e.Attacker, e.Damage.DamageTypes);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (changingOwner)
				return;

			if (occupants.Count > 0 && newOwner != occupants[0].Owner)
				Evacuate();
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (occupants.Count == 0)
				return;

			foreach (var unit in occupants)
				unit.Dispose();

			occupants.Clear();
		}
	}
}

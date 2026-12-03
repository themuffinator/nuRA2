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

		[Desc("Name of the TintedCellsLayer (radiation) that clears occupants inside when active on/adjacent to the structure.")]
		public readonly string RadiationLayerName = "radioactivity";

		[Desc("Minimum radiation level required to clear garrisoned occupants.")]
		public readonly int RadiationClearThreshold = 1;

		[Desc("Damage types inflicted on occupants cleared by radiation cells.")]
		public readonly BitSet<DamageType> RadiationClearDamageTypes = new("RadiationDeath");

		[NotificationReference("Speech")]
		[Desc("EVA speech notification played when the building is first garrisoned.")]
		public readonly string GarrisonedNotification = "StructureGarrisoned";

		[NotificationReference("Speech")]
		[Desc("EVA speech notification played when the building is evacuated.")]
		public readonly string AbandonedNotification = "StructureAbandoned";

		public override object Create(ActorInitializer init) { return new Garrisonable(init.Self, this); }
	}

	public class Garrisonable : ConditionalTrait<GarrisonableInfo>, ISync, ITick,
		IIssueOrder, IResolveOrder, IIssueDeployOrder, IOrderVoice,
		INotifyDamage, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing
	{
		public const string EvacuateOrderID = "EvacuateGarrison";

		readonly Actor self;
		readonly IOrderTargeter[] orders;
		readonly List<Actor> occupants = [];
		readonly Queue<Player> expectedOwners = new();
		IHealth health;
		INotifyGarrisonChanged[] notifyGarrisonChanged;
		TintedCellsLayer radiationLayer;
		Player originalOwner;
		Player occupantOwner;
		Player pendingOwner;
		int garrisonedToken = Actor.InvalidConditionToken;

		[VerifySync]
		public int OccupantCount => occupants.Count;

		public IReadOnlyList<Actor> Occupants => occupants;
		public int MaxOccupants => Info.MaxOccupants;
		public bool IsEmpty => occupants.Count == 0;

		public Garrisonable(Actor self, GarrisonableInfo info)
			: base(info)
		{
			this.self = self;
			orders = [new DeployOrderTargeter(EvacuateOrderID, 5, () => Info.EvacuateCursor)];
		}

		protected override void Created(Actor self)
		{
			health = self.TraitOrDefault<IHealth>();
			notifyGarrisonChanged = self.TraitsImplementing<INotifyGarrisonChanged>().ToArray();
			if (!string.IsNullOrEmpty(Info.RadiationLayerName))
				radiationLayer = self.World.WorldActor.TraitsImplementing<TintedCellsLayer>()
					.FirstOrDefault(l => l.Info.Name == Info.RadiationLayerName);
			originalOwner = self.Owner;

			base.Created(self);
		}

		void ITick.Tick(Actor self)
		{
			if (occupants.Count == 0 || self.IsDead || self.Disposed)
				return;

			// Evict any occupant whose ownership diverged (e.g. mind control revoked while inside)
			if (occupantOwner != null)
			{
				var hasDiverged = false;
				for (var i = 0; i < occupants.Count; i++)
				{
					var u = occupants[i];
					if (u.IsDead || u.Disposed || u.Owner != occupantOwner)
					{
						hasDiverged = true;
						break;
					}
				}

				if (hasDiverged)
				{
					var diverged = occupants.Where(u => u.IsDead || u.Disposed || u.Owner != occupantOwner).ToArray();
					var adjacentCells = Util.AdjacentCells(self.World, Target.FromActor(self)).ToList();
					var spawnPos = self.CenterPosition;
					foreach (var unit in diverged)
					{
						occupants.Remove(unit);
						foreach (var n in notifyGarrisonChanged)
							n.OnOccupantExited(self, unit);
						if (!unit.Disposed)
						{
							unit.TraitOrDefault<Garrisoner>()?.OnExitedGarrison(unit);
							if (!unit.IsDead)
								QueueEvacuateUnit(unit, adjacentCells, spawnPos);
						}
					}

					if (occupants.Count == 0)
					{
						ResetEmptyState();
						return;
					}
				}
			}

			if (radiationLayer == null || Info.RadiationClearThreshold <= 0 || !radiationLayer.HasActiveCells)
				return;

			// Clear occupants when deployed Desolator or Nuclear radiation blankets the building
			foreach (var kv in self.OccupiesSpace.OccupiedCells())
			{
				if (radiationLayer.GetLevel(kv.Cell) >= Info.RadiationClearThreshold)
				{
					KillOccupants(self.World.WorldActor, Info.RadiationClearDamageTypes);
					return;
				}
			}
		}

		public bool IsTooDamagedToOccupy()
		{
			return health != null && Info.EvacuateDamageStates.HasFlag(health.DamageState);
		}

		public bool CanTargetForGarrison(Actor unit)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || unit == null || unit.IsDead || unit.Disposed)
				return false;

			if (occupants.Count == 0)
			{
				var effectiveOwner = pendingOwner ?? self.Owner;
				return effectiveOwner.NonCombatant || effectiveOwner == unit.Owner;
			}

			return (occupantOwner ?? self.Owner) == unit.Owner;
		}

		public bool CanEnter(Actor unit)
		{
			if (!CanTargetForGarrison(unit))
				return false;

			if (occupants.Count >= Info.MaxOccupants || occupants.Contains(unit))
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
				occupantOwner = unit.Owner;
				if (originalOwner.NonCombatant && (pendingOwner ?? self.Owner) != unit.Owner)
				{
					expectedOwners.Enqueue(unit.Owner);
					pendingOwner = unit.Owner;
					self.ChangeOwner(unit.Owner);
				}

				if (garrisonedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.GarrisonedCondition))
					garrisonedToken = self.GrantCondition(Info.GarrisonedCondition);

				if (!string.IsNullOrEmpty(Info.GarrisonedNotification))
					Game.Sound.PlayNotification(self.World.Map.Rules, unit.Owner, "Speech", Info.GarrisonedNotification, unit.Owner.Faction.InternalName);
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

			var previousOwner = occupantOwner ?? self.Owner;

			foreach (var unit in exiting)
			{
				foreach (var n in notifyGarrisonChanged)
					n.OnOccupantExited(self, unit);

				if (unit.Disposed)
					continue;

				var garrisoner = unit.TraitOrDefault<Garrisoner>();
				garrisoner?.OnExitedGarrison(unit);

				if (unit.IsDead)
					continue;

				QueueEvacuateUnit(unit, adjacentCells, spawnPos);
			}

			ResetEmptyState();

			if (!self.World.Disposing && !string.IsNullOrEmpty(Info.AbandonedNotification) && previousOwner != null)
				Game.Sound.PlayNotification(self.World.Map.Rules, previousOwner, "Speech", Info.AbandonedNotification, previousOwner.Faction.InternalName);

			if (!self.World.Disposing && !string.IsNullOrEmpty(Info.ExitSound))
				Game.Sound.Play(SoundType.World, Info.ExitSound, self.CenterPosition);
		}

		void QueueEvacuateUnit(Actor unit, List<CPos> adjacentCells, WPos spawnPos)
		{
			var pos = unit.TraitOrDefault<IPositionable>();
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || unit.Disposed || unit.IsDead || unit.IsInWorld)
					return;

				unit.CancelActivity();

				// Choose exit subcell at FrameEnd after earlier evacuees are added to ActorMap so occupants never stack on the same subcell
				var exitLocation = ChooseExitSubCell(pos, adjacentCells);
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

				if (unit.Disposed)
					continue;

				var garrisoner = unit.TraitOrDefault<Garrisoner>();
				garrisoner?.OnExitedGarrison(unit);

				if (!unit.IsDead)
					unit.Kill(attacker ?? self, damageTypes);
			}

			ResetEmptyState();
		}

		public void DisposeOccupants()
		{
			if (occupants.Count == 0)
				return;

			var victims = occupants.ToArray();
			occupants.Clear();

			foreach (var unit in victims)
			{
				foreach (var n in notifyGarrisonChanged)
					n.OnOccupantExited(self, unit);

				if (unit.Disposed)
					continue;

				var garrisoner = unit.TraitOrDefault<Garrisoner>();
				garrisoner?.OnExitedGarrison(unit);
				unit.Dispose();
			}

			ResetEmptyState();
		}

		void ResetEmptyState()
		{
			occupantOwner = null;

			if (garrisonedToken != Actor.InvalidConditionToken)
				garrisonedToken = self.RevokeCondition(garrisonedToken);

			self.CancelActivity();

			if (!self.World.Disposing && !self.IsDead && !self.Disposed && originalOwner != null
				&& originalOwner.NonCombatant && (pendingOwner ?? self.Owner) != originalOwner)
			{
				expectedOwners.Enqueue(originalOwner);
				pendingOwner = originalOwner;
				self.ChangeOwner(originalOwner);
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
			foreach (var c in self.World.Map.FindTilesInAnnulus(self.Location, 1, 10))
			{
				var sub = pos.GetAvailableSubCell(c);
				if (sub != SubCell.Invalid)
					return (c, sub);
			}

			// Last-resort fallback: prefer a passable adjacent cell if available
			for (var i = 0; i < adjacentCells.Count; i++)
			{
				if (pos.CanEnterCell(adjacentCells[i], null, BlockedByActor.None))
					return (adjacentCells[i], SubCell.Any);
			}

			return adjacentCells.Count > 0 ? (adjacentCells[0], SubCell.Any) : (self.Location, SubCell.Any);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled || occupants.Count == 0 ? [] : orders;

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
			if (expectedOwners.Count > 0 && expectedOwners.Peek() == newOwner)
			{
				expectedOwners.Dequeue();
				if (expectedOwners.Count == 0)
					pendingOwner = null;
				return;
			}

			expectedOwners.Clear();
			pendingOwner = null;

			if (occupants.Count == 0)
				return;

			if (newOwner != occupantOwner && newOwner != occupants[0].Owner)
				Evacuate();
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			expectedOwners.Clear();
			pendingOwner = null;
			if (occupants.Count == 0)
				return;

			foreach (var unit in occupants)
			{
				if (!unit.Disposed)
					unit.Dispose();
			}

			occupants.Clear();
		}
	}
}

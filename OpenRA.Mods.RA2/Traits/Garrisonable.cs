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

		[Desc("Sound played when occupants evacuate the building (retail leaves BuildingAbandonedSound unset).")]
		public readonly string ExitSound = null;

		[CursorReference]
		[Desc("Cursor shown when hovering the occupied building to evacuate it.")]
		public readonly string EvacuateCursor = "deploy";

		[CursorReference]
		[Desc("Cursor shown when the occupied building cannot be evacuated.")]
		public readonly string EvacuateBlockedCursor = "deploy-blocked";

		[VoiceReference]
		[Desc("Voice played when evacuating the garrison.")]
		public readonly string EvacuateVoice = "Move";

		[Desc("Health percentage at or below which new occupants cannot enter (retail ConditionRed = 25%).")]
		public readonly int RedHealthPercent = 25;

		[Desc("Auto-evacuate occupants when HP drops to or below RedHealthPercent (true for civilian buildings, false for Battle Bunkers).")]
		public readonly bool AutoEvacuateOnCriticalDamage = true;

		[Desc("Damage states that prevent new occupants from entering and (when AutoEvacuateOnCriticalDamage is true) automatically evacuate current occupants.")]
		public readonly DamageState EvacuateDamageStates = DamageState.Critical;

		[Desc("Damage types that clear (kill) occupants inside without destroying the structure.")]
		public readonly BitSet<DamageType> ClearDamageTypes = default;

		[Desc("Name of the TintedCellsLayer (radiation) that clears occupants inside when active on/adjacent to the structure.")]
		public readonly string RadiationLayerName = "radioactivity";

		[Desc("Minimum radiation level to clear occupants (0 = disabled, matching retail RA2/YR where radiation does not hurt garrisoned infantry).")]
		public readonly int RadiationClearThreshold = 0;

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
		INotifyDamage, INotifyKilled, INotifySold, INotifyOwnerChanged, INotifyActorDisposing
	{
		public const string EvacuateOrderID = "EvacuateGarrison";

		readonly Actor self;
		readonly IOrderTargeter[] orders;
		readonly List<Actor> occupants = [];
		readonly Queue<Player> expectedOwners = new();
		IHealth health;
		TemporalErasable temporalErasable;
		INotifyGarrisonChanged[] notifyGarrisonChanged;
		TintedCellsLayer radiationLayer;
		Player originalOwner;
		Player occupantOwner;
		Player pendingOwner;
		int garrisonedToken = Actor.InvalidConditionToken;
		bool isSelling;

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
			temporalErasable = self.TraitOrDefault<TemporalErasable>();
			notifyGarrisonChanged = self.TraitsImplementing<INotifyGarrisonChanged>().ToArray();
			if (!string.IsNullOrEmpty(Info.RadiationLayerName))
				radiationLayer = self.World.WorldActor.TraitsImplementing<TintedCellsLayer>()
					.FirstOrDefault(l => l.Info.Name == Info.RadiationLayerName);
			originalOwner = self.Owner;

			base.Created(self);
		}

		bool IsTemporallyFrozen()
		{
			return temporalErasable != null && temporalErasable.IsFrozen;
		}

		void ITick.Tick(Actor self)
		{
			if (occupants.Count == 0 || self.IsDead || self.Disposed)
				return;

			// If the occupying player has been defeated/surrendered, clear occupants and restore neutral ownership.
			if (occupantOwner != null && occupantOwner.WinState == WinState.Lost)
			{
				KillOccupants(self.World.WorldActor, default, playAbandonedNotification: false);
				return;
			}

			// Retail BuildingClass::UpdateGarrisonOwner evacuates civilian buildings at red HP (<= 25%).
			if (Info.AutoEvacuateOnCriticalDamage && !IsTemporallyFrozen() && IsTooDamagedToOccupy())
			{
				Evacuate();
				return;
			}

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
								QueueEvacuateUnit(unit, adjacentCells, spawnPos, forceExitOnFootprint: false);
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

			// Optional mod-configured radiation clear (disabled by default for retail RA2/YR parity)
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
			if (health == null)
				return false;

			if (Info.RedHealthPercent > 0 && health.MaxHP > 0 && health.HP * 100L <= health.MaxHP * (long)Info.RedHealthPercent)
				return true;

			return Info.EvacuateDamageStates.HasFlag(health.DamageState);
		}

		public bool CanTargetForGarrison(Actor unit)
		{
			if (IsTraitDisabled || Info.MaxOccupants <= 0 || isSelling || IsTemporallyFrozen()
				|| self.IsDead || self.Disposed || unit == null || unit.IsDead || unit.Disposed)
				return false;

			// Retail BuildingClass::CanBeOccupiedBy rejects mind-controlled infantry.
			var mc = unit.TraitOrDefault<MindControllable>();
			if (mc != null && mc.Master != null)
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

			var wasEmpty = occupants.Count == 0;
			if (wasEmpty)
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

				if (!string.IsNullOrEmpty(Info.EnterSound))
					Game.Sound.PlayToPlayer(SoundType.World, unit.Owner, Info.EnterSound, self.CenterPosition);
			}

			occupants.Add(unit);

			var garrisoner = unit.TraitOrDefault<Garrisoner>();
			garrisoner?.OnEnteredGarrison(unit, self);

			self.World.WorldActor.TraitOrDefault<Campaigns.RA2CampaignRuntime>()?.NotifyActorEntered(self, unit);

			var unitPos = unit.TraitOrDefault<IPositionable>();
			unitPos?.SetCenterPosition(unit, self.CenterPosition);

			foreach (var n in notifyGarrisonChanged)
				n.OnOccupantEntered(self, unit);

			return true;
		}

		public void Evacuate()
		{
			Evacuate(forceExitOnFootprint: false, playAbandonedNotification: true);
		}

		public void Evacuate(bool forceExitOnFootprint, bool playAbandonedNotification)
		{
			if (occupants.Count == 0)
				return;

			var adjacentCells = GetAdjacentPerimeterCells();

			// Retail BuildingClass::EmptyOccupants: if no adjacent perimeter cell is passable and exit is not forced
			// (e.g. normal evacuate, red HP, or destroyed while completely walled in), occupants die inside.
			if (!forceExitOnFootprint && !HasAnyPassableExitCell(occupants[0], adjacentCells))
			{
				KillOccupants(self, default, playAbandonedNotification);
				return;
			}

			var exiting = occupants.ToArray();
			occupants.Clear();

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

				QueueEvacuateUnit(unit, adjacentCells, spawnPos, forceExitOnFootprint);
			}

			ResetEmptyState();

			if (playAbandonedNotification && !self.World.Disposing && !string.IsNullOrEmpty(Info.AbandonedNotification) && previousOwner != null)
				Game.Sound.PlayNotification(self.World.Map.Rules, previousOwner, "Speech", Info.AbandonedNotification, previousOwner.Faction.InternalName);

			if (!self.World.Disposing && !string.IsNullOrEmpty(Info.ExitSound))
				Game.Sound.Play(SoundType.World, Info.ExitSound, self.CenterPosition);
		}

		List<CPos> GetAdjacentPerimeterCells()
		{
			var occupied = self.OccupiesSpace.OccupiedCells().Select(c => c.Cell).ToList();
			if (occupied.Count == 0)
				return [];

			var occupiedSet = new HashSet<CPos>(occupied);
			var result = new List<CPos>();
			foreach (var cell in Util.ExpandFootprint(occupied, true))
			{
				if (!occupiedSet.Contains(cell) && self.World.Map.Contains(cell))
					result.Add(cell);
			}

			return result;
		}

		bool HasAnyPassableExitCell(Actor sampleUnit, List<CPos> adjacentCells)
		{
			var pos = sampleUnit.TraitOrDefault<IPositionable>();
			if (pos == null)
				return adjacentCells.Count > 0;

			for (var i = 0; i < adjacentCells.Count; i++)
			{
				var cell = adjacentCells[i];
				if (self.World.Map.Contains(cell) && pos.CanEnterCell(cell, null, BlockedByActor.Immovable))
					return true;
			}

			return false;
		}

		void QueueEvacuateUnit(Actor unit, List<CPos> adjacentCells, WPos spawnPos, bool forceExitOnFootprint)
		{
			var pos = unit.TraitOrDefault<IPositionable>();
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || unit.Disposed || unit.IsDead || unit.IsInWorld)
					return;

				unit.CancelActivity();

				// Choose exit subcell at FrameEnd after earlier evacuees are added to ActorMap so occupants never stack on the same subcell
				var exitLocation = ChooseExitSubCell(pos, adjacentCells, forceExitOnFootprint);
				if (exitLocation == null)
				{
					unit.Kill(self);
					return;
				}

				if (pos != null)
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
			KillOccupants(attacker, damageTypes, playAbandonedNotification: true);
		}

		public void KillOccupants(Actor attacker, BitSet<DamageType> damageTypes, bool playAbandonedNotification)
		{
			if (occupants.Count == 0)
				return;

			var previousOwner = occupantOwner ?? self.Owner;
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

			if (playAbandonedNotification && !self.World.Disposing && !string.IsNullOrEmpty(Info.AbandonedNotification) && previousOwner != null)
				Game.Sound.PlayNotification(self.World.Map.Rules, previousOwner, "Speech", Info.AbandonedNotification, previousOwner.Faction.InternalName);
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

		(CPos Cell, SubCell SubCell)? ChooseExitSubCell(IPositionable pos, List<CPos> adjacentCells, bool forceExitOnFootprint)
		{
			if (pos == null)
				return null;

			foreach (var c in adjacentCells.Shuffle(self.World.SharedRandom))
			{
				if (!self.World.Map.Contains(c))
					continue;

				var sub = pos.GetAvailableSubCell(c);
				if (sub != SubCell.Invalid)
					return (c, sub);
			}

			// Second pass on adjacent perimeter cells: allow sharing a passable perimeter cell if all subcells are busy
			foreach (var c in adjacentCells.Shuffle(self.World.SharedRandom))
			{
				if (self.World.Map.Contains(c) && pos.CanEnterCell(c, null, BlockedByActor.Immovable))
					return (c, SubCell.Any);
			}

			// Retail EmptyOccupants(arg, force=true) (used when selling): fall back onto the building's own footprint cells
			if (forceExitOnFootprint)
			{
				foreach (var kv in self.OccupiesSpace.OccupiedCells())
				{
					var sub = pos.GetAvailableSubCell(kv.Cell, SubCell.Any, ignoreActor: self);
					if (sub != SubCell.Invalid)
						return (kv.Cell, sub);
				}

				return (self.Location, SubCell.Any);
			}

			return null;
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled || isSelling || IsTemporallyFrozen() || occupants.Count == 0 ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == EvacuateOrderID)
				return new Order(order.OrderID, self, queued);

			return null;
		}

		Order IIssueDeployOrder.IssueDeployOrder(Actor self, bool queued)
		{
			if (IsTraitDisabled || isSelling || IsTemporallyFrozen() || occupants.Count == 0)
				return null;

			return new Order(EvacuateOrderID, self, queued);
		}

		bool IIssueDeployOrder.CanIssueDeployOrder(Actor self, bool queued)
		{
			return !IsTraitDisabled && !isSelling && !IsTemporallyFrozen() && occupants.Count > 0;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != EvacuateOrderID || IsTraitDisabled || isSelling || IsTemporallyFrozen() || occupants.Count == 0)
				return;

			Evacuate();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString != EvacuateOrderID || isSelling || IsTemporallyFrozen() || occupants.Count == 0)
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

			if (Info.AutoEvacuateOnCriticalDamage && !self.IsDead && !IsTemporallyFrozen() && IsTooDamagedToOccupy())
				Evacuate();
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			// Retail BuildingClass::ReceiveDamage case 4 calls EmptyOccupants(0, 0) when a garrisoned building is destroyed,
			// allowing occupants to evacuate alive if a passable perimeter cell exists (or die if completely surrounded).
			Evacuate(forceExitOnFootprint: false, playAbandonedNotification: false);
		}

		void INotifySold.Selling(Actor self)
		{
			isSelling = true;

			// Retail BuildingClass::Sell calls EmptyOccupants(0, 1) so occupants always evacuate cleanly.
			Evacuate(forceExitOnFootprint: true, playAbandonedNotification: false);
		}

		void INotifySold.Sold(Actor self)
		{
			isSelling = true;
			if (occupants.Count > 0)
				Evacuate(forceExitOnFootprint: true, playAbandonedNotification: false);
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

			DisposeOccupants();
		}
	}
}

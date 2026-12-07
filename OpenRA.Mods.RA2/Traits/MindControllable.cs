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
	[Desc("This actor can be mind controlled by other actors.")]
	public class MindControllableInfo : PausableConditionalTraitInfo
	{
		[Desc("Condition to grant while under mindcontrol.")]
		[GrantedConditionReference]
		public readonly string Condition = null;

		[Desc("Optional condition to grant specifically while permanently mind-controlled (e.g. Psychic Dominator).")]
		[GrantedConditionReference]
		public readonly string PermanentCondition = null;

		[Desc("The sound played when the mindcontrol is revoked.")]
		public readonly string[] RevokeControlSounds = [];

		[Desc("Map player to transfer this actor to if the owner lost the game.")]
		public readonly string FallbackOwner = "Creeps";

		public override object Create(ActorInitializer init) { return new MindControllable(this); }
	}

	public class MindControllable : PausableConditionalTrait<MindControllableInfo>,
		ISync, INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged, INotifySold
	{
		readonly MindControllableInfo info;
		readonly Queue<Player> expectedOwners = new();
		Player pendingOwner;

		int token = Actor.InvalidConditionToken;
		int permanentToken = Actor.InvalidConditionToken;

		[VerifySync]
		public Actor Master { get; private set; }

		[VerifySync]
		public bool IsPermanentlyDominated { get; private set; }

		[VerifySync]
		public bool IsSelling { get; private set; }

		public bool IsMindControlled => Master != null || IsPermanentlyDominated;

		public Player CreatorOwner { get; private set; }

		public MindControllable(MindControllableInfo info)
			: base(info)
		{
			this.info = info;
		}

		public bool WillRevertToCreator(Player newMasterOwner)
		{
			return Master != null && CreatorOwner != null && newMasterOwner == CreatorOwner;
		}

		void QueueOwnerChange(Actor self, Player newOwner)
		{
			expectedOwners.Enqueue(newOwner);
			pendingOwner = newOwner;
			self.ChangeOwner(newOwner);
		}

		void RevokePermanentCondition(Actor self)
		{
			if (permanentToken != Actor.InvalidConditionToken)
				permanentToken = self.RevokeCondition(permanentToken);
		}

		public void ApplyPermanentMindControl(Actor self, Player newOwner)
		{
			if (self.IsDead || self.Disposed || newOwner == null)
				return;

			self.CancelActivity();
			UnlinkMaster(self, Master);
			CreatorOwner = newOwner;
			IsPermanentlyDominated = true;

			if (token == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.Condition))
				token = self.GrantCondition(Info.Condition);

			if (permanentToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.PermanentCondition))
				permanentToken = self.GrantCondition(Info.PermanentCondition);

			if ((pendingOwner ?? self.Owner) != newOwner)
				QueueOwnerChange(self, newOwner);

			self.World.WorldActor.TraitOrDefault<Campaigns.RA2CampaignRuntime>()?.NotifyActorAttackedBy(self, newOwner);
		}

		public void LinkMaster(Actor self, Actor master)
		{
			if (self.IsDead || self.Disposed || !self.IsInWorld || master == null || master.IsDead || master.Disposed)
				return;

			self.CancelActivity();

			if (Master == null)
				CreatorOwner = pendingOwner ?? self.Owner;

			var previousMaster = Master;
			UnlinkMaster(self, previousMaster);

			if ((pendingOwner ?? self.Owner) != master.Owner)
				QueueOwnerChange(self, master.Owner);

			self.World.WorldActor.TraitOrDefault<Campaigns.RA2CampaignRuntime>()?.NotifyActorAttackedBy(self, master.Owner);

			if (master.Owner == CreatorOwner)
			{
				Master = null;
			}
			else
			{
				Master = master;
				if (token == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.Condition))
					token = self.GrantCondition(Info.Condition);
			}
		}

		public void UnlinkMaster(Actor self, Actor master)
		{
			if (master == null)
				return;

			if (Master == master)
				Master = null;

			if (!master.IsDead && !master.Disposed)
				master.TraitOrDefault<MindController>()?.UnlinkSlave(master, self);

			if (Master == null && !IsPermanentlyDominated && token != Actor.InvalidConditionToken)
				token = self.RevokeCondition(token);
		}

		public void RevokeMindControl(Actor self)
		{
			if (self.IsDead || self.Disposed)
				return;

			self.CancelActivity();

			if (!self.World.Disposing)
			{
				Player targetOwner;
				if (CreatorOwner == null || CreatorOwner.WinState == WinState.Lost)
				{
					targetOwner = self.World.Players.FirstOrDefault(p => p.InternalName == info.FallbackOwner)
						?? self.World.Players.FirstOrDefault(p => p.NonCombatant)
						?? self.Owner;
				}
				else
					targetOwner = CreatorOwner;

				if (targetOwner != (pendingOwner ?? self.Owner))
					QueueOwnerChange(self, targetOwner);
			}

			UnlinkMaster(self, Master);

			if (!self.World.Disposing && info.RevokeControlSounds.Length != 0)
				Game.Sound.Play(SoundType.World, info.RevokeControlSounds.Random(Game.CosmeticRandom), self.CenterPosition);
		}

		void INotifySold.Selling(Actor self)
		{
			IsSelling = true;
		}

		void INotifySold.Sold(Actor self)
		{
			UnlinkMaster(self, Master);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			UnlinkMaster(self, Master);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			expectedOwners.Clear();
			pendingOwner = null;
			IsPermanentlyDominated = false;
			RevokePermanentCondition(self);
			UnlinkMaster(self, Master);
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
			IsPermanentlyDominated = false;
			RevokePermanentCondition(self);
			UnlinkMaster(self, Master);
			if (Master == null && token != Actor.InvalidConditionToken)
				token = self.RevokeCondition(token);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (Master != null)
				RevokeMindControl(self);
		}
	}
}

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

		[Desc("The sound played when the mindcontrol is revoked.")]
		public readonly string[] RevokeControlSounds = [];

		[Desc("Map player to transfer this actor to if the owner lost the game.")]
		public readonly string FallbackOwner = "Creeps";

		public override object Create(ActorInitializer init) { return new MindControllable(this); }
	}

	public class MindControllable : PausableConditionalTrait<MindControllableInfo>, ISync, INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged
	{
		readonly MindControllableInfo info;
		int pendingControlChanges;

		int token = Actor.InvalidConditionToken;

		[VerifySync]
		public Actor Master { get; private set; }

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

		public void LinkMaster(Actor self, Actor master)
		{
			self.CancelActivity();

			if (Master == null)
				CreatorOwner = self.Owner;

			var previousMaster = Master;
			UnlinkMaster(self, previousMaster);

			pendingControlChanges++;
			self.ChangeOwner(master.Owner);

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

			self.World.AddFrameEndTask(_ => pendingControlChanges = Math.Max(0, pendingControlChanges - 1));
		}

		public void UnlinkMaster(Actor self, Actor master)
		{
			if (master == null)
				return;

			if (Master == master)
				Master = null;

			if (!master.IsDead && !master.Disposed)
				master.TraitOrDefault<MindController>()?.UnlinkSlave(master, self);

			if (Master == null && token != Actor.InvalidConditionToken)
				token = self.RevokeCondition(token);
		}

		public void RevokeMindControl(Actor self)
		{
			self.CancelActivity();

			pendingControlChanges++;

			if (CreatorOwner == null || CreatorOwner.WinState == WinState.Lost)
			{
				var fallback = self.World.Players.FirstOrDefault(p => p.InternalName == info.FallbackOwner)
					?? self.World.Players.FirstOrDefault(p => p.NonCombatant)
					?? self.Owner;
				self.ChangeOwner(fallback);
			}
			else
				self.ChangeOwner(CreatorOwner);

			UnlinkMaster(self, Master);

			if (info.RevokeControlSounds.Length != 0)
				Game.Sound.Play(SoundType.World, info.RevokeControlSounds.Random(self.World.SharedRandom), self.CenterPosition);

			self.World.AddFrameEndTask(_ => pendingControlChanges = Math.Max(0, pendingControlChanges - 1));
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			UnlinkMaster(self, Master);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			UnlinkMaster(self, Master);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (pendingControlChanges <= 0)
				UnlinkMaster(self, Master);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (Master != null)
				RevokeMindControl(self);
		}
	}
}

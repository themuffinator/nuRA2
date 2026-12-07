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

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Handles retail Red Alert 2 / Yuri's Revenge infantry cheer celebrations (Action 113, AllToCheer command, and victory celebration).")]
	public sealed class CheerManagerInfo : TraitInfo
	{
		[NotificationReference("Sounds")]
		[Desc("Sound notification played when a house cheers (retail Rules.CheerSound = Cheer -> ucheer.wav).")]
		public readonly string CheerSound = "Cheer";

		[Desc("Minimum ticks between manual AllToCheer player commands.")]
		public readonly int CooldownTicks = 75;

		public override object Create(ActorInitializer init) { return new CheerManager(init.Self, this); }
	}

	public sealed class CheerManager : IResolveOrder, ITick, ISync
	{
		public const string OrderName = "AllToCheer";

		readonly Actor self;
		readonly CheerManagerInfo info;

		[VerifySync]
		int cooldownTicks;

		[VerifySync]
		bool celebratedWin;

		[VerifySync]
		public int LastCheerTick { get; private set; } = -1000;

		public CheerManager(Actor self, CheerManagerInfo info)
		{
			this.self = self;
			this.info = info;
		}

		public static bool TryCheerActor(Actor actor)
		{
			if (actor == null || actor.Disposed || actor.IsDead || !actor.IsInWorld)
				return false;

			foreach (var body in actor.TraitsImplementing<WithInfantryBody>())
			{
				if (body.TryPlayCheerAnimation(actor))
					return true;
			}

			return false;
		}

		public static int CheerPlayer(Player player, bool playSound = true, bool audibleToAll = false, string cheerSound = "Cheer")
		{
			if (player == null)
				return 0;

			var world = player.World;
			var cheeredCount = 0;
			foreach (var actor in world.Actors)
			{
				if (actor.Owner != player || actor.Disposed || actor.IsDead || !actor.IsInWorld)
					continue;

				if (TryCheerActor(actor))
					cheeredCount++;
			}

			if (playSound && !string.IsNullOrEmpty(cheerSound) && Game.Sound != null)
			{
				var soundPlayer = audibleToAll ? null : player;
				Game.Sound.PlayNotification(world.Map.Rules, soundPlayer, "Sounds", cheerSound, player.Faction.InternalName);
			}

			return cheeredCount;
		}

		public int TriggerCheer(bool playSound = true, bool ignoreCooldown = false, bool audibleToAll = false)
		{
			if (!ignoreCooldown && cooldownTicks > 0)
				return 0;

			cooldownTicks = info.CooldownTicks;
			LastCheerTick = self.World.WorldTick;
			return CheerPlayer(self.Owner, playSound, audibleToAll, info.CheerSound);
		}

		void IResolveOrder.ResolveOrder(Actor selfActor, Order order)
		{
			if (order.OrderString == OrderName)
				TriggerCheer(playSound: true, ignoreCooldown: false, audibleToAll: false);
		}

		void ITick.Tick(Actor selfActor)
		{
			if (cooldownTicks > 0)
				cooldownTicks--;

			if (!celebratedWin && self.Owner.WinState == WinState.Won)
			{
				celebratedWin = true;
				if (self.World.WorldTick - LastCheerTick > info.CooldownTicks)
					TriggerCheer(playSound: true, ignoreCooldown: true, audibleToAll: false);
			}
		}
	}
}

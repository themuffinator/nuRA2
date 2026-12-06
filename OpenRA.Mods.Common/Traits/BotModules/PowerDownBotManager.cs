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
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI powerdown.",
		"You need to use PowerMultiplier on toggle control only on related buildings, for calculation of this bot module")]
	public class PowerDownBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Delay (in ticks) between two action on toggling powerdown.")]
		public readonly int Interval = 150;

		[Desc("Actors that allow this module to toggle")]
		public readonly FrozenSet<string> PowerDownTypes = [];

		[Desc("Order used by " + nameof(ToggleConditionOnOrderInfo) + " for powerdown on toggled actor.")]
		public readonly string PowerDownOrder = "PowerDown";

		public override object Create(ActorInitializer init) { return new PowerDownBotModule(init.Self, this); }
	}

	public class PowerDownBotModule : ConditionalTrait<PowerDownBotModuleInfo>, IBotTick, IGameSaveTraitData, INotifyActorDisposing
	{
		readonly World world;
		readonly Player player;
		readonly ActorIndex.OwnerAndNamesAndTrait<ToggleConditionOnOrderInfo> togglable;
		readonly Func<Actor, bool> isTogglableValid;

		// We keep a list to track toggled buildings for performance.
		readonly List<ToggledPowerWrapper> toggled = [];
		readonly List<ToggledPowerWrapper> onlineBuildingsBuffer = [];
		readonly List<Actor> togglingBuildingsBuffer = [];

		PowerManager playerPower;
		int toggleTick;

		sealed class ToggledPowerWrapper
		{
			public int ExpectedPowerChanging;
			public Actor Actor;
			public bool HasWeapon;

			public ToggledPowerWrapper(Actor a, int p, bool hasWeapon)
			{
				Actor = a;
				ExpectedPowerChanging = p;
				HasWeapon = hasWeapon;
			}
		}

		public PowerDownBotModule(Actor self, PowerDownBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			togglable = new ActorIndex.OwnerAndNamesAndTrait<ToggleConditionOnOrderInfo>(world, info.PowerDownTypes, player);

			isTogglableValid = a => a != null && a.Owner == self.Owner && !a.IsDead && a.IsInWorld;
		}

		protected override void Created(Actor self)
		{
			playerPower = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
		}

		protected override void TraitEnabled(Actor self)
		{
			toggleTick = world.LocalRandom.Next(Info.Interval);
		}

		// We calculate the approximate power changing if toggled on. Since we have no idea on the conditions set by users
		// Calculation here need user to use PowerMultiplier on toggle control only on related buildings, for calculation of this bot module.
		static int GetTogglePowerChanging(Actor a)
		{
			var power = 0;
			foreach (var t in a.TraitsImplementing<Power>())
				if (!t.IsTraitDisabled)
					power += t.Info.Amount;

			if (power == 0)
				return 0;

			var modifierSum = 0;
			var anyEnabled = false;
			foreach (var p in a.TraitsImplementing<PowerMultiplier>())
			{
				modifierSum += p.Info.Modifier;
				if (!p.IsTraitDisabled)
					anyEnabled = true;
			}

			var powerChangingIfToggled = power * (modifierSum - 100) / 100;
			if (anyEnabled)
				powerChangingIfToggled = -powerChangingIfToggled;

			return powerChangingIfToggled;
		}

		void PopulateOnlineBuildings()
		{
			onlineBuildingsBuffer.Clear();
			foreach (var a in togglable.Actors)
			{
				if (a.IsDead || !a.Info.HasTraitInfo<PowerInfo>())
					continue;

				// Note: it is OK if GetTogglePowerChanging is not accurate, when player is still in lowpower.
				// The bot will try to toggle off more buildings next bot tick.
				var powerChanging = GetTogglePowerChanging(a);
				if (powerChanging > 0)
					onlineBuildingsBuffer.Add(new ToggledPowerWrapper(a, powerChanging, AIUtils.GetActorMetadata(a.Info).HasWeapon));
			}

			// Power down non-weapon support structures before active armed base defenses.
			onlineBuildingsBuffer.Sort((a, b) =>
			{
				var weaponCmp = a.HasWeapon.CompareTo(b.HasWeapon);
				return weaponCmp != 0 ? weaponCmp : a.ExpectedPowerChanging.CompareTo(b.ExpectedPowerChanging);
			});
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (toggleTick > 0 || playerPower == null)
			{
				toggleTick--;
				return;
			}

			// Never toggle buildings offline during a temporary blackout (Spy infiltration, Floating Disc drain,
			// or own Force Shield): powering down buildings cannot end the outage and leaves them disabled afterward.
			if (playerPower.PowerOutageRemainingTicks > 0)
			{
				toggleTick = Info.Interval;
				return;
			}

			var power = playerPower.ExcessPower;
			togglingBuildingsBuffer.Clear();

			// When there is extra power, check if AI can toggle on (re-enable armed base defenses first).
			// TODO: captured disabled actors will never be toggled on
			if (power > 0 && toggled.Count > 0)
			{
				toggled.RemoveAll(bpw => !isTogglableValid(bpw.Actor));
				toggled.Sort((bpw1, bpw2) =>
				{
					var weaponCmp = bpw2.HasWeapon.CompareTo(bpw1.HasWeapon);
					return weaponCmp != 0 ? weaponCmp : bpw2.ExpectedPowerChanging.CompareTo(bpw1.ExpectedPowerChanging);
				});
				for (var i = 0; i < toggled.Count; i++)
				{
					var bpw = toggled[i];
					if (power + bpw.ExpectedPowerChanging < 0)
						continue;

					togglingBuildingsBuffer.Add(bpw.Actor);
					power += bpw.ExpectedPowerChanging;
					toggled.RemoveAt(i--);
				}
			}

			// When there is no power, check if AI can toggle off
			// and add those toggled to list for toggling on
			else if (power < 0)
			{
				PopulateOnlineBuildings();
				for (var i = 0; i < onlineBuildingsBuffer.Count; i++)
				{
					if (power > 0)
						break;

					var bpw = onlineBuildingsBuffer[i];
					togglingBuildingsBuffer.Add(bpw.Actor);
					toggled.Add(new ToggledPowerWrapper(bpw.Actor, -bpw.ExpectedPowerChanging, bpw.HasWeapon));
					power += bpw.ExpectedPowerChanging;
				}
			}

			if (togglingBuildingsBuffer.Count > 0)
				bot.QueueOrder(new Order(Info.PowerDownOrder, null, false, groupedActors: togglingBuildingsBuffer.ToArray()));

			toggleTick = Info.Interval;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			var data = new List<MiniYamlNode>();
			foreach (var tb in toggled.Where(td => isTogglableValid(td.Actor)))
				data.Add(new MiniYamlNode(FieldSaver.FormatValue(tb.Actor.ActorID), FieldSaver.FormatValue(tb.ExpectedPowerChanging)));

			return
			[
				new("ToggledBuildings", new MiniYaml("", data))
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var nodes = data.ToDictionary();

			if (nodes.TryGetValue("ToggledBuildings", out var toggledBuildingsNode))
			{
				foreach (var n in toggledBuildingsNode.Nodes)
				{
					var a = self.World.GetActorById(FieldLoader.GetValue<uint>(n.Key, n.Key));

					if (isTogglableValid(a))
						toggled.Add(new ToggledPowerWrapper(a, FieldLoader.GetValue<int>(n.Key, n.Value.Value), AIUtils.GetActorMetadata(a.Info).HasWeapon));
				}
			}
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			togglable.Dispose();
		}
	}
}

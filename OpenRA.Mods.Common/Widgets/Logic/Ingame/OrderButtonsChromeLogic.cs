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
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Orders;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public abstract class ChromeOrderButtonLogic<T> : ChromeLogic where T : IOrderGenerator
	{
		readonly World world;
		readonly IUserInputLock inputLock;
		readonly bool requiresOwnedBuildings;
		int ownedBuildingCount;

		protected ChromeOrderButtonLogic(Widget w, World world, string icon, bool requiresOwnedBuildings = false)
		{
			this.world = world;
			this.requiresOwnedBuildings = requiresOwnedBuildings;
			inputLock = world.WorldActor.TraitOrDefault<IUserInputLock>();

			if (w is not ButtonWidget widget)
				return;

			if (requiresOwnedBuildings)
			{
				ownedBuildingCount = CountOwnedBuildings();
				world.ActorAdded += OnActorAdded;
				world.ActorRemoved += OnActorRemoved;
			}

			widget.IsDisabled = IsButtonDisabled;

			widget.OnClick = () =>
			{
				if (IsButtonDisabled() || (inputLock != null && inputLock.IsUserInputLocked))
					return;

				if (world.OrderGenerator is T)
					world.CancelInputMode();
				else
					world.OrderGenerator = (IOrderGenerator)typeof(T).GetConstructor([typeof(World)])?.Invoke([world]);
			};

			widget.IsHighlighted = () => !widget.IsDisabled() && world.OrderGenerator is T;

			widget.Get<ImageWidget>("ICON").GetImageName =
				() => widget.IsDisabled() ? icon + "-disabled" : (world.OrderGenerator is T ? icon + "-active" : icon);
		}

		protected virtual bool IsButtonDisabled()
		{
			if (world.LocalPlayer == null)
				return true;

			if (requiresOwnedBuildings && ownedBuildingCount <= 0)
				return true;

			return false;
		}

		protected bool IsBeaconDisabled => inputLock != null && inputLock.DisableBeacons;

		int CountOwnedBuildings()
		{
			var localPlayer = world.LocalPlayer;
			if (localPlayer == null)
				return 0;

			var count = 0;
			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (a.IsInWorld && !a.IsDead && a.Owner == localPlayer)
					count++;
			}

			return count;
		}

		void OnActorAdded(Actor actor)
		{
			var localPlayer = world.LocalPlayer;
			if (localPlayer != null && actor.Owner == localPlayer && actor.Info.HasTraitInfo<BuildingInfo>())
				ownedBuildingCount++;
		}

		void OnActorRemoved(Actor actor)
		{
			var localPlayer = world.LocalPlayer;
			if (localPlayer != null && actor.Owner == localPlayer && actor.Info.HasTraitInfo<BuildingInfo>())
				ownedBuildingCount = Math.Max(0, ownedBuildingCount - 1);
		}

		public override void Tick()
		{
			if (requiresOwnedBuildings && ownedBuildingCount <= 0 && world.OrderGenerator is T)
				world.CancelInputMode();
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && requiresOwnedBuildings)
			{
				world.ActorAdded -= OnActorAdded;
				world.ActorRemoved -= OnActorRemoved;
			}

			base.Dispose(disposing);
		}
	}

	[method: ObjectCreator.UseCtor]
	public class SellOrderButtonLogic(Widget widget, World world)
		: ChromeOrderButtonLogic<SellOrderGenerator>(widget, world, "sell", requiresOwnedBuildings: true);

	[method: ObjectCreator.UseCtor]
	public class RepairOrderButtonLogic(Widget widget, World world)
		: ChromeOrderButtonLogic<RepairOrderGenerator>(widget, world, "repair", requiresOwnedBuildings: true);

	[method: ObjectCreator.UseCtor]
	public class PowerdownOrderButtonLogic(Widget widget, World world)
		: ChromeOrderButtonLogic<PowerDownOrderGenerator>(widget, world, "power", requiresOwnedBuildings: true);

	[method: ObjectCreator.UseCtor]
	public class BeaconOrderButtonLogic(Widget widget, World world)
		: ChromeOrderButtonLogic<BeaconOrderGenerator>(widget, world, "beacon")
	{
		protected override bool IsButtonDisabled()
		{
			return IsBeaconDisabled || base.IsButtonDisabled();
		}
	}
}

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
using System.Collections.Generic;
using Eluant;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Scripting;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Scripting
{
	public enum Trigger
	{
		OnIdle, OnDamaged, OnKilled, OnProduction, OnOtherProduction, OnBuildingPlaced, OnPlayerWon, OnPlayerLost,
		OnObjectiveAdded, OnObjectiveCompleted, OnObjectiveFailed, OnCapture, OnInfiltrated,
		OnAddedToWorld, OnRemovedFromWorld, OnDiscovered, OnPlayerDiscovered,
		OnPassengerEntered, OnPassengerExited, OnSold, OnSupportPowerActivated, OnTimerExpired
	}

	[Desc("Allows map scripts to attach triggers to this actor via the Triggers global.")]
	public class ScriptTriggersInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new ScriptTriggers(init.World, init.Self); }
	}

	public sealed class ScriptTriggers : INotifyIdle, INotifyDamage, INotifyKilled, INotifyProduction, INotifyBuildingPlaced, INotifyOtherProduction,
		INotifyObjectivesUpdated, INotifyCapture, INotifyInfiltrated, INotifyAddedToWorld, INotifyRemovedFromWorld, INotifyDiscovered, INotifyActorDisposing,
		INotifyPassengerEntered, INotifyPassengerExited, INotifySold, INotifySupportPower, INotifyWinStateChanged, INotifyTimeLimit
	{
		static readonly int TriggerCount = Enum.GetValues<Trigger>().Length;

		readonly World world;
		readonly Actor self;

		public event Action<Actor> OnKilledInternal;
		public event Action<Actor> OnCapturedInternal;
		public event Action<Actor> OnRemovedInternal;
		public event Action<Actor> OnAddedInternal;
		public event Action<Actor, Actor> OnProducedInternal;
		public event Action<Actor, Actor> OnOtherProducedInternal;

		List<Triggerable>[] triggerables;

		readonly struct Triggerable : IDisposable
		{
			public readonly LuaFunction Function;
			public readonly ScriptContext Context;
			public readonly LuaValue Self;
			public Triggerable(LuaFunction function, ScriptContext context, Actor self)
			{
				Function = (LuaFunction)function.CopyReference();
				Context = context;
				Self = self.ToLuaValue(Context);
			}

			public void Dispose()
			{
				Function.Dispose();
				Self.Dispose();
			}
		}

		public ScriptTriggers(World world, Actor self)
		{
			this.world = world;
			this.self = self;
		}

		List<Triggerable> TryGetTriggerables(Trigger trigger)
		{
			return triggerables?[(int)trigger];
		}

		public void RegisterCallback(Trigger trigger, LuaFunction func, ScriptContext context)
		{
			triggerables ??= new List<Triggerable>[TriggerCount];
			var list = triggerables[(int)trigger];
			if (list == null)
			{
				list = [];
				triggerables[(int)trigger] = list;
			}

			list.Add(new Triggerable(func, context, self));
		}

		public bool HasAnyCallbacksFor(Trigger trigger)
		{
			var list = TryGetTriggerables(trigger);
			return list != null && list.Count > 0;
		}

		void INotifyIdle.TickIdle(Actor self)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnIdle);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					f.Function.Call(f.Self).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnDamaged);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var b = e.Attacker.ToLuaValue(f.Context))
					using (var c = e.Damage.Value.ToLuaValue(f.Context))
						f.Function.Call(f.Self, b, c).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnKilled);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						using (var b = e.Attacker.ToLuaValue(f.Context))
							f.Function.Call(f.Self, b).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnKilledInternal?.Invoke(self);
		}

		void INotifyProduction.UnitProduced(Actor self, Actor other, CPos exit)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnProduction);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						using (var b = other.ToLuaValue(f.Context))
							f.Function.Call(f.Self, b).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnProducedInternal?.Invoke(self, other);
		}

		void INotifyWinStateChanged.OnPlayerWon(Player player)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnPlayerWon);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = player.ToLuaValue(f.Context))
						f.Function.Call(a).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyWinStateChanged.OnPlayerLost(Player player)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnPlayerLost);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = player.ToLuaValue(f.Context))
						f.Function.Call(a).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyObjectivesUpdated.OnObjectiveAdded(Player player, int id)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnObjectiveAdded);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = player.ToLuaValue(f.Context))
					using (var b = id.ToLuaValue(f.Context))
						f.Function.Call(a, b).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyObjectivesUpdated.OnObjectiveCompleted(Player player, int id)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnObjectiveCompleted);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = player.ToLuaValue(f.Context))
					using (var b = id.ToLuaValue(f.Context))
						f.Function.Call(a, b).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyObjectivesUpdated.OnObjectiveFailed(Player player, int id)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnObjectiveFailed);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = player.ToLuaValue(f.Context))
					using (var b = id.ToLuaValue(f.Context))
						f.Function.Call(a, b).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyBuildingPlaced.BuildingPlaced(Actor self, Actor building)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnBuildingPlaced);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var a = self.Owner.ToLuaValue(f.Context))
					using (var b = building.ToLuaValue(f.Context))
						f.Function.Call(a, b).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyCapture.OnCapture(Actor self, Actor captor, Player oldOwner, Player newOwner, BitSet<CaptureType> captureTypes)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnCapture);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						using (var b = captor.ToLuaValue(f.Context))
						using (var c = oldOwner.ToLuaValue(f.Context))
						using (var d = newOwner.ToLuaValue(f.Context))
							f.Function.Call(f.Self, b, c, d).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnCapturedInternal?.Invoke(self);
		}

		void INotifyInfiltrated.Infiltrated(Actor self, Actor infiltrator, BitSet<TargetableType> types)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnInfiltrated);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var b = infiltrator.ToLuaValue(f.Context))
						f.Function.Call(f.Self, b).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnAddedToWorld);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						f.Function.Call(f.Self).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnAddedInternal?.Invoke(self);
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnRemovedFromWorld);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						f.Function.Call(f.Self).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnRemovedInternal?.Invoke(self);
		}

		void INotifySold.Selling(Actor self) { }
		void INotifySold.Sold(Actor self)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnSold);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					f.Function.Call(f.Self).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyOtherProduction.UnitProducedByOther(Actor self, Actor producee, Actor produced, string productionType, TypeDictionary init)
		{
			if (world.Disposing)
				return;

			// Run Lua callbacks
			var list = TryGetTriggerables(Trigger.OnOtherProduction);
			if (list != null && list.Count > 0)
			{
				foreach (var f in list.ToArray())
				{
					try
					{
						using (var a = producee.ToLuaValue(f.Context))
						using (var b = produced.ToLuaValue(f.Context))
						using (var c = productionType.ToLuaValue(f.Context))
							f.Function.Call(a, b, c).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			// Run any internally bound callbacks
			OnOtherProducedInternal?.Invoke(producee, produced);
		}

		void INotifyDiscovered.OnDiscovered(Actor self, Player discoverer, bool playNotification)
		{
			if (world.Disposing)
				return;

			var discoveredList = TryGetTriggerables(Trigger.OnDiscovered);
			if (discoveredList != null && discoveredList.Count > 0)
			{
				foreach (var f in discoveredList.ToArray())
				{
					try
					{
						using (var b = discoverer.ToLuaValue(f.Context))
							f.Function.Call(f.Self, b).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}

			var playerDiscoveredList = TryGetTriggerables(Trigger.OnPlayerDiscovered);
			if (playerDiscoveredList != null && playerDiscoveredList.Count > 0)
			{
				foreach (var f in playerDiscoveredList.ToArray())
				{
					try
					{
						using (var a = self.Owner.ToLuaValue(f.Context))
						using (var b = discoverer.ToLuaValue(f.Context))
							f.Function.Call(a, b, f.Self).Dispose();
					}
					catch (Exception ex)
					{
						f.Context.FatalError(ex);
						return;
					}
				}
			}
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnPassengerEntered);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var trans = self.ToLuaValue(f.Context))
					using (var pass = passenger.ToLuaValue(f.Context))
						f.Function.Call(trans, pass).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnPassengerExited);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var trans = self.ToLuaValue(f.Context))
					using (var pass = passenger.ToLuaValue(f.Context))
						f.Function.Call(trans, pass).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifySupportPower.Charged(Actor self) { }
		void INotifySupportPower.Activated(Actor self, string orderName)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnSupportPowerActivated);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					using (var name = orderName.ToLuaValue(f.Context))
						f.Function.Call(f.Self, name).Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		void INotifyTimeLimit.NotifyTimerExpired(Actor self)
		{
			if (world.Disposing)
				return;

			var list = TryGetTriggerables(Trigger.OnTimerExpired);
			if (list == null || list.Count == 0)
				return;

			foreach (var f in list.ToArray())
			{
				try
				{
					f.Function.Call().Dispose();
				}
				catch (Exception ex)
				{
					f.Context.FatalError(ex);
					return;
				}
			}
		}

		public void Clear(Trigger trigger)
		{
			var list = TryGetTriggerables(trigger);
			if (list == null || list.Count == 0)
				return;

			var toDispose = list.ToArray();
			list.Clear();
			world.AddFrameEndTask(w =>
			{
				foreach (var f in toDispose)
					f.Dispose();
			});
		}

		public void ClearAll()
		{
			if (triggerables == null)
				return;

			var toDispose = new List<Triggerable>();
			for (var i = 0; i < triggerables.Length; i++)
			{
				var list = triggerables[i];
				if (list == null || list.Count == 0)
					continue;

				toDispose.AddRange(list);
				list.Clear();
			}

			if (toDispose.Count == 0)
				return;

			world.AddFrameEndTask(w =>
			{
				for (var i = 0; i < toDispose.Count; i++)
					toDispose[i].Dispose();
			});
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			ClearAll();
		}
	}
}

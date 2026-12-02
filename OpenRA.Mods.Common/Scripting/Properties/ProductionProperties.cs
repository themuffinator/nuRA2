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
using System.Linq;
using Eluant;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Scripting;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Scripting
{
	[ScriptPropertyGroup("Production")]
	public class ProductionProperties : ScriptActorProperties, Requires<ProductionInfo>
	{
		readonly Production[] productionTraits;

		public ProductionProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			productionTraits = self.TraitsImplementing<Production>().ToArray();
		}

		[ScriptActorPropertyActivity]
		[Desc("Build a unit, ignoring the production queue. The activity will wait if the exit is blocked.",
			"If productionType is nil or unavailable, then an exit will be selected based on 'Buildable.BuildAtProductionType'.",
			"If 'Buildable.BuildAtProductionType' is not set either, a random exit will be selected.")]
		public void Produce(string actorType, string factionVariant = null, string productionType = null)
		{
			if (string.IsNullOrEmpty(actorType) || !Self.World.Map.Rules.Actors.TryGetValue(actorType, out var actorInfo))
				throw new LuaException($"Unknown actor type '{actorType}'");

			var bi = actorInfo.TraitInfoOrDefault<BuildableInfo>();
			if (bi == null)
				throw new LuaException($"Actor of type '{actorType}' cannot be produced.");
			Self.QueueActivity(new WaitFor(() =>
			{
				// Go through all available traits and see which one successfully produces
				foreach (var p in productionTraits)
				{
					var type = productionType ?? bi.BuildAtProductionType;
					if (!string.IsNullOrEmpty(type) && !p.Info.Produces.Contains(type))
						continue;

					var inits = new TypeDictionary
					{
						new OwnerInit(Self.Owner),
						new FactionInit(factionVariant ?? BuildableInfo.GetInitialFaction(actorInfo, p.Faction))
					};

					if (p.Produce(Self, actorInfo, type, inits, 0))
						return true;
				}

				// We didn't produce anything, wait until we do
				return false;
			}));
		}
	}

	[ScriptPropertyGroup("Production")]
	public class RallyPointProperties : ScriptActorProperties, Requires<RallyPointInfo>
	{
		readonly RallyPoint rp;

		public RallyPointProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			rp = self.Trait<RallyPoint>();
		}

		[Desc("Query or set a factory's rally point.")]
		public CPos RallyPoint
		{
			get
			{
				if (rp.Path.Count > 0)
					return rp.Path[^1];

				var exit = Self.NearestExitOrDefault(Self.CenterPosition);
				if (exit != null)
					return Self.Location + exit.Info.ExitCell;

				return Self.Location;
			}
			set => rp.Path = [value];
		}
	}

	[ScriptPropertyGroup("Production")]
	public class PrimaryBuildingProperties : ScriptActorProperties, Requires<PrimaryBuildingInfo>
	{
		readonly PrimaryBuilding pb;

		public PrimaryBuildingProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			pb = self.Trait<PrimaryBuilding>();
		}

		[Desc("Query or set the factory's primary building status.")]
		public bool IsPrimaryBuilding
		{
			get => pb.IsPrimary;
			set => pb.SetPrimaryProducer(Self, value);
		}
	}

	[ScriptPropertyGroup("Production")]
	public class ProductionQueueProperties : ScriptActorProperties, Requires<ProductionQueueInfo>, Requires<ScriptTriggersInfo>
	{
		readonly ProductionQueue[] queues;
		readonly ScriptTriggers triggers;

		public ProductionQueueProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			queues = self.TraitsImplementing<ProductionQueue>().ToArray();
			triggers = TriggerGlobal.GetScriptTriggers(self);
		}

		[Desc("Build the specified set of actors using a TD-style (per building) production queue. " +
			"The function will return true if production could be started, false otherwise. " +
			"If an actionFunc is given, it will be called as actionFunc(actors: actor[]) once " +
			"production of all actors has been completed.  The actors array is guaranteed to " +
			"only contain alive actors.")]
		public bool Build(string[] actorTypes, [ScriptEmmyTypeOverride("fun(actors: actor[])")] LuaFunction actionFunc = null)
		{
			if (actorTypes == null || actorTypes.Length == 0)
				return false;

			if (triggers.HasAnyCallbacksFor(Trigger.OnProduction))
				return false;

			var queue = queues.Where(q => q.Enabled && actorTypes.All(t => GetBuildableInfo(t).Queue.Contains(q.Info.Type)))
				.FirstOrDefault(q => !q.AllQueued().Any());

			if (queue == null)
				return false;

			if (actionFunc != null)
			{
				var player = Self.Owner;
				var squadSize = actorTypes.Length;
				var squad = new List<Actor>();
				var func = actionFunc.CopyReference() as LuaFunction;

				void ProductionHandler(Actor factory, Actor unit)
				{
					if (player != factory.Owner)
					{
						triggers.OnProducedInternal -= ProductionHandler;
						func?.Dispose();
						return;
					}

					squad.Add(unit);
					if (squad.Count >= squadSize)
					{
						triggers.OnProducedInternal -= ProductionHandler;
						try
						{
							using (func)
							using (var luaSquad = squad.Where(u => !u.IsDead).ToArray().ToLuaValue(Context))
								func?.Call(luaSquad).Dispose();
						}
						catch (Exception e)
						{
							Context.FatalError(e);
						}
					}
				}

				triggers.OnProducedInternal += ProductionHandler;
			}

			foreach (var actorType in actorTypes)
				queue.ResolveOrder(Self, Order.StartProduction(Self, actorType, 1));

			return true;
		}

		[Desc("Check whether the factory's production queue that builds this type of actor is currently busy. " +
			"Note: it does not check whether this particular type of actor is being produced.")]
		public bool IsProducing(string actorType)
		{
			if (triggers.HasAnyCallbacksFor(Trigger.OnProduction))
				return true;

			return queues.Any(q => q.Enabled && GetBuildableInfo(actorType).Queue.Contains(q.Info.Type) && q.AllQueued().Any());
		}

		BuildableInfo GetBuildableInfo(string actorType)
		{
			if (string.IsNullOrEmpty(actorType) || !Self.World.Map.Rules.Actors.TryGetValue(actorType, out var ri))
				throw new LuaException($"Unknown actor type '{actorType}'");

			var bi = ri.TraitInfoOrDefault<BuildableInfo>();
			if (bi == null)
				throw new LuaException($"Actor of type {actorType} cannot be produced");

			return bi;
		}
	}

	[ScriptPropertyGroup("Production")]
	public class ClassicProductionQueueProperties : ScriptPlayerProperties, Requires<ClassicProductionQueueInfo>, Requires<ScriptTriggersInfo>
	{
		sealed class ActiveProductionHandler(ClassicProductionQueue[] queues, string[] queueTypes, Action<Actor, Actor> callback, Action cleanup)
		{
			public readonly ClassicProductionQueue[] Queues = queues;
			public readonly string[] QueueTypes = queueTypes;
			public readonly Action<Actor, Actor> Callback = callback;
			public readonly Action Cleanup = cleanup;
		}

		readonly Dictionary<string, ActiveProductionHandler> productionHandlers;
		readonly ClassicProductionQueue[] allQueues;

		public ClassicProductionQueueProperties(ScriptContext context, Player player)
			: base(context, player)
		{
			productionHandlers = [];
			allQueues = player.PlayerActor.TraitsImplementing<ClassicProductionQueue>().ToArray();

			void GlobalProductionHandler(Actor factory, Actor unit)
			{
				if (factory.Owner != player)
					return;

				var bi = unit.Info.TraitInfoOrDefault<BuildableInfo>();
				if (bi == null)
					return;

				foreach (var queue in bi.Queue)
				{
					if (productionHandlers.TryGetValue(queue, out var productionHandler))
					{
						productionHandler.Callback(factory, unit);
						break;
					}
				}
			}

			var triggers = TriggerGlobal.GetScriptTriggers(player.PlayerActor);
			triggers.OnOtherProducedInternal += GlobalProductionHandler;
		}

		void PruneStaleProductionHandlers()
		{
			if (productionHandlers.Count == 0)
				return;

			List<ActiveProductionHandler> stale = null;
			foreach (var handler in productionHandlers.Values)
			{
				var anyActive = false;
				for (var i = 0; i < handler.Queues.Length; i++)
				{
					var q = handler.Queues[i];
					if (!q.Actor.IsDead && !q.Actor.Disposed && q.AllQueued().Any())
					{
						anyActive = true;
						break;
					}
				}

				if (!anyActive)
				{
					stale ??= [];
					if (!stale.Contains(handler))
						stale.Add(handler);
				}
			}

			if (stale == null)
				return;

			for (var i = 0; i < stale.Count; i++)
			{
				var handler = stale[i];
				foreach (var qt in handler.QueueTypes)
					productionHandlers.Remove(qt);
				handler.Cleanup();
			}
		}

		ClassicProductionQueue FindEnabledQueue(BuildableInfo bi)
		{
			foreach (var queueType in bi.Queue)
			{
				var q = allQueues.FirstOrDefault(x => x.Enabled && x.Info.Type == queueType);
				if (q != null)
					return q;
			}

			return null;
		}

		[Desc("Build the specified set of actors using classic (RA-style) production queues. " +
			"The function will return true if production could be started, false otherwise. " +
			"If an actionFunc is given, it will be called as actionFunc(actors: actor[]) once " +
			"production of all actors has been completed. The actors array is guaranteed to " +
			"only contain alive actors. Note: This function will fail to work when called " +
			"during the first tick.")]
		public bool Build(string[] actorTypes, [ScriptEmmyTypeOverride("fun(actors: actor[])")] LuaFunction actionFunc = null)
		{
			if (actorTypes == null || actorTypes.Length == 0)
				return false;

			PruneStaleProductionHandlers();

			var typeToQueueMap = new Dictionary<string, ClassicProductionQueue>();
			foreach (var actorType in actorTypes.Distinct())
			{
				var q = FindEnabledQueue(GetBuildableInfo(actorType));
				if (q == null)
					return false;

				typeToQueueMap.Add(actorType, q);
			}

			// PERF: queues tend to live for a long time so cast to array.
			var queues = typeToQueueMap.Values.Distinct().ToArray();
			var queueTypes = queues.Select(q => q.Info.Type).ToArray();
			if (queueTypes.Any(productionHandlers.ContainsKey))
				return false;

			if (queues.Any(q => q.AllQueued().Any()))
				return false;

			if (actionFunc != null)
			{
				var squadSize = actorTypes.Length;
				var squad = new List<Actor>();
				var func = actionFunc.CopyReference() as LuaFunction;
				var disposedFunc = false;

				void CleanupFunc()
				{
					if (!disposedFunc)
					{
						disposedFunc = true;
						func?.Dispose();
					}
				}

				void ProductionHandler(Actor factory, Actor unit)
				{
					squad.Add(unit);
					if (squad.Count >= squadSize)
					{
						foreach (var q in queueTypes)
							productionHandlers.Remove(q);

						try
						{
							disposedFunc = true;
							using (func)
							using (var luaSquad = squad.Where(u => !u.IsDead).ToArray().ToLuaValue(Context))
								func?.Call(luaSquad).Dispose();
						}
						catch (Exception e)
						{
							Context.FatalError(e);
						}
					}
				}

				var activeHandler = new ActiveProductionHandler(queues, queueTypes, ProductionHandler, CleanupFunc);
				foreach (var q in queueTypes)
					productionHandlers.Add(q, activeHandler);
			}

			foreach (var actorType in actorTypes)
			{
				var queue = typeToQueueMap[actorType];
				queue.ResolveOrder(queue.Actor, Order.StartProduction(queue.Actor, actorType, 1));
			}

			return true;
		}

		[Desc("Check whether the production queue that builds this type of actor is currently busy. " +
			"Note: it does not check whether this particular type of actor is being produced.")]
		public bool IsProducing(string actorType)
		{
			PruneStaleProductionHandlers();

			var cpq = FindEnabledQueue(GetBuildableInfo(actorType));
			if (cpq == null)
				return true;

			return productionHandlers.ContainsKey(cpq.Info.Type) || cpq.AllQueued().Any();
		}

		BuildableInfo GetBuildableInfo(string actorType)
		{
			if (string.IsNullOrEmpty(actorType) || !Player.World.Map.Rules.Actors.TryGetValue(actorType, out var ri))
				throw new LuaException($"Unknown actor type '{actorType}'");

			var bi = ri.TraitInfoOrDefault<BuildableInfo>();
			if (bi == null)
				throw new LuaException($"Actor of type {actorType} cannot be produced");

			return bi;
		}
	}
}

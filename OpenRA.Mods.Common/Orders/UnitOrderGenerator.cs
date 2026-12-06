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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Orders;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Orders
{
	public class UnitOrderGenerator : IOrderGenerator
	{
		readonly string worldSelectCursor = ChromeMetrics.Get<string>("WorldSelectCursor");
		readonly string worldDefaultCursor = ChromeMetrics.Get<string>("WorldDefaultCursor");
		readonly GameSettings gameSettings;

		protected virtual MouseActionType ActionType => MouseActionType.Contextual;
		public MouseButton ActionButton => gameSettings.ResolveActionButton(ActionType);
		public MouseButton CancelButton => gameSettings.ResolveCancelButton(ActionType);

		public UnitOrderGenerator(World world)
		{
			gameSettings = Game.Settings.Game;
			HasIssuedQueuedCommand = false;
		}

		protected static List<Target> ActorTargetsForInput(World world, int2 worldPixel, MouseInput mi)
		{
			var targets = new List<Target>();
			foreach (var actor in world.ScreenMap.ActorsAtMouse(mi)
				.Where(a => !a.Actor.IsDead && a.Actor.Info.HasTraitInfo<ITargetableInfo>() && !world.FogObscures(a.Actor))
				.OrderedBySelectionPriority(worldPixel, mi.Modifiers))
				targets.Add(Target.FromActor(actor));

			foreach (var frozen in world.ScreenMap.FrozenActorsAtMouse(world.RenderPlayer, mi)
				.Where(a => a.Info.HasTraitInfo<ITargetableInfo>() && a.Visible && a.HasRenderables)
				.OrderedBySelectionPriority(worldPixel, mi.Modifiers))
				targets.Add(Target.FromFrozenActor(frozen));

			return targets;
		}

		protected static Target TargetForInput(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			var actor = world.ScreenMap.ActorsAtMouse(mi)
				.Where(a => !a.Actor.IsDead && a.Actor.Info.HasTraitInfo<ITargetableInfo>() && !world.FogObscures(a.Actor))
				.WithHighestSelectionPriority(worldPixel, mi.Modifiers);

			if (actor != null)
				return Target.FromActor(actor);

			var frozen = world.ScreenMap.FrozenActorsAtMouse(world.RenderPlayer, mi)
				.Where(a => a.Info.HasTraitInfo<ITargetableInfo>() && a.Visible && a.HasRenderables)
				.WithHighestSelectionPriority(worldPixel, mi.Modifiers);

			if (frozen != null)
				return Target.FromFrozenActor(frozen);

			return Target.FromCell(world, cell);
		}

		public virtual IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (mi.Button == ActionButton)
				return OrderInner(world, cell, worldPixel, mi);
			if (mi.Button == CancelButton)
				world.CancelInputMode();

			return [];
		}

		public virtual IEnumerable<Order> OrderMinimap(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (mi.Button != ActionButton)
				return [];

			if (GetType() != typeof(UnitOrderGenerator))
				return OrderInner(world, cell, worldPixel, mi);

			return OrderMinimapInner(world, cell, worldPixel, mi);
		}

		protected IEnumerable<Order> OrderMinimapInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (world.LocalPlayer == null || world.Selection.Actors.Count == 0)
				return [];

			if (gameSettings.MouseControlStyle == MouseControlStyle.Classic
				&& !InputOverridesSelection(world, worldPixel, mi, true))
				return [];

			return OrderForSelection(world, cell, worldPixel, mi, true);
		}

		protected virtual IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			return OrderForSelection(world, cell, worldPixel, mi, false);
		}

		IEnumerable<Order> OrderForSelection(World world, CPos cell, int2 worldPixel, MouseInput mi, bool fromMinimap)
		{
			List<UnitOrderResult> orders;
			if (gameSettings.MouseControlStyle != MouseControlStyle.Classic)
			{
				var actorTargets = ActorTargetsForInput(world, worldPixel, mi);
				orders = world.Selection.Actors
					.Select(a => OrderForUnit(a, actorTargets, cell, mi, fromMinimap))
					.Where(o => o != null)
					.ToList();
			}
			else
			{
				var target = TargetForInput(world, cell, worldPixel, mi);
				orders = world.Selection.Actors
					.Select(a => OrderForUnit(a, target, cell, mi, fromMinimap))
					.Where(o => o != null)
					.ToList();
			}

			var actorsInvolved = orders.Select(o => o.Actor).Distinct().ToArray();
			if (actorsInvolved.Length == 0)
				yield break;

			// HACK: This is required by the hacky player actions-per-minute calculation
			// TODO: Reimplement APM properly and then remove this
			yield return new Order("CreateGroup", actorsInvolved[0].Owner.PlayerActor, false, actorsInvolved);

			foreach (var o in orders)
				yield return CheckSameOrder(o.Order, o.Trait.IssueOrder(o.Actor, o.Order, o.Target, mi.Modifiers.HasModifier(Modifiers.Shift)));
		}

		public virtual void Tick(World world) { }

		public virtual IEnumerable<IRenderable> Render(WorldRenderer wr, World world) { yield break; }
		public virtual IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }
		public virtual IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world) { yield break; }

		public virtual string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			var target = TargetForInput(world, cell, worldPixel, mi);

			bool useSelect;
			if (gameSettings.MouseControlStyle == MouseControlStyle.Classic && !InputOverridesSelection(world, worldPixel, mi))
				useSelect = target.Type == TargetType.Actor && target.Actor.Info.HasTraitInfo<ISelectableInfo>();
			else
			{
				IEnumerable<UnitOrderResult> ordersWithCursor;
				if (gameSettings.MouseControlStyle != MouseControlStyle.Classic)
				{
					var actorTargets = ActorTargetsForInput(world, worldPixel, mi);
					ordersWithCursor = world.Selection.Actors
						.Select(a => OrderForUnit(a, actorTargets, cell, mi))
						.Where(o => o != null && o.Cursor != null);
				}
				else
				{
					ordersWithCursor = world.Selection.Actors
						.Select(a => OrderForUnit(a, target, cell, mi))
						.Where(o => o != null && o.Cursor != null);
				}

				var cursorOrder = ordersWithCursor.MaxByOrDefault(o => o.Order.OrderPriority);

				// In non-classic modes, if an overlapping higher-priority actor (e.g. a friendly infantryman standing
				// in front of a garrisonable building) yielded no order and we matched a lower-priority actor target
				// that overrides selection (e.g. EnterGarrison), show that action cursor rather than Select.
				var matchedUnderlyingActorOrder = gameSettings.MouseControlStyle != MouseControlStyle.Classic
					&& cursorOrder != null
					&& cursorOrder.Target.Type != TargetType.Terrain
					&& cursorOrder.Target != target;

				useSelect = !matchedUnderlyingActorOrder
					&& target.Type == TargetType.Actor && target.Actor.Info.HasTraitInfo<ISelectableInfo>()
					&& (cursorOrder == null || world.Selection.Actors.Count == 0 || !InputOverridesSelection(world, worldPixel, mi));

				if (!useSelect && cursorOrder != null)
					return cursorOrder.Cursor;
			}

			return useSelect ? worldSelectCursor : worldDefaultCursor;
		}

		public virtual string GetMinimapCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (GetType() != typeof(UnitOrderGenerator))
				return GetCursor(world, cell, worldPixel, mi);

			return GetDefaultMinimapCursor(world, cell, worldPixel, mi);
		}

		protected string GetDefaultMinimapCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (world.LocalPlayer == null || world.Selection.Actors.Count == 0)
				return null;

			if (gameSettings.MouseControlStyle == MouseControlStyle.Classic)
			{
				if (!InputOverridesSelection(world, worldPixel, mi, true))
					return null;

				var target = TargetForInput(world, cell, worldPixel, mi);
				var cursorOrder = world.Selection.Actors
					.Select(a => OrderForUnit(a, target, cell, mi, true))
					.Where(o => o != null && o.Cursor != null)
					.MaxByOrDefault(o => o.Order.OrderPriority);

				return cursorOrder?.Cursor;
			}
			else
			{
				var actorTargets = ActorTargetsForInput(world, worldPixel, mi);
				var cursorOrder = world.Selection.Actors
					.Select(a => OrderForUnit(a, actorTargets, cell, mi, true))
					.Where(o => o != null && o.Cursor != null)
					.MaxByOrDefault(o => o.Order.OrderPriority);

				return cursorOrder?.Cursor;
			}
		}

		public void Deactivate() { }

		bool IOrderGenerator.HandleKeyPress(KeyInput e) { return false; }

		// Used for classic mouse orders, determines whether or not action at xy is move or select
		public virtual bool InputOverridesSelection(World world, int2 xy, MouseInput mi)
		{
			return InputOverridesSelection(world, xy, mi, false);
		}

		protected bool InputOverridesSelection(World world, int2 xy, MouseInput mi, bool fromMinimap)
		{
			var actor = world.ScreenMap.ActorsAtMouse(xy)
				.Where(a =>
					!a.Actor.IsDead &&
					a.Actor.Info.HasTraitInfo<ISelectableInfo>() &&
					(a.Actor.Owner.IsAlliedWith(world.RenderPlayer) || !world.FogObscures(a.Actor)))
				.WithHighestSelectionPriority(xy, mi.Modifiers);

			if (actor == null)
				return true;

			var target = Target.FromActor(actor);
			var cell = world.Map.CellContaining(target.CenterPosition);
			var actorsAt = world.ActorMap.GetActorsAt(cell).ToList();

			var modifiers = TargetModifiers.None;
			if (mi.Modifiers.HasModifier(Modifiers.Ctrl))
				modifiers |= TargetModifiers.ForceAttack;
			if (mi.Modifiers.HasModifier(Modifiers.Shift))
				modifiers |= TargetModifiers.ForceQueue;
			if (mi.Modifiers.HasModifier(Modifiers.Alt))
				modifiers |= TargetModifiers.ForceMove;

			foreach (var a in world.Selection.Actors)
			{
				var o = OrderForUnit(a, target, cell, mi, fromMinimap);
				if (o != null && o.Order.TargetOverridesSelection(a, target, actorsAt, cell, modifiers))
					return true;
			}

			return false;
		}

		public virtual void SelectionChanged(World world, IEnumerable<Actor> selected) { }

		protected UnitOrderResult OrderForUnit(Actor self, IReadOnlyList<Target> actorTargets, CPos xy, MouseInput mi, bool fromMinimap = false)
		{
			if (self.Owner != self.World.LocalPlayer || self.World.IsGameOver || self.Disposed)
				return null;

			var modifiers = TargetModifiers.None;
			if (mi.Modifiers.HasModifier(Modifiers.Ctrl))
				modifiers |= TargetModifiers.ForceAttack;
			if (mi.Modifiers.HasModifier(Modifiers.Shift))
				modifiers |= TargetModifiers.ForceQueue;
			if (mi.Modifiers.HasModifier(Modifiers.Alt))
				modifiers |= TargetModifiers.ForceMove;

			var orders = self.TraitsImplementing<IIssueOrder>()
				.SelectMany(trait => trait.Orders.Select(x => new { Trait = trait, Order = x }))
				.OrderByDescending(x => x.Order.OrderPriority)
				.ToList();

			var blockForceAttackTerrainFallback = false;
			for (var t = 0; t < actorTargets.Count; t++)
			{
				var candidate = actorTargets[t];
				if (!candidate.IsValidFor(self))
					continue;

				// When force-attacking a cell outside an allied production building's solid footprint (e.g. a War Factory exit cell),
				// target the ground cell directly instead of accidentally shooting the friendly factory.
				if (modifiers.HasModifier(TargetModifiers.ForceAttack)
					&& candidate.Type == TargetType.Actor
					&& candidate.Actor.Owner.IsAlliedWith(self.Owner)
					&& candidate.Actor.Info.HasTraitInfo<ProductionInfo>()
					&& candidate.Actor.OccupiesSpace != null
					&& !candidate.Actor.OccupiesSpace.OccupiedCells().Any(c => c.Cell == xy))
					continue;

				foreach (var o in orders)
				{
					if (fromMinimap && !o.Order.AllowMinimap)
						continue;

					var localModifiers = modifiers;
					string cursor = null;
					if (o.Order.CanTarget(self, candidate, ref localModifiers, ref cursor))
						return new UnitOrderResult(self, o.Order, o.Trait, cursor, candidate);
				}

				if (modifiers.HasModifier(TargetModifiers.ForceAttack)
					&& candidate.Type == TargetType.Actor
					&& candidate.Actor.Owner.IsAlliedWith(self.Owner)
					&& ForbidsForceAttackOnAllies(self))
					blockForceAttackTerrainFallback = true;
			}

			if (blockForceAttackTerrainFallback)
				return null;

			var cellTarget = Target.FromCell(self.World, xy);
			if (!cellTarget.IsValidFor(self))
				return null;

			foreach (var o in orders)
			{
				if (fromMinimap && !o.Order.AllowMinimap)
					continue;

				var localModifiers = modifiers;
				string cursor = null;
				if (o.Order.CanTarget(self, cellTarget, ref localModifiers, ref cursor))
					return new UnitOrderResult(self, o.Order, o.Trait, cursor, cellTarget);
			}

			return null;
		}

		/// <summary>
		/// Returns the most appropriate order for a given actor and target.
		/// First priority is given to orders that interact with the given actors.
		/// Second priority is given to actors in the given cell.
		/// </summary>
		protected UnitOrderResult OrderForUnit(Actor self, Target target, CPos xy, MouseInput mi, bool fromMinimap = false)
		{
			if (self.Owner != self.World.LocalPlayer)
				return null;

			if (self.World.IsGameOver)
				return null;

			if (self.Disposed || !target.IsValidFor(self))
				return null;

			var modifiers = TargetModifiers.None;
			if (mi.Modifiers.HasModifier(Modifiers.Ctrl))
				modifiers |= TargetModifiers.ForceAttack;
			if (mi.Modifiers.HasModifier(Modifiers.Shift))
				modifiers |= TargetModifiers.ForceQueue;
			if (mi.Modifiers.HasModifier(Modifiers.Alt))
				modifiers |= TargetModifiers.ForceMove;

			var orders = self.TraitsImplementing<IIssueOrder>()
				.SelectMany(trait => trait.Orders.Select(x => new { Trait = trait, Order = x }))
				.OrderByDescending(x => x.Order.OrderPriority)
				.ToList();

			// When force-attacking a cell outside an allied production building's solid footprint (e.g. a War Factory exit cell),
			// target the ground cell directly instead of accidentally shooting the friendly factory.
			if (modifiers.HasModifier(TargetModifiers.ForceAttack)
				&& target.Type == TargetType.Actor
				&& target.Actor.Owner.IsAlliedWith(self.Owner)
				&& target.Actor.Info.HasTraitInfo<ProductionInfo>()
				&& target.Actor.OccupiesSpace != null
				&& !target.Actor.OccupiesSpace.OccupiedCells().Any(c => c.Cell == xy))
				target = Target.FromCell(self.World, xy);

			for (var i = 0; i < 2; i++)
			{
				foreach (var o in orders)
				{
					if (fromMinimap && !o.Order.AllowMinimap)
						continue;

					var localModifiers = modifiers;
					string cursor = null;
					if (o.Order.CanTarget(self, target, ref localModifiers, ref cursor))
						return new UnitOrderResult(self, o.Order, o.Trait, cursor, target);
				}

				// If we already checked the terrain cell target, don't scan all orders a second time
				if (target.Type == TargetType.Terrain)
					break;

				// Do not fall through to force-attacking the terrain under an allied actor when this unit forbids ally force-attack
				if (modifiers.HasModifier(TargetModifiers.ForceAttack)
					&& target.Type == TargetType.Actor
					&& target.Actor.Owner.IsAlliedWith(self.Owner)
					&& ForbidsForceAttackOnAllies(self))
					break;

				// No valid orders, so check for orders against the cell
				target = Target.FromCell(self.World, xy);
			}

			return null;
		}

		static bool ForbidsForceAttackOnAllies(Actor self)
		{
			var hasActiveAttack = false;
			foreach (var ab in self.TraitsImplementing<AttackBase>())
			{
				if (ab.IsTraitDisabled)
					continue;

				hasActiveAttack = true;
				if (ab.ForceAttackTargetStances().HasRelationship(PlayerRelationship.Ally))
					return false;
			}

			return hasActiveAttack;
		}

		static Order CheckSameOrder(IOrderTargeter iot, Order order)
		{
			if (order == null && iot.OrderID != null)
				TextNotificationsManager.Debug("BUG: in order targeter - decided on {0} but then didn't order", iot.OrderID);
			else if (order != null && iot.OrderID != order.OrderString)
				TextNotificationsManager.Debug("BUG: in order targeter - decided on {0} but ordered {1}", iot.OrderID, order.OrderString);
			return order;
		}

		protected sealed class UnitOrderResult(Actor actor, IOrderTargeter order, IIssueOrder trait, string cursor, in Target target)
		{
			public readonly Actor Actor = actor;
			public readonly IOrderTargeter Order = order;
			public readonly IIssueOrder Trait = trait;
			public readonly string Cursor = cursor;
			public ref readonly Target Target => ref target;

			readonly Target target = target;
		}

		public virtual bool ClearSelectionOnLeftClick => true;
		public virtual bool HasIssuedQueuedCommand { get; set; }
	}
}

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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Traits
{
	public interface ICreatesFrozenActors
	{
		void OnVisibilityChanged(FrozenActor frozen);
	}

	[TraitLocation(SystemActors.Player)]
	[Desc("Required for FrozenUnderFog to work. Attach this to the player actor.")]
	public class FrozenActorLayerInfo : TraitInfo, Requires<ShroudInfo>
	{
		[Desc("Size of partition bins (cells)")]
		public readonly int BinSize = 10;

		public override object Create(ActorInitializer init) { return new FrozenActorLayer(init.Self, this); }
	}

	public class FrozenActor
	{
		public readonly PPos[] Footprint;
		public readonly WPos CenterPosition;
		readonly Actor actor;
		readonly ICreatesFrozenActors frozenTrait;
		readonly Shroud shroud;

		public Player Viewer { get; }
		public Player Owner { get; private set; }
		public BitSet<TargetableType> TargetTypes { get; private set; }
		public IEnumerable<WPos> TargetablePositions => TargetablePositionsList;
		internal List<WPos> TargetablePositionsList { get; } = [];

		public ITooltipInfo TooltipInfo { get; private set; }
		public Player TooltipOwner { get; private set; }
		readonly ITooltip[] tooltips;

		public int HP { get; private set; }
		public DamageState DamageState { get; private set; }
		readonly IHealth health;

		readonly IVisibilityModifier[] visibilityModifiers;

		// The Visible flag is tied directly to the actor visibility under the fog.
		// If Visible is true, the actor is made invisible (via FrozenUnderFog/IDefaultVisibility)
		// and this FrozenActor is rendered instead.
		// The Hidden flag covers the edge case that occurs when the backing actor was last "seen"
		// but not actually visible because a visibility modifier hid the actor. Setting Visible to
		// true when the actor is hidden under the fog would leak the actors position via the
		// tooltips and AutoTargetability, and keeping Visible as false would cause the actor to be
		// rendered under the fog.
		public bool Visible { get; private set; } = true;
		public bool Hidden { get; private set; } = false;

		public bool Shrouded { get; private set; }
		public bool NeedRenderables { get; set; }
		public bool UpdateVisibilityNextTick { get; set; }
		public IRenderable[] Renderables = NoRenderables;
		public Rectangle[] ScreenBounds = NoBounds;

		public Polygon MouseBounds = Polygon.Empty;

		static readonly IRenderable[] NoRenderables = [];
		static readonly Rectangle[] NoBounds = [];

		int flashTicks;
		TintModifiers flashModifiers;
		Vector3 flashTint;
		float? flashAlpha;
		internal FrozenActorLayer Layer;
		internal bool IsInNonVisibleList;
		internal int NonVisibleListIndex = -1;
		internal bool IsCountedVisible;

		public bool IsFlashing => flashTicks > 0;

		public FrozenActor(Actor actor, ICreatesFrozenActors frozenTrait, PPos[] footprint, Player viewer, bool startsRevealed)
		{
			this.actor = actor;
			this.frozenTrait = frozenTrait;
			Viewer = viewer;
			shroud = viewer.Shroud;
			NeedRenderables = startsRevealed;

			// Consider all cells inside the map area (ignoring the current map bounds)
			Footprint = footprint
				.Where(m => shroud.Contains(m))
				.ToArray();

			if (Footprint.Length == 0)
				throw new ArgumentException("This frozen actor has no footprint.\n" +
					$"Actor Name: {actor.Info.Name}\n" +
					$"Actor Location: {actor.Location}\n" +
					$"Input footprint: [{footprint.Select(p => p.ToString()).JoinWith("|")}]\n" +
					$"Input footprint (after shroud.Contains): [{footprint.Select(p => shroud.Contains(p).ToString()).JoinWith("|")}]");

			CenterPosition = actor.CenterPosition;

			tooltips = actor.TraitsImplementing<ITooltip>().ToArray();
			health = actor.TraitOrDefault<IHealth>();
			visibilityModifiers = actor.TraitsImplementing<IVisibilityModifier>().ToArray();

			UpdateVisibility();
		}

		public uint ID => actor.ActorID;
		public bool IsValid => Owner != null;
		public ActorInfo Info => actor.Info;
		public Actor Actor => !actor.IsDead ? actor : null;

		public void RefreshState()
		{
			Owner = actor.Owner;
			TargetTypes = actor.GetEnabledTargetTypes();
			TargetablePositionsList.Clear();
			TargetablePositionsList.AddRange(actor.GetTargetablePositions());

			if (health != null)
			{
				HP = health.HP;
				DamageState = health.DamageState;
			}

			var tooltip = tooltips.FirstEnabledTraitOrDefault();
			if (tooltip != null)
			{
				TooltipInfo = tooltip.TooltipInfo;
				TooltipOwner = tooltip.Owner;
			}
		}

		public void RefreshHidden()
		{
			Hidden = false;
			foreach (var visibilityModifier in visibilityModifiers)
			{
				if (!visibilityModifier.IsVisible(actor, Viewer))
				{
					Hidden = true;
					break;
				}
			}
		}

		public void Tick()
		{
			if (flashTicks > 0)
				flashTicks--;

			if (UpdateVisibilityNextTick)
				UpdateVisibility();
		}

		void UpdateVisibility()
		{
			UpdateVisibilityNextTick = false;

			var wasVisible = Visible;
			Shrouded = true;
			Visible = true;

			// PERF: Avoid LINQ.
			foreach (var puv in Footprint)
			{
				var cv = shroud.GetVisibility(puv);
				if (cv.HasFlag(Shroud.CellVisibility.Visible) && (shroud.FogEnabled || cv.HasFlag(Shroud.CellVisibility.Explored)))
				{
					Visible = false;
					Shrouded = false;
					break;
				}

				if (Shrouded && cv.HasFlag(Shroud.CellVisibility.Explored))
					Shrouded = false;
			}

			// Force the backing trait to update so other actors can't
			// query inconsistent state (both hidden or both visible)
			if (Visible != wasVisible)
				frozenTrait.OnVisibilityChanged(this);

			NeedRenderables |= Visible && !wasVisible;
		}

		public void Invalidate()
		{
			Owner = null;
		}

		public void Flash(Color color, float alpha)
		{
			flashTicks = 5;
			flashModifiers = TintModifiers.ReplaceColor;
			flashTint = color.ToVector3();
			flashAlpha = alpha;
			Layer?.NotifyFlashing(this);
		}

		public void Flash(Vector3 tint)
		{
			flashTicks = 5;
			flashModifiers = TintModifiers.None;
			flashTint = tint;
			flashAlpha = null;
			Layer?.NotifyFlashing(this);
		}

		public IEnumerable<IRenderable> Render()
		{
			if (Shrouded)
				return NoRenderables;

			if (flashTicks > 0 && flashTicks % 2 == 0)
			{
				return Renderables.Concat(Renderables.Where(r => !r.IsDecoration && r is IModifyableRenderable)
					.Select(r =>
					{
						var mr = (IModifyableRenderable)r;
						mr = mr.WithTint(flashTint, mr.TintModifiers | flashModifiers);
						if (flashAlpha.HasValue)
							mr = mr.WithAlpha(flashAlpha.Value);

						return mr;
					}));
			}

			return Renderables;
		}

		public bool HasRenderables => !Shrouded && Renderables.Length > 0;

		public override string ToString()
		{
			return $"{Info.Name} {ID}{(IsValid ? "" : " (invalid)")}";
		}
	}

	public class FrozenActorLayer : IRender, ITick, ISync
	{
		[VerifySync]
		public int VisibilityHash;

		[VerifySync]
		public int FrozenHash;

		readonly int binSize;
		readonly World world;
		readonly Player owner;
		readonly Dictionary<uint, FrozenActor> frozenActorsById;
		readonly SpatiallyPartitioned<FrozenActor> partitionedFrozenActors;
		readonly List<FrozenActor> nonVisibleActors = [];
		readonly HashSet<FrozenActor> dirtyVisibilityActors = [];
		readonly HashSet<FrozenActor> flashingActors = [];
		readonly List<FrozenActor> tickScratch = [];
		int trackedFrozenHash;
		int trackedVisibilityHash;

		public FrozenActorLayer(Actor self, FrozenActorLayerInfo info)
		{
			binSize = info.BinSize;
			world = self.World;
			owner = self.Owner;
			frozenActorsById = [];

			partitionedFrozenActors = new SpatiallyPartitioned<FrozenActor>(
				world.Map.MapSize.Width, world.Map.MapSize.Height, binSize);

			self.Trait<Shroud>().OnShroudChanged += uv =>
			{
				foreach (var fa in partitionedFrozenActors.At(new int2(uv.U, uv.V)))
				{
					fa.UpdateVisibilityNextTick = true;
					dirtyVisibilityActors.Add(fa);
				}
			};
		}

		internal void NotifyFlashing(FrozenActor fa)
		{
			flashingActors.Add(fa);
		}

		void AddToNonVisibleList(FrozenActor fa)
		{
			if (fa.IsInNonVisibleList)
				return;

			fa.IsInNonVisibleList = true;
			fa.NonVisibleListIndex = nonVisibleActors.Count;
			nonVisibleActors.Add(fa);
		}

		void RemoveFromNonVisibleList(FrozenActor fa)
		{
			if (!fa.IsInNonVisibleList)
				return;

			var idx = fa.NonVisibleListIndex;
			var lastIdx = nonVisibleActors.Count - 1;
			if (idx != lastIdx)
			{
				var moved = nonVisibleActors[lastIdx];
				nonVisibleActors[idx] = moved;
				moved.NonVisibleListIndex = idx;
			}

			nonVisibleActors.RemoveAt(lastIdx);
			fa.IsInNonVisibleList = false;
			fa.NonVisibleListIndex = -1;
		}

		public void Add(FrozenActor fa)
		{
			frozenActorsById.Add(fa.ID, fa);
			fa.Layer = this;
			trackedFrozenHash += (int)fa.ID;
			fa.IsCountedVisible = fa.Visible;
			if (fa.Visible)
				trackedVisibilityHash += (int)fa.ID;
			else
				AddToNonVisibleList(fa);

			if (fa.UpdateVisibilityNextTick)
				dirtyVisibilityActors.Add(fa);

			if (fa.IsFlashing)
				flashingActors.Add(fa);

			world.ScreenMap.AddOrUpdate(owner, fa);
			partitionedFrozenActors.Add(fa, FootprintBounds(fa));
		}

		public void Remove(FrozenActor fa)
		{
			partitionedFrozenActors.Remove(fa);
			world.ScreenMap.Remove(owner, fa);
			if (frozenActorsById.Remove(fa.ID))
			{
				trackedFrozenHash -= (int)fa.ID;
				if (fa.IsCountedVisible)
				{
					trackedVisibilityHash -= (int)fa.ID;
					fa.IsCountedVisible = false;
				}
			}

			RemoveFromNonVisibleList(fa);
			dirtyVisibilityActors.Remove(fa);
			flashingActors.Remove(fa);
			fa.Layer = null;
		}

		static Rectangle FootprintBounds(FrozenActor fa)
		{
			var p1 = fa.Footprint[0];
			var minU = p1.U;
			var maxU = p1.U;
			var minV = p1.V;
			var maxV = p1.V;
			foreach (var p in fa.Footprint)
			{
				if (minU > p.U)
					minU = p.U;
				else if (maxU < p.U)
					maxU = p.U;

				if (minV > p.V)
					minV = p.V;
				else if (maxV < p.V)
					maxV = p.V;
			}

			return Rectangle.FromLTRB(minU, minV, maxU + 1, maxV + 1);
		}

		void ITick.Tick(Actor self)
		{
			// Preserve exact FrozenHash semantics: actors removed at the end of this tick
			// still contribute to FrozenHash on the tick they are removed.
			FrozenHash = trackedFrozenHash;

			if (flashingActors.Count > 0)
			{
				tickScratch.Clear();
				tickScratch.AddRange(flashingActors);

				for (var i = 0; i < tickScratch.Count; i++)
				{
					var fa = tickScratch[i];
					var wasUpdateVis = fa.UpdateVisibilityNextTick;
					fa.Tick();
					if (wasUpdateVis)
					{
						dirtyVisibilityActors.Remove(fa);
						SyncVisibilityTracking(fa);
					}

					if (!fa.IsFlashing)
						flashingActors.Remove(fa);
				}

				tickScratch.Clear();
			}

			if (dirtyVisibilityActors.Count > 0)
			{
				tickScratch.Clear();
				tickScratch.AddRange(dirtyVisibilityActors);

				dirtyVisibilityActors.Clear();
				for (var i = 0; i < tickScratch.Count; i++)
				{
					var fa = tickScratch[i];
					if (fa.Layer != this)
						continue;

					fa.Tick();
					SyncVisibilityTracking(fa);
				}

				tickScratch.Clear();
			}

			VisibilityHash = trackedVisibilityHash;

			for (var i = nonVisibleActors.Count - 1; i >= 0; i--)
			{
				var fa = nonVisibleActors[i];
				if (fa.Actor == null)
					Remove(fa);
			}
		}

		void SyncVisibilityTracking(FrozenActor fa)
		{
			if (fa.Visible == fa.IsCountedVisible)
				return;

			fa.IsCountedVisible = fa.Visible;
			if (fa.Visible)
			{
				trackedVisibilityHash += (int)fa.ID;
				RemoveFromNonVisibleList(fa);
			}
			else
			{
				trackedVisibilityHash -= (int)fa.ID;
				AddToNonVisibleList(fa);
			}
		}

		public virtual IEnumerable<IRenderable> Render(Actor self, WorldRenderer wr)
		{
			return world.ScreenMap.RenderableFrozenActorsInBox(owner, wr.Viewport.TopLeft, wr.Viewport.BottomRight)
				.Where(f => f.Visible)
				.SelectMany(ff => ff.Render());
		}

		static readonly Rectangle[] NoScreenBounds = [];

		public IEnumerable<Rectangle> ScreenBounds(Actor self, WorldRenderer wr)
		{
			// Player-actor render traits don't require screen bounds
			return NoScreenBounds;
		}

		public FrozenActor FromID(uint id)
		{
			if (!frozenActorsById.TryGetValue(id, out var fa))
				return null;

			return fa;
		}

		public IEnumerable<FrozenActor> FrozenActorsInRegion(CellRegion region, bool onlyVisible = true)
		{
			var mapCoords = region.MapCoords;
			var maxHeight = world.Map.Grid.MaximumTerrainHeight;
			var uPad = maxHeight > 0 ? 1 : 0;
			var vTopPad = maxHeight > 0 ? maxHeight + 1 : 0;
			var vBottomPad = maxHeight > 0 ? 1 : 0;
			var box = Rectangle.FromLTRB(
				mapCoords.TopLeft.U - uPad,
				mapCoords.TopLeft.V - vTopPad,
				mapCoords.BottomRight.U + uPad + 1,
				mapCoords.BottomRight.V + vBottomPad + 1);

			return partitionedFrozenActors.InBox(box)
				.Where(fa => fa.IsValid && (!onlyVisible || (fa.Visible && !fa.Shrouded)));
		}

		public IEnumerable<FrozenActor> FrozenActorsInCircle(World world, WPos origin, WDist r, bool onlyVisible = true)
		{
			var gridType = world.Map.Grid.Type;
			var delta = new WVec(r.Length, r.Length, 0);
			var tl = world.Map.CellContaining(origin - delta).ToMPos(gridType);
			var br = world.Map.CellContaining(origin + delta).ToMPos(gridType);
			var maxHeight = world.Map.Grid.MaximumTerrainHeight;
			var vTopPad = maxHeight > 0 ? maxHeight + 1 : 0;
			var box = Rectangle.FromLTRB(
				Math.Min(tl.U, br.U) - 1,
				Math.Min(tl.V, br.V) - vTopPad - 1,
				Math.Max(tl.U, br.U) + 2,
				Math.Max(tl.V, br.V) + 2);

			// Target ranges are calculated in 2D against targetable footprint positions, so ignore height differences
			return partitionedFrozenActors.InBox(box)
				.Where(fa => fa.IsValid &&
					(!onlyVisible || (fa.Visible && !fa.Shrouded)) &&
					IsFrozenActorInRange(fa, origin, r));
		}

		static bool IsFrozenActorInRange(FrozenActor fa, WPos origin, WDist r)
		{
			var positions = fa.TargetablePositionsList;
			if (positions.Count == 0)
				return (fa.CenterPosition - origin).HorizontalLengthSquared <= r.LengthSquared;

			var rangeSq = r.LengthSquared;
			for (var i = 0; i < positions.Count; i++)
				if ((positions[i] - origin).HorizontalLengthSquared <= rangeSq)
					return true;

			return false;
		}
	}
}

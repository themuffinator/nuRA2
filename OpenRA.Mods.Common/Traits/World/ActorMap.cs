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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	public class ActorMapInfo : TraitInfo
	{
		[Desc("Size of partition bins (cells)")]
		public readonly int BinSize = 10;

		public override object Create(ActorInitializer init) { return new ActorMap(init.World, this); }
	}

	public class ActorMap : IActorMap, ITick, INotifyCreated
	{
		internal sealed class InfluenceNode
		{
			public InfluenceNode Next;
			public SubCell SubCell;
			public Actor Actor;
		}

		sealed class Bin
		{
			public readonly List<Actor> Actors = [];
			public readonly List<ProximityTrigger> ProximityTriggers = [];
		}

		sealed class CellTrigger
		{
			public readonly CPos[] Footprint;
			public bool Dirty;
			public bool Disposed;

			readonly Action<Actor> onActorEntered;
			readonly Action<Actor> onActorExited;
			readonly HashSet<Actor> oldActors = [];
			readonly HashSet<Actor> currentActors = [];

			public CellTrigger(CPos[] footprint, Action<Actor> onActorEntered, Action<Actor> onActorExited)
			{
				Footprint = footprint;

				this.onActorEntered = onActorEntered;
				this.onActorExited = onActorExited;

				// Notify any actors that are initially inside the trigger zone
				Dirty = true;
			}

			public void Tick(ActorMap actorMap)
			{
				if (Disposed || !Dirty)
					return;

				// PERF: Reuse collection to avoid allocations.
				oldActors.Clear();
				oldActors.UnionWith(currentActors);

				currentActors.Clear();
				for (var i = 0; i < Footprint.Length; i++)
				{
					var cell = Footprint[i];
					var layer = actorMap.GetInfluenceLayer(cell.Layer);
					if (layer == null)
						continue;

					var uv = cell.ToMPos(actorMap.map);
					if (!layer.Contains(uv))
						continue;

					for (var node = layer[uv]; node != null; node = node.Next)
						currentActors.Add(node.Actor);
				}

				if (onActorEntered != null)
					foreach (var a in currentActors)
						if (!oldActors.Contains(a))
							onActorEntered(a);

				if (onActorExited != null)
					foreach (var a in oldActors)
						if (!currentActors.Contains(a))
							onActorExited(a);

				Dirty = false;
			}
		}

		sealed class ProximityTrigger : IDisposable
		{
			public WPos TopLeft { get; private set; }
			public WPos BottomRight { get; private set; }

			public bool Dirty;
			public bool Disposed;

			readonly Action<Actor> onActorEntered;
			readonly Action<Actor> onActorExited;
			readonly HashSet<Actor> oldActors = [];
			readonly HashSet<Actor> currentActors = [];

			WPos position;
			WDist range;
			WDist vRange;

			public ProximityTrigger(WPos pos, WDist range, WDist vRange, Action<Actor> onActorEntered, Action<Actor> onActorExited)
			{
				this.onActorEntered = onActorEntered;
				this.onActorExited = onActorExited;

				Update(pos, range, vRange);
			}

			public void Update(WPos newPos, WDist newRange, WDist newVRange)
			{
				position = newPos;
				range = newRange;
				vRange = newVRange;

				var offset = new WVec(newRange, newRange, newVRange);

				TopLeft = newPos - offset;
				BottomRight = newPos + offset;

				Dirty = true;
			}

			public void Tick(ActorMap am)
			{
				if (Disposed || !Dirty)
					return;

				// PERF: Reuse collection to avoid allocations.
				oldActors.Clear();
				oldActors.UnionWith(currentActors);

				var delta = new WVec(range, range, WDist.Zero);
				var rangeSq = range.LengthSquared;
				var vRangeSq = vRange.LengthSquared;
				var checkVRange = vRange.Length != 0;
				currentActors.Clear();
				foreach (var a in am.ActorsInBox(position - delta, position + delta))
				{
					if ((a.CenterPosition - position).HorizontalLengthSquared < rangeSq
						&& (!checkVRange || a.World.Map.DistanceAboveTerrain(a.CenterPosition).LengthSquared <= vRangeSq))
						currentActors.Add(a);
				}

				if (onActorEntered != null)
					foreach (var a in currentActors)
						if (!oldActors.Contains(a))
							onActorEntered(a);

				if (onActorExited != null)
					foreach (var a in oldActors)
						if (!currentActors.Contains(a))
							onActorExited(a);

				Dirty = false;
			}

			public void Dispose()
			{
				if (Disposed)
					return;

				Disposed = true;
				if (onActorExited != null)
					foreach (var a in currentActors)
						onActorExited(a);
				currentActors.Clear();
				oldActors.Clear();
			}
		}

		readonly ActorMapInfo info;
		readonly Map map;
		readonly Dictionary<int, CellTrigger> cellTriggers = [];
		readonly Dictionary<CPos, List<CellTrigger>> cellTriggerInfluence = [];
		readonly Dictionary<int, ProximityTrigger> proximityTriggers = [];
		readonly List<CellTrigger> cellTriggerTickBuffer = [];
		readonly List<ProximityTrigger> proximityTriggerTickBuffer = [];
		int nextTriggerId;

		CellLayer<InfluenceNode>[] influence;
		InfluenceNode freeInfluenceNodes;

		// Index 0 is kept null as layer 0 is used for the ground layer.
		public ICustomMovementLayer[] CustomMovementLayers = [null];
		public event Action<CPos> CellUpdated;
		readonly Bin[] bins;
		readonly Dictionary<Actor, Bin> actorBin = [];
		readonly int rows, cols;

		// Position updates are done in one pass
		// to ensure consistency during a tick
		readonly HashSet<Actor> addActorPosition = [];
		readonly HashSet<Actor> removeActorPosition = [];

		public WDist LargestActorRadius { get; }
		public WDist LargestBlockingActorRadius { get; }

		public ActorMap(World world, ActorMapInfo info)
		{
			this.info = info;
			map = world.Map;
			influence = [new CellLayer<InfluenceNode>(world.Map)];

			cols = CellCoordToBinIndex(world.Map.MapSize.Width) + 1;
			rows = CellCoordToBinIndex(world.Map.MapSize.Height) + 1;
			bins = new Bin[rows * cols];
			for (var row = 0; row < rows; row++)
				for (var col = 0; col < cols; col++)
					bins[row * cols + col] = new Bin();

			var largestActorRadius = WDist.Zero;
			var largestBlockingRadius = WDist.Zero;
			foreach (var actorInfo in map.Rules.Actors.Values)
			{
				var isBlocker = actorInfo.HasTraitInfo<IBlocksProjectilesInfo>();
				foreach (var hitShape in actorInfo.TraitInfos<HitShapeInfo>())
				{
					var r = hitShape.Type.OuterRadius;
					if (r > largestActorRadius)
						largestActorRadius = r;
					if (isBlocker && r > largestBlockingRadius)
						largestBlockingRadius = r;
				}
			}

			LargestActorRadius = largestActorRadius;
			LargestBlockingActorRadius = largestBlockingRadius;
		}

		void INotifyCreated.Created(Actor self)
		{
			var customMovementLayers = self.TraitsImplementing<ICustomMovementLayer>().ToList();
			if (customMovementLayers.Count == 0)
				return;

			var length = customMovementLayers.Max(cml => cml.Index) + 1;
			Array.Resize(ref CustomMovementLayers, length);
			Array.Resize(ref influence, length);

			foreach (var cml in customMovementLayers)
			{
				CustomMovementLayers[cml.Index] = cml;
				influence[cml.Index] = new CellLayer<InfluenceNode>(self.World.Map);
			}
		}

		internal struct ActorsAtEnumerator : IEnumerator<Actor>
		{
			InfluenceNode node;

			internal ActorsAtEnumerator(InfluenceNode node)
			{
				this.node = node;
				Current = null;
			}

			public void Reset() { throw new NotSupportedException(); }
			public Actor Current { get; private set; }

			readonly object IEnumerator.Current => Current;
			public readonly void Dispose() { }
			public bool MoveNext()
			{
				while (node != null)
				{
					Current = node.Actor;
					node = node.Next;
					return true;
				}

				return false;
			}
		}

		internal readonly struct ActorsAtEnumerable : IEnumerable<Actor>
		{
			readonly InfluenceNode node;
			internal ActorsAtEnumerable(InfluenceNode node) { this.node = node; }
			public ActorsAtEnumerator GetEnumerator() { return new ActorsAtEnumerator(node); }
			IEnumerator<Actor> IEnumerable<Actor>.GetEnumerator() { return new ActorsAtEnumerator(node); }
			IEnumerator IEnumerable.GetEnumerator() { return new ActorsAtEnumerator(node); }
		}

		internal struct ActorsAtSubCellEnumerator : IEnumerator<Actor>
		{
			InfluenceNode node;
			readonly SubCell sub;
			readonly bool always;

			internal ActorsAtSubCellEnumerator(InfluenceNode node, SubCell sub)
			{
				this.node = node;
				this.sub = sub;
				always = sub == SubCell.FullCell || sub == SubCell.Any;
				Current = null;
			}

			public void Reset() { throw new NotSupportedException(); }
			public Actor Current { get; private set; }
			readonly object IEnumerator.Current => Current;
			public readonly void Dispose() { }
			public bool MoveNext()
			{
				while (node != null)
				{
					var current = node;
					node = node.Next;
					if (current.SubCell == sub || current.SubCell == SubCell.FullCell || always)
					{
						Current = current.Actor;
						return true;
					}
				}

				return false;
			}
		}

		internal readonly struct ActorsAtSubCellEnumerable : IEnumerable<Actor>
		{
			readonly InfluenceNode node;
			readonly SubCell sub;
			internal ActorsAtSubCellEnumerable(InfluenceNode node, SubCell sub)
			{
				this.node = node;
				this.sub = sub;
			}

			public ActorsAtSubCellEnumerator GetEnumerator() { return new ActorsAtSubCellEnumerator(node, sub); }
			IEnumerator<Actor> IEnumerable<Actor>.GetEnumerator() { return new ActorsAtSubCellEnumerator(node, sub); }
			IEnumerator IEnumerable.GetEnumerator() { return new ActorsAtSubCellEnumerator(node, sub); }
		}

		CellLayer<InfluenceNode> GetInfluenceLayer(byte layer)
		{
			return layer < influence.Length ? influence[layer] : null;
		}

		internal ActorsAtEnumerable GetActorsAtFast(CPos a)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return default;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return default;

			return new ActorsAtEnumerable(layer[uv]);
		}

		internal ActorsAtSubCellEnumerable GetActorsAtFast(CPos a, SubCell sub)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return default;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return default;

			return new ActorsAtSubCellEnumerable(layer[uv], sub);
		}

		public IEnumerable<Actor> GetActorsAt(CPos a)
		{
			// PERF: Custom enumerator for efficiency - using `yield` is slower.
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return [];

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return [];

			return new ActorsAtEnumerable(layer[uv]);
		}

		public IEnumerable<Actor> GetActorsAt(CPos a, SubCell sub)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				yield break;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				yield break;

			var always = sub == SubCell.FullCell || sub == SubCell.Any;
			for (var i = layer[uv]; i != null; i = i.Next)
				if (i.SubCell == sub || i.SubCell == SubCell.FullCell || always)
					yield return i.Actor;
		}

		public bool HasFreeSubCell(CPos cell, bool checkTransient = true)
		{
			return FreeSubCell(cell, SubCell.Any, checkTransient) != SubCell.Invalid;
		}

		public SubCell FreeSubCell(CPos cell, SubCell preferredSubCell = SubCell.Any, bool checkTransient = true)
		{
			var layer = GetInfluenceLayer(cell.Layer);
			var uv = cell.ToMPos(map);
			if (layer == null || !layer.Contains(uv))
				return preferredSubCell != SubCell.Any ? preferredSubCell : SubCell.First;

			var influenceNode = layer[uv];
			if (preferredSubCell != SubCell.Any && !AnyActorsAt(influenceNode, cell, preferredSubCell, checkTransient))
				return preferredSubCell;

			if (influenceNode == null)
				return map.Grid.DefaultSubCell;

			for (var i = (int)SubCell.First; i < map.Grid.SubCellOffsets.Length; i++)
				if (i != (int)preferredSubCell && !AnyActorsAt(influenceNode, cell, (SubCell)i, checkTransient))
					return (SubCell)i;

			return SubCell.Invalid;
		}

		public SubCell FreeSubCell(CPos cell, SubCell preferredSubCell, Func<Actor, bool> checkIfBlocker)
		{
			var layer = GetInfluenceLayer(cell.Layer);
			var uv = cell.ToMPos(map);
			if (layer == null || !layer.Contains(uv))
				return preferredSubCell != SubCell.Any ? preferredSubCell : SubCell.First;

			var influenceNode = layer[uv];
			if (preferredSubCell != SubCell.Any && !AnyActorsAt(influenceNode, preferredSubCell, checkIfBlocker))
				return preferredSubCell;

			if (influenceNode == null)
				return map.Grid.DefaultSubCell;

			for (var i = (byte)SubCell.First; i < map.Grid.SubCellOffsets.Length; i++)
				if (i != (byte)preferredSubCell && !AnyActorsAt(influenceNode, (SubCell)i, checkIfBlocker))
					return (SubCell)i;

			return SubCell.Invalid;
		}

		// NOTE: always includes transients with influence
		public bool AnyActorsAt(CPos a)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return false;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return false;

			return layer[uv] != null;
		}

		// NOTE: pos required to be in map bounds
		static bool AnyActorsAt(InfluenceNode influenceNode, CPos a, SubCell sub, bool checkTransient)
		{
			var always = sub == SubCell.FullCell || sub == SubCell.Any;
			for (var i = influenceNode; i != null; i = i.Next)
			{
				if (always || i.SubCell == sub || i.SubCell == SubCell.FullCell)
				{
					if (checkTransient)
						return true;

					// PERF: Avoid trait lookup
					if (i.Actor.OccupiesSpace is not IPositionable pos || !pos.IsLeavingCell(a, i.SubCell))
						return true;
				}
			}

			return false;
		}

		// NOTE: can not check aircraft
		public bool AnyActorsAt(CPos a, SubCell sub, bool checkTransient = true)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return false;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return false;

			return AnyActorsAt(layer[uv], a, sub, checkTransient);
		}

		// NOTE: can not check aircraft
		static bool AnyActorsAt(InfluenceNode influenceNode, SubCell sub, Func<Actor, bool> withCondition)
		{
			var always = sub == SubCell.FullCell || sub == SubCell.Any;

			for (var i = influenceNode; i != null; i = i.Next)
				if ((always || i.SubCell == sub || i.SubCell == SubCell.FullCell) && withCondition(i.Actor))
					return true;

			return false;
		}

		// NOTE: can not check aircraft
		public bool AnyActorsAt(CPos a, SubCell sub, Func<Actor, bool> withCondition)
		{
			var layer = GetInfluenceLayer(a.Layer);
			if (layer == null)
				return false;

			var uv = a.ToMPos(map);
			if (!layer.Contains(uv))
				return false;

			return AnyActorsAt(layer[uv], sub, withCondition);
		}

		public IEnumerable<Actor> AllActors()
		{
			foreach (var layer in influence)
			{
				if (layer == null)
					continue;
				foreach (var node in layer)
					for (var i = node; i != null; i = i.Next)
						yield return i.Actor;
			}
		}

		public void AddInfluence(Actor self, IOccupySpace ios)
		{
			foreach (var c in ios.OccupiedCells())
			{
				var layer = GetInfluenceLayer(c.Cell.Layer);
				if (layer == null)
					continue;

				var uv = c.Cell.ToMPos(map);
				if (!layer.Contains(uv))
					continue;

				var node = RentInfluenceNode(layer[uv], c.SubCell, self);
				layer[uv] = node;

				if (cellTriggerInfluence.TryGetValue(c.Cell, out var triggers))
					foreach (var t in triggers)
						t.Dirty = true;

				CellUpdated?.Invoke(c.Cell);
			}
		}

		public void RemoveInfluence(Actor self, IOccupySpace ios)
		{
			foreach (var c in ios.OccupiedCells())
			{
				var layer = GetInfluenceLayer(c.Cell.Layer);
				if (layer == null)
					continue;

				var uv = c.Cell.ToMPos(map);
				if (!layer.Contains(uv))
					continue;

				var temp = layer[uv];
				RemoveInfluenceInner(ref temp, self);
				layer[uv] = temp;

				if (cellTriggerInfluence.TryGetValue(c.Cell, out var triggers))
					foreach (var t in triggers)
						t.Dirty = true;

				CellUpdated?.Invoke(c.Cell);
			}
		}

		InfluenceNode RentInfluenceNode(InfluenceNode next, SubCell subCell, Actor actor)
		{
			var node = freeInfluenceNodes;
			if (node != null)
			{
				freeInfluenceNodes = node.Next;
				node.Next = next;
				node.SubCell = subCell;
				node.Actor = actor;
				return node;
			}

			return new InfluenceNode { Next = next, SubCell = subCell, Actor = actor };
		}

		void ReturnInfluenceNode(InfluenceNode node)
		{
			node.Actor = null;
			node.Next = freeInfluenceNodes;
			freeInfluenceNodes = node;
		}

		void RemoveInfluenceInner(ref InfluenceNode head, Actor toRemove)
		{
			InfluenceNode prev = null;
			var current = head;
			while (current != null)
			{
				var next = current.Next;
				if (current.Actor == toRemove)
				{
					if (prev == null)
						head = next;
					else
						prev.Next = next;

					ReturnInfluenceNode(current);
				}
				else
					prev = current;

				current = next;
			}
		}

		public void UpdateOccupiedCells(IOccupySpace ios)
		{
			if (CellUpdated == null)
				return;

			foreach (var c in ios.OccupiedCells())
			{
				var layer = GetInfluenceLayer(c.Cell.Layer);
				if (layer != null && layer.Contains(c.Cell.ToMPos(map)))
					CellUpdated(c.Cell);
			}
		}

		void ITick.Tick(Actor self)
		{
			// Position updates are done in one pass
			// to ensure consistency during a tick
			if (removeActorPosition.Count > 0)
			{
				foreach (var a in removeActorPosition)
				{
					if (actorBin.Remove(a, out var bin) && bin.Actors.Remove(a))
						foreach (var t in bin.ProximityTriggers)
							t.Dirty = true;
				}

				removeActorPosition.Clear();
			}

			if (addActorPosition.Count > 0)
			{
				foreach (var a in addActorPosition)
				{
					var pos = a.CenterPosition;
					var col = WorldCoordToBinIndex(pos.X).Clamp(0, cols - 1);
					var row = WorldCoordToBinIndex(pos.Y).Clamp(0, rows - 1);
					var bin = BinAt(row, col);

					if (actorBin.TryGetValue(a, out var existingBin))
					{
						if (existingBin.Actors.Remove(a))
							foreach (var t in existingBin.ProximityTriggers)
								t.Dirty = true;
					}

					actorBin[a] = bin;
					bin.Actors.Add(a);
					foreach (var t in bin.ProximityTriggers)
						t.Dirty = true;
				}

				addActorPosition.Clear();
			}

			if (cellTriggers.Count > 0)
			{
				cellTriggerTickBuffer.Clear();
				cellTriggerTickBuffer.AddRange(cellTriggers.Values);
				for (var i = 0; i < cellTriggerTickBuffer.Count; i++)
					cellTriggerTickBuffer[i].Tick(this);
				cellTriggerTickBuffer.Clear();
			}

			if (proximityTriggers.Count > 0)
			{
				proximityTriggerTickBuffer.Clear();
				proximityTriggerTickBuffer.AddRange(proximityTriggers.Values);
				for (var i = 0; i < proximityTriggerTickBuffer.Count; i++)
					proximityTriggerTickBuffer[i].Tick(this);
				proximityTriggerTickBuffer.Clear();
			}
		}

		public int AddCellTrigger(CPos[] cells, Action<Actor> onEntry, Action<Actor> onExit)
		{
			var id = nextTriggerId++;
			var t = new CellTrigger(cells, onEntry, onExit);
			cellTriggers.Add(id, t);

			foreach (var c in cells)
			{
				var layer = GetInfluenceLayer(c.Layer);
				if (layer == null || !layer.Contains(c))
					continue;

				if (!cellTriggerInfluence.TryGetValue(c, out var list))
				{
					list = [];
					cellTriggerInfluence.Add(c, list);
				}

				list.Add(t);
			}

			return id;
		}

		public IEnumerable<CPos> TriggerPositions()
		{
			return cellTriggerInfluence.Keys;
		}

		public void RemoveCellTrigger(int id)
		{
			if (!cellTriggers.Remove(id, out var trigger))
				return;

			trigger.Disposed = true;
			foreach (var c in trigger.Footprint)
			{
				if (!cellTriggerInfluence.TryGetValue(c, out var list))
					continue;

				list.Remove(trigger);
				if (list.Count == 0)
					cellTriggerInfluence.Remove(c);
			}
		}

		public int AddProximityTrigger(WPos pos, WDist range, WDist vRange, Action<Actor> onEntry, Action<Actor> onExit)
		{
			var id = nextTriggerId++;
			var t = new ProximityTrigger(pos, range, vRange, onEntry, onExit);
			proximityTriggers.Add(id, t);

			foreach (var bin in BinsInBox(t.TopLeft, t.BottomRight))
				bin.ProximityTriggers.Add(t);

			return id;
		}

		public void RemoveProximityTrigger(int id)
		{
			if (!proximityTriggers.Remove(id, out var t))
				return;

			foreach (var bin in BinsInBox(t.TopLeft, t.BottomRight))
				bin.ProximityTriggers.Remove(t);

			t.Dispose();
		}

		public void UpdateProximityTrigger(int id, WPos newPos, WDist newRange, WDist newVRange)
		{
			if (!proximityTriggers.TryGetValue(id, out var t))
				return;

			foreach (var bin in BinsInBox(t.TopLeft, t.BottomRight))
				bin.ProximityTriggers.Remove(t);

			t.Update(newPos, newRange, newVRange);

			foreach (var bin in BinsInBox(t.TopLeft, t.BottomRight))
				bin.ProximityTriggers.Add(t);
		}

		public void AddPosition(Actor a, IOccupySpace ios)
		{
			addActorPosition.Add(a);
		}

		public void RemovePosition(Actor a, IOccupySpace ios)
		{
			addActorPosition.Remove(a);
			removeActorPosition.Add(a);
		}

		public void UpdatePosition(Actor a, IOccupySpace ios)
		{
			removeActorPosition.Remove(a);
			addActorPosition.Add(a);
		}

		int CellCoordToBinIndex(int cell)
		{
			return cell / info.BinSize;
		}

		int WorldCoordToBinIndex(int world)
		{
			return CellCoordToBinIndex(world / 1024);
		}

		Rectangle BinRectangleCoveringWorldArea(int worldLeft, int worldTop, int worldRight, int worldBottom)
		{
			var minCol = WorldCoordToBinIndex(worldLeft).Clamp(0, cols - 1);
			var minRow = WorldCoordToBinIndex(worldTop).Clamp(0, rows - 1);
			var maxCol = WorldCoordToBinIndex(worldRight).Clamp(0, cols - 1);
			var maxRow = WorldCoordToBinIndex(worldBottom).Clamp(0, rows - 1);
			return Rectangle.FromLTRB(minCol, minRow, maxCol, maxRow);
		}

		Bin BinAt(int binRow, int binCol)
		{
			return bins[binRow * cols + binCol];
		}

		IEnumerable<Bin> BinsInBox(WPos a, WPos b)
		{
			var left = Math.Min(a.X, b.X);
			var top = Math.Min(a.Y, b.Y);
			var right = Math.Max(a.X, b.X);
			var bottom = Math.Max(a.Y, b.Y);
			var region = BinRectangleCoveringWorldArea(left, top, right, bottom);
			var minCol = region.Left;
			var minRow = region.Top;
			var maxCol = region.Right;
			var maxRow = region.Bottom;
			for (var row = minRow; row <= maxRow; row++)
				for (var col = minCol; col <= maxCol; col++)
					yield return BinAt(row, col);
		}

		public IEnumerable<Actor> ActorsInBox(WPos a, WPos b)
		{
			// PERF: Inline BinsInBox here to avoid allocations as this method is called often.
			var left = Math.Min(a.X, b.X);
			var top = Math.Min(a.Y, b.Y);
			var right = Math.Max(a.X, b.X);
			var bottom = Math.Max(a.Y, b.Y);
			var region = BinRectangleCoveringWorldArea(left, top, right, bottom);
			var minCol = region.Left;
			var minRow = region.Top;
			var maxCol = region.Right;
			var maxRow = region.Bottom;
			for (var row = minRow; row <= maxRow; row++)
			{
				for (var col = minCol; col <= maxCol; col++)
				{
					foreach (var actor in BinAt(row, col).Actors)
					{
						if (actor.IsInWorld)
						{
							var c = actor.CenterPosition;
							if (left <= c.X && c.X <= right && top <= c.Y && c.Y <= bottom)
								yield return actor;
						}
					}
				}
			}
		}
	}

	public static class ActorMapWorldExts
	{
		/// <summary>
		/// Returns an array of custom movement layers.
		/// The <see cref="ICustomMovementLayer.Index"/> of a layer is used to index into this array.
		/// This array may contain null entries for layers which are not present in the world.
		/// This array is guaranteed to have a length of at least one. Index 0 is always null.
		/// Index 0 is kept null as layer 0 is used for the ground layer, consumers can combine
		/// the ground layer and custom layers into a single array for easy indexing.
		/// </summary>
		public static ICustomMovementLayer[] GetCustomMovementLayers(this World world)
		{
			return ((ActorMap)world.ActorMap).CustomMovementLayers;
		}
	}
}

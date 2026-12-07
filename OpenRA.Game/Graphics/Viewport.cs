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
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	[Flags]
	public enum ScrollDirection { None = 0, Up = 1, Left = 2, Down = 4, Right = 8 }

	public interface INotifyViewportZoomExtentsChanged
	{
		void ViewportZoomExtentsChanged(float minZoom, float maxZoom);
	}

	public static class ViewportExts
	{
		public static bool Includes(this ScrollDirection d, ScrollDirection s)
		{
			// PERF: Enum.HasFlag is slower and requires allocations.
			return (d & s) == s;
		}

		public static ScrollDirection Set(this ScrollDirection d, ScrollDirection s, bool val)
		{
			return (d.Includes(s) != val) ? d ^ s : d;
		}
	}

	public class Viewport
	{
		readonly WorldRenderer worldRenderer;
		readonly WorldViewportSizes viewportSizes;
		readonly GraphicSettings graphicSettings;

		// Map bounds (world-px)
		readonly Rectangle mapBounds;
		readonly Size tileSize;

		public Rectangle GetMapBounds() => mapBounds;

		// Viewport geometry (world-px)
		public Vector2 CenterLocation { get; private set; }

		public WPos CenterPosition => worldRenderer.ProjectedPosition(int2.FromVector(CenterLocation));

		public int2 TopLeft => int2.FromVector(CenterLocation) - ViewportSize.ToInt2() / 2;
		public int2 BottomRight => int2.FromVector(CenterLocation) + ViewportSize.ToInt2() / 2;
		public Size ViewportSize { get; private set; }
		ProjectedCellRegion cells;
		bool cellsDirty = true;

		ProjectedCellRegion allCells;
		bool allCellsDirty = true;

		WorldViewport lastViewportDistance;
		Size lastNativeResolution;
		Size lastSurfaceSize;
		float lastNativeWindowScale;
		float lastRightBorderWorldMargin;

		float zoom = 1f;
		bool unlockMinZoom;
		float unlockedMinZoomScale;
		float unlockedMinZoom = 1f;
		float defaultScale;
		float overrideDefaultHeight;
		bool overrideUserScale;

		public Func<Vector2> ViewportCenterProvider;
		public Func<int> RightBorderUiMarginProvider;
		public event Action ViewportTick;

		public float RightBorderWorldMargin
		{
			get
			{
				if (RightBorderUiMarginProvider == null || zoom <= 0f)
					return 0f;

				var uiMargin = Math.Max(0, RightBorderUiMarginProvider());
				if (uiMargin <= 0)
					return 0f;

				if (Game.Renderer != null && Game.Renderer.Resolution.Width > 0 && ViewportSize.Width > 0)
				{
					var clampedUiMargin = Math.Min(uiMargin, Math.Max(0, Game.Renderer.Resolution.Width - 1));
					return clampedUiMargin * ((float)ViewportSize.Width / Game.Renderer.Resolution.Width);
				}

				var uiScale = graphicSettings?.UIScale ?? 1f;
				return Math.Min(uiMargin * uiScale / zoom, Math.Max(0f, ViewportSize.Width - 1f));
			}
		}

		public float Zoom
		{
			get => zoom;

			private set
			{
				zoom = value;
				ViewportSize = Size.FromVector(1f / zoom * Game.Renderer.NativeResolution.ToVector2());
				cellsDirty = true;
				allCellsDirty = true;
			}
		}

		public float MinZoom { get; private set; } = 1f;
		public float MaxZoom { get; private set; } = 2f;

		public void OverrideDefaultHeight(float height)
		{
			if (height <= 0f || !float.IsFinite(height))
				return;

			overrideDefaultHeight = height;
			defaultScale = viewportSizes.DefaultScale * Game.Renderer.NativeResolution.Height / height;
			overrideUserScale = true;
			UpdateViewportZooms(false);
		}

		public void AdjustZoom(float dz)
		{
			// Exponential ensures that equal positive and negative steps have the same effect
			Zoom = (zoom * (float)Math.Exp(dz)).Clamp(unlockMinZoom ? unlockedMinZoom : MinZoom, MaxZoom);
			CenterLocation = ClampCenterLocation(CenterLocation);
		}

		public void AdjustZoom(float dz, int2 center)
		{
			var oldCenter = worldRenderer.Viewport.ViewToWorldPx(center);
			Zoom = (zoom * (float)Math.Exp(dz)).Clamp(unlockMinZoom ? unlockedMinZoom : MinZoom, MaxZoom);
			var newCenter = worldRenderer.Viewport.ViewToWorldPx(center);

			var candidateCenterLocation = CenterLocation + (oldCenter - newCenter).ToVector2();
			CenterLocation = ClampCenterLocation(candidateCenterLocation);
		}

		public void ToggleZoom()
		{
			// Unlocked zooms always reset to the default zoom
			if (zoom < MinZoom)
				Zoom = MinZoom;
			else
				Zoom = zoom > MinZoom ? MinZoom : MaxZoom;

			CenterLocation = ClampCenterLocation(CenterLocation);
		}

		public void UnlockMinimumZoom(float scale)
		{
			unlockMinZoom = true;
			unlockedMinZoomScale = scale;
			UpdateViewportZooms(false);
		}

		public static long LastMoveRunTime = 0;
		public static int2 LastMousePos;

		void GetCenterBounds(out float minX, out float maxX, out float minY, out float maxY, out float rightMargin)
		{
			var halfLeft = ViewportSize.Width / 2;
			var halfRight = ViewportSize.Width - halfLeft;
			var halfTop = ViewportSize.Height / 2;
			var halfBottom = ViewportSize.Height - halfTop;
			rightMargin = RightBorderWorldMargin;

			minX = mapBounds.Left + halfLeft;
			maxX = mapBounds.Right - halfRight + rightMargin;
			if (minX > maxX)
			{
				// Map is narrower than the unobscured viewport: center the map in the unobscured area
				var centeredX = (mapBounds.Left + mapBounds.Right + rightMargin) / 2f + (halfLeft - ViewportSize.Width / 2f);
				minX = maxX = centeredX;
			}

			minY = mapBounds.Top + halfTop;
			maxY = mapBounds.Bottom - halfBottom;
			if (minY > maxY)
			{
				var centeredY = (mapBounds.Top + mapBounds.Bottom) / 2f + (halfTop - ViewportSize.Height / 2f);
				minY = maxY = centeredY;
			}
		}

		public Vector2 ClampCenterLocation(Vector2 location)
		{
			GetCenterBounds(out var minX, out var maxX, out var minY, out var maxY, out var rightMargin);
			lastRightBorderWorldMargin = rightMargin;
			return new Vector2(
				Math.Clamp(location.X, minX, maxX),
				Math.Clamp(location.Y, minY, maxY));
		}

		public ScrollDirection GetBlockedDirections()
		{
			GetCenterBounds(out var minX, out var maxX, out var minY, out var maxY, out _);
			const float Epsilon = 0.01f;
			var ret = ScrollDirection.None;
			if (CenterLocation.Y <= minY + Epsilon)
				ret |= ScrollDirection.Up;
			if (CenterLocation.X <= minX + Epsilon)
				ret |= ScrollDirection.Left;
			if (CenterLocation.Y >= maxY - Epsilon)
				ret |= ScrollDirection.Down;
			if (CenterLocation.X >= maxX - Epsilon)
				ret |= ScrollDirection.Right;

			return ret;
		}

		public Viewport(WorldRenderer wr, Map map)
		{
			worldRenderer = wr;
			tileSize = map.Rules.TerrainInfo.TileSize;
			viewportSizes = Game.ModData.GetOrCreate<WorldViewportSizes>();
			graphicSettings = Game.Settings.Graphics;
			defaultScale = viewportSizes.DefaultScale;

			// Calculate map bounds in world-px matching the exact playable terrain border
			var rowHeight = map.Grid.Type == MapGridType.RectangularIsometric ? tileSize.Height / 2 : tileSize.Height;
			if (wr.World.Type == WorldType.Editor)
			{
				// The full map is visible in the editor
				var width = map.MapSize.Width * tileSize.Width;
				var height = map.MapSize.Height * rowHeight;
				mapBounds = new Rectangle(0, 0, width, height);
				CenterLocation = new int2(width / 2, height / 2).ToVector2();
			}
			else
			{
				mapBounds = Rectangle.FromLTRB(
					map.Bounds.Left * tileSize.Width,
					map.Bounds.Top * rowHeight,
					map.Bounds.Right * tileSize.Width,
					map.Bounds.Bottom * rowHeight);
				CenterLocation = new Vector2(
					(mapBounds.Left + mapBounds.Right) / 2f,
					(mapBounds.Top + mapBounds.Bottom) / 2f);
			}

			UpdateViewportZooms();
		}

		public void Tick()
		{
			if (lastViewportDistance != graphicSettings.ViewportDistance)
				UpdateViewportZooms();
			else if (Game.Renderer != null &&
				(lastNativeResolution != Game.Renderer.NativeResolution ||
				 lastSurfaceSize != Game.Renderer.SurfaceSize ||
				 Math.Abs(lastNativeWindowScale - Game.Renderer.NativeWindowScale) > 0.01f))
				UpdateViewportZooms(false);

			var currentRightMargin = RightBorderWorldMargin;
			if (Math.Abs(lastRightBorderWorldMargin - currentRightMargin) > 0.01f)
			{
				lastRightBorderWorldMargin = currentRightMargin;
				var clamped = ClampCenterLocation(CenterLocation);
				if (clamped != CenterLocation)
				{
					CenterLocation = clamped;
					cellsDirty = true;
					allCellsDirty = true;
				}
			}

			if (ViewportCenterProvider != null)
				Center(ViewportCenterProvider());

			ViewportTick?.Invoke();
		}

		static float CalculateMinimumZoom(float minHeight, float maxHeight)
		{
			var h = Game.Renderer.SurfaceSize.Height;

			// Check the easy case: the physical resolution is within the maximum limit
			// Also catches the case where the user may force a resolution smaller than the minimum window size
			if (h <= maxHeight || minHeight <= 0f || minHeight >= maxHeight)
				return 1;

			// Find a clean fraction that brings us within the desired range to reduce aliasing
			var step = 1f;
			while (step > 0f)
			{
				var testZoom = 1f;
				while (true)
				{
					var nextZoom = testZoom + step;
					if (nextZoom == testZoom || h < minHeight * nextZoom)
						break;

					testZoom = nextZoom;
				}

				if (h < maxHeight * testZoom)
					return testZoom;

				step /= 2;
			}

			return h / maxHeight;
		}

		void UpdateViewportZooms(bool resetCurrentZoom = true)
		{
			lastViewportDistance = graphicSettings.ViewportDistance;
			lastNativeResolution = Game.Renderer.NativeResolution;
			lastSurfaceSize = Game.Renderer.SurfaceSize;
			lastNativeWindowScale = Game.Renderer.NativeWindowScale;

			if (overrideUserScale && overrideDefaultHeight > 0f)
				defaultScale = viewportSizes.DefaultScale * lastNativeResolution.Height / overrideDefaultHeight;

			var vd = graphicSettings.ViewportDistance;
			var nativeScale = lastNativeWindowScale;
			if (overrideUserScale)
				MinZoom = defaultScale;
			else if (viewportSizes.AllowNativeZoom && vd == WorldViewport.Native)
				MinZoom = defaultScale / nativeScale;
			else
			{
				var range = viewportSizes.GetSizeRange(vd);
				MinZoom = CalculateMinimumZoom(range.X, range.Y) * defaultScale / nativeScale;
			}

			MaxZoom = Math.Max(MinZoom, Math.Min(
				MinZoom * viewportSizes.MaxZoomScale,
				Game.Renderer.NativeResolution.Height * defaultScale / viewportSizes.MaxZoomWindowHeight));

			if (unlockMinZoom)
			{
				// Spectators and the map editor support zooming out by an extra factor of two.
				// TODO: Allow zooming out until the full map is visible
				// We need to improve our viewport scroll handling to center the map as we zoom out
				// before this will work well enough to enable
				unlockedMinZoom = MinZoom * unlockedMinZoomScale;
			}

			var minZoom = unlockMinZoom ? unlockedMinZoom : MinZoom;
			if (resetCurrentZoom)
				Zoom = MinZoom;
			else
				Zoom = Zoom.Clamp(minZoom, MaxZoom);

			lastRightBorderWorldMargin = RightBorderWorldMargin;
			CenterLocation = ClampCenterLocation(CenterLocation);

			var maxSize = Size.FromVector(1f / minZoom * Game.Renderer.NativeResolution.ToVector2());
			Game.Renderer.SetMaximumViewportSize(maxSize);

			foreach (var t in worldRenderer.World.WorldActor.TraitsImplementing<INotifyViewportZoomExtentsChanged>())
				t.ViewportZoomExtentsChanged(minZoom, MaxZoom);
		}

		static bool PolygonContains(ReadOnlySpan<int2> polygon, int2 p)
		{
			var windingNumber = 0;
			for (var i = 0; i < polygon.Length; i++)
			{
				var tv = polygon[i];
				var nv = polygon[(i + 1) % polygon.Length];
				if (tv.Y <= p.Y && nv.Y > p.Y)
				{
					if ((long)(nv.X - tv.X) * (p.Y - tv.Y) - (long)(p.X - tv.X) * (nv.Y - tv.Y) > 0)
						windingNumber++;
				}
				else if (tv.Y > p.Y && nv.Y <= p.Y)
				{
					if ((long)(nv.X - tv.X) * (p.Y - tv.Y) - (long)(p.X - tv.X) * (nv.Y - tv.Y) < 0)
						windingNumber--;
				}
			}

			return windingNumber != 0;
		}

		public CPos ViewToWorld(int2 view)
		{
			var world = ViewToWorldPx(view);
			var map = worldRenderer.World.Map;
			var tileScale = map.Grid.TileScale / 2;
			var minPos = worldRenderer.ProjectedPosition(world);

			MPos a;
			MPos b;
			if (map.Grid.Type == MapGridType.RectangularIsometric)
			{
				a = map.CellContaining(minPos - new WVec(tileScale, 0, 0)).ToMPos(map.Grid.Type);
				b = map.CellContaining(minPos + new WVec(tileScale, tileScale * map.Grid.MaximumTerrainHeight, 0)).ToMPos(map.Grid.Type);
			}
			else
			{
				a = map.CellContaining(minPos).ToMPos(map.Grid.Type);
				b = map.CellContaining(minPos + new WVec(0, tileScale * map.Grid.MaximumTerrainHeight, 0)).ToMPos(map.Grid.Type);
			}

			Span<int2> screen = stackalloc int2[4];
			var hasCandidate = false;
			var closestUv = default(MPos);
			var closestDistSq = long.MaxValue;
			var elevatedPicker = worldRenderer.World.WorldActor?.TraitOrDefault<Traits.IElevatedCellPicker>();
			var useElevatedPicker = elevatedPicker != null && elevatedPicker.HasElevatedCells;
			var flatCorners = map.Grid.Ramps[0].Corners;

			for (var v = b.V; v >= a.V; v--)
			{
				for (var u = b.U; u >= a.U; u--)
				{
					var uv = new MPos(u, v);
					var cell = uv.ToCPos(map.Grid.Type);
					var p = map.CenterOfCell(cell);

					if (useElevatedPicker)
					{
						var elevatedCell = new CPos(cell.X, cell.Y, elevatedPicker.LayerIndex);
						if (elevatedPicker.ContainsCell(elevatedCell))
						{
							var ep = elevatedPicker.CenterOfCell(elevatedCell);
							if (ep.Z > p.Z + 128)
							{
								var es = worldRenderer.ScreenPxPosition(ep);
								if (Math.Abs(es.X - world.X) <= tileSize.Width && Math.Abs(es.Y - world.Y) <= tileSize.Height)
								{
									var cornerSpan = flatCorners.Length <= 4 ? screen[..flatCorners.Length] : new int2[flatCorners.Length];
									for (var i = 0; i < flatCorners.Length; i++)
										cornerSpan[i] = worldRenderer.ScreenPxPosition(ep + flatCorners[i]);

									if (PolygonContains(cornerSpan, world))
										return elevatedCell;
								}
							}
						}
					}

					var s = worldRenderer.ScreenPxPosition(p);
					var dx = Math.Abs(s.X - world.X);
					var dy = Math.Abs(s.Y - world.Y);

					if (dx <= tileSize.Width && dy <= tileSize.Height)
					{
						var ramp = map.Grid.Ramps[map.Ramp.Contains(uv) ? map.Ramp[uv] : 0];
						var pos = p - new WVec(0, 0, ramp.CenterHeightOffset);
						var corners = ramp.Corners;
						var cornerSpan = corners.Length <= 4 ? screen[..corners.Length] : new int2[corners.Length];
						for (var i = 0; i < corners.Length; i++)
							cornerSpan[i] = worldRenderer.ScreenPxPosition(pos + corners[i]);

						if (PolygonContains(cornerSpan, world))
							return cell;
					}

					var distSq = (long)dx * dx + (long)dy * dy;
					if (!hasCandidate || distSq < closestDistSq)
					{
						hasCandidate = true;
						closestDistSq = distSq;
						closestUv = uv;
					}
				}
			}

			// Mouse is not directly over a cell (perhaps on a cliff)
			// Try and find the closest cell
			if (hasCandidate)
				return closestUv.ToCPos(map);

			// Something is very wrong, but lets return something that isn't completely bogus and hope the caller can recover
			return worldRenderer.World.Map.CellContaining(minPos);
		}

		public int2 ViewToWorldPx(int2 view)
			=> int2.FromVector(graphicSettings.UIScale / Zoom * view.ToVector2() + CenterLocation - (ViewportSize.ToInt2() / 2).ToVector2());

		public int2 WorldToViewPx(int2 world)
			=> int2.FromVector(Zoom / graphicSettings.UIScale * (world.ToVector2() - CenterLocation + (ViewportSize.ToInt2() / 2).ToVector2()));

		public int2 WorldToViewPx(in Vector3 world)
			=> int2.FromVector(Zoom / graphicSettings.UIScale * (world.AsVector2() - CenterLocation + ViewportSize.ToVector2() / 2));

		public void Center(IEnumerable<Actor> actors)
		{
			var actorsCollection = actors as IReadOnlyCollection<Actor>;
			actorsCollection ??= actors.ToList();

			if (actorsCollection.Count == 0)
				return;

			Center(actorsCollection.Select(a => a.CenterPosition).Average());
		}

		public void Center(WPos pos)
		{
			CenterLocation = ClampCenterLocation(worldRenderer.ScreenPxPosition(pos).ToVector2());
			cellsDirty = true;
			allCellsDirty = true;
		}

		public void CenterVisible(WPos pos)
		{
			var screenPos = worldRenderer.ScreenPxPosition(pos).ToVector2();
			screenPos.X += RightBorderWorldMargin / 2f;
			CenterLocation = ClampCenterLocation(screenPos);
			cellsDirty = true;
			allCellsDirty = true;
		}

		public void CenterVisible(Vector2 pos)
		{
			var screenPos = worldRenderer.ScreenPosition(pos);
			screenPos.X += RightBorderWorldMargin / 2f;
			CenterLocation = ClampCenterLocation(screenPos);
			cellsDirty = true;
			allCellsDirty = true;
		}

		public void Center(Vector2 pos)
		{
			CenterLocation = ClampCenterLocation(worldRenderer.ScreenPosition(pos));
			cellsDirty = true;
			allCellsDirty = true;
		}

		public void Scroll(Vector2 delta, bool ignoreBorders)
		{
			// Convert scroll delta from world-px to viewport-px
			CenterLocation += 1f / Zoom * delta;
			cellsDirty = true;
			allCellsDirty = true;

			if (!ignoreBorders)
				CenterLocation = ClampCenterLocation(CenterLocation);
		}

		// Rectangle (in viewport coords) that contains things to be drawn
		public Rectangle GetScissorBounds(bool insideBounds)
		{
			var map = worldRenderer.World.Map;
			if (insideBounds)
			{
				var rowHeight = map.Grid.Type == MapGridType.RectangularIsometric ? tileSize.Height / 2 : tileSize.Height;
				var left = map.Bounds.Left * tileSize.Width - TopLeft.X;
				var top = map.Bounds.Top * rowHeight - TopLeft.Y;
				var right = map.Bounds.Right * tileSize.Width - TopLeft.X;
				var bottom = map.Bounds.Bottom * rowHeight - TopLeft.Y;
				return Rectangle.FromLTRB(left, top, right, bottom);
			}

			// Visible rectangle in world coordinates (expanded to the corners of the cells)
			var bounds = AllVisibleCells;
			var ctl = map.CenterOfCell(((MPos)bounds.TopLeft).ToCPos(map)) - new WVec(512, 512, 0);
			var cbr = map.CenterOfCell(((MPos)bounds.BottomRight).ToCPos(map)) + new WVec(512, 512, 0);

			// Convert to screen coordinates
			var tl = worldRenderer.ScreenPxPosition(ctl - new WVec(0, 0, ctl.Z)) - TopLeft;
			var br = worldRenderer.ScreenPxPosition(cbr - new WVec(0, 0, cbr.Z)) - TopLeft;

			// Add an extra half-cell fudge to avoid clipping isometric tiles
			return Rectangle.FromLTRB(tl.X - tileSize.Width / 2, tl.Y - tileSize.Height / 2,
				br.X + tileSize.Width / 2, br.Y + tileSize.Height / 2);
		}

		ProjectedCellRegion CalculateVisibleCells(bool insideBounds)
		{
			var map = worldRenderer.World.Map;

			// Calculate the projected cell position at the corners of the visible area
			var tl = (PPos)map.CellContaining(worldRenderer.ProjectedPosition(TopLeft)).ToMPos(map);
			var br = (PPos)map.CellContaining(worldRenderer.ProjectedPosition(BottomRight)).ToMPos(map);

			// RectangularIsometric maps don't have straight edges, and so we need an additional
			// cell margin to include the cells that are half visible on each edge.
			if (map.Grid.Type == MapGridType.RectangularIsometric)
			{
				tl = new PPos(tl.U - 1, tl.V - 1);
				br = new PPos(br.U + 1, br.V + 1);
			}

			// Clamp to the visible map bounds, if requested
			if (insideBounds)
			{
				tl = map.Clamp(tl);
				br = map.Clamp(br);
			}

			return new ProjectedCellRegion(map, tl, br);
		}

		public ProjectedCellRegion VisibleCellsInsideBounds
		{
			get
			{
				if (cellsDirty)
				{
					cells = CalculateVisibleCells(true);
					cellsDirty = false;
				}

				return cells;
			}
		}

		public ProjectedCellRegion AllVisibleCells
		{
			get
			{
				if (allCellsDirty)
				{
					allCells = CalculateVisibleCells(false);
					allCellsDirty = false;
				}

				return allCells;
			}
		}
	}
}

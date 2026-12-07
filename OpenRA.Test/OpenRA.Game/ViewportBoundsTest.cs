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
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class ViewportBoundsTest
	{
		static readonly FieldInfo WorldRendererField =
			typeof(Viewport).GetField("worldRenderer", BindingFlags.Instance | BindingFlags.NonPublic);
		static readonly FieldInfo GraphicSettingsField =
			typeof(Viewport).GetField("graphicSettings", BindingFlags.Instance | BindingFlags.NonPublic);
		static readonly FieldInfo MapBoundsField =
			typeof(Viewport).GetField("mapBounds", BindingFlags.Instance | BindingFlags.NonPublic);
		static readonly FieldInfo ZoomField =
			typeof(Viewport).GetField("zoom", BindingFlags.Instance | BindingFlags.NonPublic);
		static readonly PropertyInfo ViewportSizeProperty =
			typeof(Viewport).GetProperty(nameof(Viewport.ViewportSize), BindingFlags.Instance | BindingFlags.Public);
		static readonly PropertyInfo CenterLocationProperty =
			typeof(Viewport).GetProperty(nameof(Viewport.CenterLocation), BindingFlags.Instance | BindingFlags.Public);
		static readonly FieldInfo LastViewportDistanceField =
			typeof(Viewport).GetField("lastViewportDistance", BindingFlags.Instance | BindingFlags.NonPublic);
		static readonly FieldInfo WorldRendererTileSizeField =
			typeof(WorldRenderer).GetField(nameof(WorldRenderer.TileSize), BindingFlags.Instance | BindingFlags.Public);
		static readonly FieldInfo WorldRendererTileScaleField =
			typeof(WorldRenderer).GetField(nameof(WorldRenderer.TileScale), BindingFlags.Instance | BindingFlags.Public);
		static readonly FieldInfo WorldRendererViewportField =
			typeof(WorldRenderer).GetField("<Viewport>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

		static Viewport CreateViewport(Rectangle mapBounds, Size viewportSize, float zoom = 1f, float uiScale = 1f, Func<int> rightUiMarginProvider = null)
		{
			var wr = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
			WorldRendererTileSizeField.SetValue(wr, new Size(60, 30));
			WorldRendererTileScaleField.SetValue(wr, 1448);

			var gs = new GraphicSettings { UIScale = uiScale };

			var vp = (Viewport)RuntimeHelpers.GetUninitializedObject(typeof(Viewport));
			WorldRendererField.SetValue(vp, wr);
			GraphicSettingsField.SetValue(vp, gs);
			MapBoundsField.SetValue(vp, mapBounds);
			ZoomField.SetValue(vp, zoom);
			ViewportSizeProperty.SetValue(vp, viewportSize);
			LastViewportDistanceField.SetValue(vp, gs.ViewportDistance);
			vp.RightBorderUiMarginProvider = rightUiMarginProvider;
			CenterLocationProperty.SetValue(vp, vp.ClampCenterLocation(new Vector2((mapBounds.Left + mapBounds.Right) / 2f, (mapBounds.Top + mapBounds.Bottom) / 2f)));
			WorldRendererViewportField.SetValue(wr, vp);

			return vp;
		}

		[TestCase(TestName = "Scrolling cannot move any viewport edge past map boundaries when no right panel is present")]
		public void ScrollClampsAllFourEdgesInsideMapBounds()
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 4860, 2550);
			var vp = CreateViewport(mapBounds, new Size(1280, 720));

			vp.Scroll(new Vector2(-100000, -100000), false);
			Assert.That(vp.TopLeft.X, Is.EqualTo(mapBounds.Left));
			Assert.That(vp.TopLeft.Y, Is.EqualTo(mapBounds.Top));
			Assert.That(vp.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Left | ScrollDirection.Up));

			vp.Scroll(new Vector2(100000, 100000), false);
			Assert.That(vp.TopLeft.X + vp.ViewportSize.Width, Is.EqualTo(mapBounds.Right));
			Assert.That(vp.TopLeft.Y + vp.ViewportSize.Height, Is.EqualTo(mapBounds.Bottom));
			Assert.That(vp.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Right | ScrollDirection.Down));
		}

		[TestCase(TestName = "Odd viewport sizes clamp without leaving a 1px gap on right or bottom edges")]
		public void OddViewportSizeClampsExactEdges()
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 4860, 2550);
			var vp = CreateViewport(mapBounds, new Size(1281, 721));

			vp.Scroll(new Vector2(-100000, -100000), false);
			Assert.That(vp.TopLeft.X, Is.EqualTo(mapBounds.Left));
			Assert.That(vp.TopLeft.Y, Is.EqualTo(mapBounds.Top));

			vp.Scroll(new Vector2(100000, 100000), false);
			Assert.That(vp.TopLeft.X + vp.ViewportSize.Width, Is.EqualTo(mapBounds.Right));
			Assert.That(vp.TopLeft.Y + vp.ViewportSize.Height, Is.EqualTo(mapBounds.Bottom));
		}

		[TestCase(1f, 1f, 234, 1920, TestName = "Right-hand panel exception stops map right edge flush with sidebar at 1x zoom")]
		[TestCase(2f, 1f, 234, 1920, TestName = "Right-hand panel exception stops map right edge flush with sidebar at 2x zoom")]
		[TestCase(1f, 1.25f, 234, 2560, TestName = "Right-hand panel exception accounts for UIScale")]
		public void RightEdgeStopsFlushWithRightControlPanel(float zoom, float uiScale, int sidebarUiWidth, int nativeWidth)
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 6060, 3150);
			var viewportSize = new Size((int)(nativeWidth / zoom), (int)(1080 / zoom));
			var vp = CreateViewport(mapBounds, viewportSize, zoom: zoom, uiScale: uiScale, rightUiMarginProvider: () => sidebarUiWidth);

			// Left, top, and bottom remain strictly clamped to map bounds
			vp.Scroll(new Vector2(-100000, -100000), false);
			Assert.That(vp.TopLeft.X, Is.EqualTo(mapBounds.Left));
			Assert.That(vp.TopLeft.Y, Is.EqualTo(mapBounds.Top));

			// Right edge allows scrolling until mapBounds.Right meets the left side of the sidebar
			vp.Scroll(new Vector2(100000, 100000), false);
			var expectedWorldMargin = sidebarUiWidth * uiScale / zoom;
			Assert.That(vp.RightBorderWorldMargin, Is.EqualTo(expectedWorldMargin).Within(0.01f));
			Assert.That(vp.TopLeft.Y + vp.ViewportSize.Height, Is.EqualTo(mapBounds.Bottom));

			var mapRightUiX = vp.WorldToViewPx(new int2(mapBounds.Right, mapBounds.Top)).X;
			var expectedSidebarLeftUiX = (int)MathF.Round(nativeWidth / uiScale) - sidebarUiWidth;
			Assert.That(mapRightUiX, Is.EqualTo(expectedSidebarLeftUiX).Within(1));
			Assert.That(vp.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Right | ScrollDirection.Down));
		}

		[TestCase(TestName = "Hiding the right-hand control panel immediately re-clamps the viewport on Tick")]
		public void HidingRightPanelReclampsViewportOnTick()
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 4860, 2550);
			var sidebarWidth = 234;
			var vp = CreateViewport(mapBounds, new Size(1920, 1080), rightUiMarginProvider: () => sidebarWidth);

			vp.Scroll(new Vector2(100000, 0), false);
			Assert.That(vp.TopLeft.X + vp.ViewportSize.Width, Is.EqualTo(mapBounds.Right + sidebarWidth));

			sidebarWidth = 0;
			vp.Tick();
			Assert.That(vp.TopLeft.X + vp.ViewportSize.Width, Is.EqualTo(mapBounds.Right));
			Assert.That(vp.GetBlockedDirections().Includes(ScrollDirection.Right), Is.True);
		}

		[TestCase(TestName = "Maps narrower or shorter than the unobscured viewport center cleanly and block scrolling")]
		public void SmallMapCentersInsideUnobscuredViewport()
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 1060, 750);
			const int SidebarWidth = 234;
			var vp = CreateViewport(mapBounds, new Size(1920, 1080), rightUiMarginProvider: () => SidebarWidth);

			vp.Scroll(new Vector2(5000, -5000), false);
			var leftScreenX = vp.WorldToViewPx(new int2(mapBounds.Left, mapBounds.Top)).X;
			var rightScreenX = vp.WorldToViewPx(new int2(mapBounds.Right, mapBounds.Top)).X;
			var distanceFromRightPanel = 1920 - SidebarWidth - rightScreenX;

			Assert.That(leftScreenX, Is.EqualTo(distanceFromRightPanel).Within(1));
			Assert.That(vp.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Up | ScrollDirection.Down | ScrollDirection.Left | ScrollDirection.Right));
		}

		[TestCase(TestName = "CenterVisible centers a world position within the unobscured viewport to the left of the sidebar")]
		public void CenterVisibleCentersInUnobscuredArea()
		{
			var mapBounds = Rectangle.FromLTRB(60, 150, 6060, 3150);
			const int SidebarWidth = 234;
			var vp = CreateViewport(mapBounds, new Size(1920, 1080), rightUiMarginProvider: () => SidebarWidth);

			// Pick a position near the middle of the map
			var worldPos = new WPos(1448 * 50, 724 * 100, 0);
			vp.CenterVisible(worldPos);

			var screenX = vp.WorldToViewPx(new int2(60 * 50, 15 * 100)).X;
			const int UnobscuredCenterX = (1920 - SidebarWidth) / 2;
			Assert.That(screenX, Is.EqualTo(UnobscuredCenterX).Within(1));
		}
	}
}

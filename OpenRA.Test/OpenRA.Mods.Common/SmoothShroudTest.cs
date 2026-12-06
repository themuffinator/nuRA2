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
using System.IO;
using System.Numerics;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class SmoothShroudTest
	{
		[TestCase(TestName = "SmoothShroud graphic setting defaults to enabled and never requires restart")]
		public void SmoothShroudDefaultsEnabledAndAppliesLive()
		{
			var settings = new GraphicSettings();
			Assert.That(settings.SmoothShroud, Is.True);

			var cloned = settings.Clone();
			Assert.That(cloned.SmoothShroud, Is.True);

			settings.SmoothShroud = false;
			var supported = new[] { GLProfile.Modern };
			var controllers = new[] { new DisplayController("gpu-0", "GPU", isHighPerformance: true) };
			Assert.That(
				DisplaySettingsLogic.RequiresRestart(settings, GLProfile.Modern, supported, "gpu-0", controllers),
				Is.False);
		}

		[TestCase(
			MapGridType.RectangularIsometric, 64, 128, 60, 30,
			TestName = "Isometric layout maps every cell bijectively and matches screen-to-texel inverse")]
		[TestCase(
			MapGridType.RectangularIsometric, 37, 75, 60, 30,
			TestName = "Odd-sized isometric layout maps every cell bijectively and matches screen-to-texel inverse")]
		[TestCase(
			MapGridType.Rectangular, 48, 32, 24, 24,
			TestName = "Rectangular layout maps every cell bijectively and matches screen-to-texel inverse")]
		public void GridLayoutMatchesCellScreenProjection(MapGridType gridType, int mapWidth, int mapHeight, int tileWidth, int tileHeight)
		{
			var layout = SmoothShroudGridLayout.Create(gridType, new Size(mapWidth, mapHeight));
			Assert.That(Exts.IsPowerOf2(layout.TextureWidth), Is.True);
			Assert.That(Exts.IsPowerOf2(layout.TextureHeight), Is.True);
			Assert.That(layout.TextureWidth, Is.GreaterThanOrEqualTo(layout.GridWidth));
			Assert.That(layout.TextureHeight, Is.GreaterThanOrEqualTo(layout.GridHeight));

			var tileSize = new Size(tileWidth, tileHeight);
			var seen = new HashSet<(int, int)>();
			const int Padding = SmoothShroudGridLayout.DefaultPadding;

			for (var v = 0; v < mapHeight; v++)
			{
				for (var u = 0; u < mapWidth; u++)
				{
					var uv = new MPos(u, v);
					Assert.That(layout.TryGetTexel(uv, out var tx, out var ty), Is.True);
					Assert.That(tx, Is.GreaterThanOrEqualTo(Padding));
					Assert.That(ty, Is.GreaterThanOrEqualTo(Padding));
					Assert.That(tx, Is.LessThan(layout.GridWidth - Padding));
					Assert.That(ty, Is.LessThan(layout.GridHeight - Padding));
					Assert.That(seen.Add((tx, ty)), Is.True, $"Duplicate texel ({tx}, {ty}) for MPos({u}, {v})");

					// Match WorldRenderer.ScreenPosition(Map.CenterOfCell(cell) with z = 0)
					var cell = uv.ToCPos(gridType);
					Vector2 screenPos;
					if (gridType == MapGridType.RectangularIsometric)
					{
						var wx = 724 * (cell.X - cell.Y + 1);
						var wy = 724 * (cell.X + cell.Y + 1);
						screenPos = new Vector2((float)tileWidth * wx / 1448f, (float)tileHeight * wy / 1448f);
					}
					else
					{
						var wx = 1024 * cell.X + 512;
						var wy = 1024 * cell.Y + 512;
						screenPos = new Vector2((float)tileWidth * wx / 1024f, (float)tileHeight * wy / 1024f);
					}

					var inverseTexel = layout.WorldPxToTexel(screenPos, tileSize);
					Assert.That(inverseTexel.X, Is.EqualTo(tx).Within(1e-4f));
					Assert.That(inverseTexel.Y, Is.EqualTo(ty).Within(1e-4f));
				}
			}
		}

		[TestCase(TestName = "SmoothShroudField snaps visibility, fades transitions cleanly, and stops uploading once converged")]
		public void FieldSnapsAndAdvancesTransitions()
		{
			var layout = SmoothShroudGridLayout.Create(MapGridType.RectangularIsometric, new Size(8, 16));
			var field = new SmoothShroudField(layout);

			var cells = new List<MPos>();
			for (var v = 0; v < 16; v++)
				for (var u = 0; u < 8; u++)
					cells.Add(new MPos(u, v));

			var visibleCell = new MPos(4, 8);
			var foggedCell = new MPos(4, 9);
			var shroudedCell = new MPos(4, 10);

			field.SnapAll(Shroud.CellVisibility.Hidden, cells, puv =>
			{
				var uv = (MPos)puv;
				if (uv == visibleCell)
					return Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored;
				if (uv == foggedCell)
					return Shroud.CellVisibility.Explored;
				return Shroud.CellVisibility.Hidden;
			});

			Assert.That(field.HasActiveTransitions, Is.False);
			Assert.That(field.AdvanceTransitions(0.016f, out _), Is.False);

			// Out-of-bounds corner texel (0, 0) must be fully shrouded & fogged (BGRA: G=255, R=255)
			Assert.That(field.TextureBytes[1], Is.EqualTo(255));
			Assert.That(field.TextureBytes[2], Is.EqualTo(255));

			AssertTexelBytes(field, visibleCell, expectedShroud: 0, expectedFog: 0);
			AssertTexelBytes(field, foggedCell, expectedShroud: 0, expectedFog: 255);
			AssertTexelBytes(field, shroudedCell, expectedShroud: 255, expectedFog: 255);

			// Reveal the shrouded cell and cover the visible cell with fog
			field.SetCellTarget(shroudedCell, Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored);
			field.SetCellTarget(visibleCell, Shroud.CellVisibility.Explored);
			Assert.That(field.HasActiveTransitions, Is.True);

			// Halfway step (~0.05s): both should be mid-transition with a tight dirty rectangle
			Assert.That(field.AdvanceTransitions(0.05f, out var dirtyRect), Is.True);
			Assert.That(dirtyRect.Width, Is.GreaterThan(0));
			Assert.That(dirtyRect.Height, Is.GreaterThan(0));

			layout.TryGetTexel(shroudedCell, out var stx, out var sty);
			var sOffset = 4 * (sty * layout.TextureWidth + stx);
			Assert.That(field.TextureBytes[sOffset + 2], Is.InRange((byte)100, (byte)155));
			Assert.That(field.TextureBytes[sOffset + 1], Is.InRange((byte)100, (byte)155));

			layout.TryGetTexel(visibleCell, out var vtx, out var vty);
			var vOffset = 4 * (vty * layout.TextureWidth + vtx);
			Assert.That(field.TextureBytes[vOffset + 2], Is.EqualTo(0));
			Assert.That(field.TextureBytes[vOffset + 1], Is.InRange((byte)60, (byte)110));

			// Advance to full convergence
			for (var step = 0; step < 5; step++)
				field.AdvanceTransitions(0.05f, out _);

			Assert.That(field.HasActiveTransitions, Is.False);
			AssertTexelBytes(field, shroudedCell, expectedShroud: 0, expectedFog: 0);
			AssertTexelBytes(field, visibleCell, expectedShroud: 0, expectedFog: 255);
			Assert.That(field.AdvanceTransitions(0.016f, out _), Is.False);
		}

		[TestCase(TestName = "Smooth shroud GLSL vertex and fragment shaders exist and declare required bindings")]
		public void ShroudShadersDeclareExpectedEntryPoints()
		{
			var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, ".."));
			var vertPath = Path.Combine(repoRoot, "glsl", "shroud.vert");
			var fragPath = Path.Combine(repoRoot, "glsl", "shroud.frag");

			Assert.That(File.Exists(vertPath), Is.True, $"Missing vertex shader at {vertPath}");
			Assert.That(File.Exists(fragPath), Is.True, $"Missing fragment shader at {fragPath}");

			var vert = File.ReadAllText(vertPath);
			var frag = File.ReadAllText(fragPath);

			Assert.That(vert, Does.Contain("#version {VERSION}"));
			Assert.That(vert, Does.Contain("aVertexPosition"));
			Assert.That(vert, Does.Contain("vTexelPos"));

			Assert.That(frag, Does.Contain("#version {VERSION}"));
			Assert.That(frag, Does.Contain("precision highp float;"));
			Assert.That(frag, Does.Contain("SampleSmoothGaussian"));
			Assert.That(frag, Does.Contain("out vec4 fragColor;"));
		}

		[TestCase(
			MapGridType.RectangularIsometric, 16, 32, 2, 4, 12, 24,
			TestName = "SmoothShroudField clamps out-of-bounds texels to isometric map edges without edge shroud bleed")]
		[TestCase(
			MapGridType.Rectangular, 16, 16, 2, 2, 12, 12,
			TestName = "SmoothShroudField clamps out-of-bounds texels to rectangular map edges without edge shroud bleed")]
		public void FieldClampsOutOfBoundsToMapEdges(MapGridType gridType, int mapW, int mapH, int bLeft, int bTop, int bW, int bH)
		{
			var layout = SmoothShroudGridLayout.Create(gridType, new Size(mapW, mapH));
			var field = new SmoothShroudField(layout);
			var bounds = new Rectangle(bLeft, bTop, bW, bH);
			var clampRect = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);

			// Verify TexelToPPos round-trips every map cell cleanly
			for (var v = 0; v < mapH; v++)
			{
				for (var u = 0; u < mapW; u++)
				{
					var uv = new MPos(u, v);
					Assert.That(layout.TryGetTexel(uv, out var tx, out var ty), Is.True);
					Assert.That(layout.TexelToPPos(tx, ty), Is.EqualTo((PPos)uv));
				}
			}

			// 1. Fully explored map: EVERY texel (including out-of-bounds cordon and padding) must have 0 shroud
			field.SnapAllClamped(bounds, puv => bounds.Contains(puv.U, puv.V)
				? Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible
				: Shroud.CellVisibility.Hidden);

			for (var ty = 0; ty < layout.TextureHeight; ty++)
			{
				for (var tx = 0; tx < layout.TextureWidth; tx++)
				{
					var offset = 4 * (ty * layout.TextureWidth + tx);
					Assert.That(field.TextureBytes[offset + 2], Is.EqualTo(0),
						$"Fully explored map must have zero shroud bleed at texel ({tx},{ty})");
				}
			}

			// 2. Unexplored map: revealing a single border corner dynamically clears its clamped out-of-bounds padding too
			field.SnapAllClamped(bounds, _ => Shroud.CellVisibility.Hidden);
			var topLeftEdge = new MPos(bounds.Left, bounds.Top);
			field.SetCellTargetClamped(topLeftEdge, bounds, Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible);
			Assert.That(field.HasActiveTransitions, Is.True);

			for (var step = 0; step < 8; step++)
				field.AdvanceTransitions(0.05f, out _);

			Assert.That(field.HasActiveTransitions, Is.False);
			AssertTexelBytes(field, topLeftEdge, expectedShroud: 0, expectedFog: 0);

			// Out-of-bounds texels within Gaussian radius whose clamped cell is topLeftEdge must also be 0 shroud
			layout.TryGetTexel(topLeftEdge, out var tlx, out var tly);
			var checkedClampedNeighbors = 0;
			for (var dy = -3; dy <= 3; dy++)
			{
				for (var dx = -3; dx <= 3; dx++)
				{
					var ntx = tlx + dx;
					var nty = tly + dy;
					if ((uint)ntx >= (uint)layout.TextureWidth || (uint)nty >= (uint)layout.TextureHeight)
						continue;

					var npuv = layout.TexelToPPos(ntx, nty);
					if (!bounds.Contains(npuv.U, npuv.V) && npuv.Clamp(clampRect) == (PPos)topLeftEdge)
					{
						var offset = 4 * (nty * layout.TextureWidth + ntx);
						Assert.That(field.TextureBytes[offset + 2], Is.EqualTo(0),
							$"Clamped out-of-bounds texel ({ntx},{nty}) must reveal with edge cell {topLeftEdge}");
						checkedClampedNeighbors++;
					}
				}
			}

			Assert.That(checkedClampedNeighbors, Is.GreaterThan(0), "Expected out-of-bounds neighbors clamped to top-left corner");

			// 3. Re-shrouding that border cell (e.g. Gap Generator near map edge) re-shrouds its clamped padding in lockstep
			field.SetCellTargetClamped(topLeftEdge, bounds, Shroud.CellVisibility.Hidden);
			for (var step = 0; step < 10; step++)
				field.AdvanceTransitions(0.05f, out _);

			Assert.That(field.HasActiveTransitions, Is.False);
			AssertTexelBytes(field, topLeftEdge, expectedShroud: 255, expectedFog: 255);
			for (var dy = -3; dy <= 3; dy++)
			{
				for (var dx = -3; dx <= 3; dx++)
				{
					var ntx = tlx + dx;
					var nty = tly + dy;
					if ((uint)ntx >= (uint)layout.TextureWidth || (uint)nty >= (uint)layout.TextureHeight)
						continue;

					var npuv = layout.TexelToPPos(ntx, nty);
					if (!bounds.Contains(npuv.U, npuv.V) && npuv.Clamp(clampRect) == (PPos)topLeftEdge)
					{
						var offset = 4 * (nty * layout.TextureWidth + ntx);
						Assert.That(field.TextureBytes[offset + 2], Is.EqualTo(255),
							$"Clamped out-of-bounds texel ({ntx},{nty}) must re-shroud with edge cell {topLeftEdge}");
					}
				}
			}
		}

		static void AssertTexelBytes(SmoothShroudField field, MPos uv, byte expectedShroud, byte expectedFog)
		{
			Assert.That(field.Layout.TryGetTexel(uv, out var tx, out var ty), Is.True);
			var offset = 4 * (ty * field.Layout.TextureWidth + tx);
			Assert.That(field.TextureBytes[offset + 2], Is.EqualTo(expectedShroud), $"Unexpected shroud byte at {uv}");
			Assert.That(field.TextureBytes[offset + 1], Is.EqualTo(expectedFog), $"Unexpected fog byte at {uv}");
		}
	}
}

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

		static void AssertTexelBytes(SmoothShroudField field, MPos uv, byte expectedShroud, byte expectedFog)
		{
			Assert.That(field.Layout.TryGetTexel(uv, out var tx, out var ty), Is.True);
			var offset = 4 * (ty * field.Layout.TextureWidth + tx);
			Assert.That(field.TextureBytes[offset + 2], Is.EqualTo(expectedShroud), $"Unexpected shroud byte at {uv}");
			Assert.That(field.TextureBytes[offset + 1], Is.EqualTo(expectedFog), $"Unexpected fog byte at {uv}");
		}
	}
}

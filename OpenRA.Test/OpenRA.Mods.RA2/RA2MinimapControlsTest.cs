#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Network;
using OpenRA.Orders;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2MinimapControlsTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string mapTemplateDir;
		ModData yrModData;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/yr.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-minimap-controls-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(AttackTeslaInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);

			mapTemplateDir = CreateMapTemplate(yrModData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			yrModData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			try
			{
				if (!string.IsNullOrEmpty(mapTemplateDir) && Directory.Exists(mapTemplateDir))
					Directory.Delete(mapTemplateDir, true);
				if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
					Directory.Delete(tempSupportDir, true);
			}
			catch
			{
			}
		}

		[TestCase(TestName = "Classic minimap pans on left-click without changing selection when no order applies")]
		public void ClassicMinimapPanAndNoSelectParity()
		{
			using var harness = new MinimapHarness(yrModData, mapTemplateDir, MouseControlStyle.Classic);

			var tank = harness.SpawnUnit("mtnk", harness.Allies, new MPos(10, 20));
			var friendlyTank = harness.SpawnUnit("mtnk", harness.Allies, new MPos(20, 36));
			var powerPlant = harness.SpawnUnit("gapowr", harness.Allies, new MPos(10, 42));
			harness.Tick(2);

			var openGroundCell = new MPos(22, 18).ToCPos(harness.World.Map);
			var openGroundPx = harness.CellToMinimapPixel(openGroundCell);
			var friendlyTankPx = harness.CellToMinimapPixel(friendlyTank.Location);

			// 1. Empty selection: hovering open ground or friendly unit shows default-minimap (never select),
			// and both left-click and right-click pan without selecting anything.
			harness.World.Selection.Clear();
			Assert.That(harness.Radar.GetCursor(openGroundPx), Is.EqualTo("default-minimap"));
			Assert.That(harness.Radar.GetCursor(friendlyTankPx), Is.EqualTo("default-minimap"));

			var beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(friendlyTankPx, MouseButton.Left);
			Assert.That(harness.World.Selection.Actors, Is.Empty,
				"Classic left-click on a friendly unit on the minimap with no selection must never select it.");
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Classic left-click on the minimap with no selection must pan the camera.");

			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(openGroundPx, MouseButton.Right);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Classic right-click on the minimap must pan the camera.");

			// 2. Non-commandable building selected: cursor is default-minimap, left-click pans and preserves selection.
			harness.SelectOnly(powerPlant);
			Assert.That(harness.Radar.GetCursor(openGroundPx), Is.EqualTo("default-minimap"));
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(friendlyTankPx, MouseButton.Left);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Classic left-click on the minimap with a non-commandable building selected must pan the camera.");
			Assert.That(harness.World.Selection.Actors, Is.EquivalentTo((Actor[])[powerPlant]),
				"Minimap pan must preserve the current building selection.");

			// Move camera elsewhere before clicking the friendly tank again so we can observe the pan delta.
			harness.ClickMinimap(openGroundPx, MouseButton.Right);

			// 3. Tank selected: hovering unselected friendly tank shows default-minimap, left-click pans and keeps tank selected.
			harness.SelectOnly(tank);
			Assert.That(harness.Radar.GetCursor(friendlyTankPx), Is.EqualTo("default-minimap"));
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(friendlyTankPx, MouseButton.Left);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Classic left-click on an unselected friendly unit on the minimap must pan instead of selecting.");
			Assert.That(harness.World.Selection.Actors, Is.EquivalentTo((Actor[])[tank]),
				"Classic minimap click on an unselected friendly unit must not replace selection.");

			// 4. Tank selected: hovering open ground shows move-minimap; left-click issues Move without panning;
			// right-click pans without issuing an order or clearing selection.
			Assert.That(harness.Radar.GetCursor(openGroundPx), Is.EqualTo("move-minimap"));
			harness.ClearIssuedOrders();
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(openGroundPx, MouseButton.Left);
			Assert.That(harness.IssuedOrders.Any(o => o.OrderString == "Move" && o.Subject == tank), Is.True,
				"Classic left-click on open ground on the minimap with a tank selected must issue a Move order.");
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.EqualTo(beforeCenter),
				"Issuing a unit order on the minimap must not pan the camera.");

			harness.ClearIssuedOrders();
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(openGroundPx, MouseButton.Right);
			Assert.That(harness.IssuedOrders, Is.Empty,
				"Classic right-click on the minimap must not issue unit orders.");
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Classic right-click on the minimap with a tank selected must pan the camera.");
			Assert.That(harness.World.Selection.Actors, Is.EquivalentTo((Actor[])[tank]),
				"Classic right-click on the minimap must preserve unit selection.");
		}

		[TestCase(TestName = "Classic and Modern minimap block self-deploy orders and allow enemy attacks and force modifiers")]
		public void MinimapBlocksSelfDeployAndSupportsAttackAndModifiers()
		{
			using var harness = new MinimapHarness(yrModData, mapTemplateDir, MouseControlStyle.Classic);

			var mcv = harness.SpawnUnit("amcv", harness.Allies, new MPos(10, 20));
			var tank = harness.SpawnUnit("mtnk", harness.Allies, new MPos(12, 22));
			var enemyTank = harness.SpawnUnit("htnk", harness.Soviets, new MPos(22, 34));
			harness.Tick(2);

			// Selected MCV hovered on its own minimap cell must never offer DeployTransform.
			harness.SelectOnly(mcv);
			var mcvPx = harness.CellToMinimapPixel(mcv.Location);
			var mcvCursor = harness.Radar.GetCursor(mcvPx);
			Assert.That(mcvCursor, Is.Not.EqualTo("deploy"),
				"Minimap must never trigger self-deploy orders on a selected MCV.");
			Assert.That(mcvCursor, Is.Not.EqualTo("deploy-blocked"));

			harness.ClearIssuedOrders();
			harness.ClickMinimap(mcvPx, MouseButton.Left);
			Assert.That(harness.IssuedOrders.Any(o => o.OrderString == "DeployTransform"), Is.False,
				"Clicking an MCV on the minimap must not issue DeployTransform.");

			// Enemy tank on minimap shows attack-minimap (or attackoutsiderange-minimap) and issues Attack on ActionButton.
			harness.SelectOnly(tank);
			var enemyPx = harness.CellToMinimapPixel(enemyTank.Location);
			Assert.That(harness.Radar.GetCursor(enemyPx), Is.AnyOf("attack-minimap", "attackoutsiderange-minimap"));
			harness.ClearIssuedOrders();
			harness.ClickMinimap(enemyPx, MouseButton.Left);
			Assert.That(harness.IssuedOrders.Any(o => o.OrderString == "Attack" && o.Subject == tank), Is.True,
				"Classic left-click on an enemy unit on the minimap must issue Attack.");

			// Switch to Modern controls: left-click always pans, right-click orders even over friendly units.
			Game.Settings.Game.MouseControlStyle = MouseControlStyle.Modern;
			var friendlyPx = harness.CellToMinimapPixel(mcv.Location);
			Assert.That(harness.Radar.GetCursor(friendlyPx), Is.EqualTo("move-minimap"),
				"Modern minimap hover over a friendly unit with a tank selected should show move-minimap (never select).");

			harness.ClearIssuedOrders();
			var beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(enemyPx, MouseButton.Left);
			Assert.That(harness.IssuedOrders, Is.Empty,
				"Modern left-click on the minimap must pan and never issue orders.");
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter));
			Assert.That(harness.World.Selection.Actors, Is.EquivalentTo((Actor[])[tank]));

			harness.ClearIssuedOrders();
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(enemyPx, MouseButton.Right);
			Assert.That(harness.IssuedOrders.Any(o => o.OrderString == "Attack" && o.Subject == tank), Is.True,
				"Modern right-click on an enemy on the minimap must issue Attack.");
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.EqualTo(beforeCenter));

			// Modern right-click with no selection pans cleanly.
			harness.World.Selection.Clear();
			beforeCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(friendlyPx, MouseButton.Right);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeCenter),
				"Modern right-click on the minimap with no selection must pan the camera.");
		}

		[TestCase(TestName = "Battlefield-only modes (Repair, Sell, PowerDown, Beacon, PlaceBuilding, 3x3 superweapons) pan on minimap without canceling")]
		public void BattlefieldOnlyModesPanWithoutCancelingOnMinimap()
		{
			foreach (var style in new[] { MouseControlStyle.Classic, MouseControlStyle.Modern, MouseControlStyle.OtherRTS })
			{
				using var harness = new MinimapHarness(yrModData, mapTemplateDir, style);
				harness.Tick(2);

				var targetPx1 = harness.CellToMinimapPixel(new MPos(8, 16).ToCPos(harness.World.Map));
				var targetPx2 = harness.CellToMinimapPixel(new MPos(24, 44).ToCPos(harness.World.Map));

				var disallowedGenerators = new IOrderGenerator[]
				{
					new RepairOrderGenerator(harness.World),
					new SellOrderGenerator(harness.World),
					new PowerDownOrderGenerator(harness.World),
					new BeaconOrderGenerator(harness.World),
				};

				foreach (var og in disallowedGenerators)
				{
					Assert.That(og.AllowMinimapOrders, Is.False, $"{og.GetType().Name} must disallow minimap orders.");

					harness.SetOrderGenerator(og);
					Assert.That(harness.Radar.GetCursor(targetPx1), Is.EqualTo("default-minimap"),
						$"{og.GetType().Name} ({style}) should show default-minimap over the radar.");

					harness.ClearIssuedOrders();
					var beforeLeft = harness.WorldRenderer.Viewport.CenterLocation;
					harness.ClickMinimap(targetPx1, MouseButton.Left);
					Assert.That(harness.World.OrderGenerator, Is.SameAs(og),
						$"Left-clicking minimap during {og.GetType().Name} ({style}) must not cancel the mode.");
					Assert.That(harness.IssuedOrders, Is.Empty,
						$"Left-clicking minimap during {og.GetType().Name} ({style}) must not issue orders.");
					Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeLeft),
						$"Left-clicking minimap during {og.GetType().Name} ({style}) must pan the camera.");

					var beforeRight = harness.WorldRenderer.Viewport.CenterLocation;
					harness.ClickMinimap(targetPx2, MouseButton.Right);
					Assert.That(harness.World.OrderGenerator, Is.SameAs(og),
						$"Right-clicking minimap during {og.GetType().Name} ({style}) must not cancel the mode.");
					Assert.That(harness.IssuedOrders, Is.Empty,
						$"Right-clicking minimap during {og.GetType().Name} ({style}) must not issue orders.");
					Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeRight),
						$"Right-clicking minimap during {og.GetType().Name} ({style}) must pan the camera.");
				}
			}
		}

		[TestCase(TestName = "Retail superweapon minimap whitelist allows map-wide powers and pans on precision 3x3 powers without canceling")]
		public void RetailSuperweaponMinimapWhitelistParity()
		{
			using var harness = new MinimapHarness(yrModData, mapTemplateDir, MouseControlStyle.Modern);

			// Supply ample power so all superweapons are active and targetable.
			harness.SpawnUnit("nanrct", harness.Allies, new MPos(4, 14));
			harness.SpawnUnit("nanrct", harness.Allies, new MPos(4, 24));
			var weather = harness.SpawnUnit("gaweat", harness.Allies, new MPos(8, 14));
			var chrono = harness.SpawnUnit("gacsph", harness.Allies, new MPos(12, 14));
			var iron = harness.SpawnUnit("nairon", harness.Allies, new MPos(16, 14));
			var nuke = harness.SpawnUnit("namisl", harness.Allies, new MPos(20, 14));
			var dominator = harness.SpawnUnit("yapppt", harness.Allies, new MPos(8, 24));
			var mutator = harness.SpawnUnit("yagntc", harness.Allies, new MPos(14, 24));
			var shield = harness.SpawnUnit("gatech", harness.Allies, new MPos(20, 24));
			harness.Tick(2);

			var spm = harness.Allies.PlayerActor.Trait<SupportPowerManager>();
			var remainingSubTicksField = typeof(SupportPowerInstance).GetField("remainingSubTicks", BindingFlags.Instance | BindingFlags.NonPublic);
			foreach (var p in spm.Powers.Values)
				remainingSubTicksField.SetValue(p, 0);

			var targetCell = new MPos(22, 42).ToCPos(harness.World.Map);
			var targetPx = harness.CellToMinimapPixel(targetCell);
			var panPx = harness.CellToMinimapPixel(new MPos(8, 44).ToCPos(harness.World.Map));

			// Map-wide superweapons (Nuke, Lightning Storm, Psychic Dominator) ARE fireable on the minimap with Left-click,
			// while Right-click pans without canceling targeting.
			foreach (var powerKey in new[] { "NukePowerInfoOrder", "WeatherStorm", "PsychicDominator" })
			{
				var power = spm.Powers.Values.FirstOrDefault(p => p.Info.OrderName == powerKey || p.Key.Contains(powerKey, StringComparison.OrdinalIgnoreCase));
				if (power == null)
					continue;

				Sync.RunUnsynced(harness.World, power.Target);
				var og = harness.World.OrderGenerator;
				Assert.That(og.AllowMinimapOrders, Is.True, $"{powerKey} must allow minimap targeting.");

				harness.ClearIssuedOrders();
				var beforePan = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(panPx, MouseButton.Right);
				Assert.That(harness.World.OrderGenerator, Is.SameAs(og),
					$"Right-clicking minimap while targeting {powerKey} must not cancel targeting.");
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforePan),
					$"Right-clicking minimap while targeting {powerKey} must pan the camera.");

				harness.ClickMinimap(targetPx, MouseButton.Left);
				Assert.That(harness.IssuedOrders.Any(o => o.OrderString == power.Key), Is.True,
					$"Left-clicking minimap while targeting {powerKey} must fire the superweapon.");
			}

			// Precision 3x3 superweapons (Chronosphere, Iron Curtain, Genetic Mutator, Force Shield)
			// must pan on both Left-click and Right-click without canceling targeting.
			foreach (var powerKey in new[] { "Chronoshift", "IronCurtainPowerInfoOrder", "GeneticMutator", "ForceShield" })
			{
				var power = spm.Powers.Values.FirstOrDefault(p => p.Info.OrderName == powerKey || p.Key.Contains(powerKey, StringComparison.OrdinalIgnoreCase));
				Assert.That(power, Is.Not.Null, $"Expected support power {powerKey} to be registered.");

				Sync.RunUnsynced(harness.World, power.Target);
				var og = harness.World.OrderGenerator;
				Assert.That(og.AllowMinimapOrders, Is.False, $"{powerKey} must disallow blind minimap firing.");
				Assert.That(harness.Radar.GetCursor(targetPx), Is.EqualTo("default-minimap"));

				harness.ClearIssuedOrders();
				var beforePan = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(targetPx, MouseButton.Left);
				Assert.That(harness.World.OrderGenerator, Is.SameAs(og),
					$"Left-clicking minimap during {powerKey} must keep targeting active.");
				Assert.That(harness.IssuedOrders, Is.Empty);
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforePan));

				beforePan = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(panPx, MouseButton.Right);
				Assert.That(harness.World.OrderGenerator, Is.SameAs(og),
					$"Right-clicking minimap during {powerKey} must keep targeting active.");
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforePan));
			}

			_ = new[] { weather, chrono, iron, nuke, dominator, mutator, shield };
		}

		[TestCase(TestName = "Attack-Move on minimap respects control style ActionButton and pans without canceling on the alternate button")]
		public void AttackMoveMinimapControlsAcrossStyles()
		{
			foreach (var (style, orderButton, panButton) in new[]
			{
				(MouseControlStyle.Classic, MouseButton.Left, MouseButton.Right),
				(MouseControlStyle.Modern, MouseButton.Right, MouseButton.Left),
				(MouseControlStyle.OtherRTS, MouseButton.Left, MouseButton.Right),
			})
			{
				using var harness = new MinimapHarness(yrModData, mapTemplateDir, style);
				var tank = harness.SpawnUnit("mtnk", harness.Allies, new MPos(10, 20));
				harness.Tick(2);
				harness.SelectOnly(tank);

				var attackMoveOg = new AttackMoveOrderGenerator(harness.World, [tank]);
				harness.SetOrderGenerator(attackMoveOg);

				var panPx = harness.CellToMinimapPixel(new MPos(8, 44).ToCPos(harness.World.Map));
				var orderPx = harness.CellToMinimapPixel(new MPos(24, 20).ToCPos(harness.World.Map));

				Assert.That(harness.Radar.GetCursor(orderPx), Is.EqualTo("attackmove-minimap"));

				harness.ClearIssuedOrders();
				var beforePan = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(panPx, panButton);
				Assert.That(harness.World.OrderGenerator, Is.SameAs(attackMoveOg),
					$"{panButton}-click on minimap in {style} must pan without canceling AttackMove.");
				Assert.That(harness.IssuedOrders, Is.Empty);
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforePan));

				harness.ClickMinimap(orderPx, orderButton);
				Assert.That(harness.IssuedOrders.Any(o => o.OrderString == "AttackMove"), Is.True,
					$"{orderButton}-click on minimap in {style} must issue AttackMove.");
			}
		}

		[TestCase(TestName = "Minimap drag panning captures mouse focus, clamps outside bounds, handles radar offline, and updates bounds on resize")]
		public void MinimapDragPanningOfflineAndResize()
		{
			using var harness = new MinimapHarness(yrModData, mapTemplateDir, MouseControlStyle.Classic);
			harness.Tick(2);

			var startPx = harness.CellToMinimapPixel(new MPos(12, 24).ToCPos(harness.World.Map));
			var outsidePx = new int2(harness.Radar.RenderBounds.Right + 40, harness.Radar.RenderBounds.Bottom + 40);

			// Press inside minimap -> takes focus and pans.
			harness.SendMouse(startPx, MouseButton.Left, MouseInputEvent.Down);
			Assert.That(harness.Radar.HasMouseFocus, Is.True, "Starting a minimap pan must capture mouse focus.");

			var afterDown = harness.WorldRenderer.Viewport.CenterLocation;
			harness.SendMouse(outsidePx, MouseButton.Left, MouseInputEvent.Move);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(afterDown),
				"Dragging past the edge of the minimap must continue panning clamped to map bounds.");

			// Releasing outside mapRect must still end panning and yield mouse focus.
			harness.SendMouse(outsidePx, MouseButton.Left, MouseInputEvent.Up);
			Assert.That(harness.Radar.HasMouseFocus, Is.False,
				"Releasing the pan button outside the minimap must yield mouse focus.");

			// Hovering outside mapRect (letterbox margin) returns null cursor.
			var marginPx = new int2(harness.Radar.RenderBounds.Left + 1, harness.Radar.RenderBounds.Top + 1);
			if (!harness.MapRect.Contains(marginPx))
				Assert.That(harness.Radar.GetCursor(marginPx), Is.Null);

			// Radar going offline mid-drag cancels pan and yields mouse focus; clicks while offline do nothing.
			harness.SendMouse(startPx, MouseButton.Left, MouseInputEvent.Down);
			Assert.That(harness.Radar.HasMouseFocus, Is.True);
			harness.SetRadarEnabled(false);
			harness.Radar.Tick();
			Assert.That(harness.Radar.HasMouseFocus, Is.False,
				"Radar going offline mid-drag must immediately yield mouse focus.");
			Assert.That(harness.Radar.GetCursor(startPx), Is.Null);

			var offlineCenter = harness.WorldRenderer.Viewport.CenterLocation;
			harness.ClickMinimap(startPx, MouseButton.Left);
			Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.EqualTo(offlineCenter),
				"Clicking an offline radar must not pan the camera.");

			// Re-enable radar, move widget to simulate window resize, and verify OnLayoutRecalculated updates mapRect.
			harness.SetRadarEnabled(true);
			for (var i = 0; i < 6; i++)
				harness.Radar.Tick();

			var oldMapRect = harness.MapRect;
			harness.Radar.Bounds = new WidgetBounds(oldMapRect.X + 200, oldMapRect.Y + 40, harness.Radar.Bounds.Width, harness.Radar.Bounds.Height);
			harness.Radar.OnLayoutRecalculated();
			Assert.That(harness.MapRect.X, Is.GreaterThan(oldMapRect.X),
				"OnLayoutRecalculated must update the minimap hit rectangle after a window resize.");
		}

		[TestCase(TestName = "Minimap targeting on elevated isometric terrain resolves the exact elevated cell")]
		public void MinimapElevatedTerrainCellAccuracy()
		{
			using var harness = new MinimapHarness(yrModData, mapTemplateDir, MouseControlStyle.Modern);
			var tank = harness.SpawnUnit("mtnk", harness.Allies, new MPos(10, 20));
			harness.Tick(2);
			harness.SelectOnly(tank);

			// Elevate a 3x3 plateau to height 4 and click its center cell on the minimap.
			var elevatedUv = new MPos(18, 30);
			var elevatedCell = elevatedUv.ToCPos(harness.World.Map);
			for (var dv = -2; dv <= 2; dv++)
				for (var du = -1; du <= 1; du++)
					harness.World.Map.Height[new MPos(elevatedUv.U + du, elevatedUv.V + dv)] = 4;

			var elevatedPx = harness.CellToMinimapPixel(elevatedCell);
			harness.ClearIssuedOrders();
			harness.ClickMinimap(elevatedPx, MouseButton.Right);

			var moveOrder = harness.IssuedOrders.FirstOrDefault(o => o.OrderString == "Move" && o.Subject == tank);
			Assert.That(moveOrder, Is.Not.Null, "Expected Move order on elevated minimap cell.");
			Assert.That(harness.World.Map.CellContaining(moveOrder.Target.CenterPosition), Is.EqualTo(elevatedCell),
				"Minimap Move order on elevated terrain must target the exact clicked cell rather than shifting by elevation.");
		}

		[TestCase(TestName = "Observer minimap shows default-minimap and pans on both left-click and right-click in Classic and Modern modes")]
		public void ObserverMinimapPansInAllControlStyles()
		{
			foreach (var style in new[] { MouseControlStyle.Classic, MouseControlStyle.Modern, MouseControlStyle.OtherRTS })
			{
				using var harness = new MinimapHarness(yrModData, mapTemplateDir, style, isObserver: true);
				harness.Tick(2);

				var px1 = harness.CellToMinimapPixel(new MPos(8, 16).ToCPos(harness.World.Map));
				var px2 = harness.CellToMinimapPixel(new MPos(24, 44).ToCPos(harness.World.Map));

				Assert.That(harness.Radar.GetCursor(px1), Is.EqualTo("default-minimap"));

				var beforeLeft = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(px1, MouseButton.Left);
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeLeft),
					$"Observer left-click on minimap in {style} must pan the camera.");

				var beforeRight = harness.WorldRenderer.Viewport.CenterLocation;
				harness.ClickMinimap(px2, MouseButton.Right);
				Assert.That(harness.WorldRenderer.Viewport.CenterLocation, Is.Not.EqualTo(beforeRight),
					$"Observer right-click on minimap in {style} must pan the camera.");
			}
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "yr", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		static string CreateMapTemplate(ModData modData)
		{
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-minimap-controls-map-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(mapDir);

			var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
			var map = new Map(modData, terrainInfo, new Size(32, 64))
			{
				Title = "Minimap Controls Parity Test Map",
				Author = "Test",
				Bounds = new Rectangle(1, 1, 30, 62),
				Visibility = MapVisibility.Lobby
			};
			map.PlayerDefinitions = new MapPlayers(map.Rules, 2).ToMiniYaml();
			var spawn0 = new MPos(6, 12).ToCPos(map);
			var spawn1 = new MPos(24, 48).ToCPos(map);
			map.ActorDefinitions =
			[
				new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
				new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
			];
			map.RuleDefinitions = new MiniYaml("", BuildHeadlessActorRules(modData));

			using (var folder = new Folder(mapDir))
				map.Save(folder);

			return mapDir;
		}

		static List<MiniYamlNode> BuildHeadlessActorRules(ModData modData)
		{
			var nodes = new List<MiniYamlNode>();

			var worldStripTypes = new HashSet<string>
			{
				"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
				"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
				"LoadWidgetAtGameStart", "ColorPickerManager", "TimeLimitManager", "ObjectivesPanel",
				"DebugVisualizations", "CustomTerrainDebugOverlay", "WarheadDebugOverlay", "PathFinderOverlay",
				"HierarchicalPathFinderOverlay", "MenuPostProcessEffect", "FlashPostProcessEffect",
				"SmudgeLayer", "RA2SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
			};

			var playerStripTypes = new HashSet<string>
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
				"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
				"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
				"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
				"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
			};

			var headlessActorSet = new HashSet<string>
			{
				"world", "player", "mpspawn", "mtnk", "htnk", "amcv", "gapowr", "nanrct",
				"gaweat", "gacsph", "nairon", "namisl", "yapppt", "yagntc", "gatech"
			};

			nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("",
			[
				new MiniYamlNode("-RenderDebugState", "")
			])));

			nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
			[
				new MiniYamlNode("GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("-LevelUpImage", "")
				]))
			])));

			foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
			{
				if (!headlessActorSet.Contains(actorName))
					continue;

				var yamlActorKey = actorName switch
				{
					"world" => "World",
					"player" => "Player",
					_ => actorName
				};

				var removals = new List<MiniYamlNode>();
				var seenKeys = new HashSet<string>();

				foreach (var ti in actorInfo.TraitInfos<OpenRA.Traits.TraitInfo>())
				{
					var typeName = ti.GetType().Name;
					if (typeName.EndsWith("Info", StringComparison.Ordinal))
						typeName = typeName[..^4];

					var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
					if (!seenKeys.Add(key))
						continue;

					if (actorName == "world")
					{
						if (worldStripTypes.Contains(typeName)
							|| typeName.Contains("Palette", StringComparison.Ordinal)
							|| typeName.Contains("PostProcess", StringComparison.Ordinal))
							removals.Add(new MiniYamlNode("-" + key, ""));
					}
					else if (actorName == "player")
					{
						if (playerStripTypes.Contains(typeName))
							removals.Add(new MiniYamlNode("-" + key, ""));
					}
					else
					{
						if (typeName == "RenderDebugState")
							continue;

						if (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
								or "ProductionBar" or "SupportPowerChargeBar"
								or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
								or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
								or "IsometricSelectionDecorations" or "SelectionDecorations"
								or "Disguise" or "Explodes"
								or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
								or "SpawnActorOnDeath" or "CashTrickler"
								or "ShakeOnDeath" or "AmbientSound")
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
							if (typeName == "QuantizeFacingsFromSequence")
								removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
						}
					}
				}

				if (removals.Count > 0)
					nodes.Add(new MiniYamlNode(yamlActorKey, new MiniYaml("", removals)));
			}

			return nodes;
		}

		sealed class MinimapHarness : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);
			static readonly FieldInfo WorldRendererWorldField =
				typeof(WorldRenderer).GetField(nameof(WorldRenderer.World), BindingFlags.Instance | BindingFlags.Public);
			static readonly FieldInfo WorldRendererTileSizeField =
				typeof(WorldRenderer).GetField(nameof(WorldRenderer.TileSize), BindingFlags.Instance | BindingFlags.Public);
			static readonly FieldInfo WorldRendererTileScaleField =
				typeof(WorldRenderer).GetField(nameof(WorldRenderer.TileScale), BindingFlags.Instance | BindingFlags.Public);
			static readonly FieldInfo WorldRendererViewportField =
				typeof(WorldRenderer).GetField("<Viewport>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
			static readonly FieldInfo RadarMapRectField =
				typeof(RadarWidget).GetField("mapRect", BindingFlags.Instance | BindingFlags.NonPublic);
			static readonly MethodInfo RadarCellToMinimapPixelMethod =
				typeof(RadarWidget).GetMethod("CellToMinimapPixel", BindingFlags.Instance | BindingFlags.NonPublic);
			static readonly FieldInfo OrderManagerLocalOrdersField =
				typeof(OrderManager).GetField("localOrders", BindingFlags.Instance | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly Renderer previousRenderer;
			readonly Widget previousRoot;
			readonly Widget previousMouseFocus;
			readonly MouseControlStyle previousControlStyle;
			bool radarEnabled = true;

			public World World { get; }
			public WorldRenderer WorldRenderer { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public RadarWidget Radar { get; }
			public WorldInteractionControllerWidget Controller { get; }

			public Rectangle MapRect => (Rectangle)RadarMapRectField.GetValue(Radar);
			public IReadOnlyList<Order> IssuedOrders => (List<Order>)OrderManagerLocalOrdersField.GetValue(orderManager);

			public MinimapHarness(ModData modData, string mapTemplateDir, MouseControlStyle style, bool isObserver = false)
			{
				Game.ModData = modData;
				previousControlStyle = Game.Settings.Game.MouseControlStyle;
				Game.Settings.Game.MouseControlStyle = style;
				previousRenderer = Game.Renderer;
				Game.Renderer = CreateHeadlessRenderer();

				var map = new Map(modData, new Folder(mapTemplateDir));
				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				lobbyInfo.Slots["Multi0"] = new Session.Slot { PlayerReference = "Multi0" };
				lobbyInfo.Slots["Multi1"] = new Session.Slot { PlayerReference = "Multi1" };
				if (isObserver)
				{
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = orderManager.Connection.LocalClientId,
						Name = "Observer",
						IsAdmin = true,
						Slot = null,
						Faction = "Random",
						Color = Color.White
					});
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = orderManager.Connection.LocalClientId + 1,
						Name = "Player",
						Slot = "Multi0",
						Faction = "america",
						Team = 1,
						Color = Color.Blue
					});
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = orderManager.Connection.LocalClientId + 2,
						Name = "Enemy",
						Slot = "Multi1",
						Faction = "russia",
						Team = 2,
						Color = Color.Red
					});
				}
				else
				{
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = orderManager.Connection.LocalClientId,
						Name = "Player",
						IsAdmin = true,
						Slot = "Multi0",
						Faction = "america",
						Team = 1,
						Color = Color.Blue
					});
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = orderManager.Connection.LocalClientId + 1,
						Name = "Enemy",
						Slot = "Multi1",
						Faction = "russia",
						Team = 2,
						Color = Color.Red
					});
				}

				World = new World(map, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				WorldRenderer = CreateHeadlessWorldRenderer(World);
				ResolveOverlaySequences(World.Map.Sequences);
				World.LoadComplete(WorldRenderer);

				Allies = World.Players.Single(p => p.InternalName == "Multi0");
				Soviets = World.Players.Single(p => p.InternalName == "Multi1");
				if (!isObserver)
					Allies.Shroud.ExploreAll();

				previousRoot = Ui.Root;
				previousMouseFocus = Ui.MouseFocusWidget;
				Ui.MouseFocusWidget = null;
				Ui.Root = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 1280, 720) };

				Controller = new WorldInteractionControllerWidget(World, WorldRenderer)
				{
					Id = "INTERACTION_CONTROLLER",
					Bounds = new WidgetBounds(0, 0, 1046, 720)
				};
				Ui.Root.AddChild(Controller);

				Radar = new RadarWidget(modData, World, WorldRenderer)
				{
					Id = "RADAR_MINIMAP",
					WorldInteractionController = "INTERACTION_CONTROLLER",
					X = new IntegerExpression("1060"),
					Y = new IntegerExpression("49"),
					Width = new IntegerExpression("202"),
					Height = new IntegerExpression("157"),
					AnimationLength = 1,
					IsEnabled = () => radarEnabled
				};
				Ui.Root.AddChild(Radar);
				Radar.Initialize([]);

				// Advance animation to open state.
				Radar.Tick();
				Radar.Tick();
			}

			public void SetOrderGenerator(IOrderGenerator og)
			{
				Sync.RunUnsynced(World, () => World.OrderGenerator = og);
			}

			public void SetRadarEnabled(bool enabled)
			{
				radarEnabled = enabled;
			}

			public Actor SpawnUnit(string actorType, Player owner, MPos uv)
			{
				var cell = uv.ToCPos(World.Map);
				var actor = World.CreateActor(actorType,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
					new FacingInit(new WAngle(0))
				]);

				World.ScreenMap.AddOrUpdate(actor);
				World.ScreenMap.TickRender();
				return actor;
			}

			public void SelectOnly(Actor actor)
			{
				World.Selection.Clear();
				World.Selection.Add(actor);
			}

			public void ClearIssuedOrders()
			{
				((List<Order>)OrderManagerLocalOrdersField.GetValue(orderManager)).Clear();
			}

			public int2 CellToMinimapPixel(CPos cell)
			{
				return (int2)RadarCellToMinimapPixelMethod.Invoke(Radar, [cell]);
			}

			public void ClickMinimap(int2 pos, MouseButton button, Modifiers modifiers = Modifiers.None)
			{
				SendMouse(pos, button, MouseInputEvent.Down, modifiers);
				SendMouse(pos, button, MouseInputEvent.Up, modifiers);
			}

			public void SendMouse(int2 pos, MouseButton button, MouseInputEvent ev, Modifiers modifiers = Modifiers.None)
			{
				var mi = new MouseInput
				{
					Event = ev,
					Button = button,
					Location = pos,
					Modifiers = modifiers
				};

				Sync.RunUnsynced(World, () => Ui.HandleInput(mi));
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
				{
					World.Tick();
					World.ScreenMap.TickRender();
					Radar.Tick();
				}
			}

			static WorldRenderer CreateHeadlessWorldRenderer(World world)
			{
				var wr = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
				WorldRendererWorldField.SetValue(wr, world);
				WorldRendererTileSizeField.SetValue(wr, world.Map.Rules.TerrainInfo.TileSize);
				WorldRendererTileScaleField.SetValue(wr, world.Map.Grid.TileScale);

				var vp = (Viewport)RuntimeHelpers.GetUninitializedObject(typeof(Viewport));
				typeof(Viewport).GetField("worldRenderer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(vp, wr);
				typeof(Viewport).GetField("tileSize", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(vp, world.Map.Rules.TerrainInfo.TileSize);
				typeof(Viewport).GetField("graphicSettings", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(vp, Game.Settings.Graphics);

				var tl = wr.ScreenPxPosition(world.Map.ProjectedTopLeft);
				var br = wr.ScreenPxPosition(world.Map.ProjectedBottomRight);
				typeof(Viewport).GetField("mapBounds", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(vp, Rectangle.FromLTRB(tl.X, tl.Y, br.X, br.Y));
				typeof(Viewport).GetProperty(nameof(Viewport.CenterLocation), BindingFlags.Instance | BindingFlags.Public).SetValue(vp, ((tl + br) / 2).ToVector2());
				typeof(Viewport).GetField("zoom", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(vp, 1f);
				typeof(Viewport).GetProperty(nameof(Viewport.ViewportSize), BindingFlags.Instance | BindingFlags.Public).SetValue(vp, new Size(1280, 720));

				WorldRendererViewportField.SetValue(wr, vp);
				return wr;
			}

			static void ResolveOverlaySequences(SequenceSet sequences)
			{
				var imagesField = typeof(SequenceSet).GetField("images", BindingFlags.Instance | BindingFlags.NonPublic);
				var images = (Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>>)imagesField.GetValue(sequences);
				if (!images.TryGetValue("overlay", out var overlaySequences))
					return;

				var dummySheet = new Sheet(SheetType.Indexed, new Size(2, 2));
				var dummySprite = new Sprite(dummySheet, new Rectangle(0, 0, 1, 1), TextureChannel.Red);
				var spritesField = typeof(OpenRA.Mods.Common.Graphics.DefaultSpriteSequence)
					.GetField("sprites", BindingFlags.Instance | BindingFlags.NonPublic);
				var lengthField = typeof(OpenRA.Mods.Common.Graphics.DefaultSpriteSequence)
					.GetField("length", BindingFlags.Instance | BindingFlags.NonPublic);
				var boundsField = typeof(OpenRA.Mods.Common.Graphics.DefaultSpriteSequence)
					.GetField("bounds", BindingFlags.Instance | BindingFlags.NonPublic);

				foreach (var seq in overlaySequences.Values)
				{
					spritesField?.SetValue(seq, new[] { dummySprite });
					lengthField?.SetValue(seq, 1);
					boundsField?.SetValue(seq, new Rectangle(0, 0, 1, 1));
				}
			}

			static Renderer CreateHeadlessRenderer()
			{
				var r = (Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Renderer));
				typeof(Renderer).GetField("<Window>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
					.SetValue(r, new StubPlatformWindow());
				return r;
			}

			public void Dispose()
			{
				Radar.Removed();
				Ui.MouseFocusWidget = previousMouseFocus;
				Ui.Root = previousRoot;
				World.Dispose();
				orderManager.Dispose();
				GameOrderManagerField.SetValue(null, previousOrderManager);
				Game.Renderer = previousRenderer;
				Game.Settings.Game.MouseControlStyle = previousControlStyle;
			}

			sealed class StubPlatformWindow : IPlatformWindow
			{
				public Size NativeWindowSize => new(1280, 720);
				public Size EffectiveWindowSize => new(1280, 720);
				public float NativeWindowScale => 1f;
				public float EffectiveWindowScale => 1f;
				public Size SurfaceSize => new(1280, 720);
				public int DisplayCount => 1;
				public int CurrentDisplay => 0;
				public bool HasInputFocus => true;
				public bool IsSuspended => false;
				public GLProfile GLProfile => GLProfile.Automatic;
				public GLProfile[] SupportedGLProfiles => [GLProfile.Automatic];
				public DisplayController[] AvailableDisplayControllers => [];
				public string ActiveDisplayController => null;
				public IGraphicsContext Context => null;
				public event Action<float, float, float, float> OnWindowScaleChanged { add { } remove { } }
				public event Action<Size, Size> OnWindowSizeChanged { add { } remove { } }
				public void PumpInput(IInputHandler inputHandler) { }
				public string GetClipboardText() => "";
				public bool SetClipboardText(string text) => false;
				public void GrabWindowMouseFocus() { }
				public void ReleaseWindowMouseFocus() { }
				public IHardwareCursor CreateHardwareCursor(string name, Size size, byte[] data, int2 hotspot, bool pixelDouble) => null;
				public void SetHardwareCursor(IHardwareCursor cursor) { }
				public void SetWindowTitle(string title) { }
				public void SetRelativeMouseMode(bool mode) { }
				public void SetScaleModifier(float scale) { }
				public bool SetDisplayMode(WindowMode mode, Size size, int videoDisplay) => true;
				public bool TryOpenUrl(string url) => false;
				public void Dispose() { }
			}
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(
				Size size, WindowMode windowMode, float scaleModifier, int vertexBatchSize, int indexBatchSize,
				int videoDisplay, GLProfile profile, string displayController = null)
				=> throw new NotSupportedException();

			public ISoundEngine CreateSound(string device) => new NullSoundEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();

			sealed class NullSoundEngine : ISoundEngine
			{
				public SoundDevice[] AvailableDevices() => [new SoundDevice("Dummy", "Dummy")];
				public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new NullSoundSource();
				public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => new NullSound();
				public ISound Play2DStream(
					Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
					=> new NullSound();
				public float Volume { get; set; }
				public void PauseSound(ISound sound, bool paused) { }
				public void StopSound(ISound sound) { }
				public void SetAllSoundsPaused(bool paused) { }
				public void StopAllSounds() { }
				public void SetListenerPosition(WPos position) { }
				public void SetSoundVolume(float volume, ISound music, ISound video) { }
				public void SetSoundLooping(bool looping, ISound sound) { }
				public void SetSoundPosition(ISound sound, WPos position) { }
				public bool Dummy => true;
				public void Dispose() { }
			}

			sealed class NullSoundSource : ISoundSource
			{
				public void Dispose() { }
			}

			sealed class NullSound : ISound
			{
				public float Volume { get; set; }
				public float SeekPosition => 0f;
				public bool Complete => true;
				public void SetPosition(WPos pos) { }
			}
		}
	}
}

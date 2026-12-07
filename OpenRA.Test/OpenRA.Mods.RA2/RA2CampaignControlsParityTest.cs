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
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Widgets.Logic;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2CampaignControlsParityTest
	{
		static readonly FieldInfo GameOrderManagerField =
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml"))
					&& File.Exists(Path.Combine(dir.FullName, "mods", "yr", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[Test]
		public void Action46LocksIndefinitelyUntilAction47ViaEvent47ElapsedScenarioTime()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-ctrl-parity-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempSupportDir);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevModData = Game.ModData;

			try
			{
				SetupHeadlessEnvironment();
				var installedMods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(installedMods["ra2"], installedMods);
				Game.ModData = modData;
				ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				// Action 46 at t=0, Action 47 via Event 47 (ElapsedScenarioTime = 20s = 500 ticks, beyond old 375-tick timeout)
				const string MissionIni =
					"[Basic]\r\nName=Lock Parity Test\r\nPlayer=Americans\r\nFreeRadar=yes\r\n" +
					"[Map]\r\nSize=0,0,48,96\r\nLocalSize=4,10,40,76\r\n" +
					"[Countries]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Houses]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Americans]\r\nCountry=Americans\r\nColor=Blue\r\nCredits=50\r\nPlayerControl=yes\r\nAllies=Americans\r\n" +
					"[Russians]\r\nCountry=Russians\r\nColor=Red\r\nCredits=50\r\nAllies=Russians\r\n" +
					"[Waypoints]\r\n0=10010\r\n" +
					"[Tags]\r\n" +
					"T1=0,LockTag,TR1\r\n" +
					"T2=0,UnlockTag,TR2\r\n" +
					"[Triggers]\r\n" +
					"TR1=Americans,<none>,LockAtStart,0,1,1,1,0\r\n" +
					"TR2=Americans,<none>,UnlockAt20s,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR1=1,13,0,0\r\n" +
					"TR2=1,47,0,20\r\n" +
					"[Actions]\r\n" +
					"TR1=1,46,0,0,0,0,0,0,A\r\n" +
					"TR2=1,47,0,0,0,0,0,0,A\r\n";

				var (world, orderManager, prevOm, _) = CreateSyntheticCampaignWorld(modData, MissionIni, isCooperative: false);
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					var inputLock = world.WorldActor.Trait<IUserInputLock>();

					Assert.That(runtime.InputLocked, Is.False);
					Assert.That(inputLock.IsUserInputLocked, Is.False);
					Assert.That(inputLock.InputLockGeneration, Is.EqualTo(0));
					Assert.That(inputLock.DisableBeacons, Is.True, "Single-player campaigns disable multiplayer beacons.");

					// Tick 1 fires TR1 (Action 46 -> lock input)
					TickWorld(world, orderManager, 1);
					Assert.That(runtime.InputLocked, Is.True);
					Assert.That(inputLock.IsUserInputLocked, Is.True);
					Assert.That(inputLock.InputLockGeneration, Is.EqualTo(1));

					// Advance to tick 499 (past the old broken 375-tick timeout): must STILL be locked!
					TickWorld(world, orderManager, 498);
					Assert.That(runtime.SimulationTick, Is.EqualTo(499));
					Assert.That(runtime.InputLocked, Is.True, "Action 46 must stay locked past 15s (375 ticks) until Action 47 fires.");
					Assert.That(inputLock.IsUserInputLocked, Is.True);

					// Tick 500 hits Event 47 (ElapsedScenarioTime = 20s = 500 ticks) -> Action 47 unlocks input!
					TickWorld(world, orderManager, 1);
					Assert.That(runtime.SimulationTick, Is.EqualTo(500));
					Assert.That(runtime.InputLocked, Is.False, "Event 47 (ElapsedScenarioTime = 20s) must unlock input at exact tick 500.");
					Assert.That(inputLock.IsUserInputLocked, Is.False);
					Assert.That(inputLock.InputLockGeneration, Is.EqualTo(2));
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				Game.ModData = prevModData;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				TryDeleteDirectory(tempSupportDir);
			}
		}

		[Test]
		public void Event51RandomDelayAndLocalVariableTimerResetAndAction114MatchRetail()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-ctrl-parity-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempSupportDir);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevModData = Game.ModData;

			try
			{
				SetupHeadlessEnvironment();
				var installedMods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(installedMods["ra2"], installedMods);
				Game.ModData = modData;
				ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				// TR1 sets Local 0 at t=4s (tick 100) and invokes Action 114 (SetSidebarTab -> 2 = Infantry).
				// TR2 waits for Local 0 == true AND ElapsedTime 3s -> must fire at t=7s (tick 175), NOT t=4s (NotifyLocalChanged resets timer).
				// TR3 uses Event 51 (RandomDelay 4s -> retail [2s..6s] = [50..150] ticks) to set Local 2.
				const string MissionIni =
					"[Basic]\r\nName=Timer & Tab Test\r\nPlayer=Americans\r\nFreeRadar=yes\r\n" +
					"[Map]\r\nSize=0,0,48,96\r\nLocalSize=4,10,40,76\r\n" +
					"[Countries]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Houses]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Americans]\r\nCountry=Americans\r\nColor=Blue\r\nCredits=50\r\nPlayerControl=yes\r\nAllies=Americans\r\n" +
					"[Russians]\r\nCountry=Russians\r\nColor=Red\r\nCredits=50\r\nAllies=Russians\r\n" +
					"[VariableNames]\r\n0=Gate,0\r\n1=AfterGate,0\r\n2=RandomFired,0\r\n" +
					"[Tags]\r\n" +
					"T1=0,SetGate,TR1\r\n" +
					"T2=0,WaitAfterGate,TR2\r\n" +
					"T3=0,RandDelay,TR3\r\n" +
					"[Triggers]\r\n" +
					"TR1=Americans,<none>,SetGate,0,1,1,1,0\r\n" +
					"TR2=Americans,<none>,WaitAfterGate,0,1,1,1,0\r\n" +
					"TR3=Americans,<none>,RandDelay,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR1=1,13,0,4\r\n" +
					"TR2=2,36,0,0,13,0,3\r\n" +
					"TR3=1,51,0,4\r\n" +
					"[Actions]\r\n" +
					"TR1=2,56,0,0,0,0,0,0,A,114,0,2,0,0,0,0,A\r\n" +
					"TR2=1,56,0,1,0,0,0,0,A\r\n" +
					"TR3=1,56,0,2,0,0,0,0,A\r\n";

				var (world, orderManager, prevOm, _) = CreateSyntheticCampaignWorld(modData, MissionIni, isCooperative: true);
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					var inputLock = world.WorldActor.Trait<IUserInputLock>();
					Assert.That(inputLock.DisableBeacons, Is.False, "Cooperative missions allow multiplayer beacons.");

					var randomFireTick = -1;
					for (var tick = 1; tick <= 180; tick++)
					{
						TickWorld(world, orderManager, 1);

						if (randomFireTick < 0 && runtime.GetLocalVariable(2))
							randomFireTick = tick;

						if (tick == 100)
						{
							Assert.That(runtime.GetLocalVariable(0), Is.True, "TR1 must set Local 0 at tick 100.");
							Assert.That(runtime.GetLocalVariable(1), Is.False,
								"TR2 timer must reset when Local 0 changes (retail 0x7263D0), so it must not fire immediately.");
							Assert.That(inputLock.TryConsumeRequestedProductionGroup(out var group), Is.True);
							Assert.That(group, Is.EqualTo("Infantry"));
							Assert.That(inputLock.TryConsumeRequestedProductionGroup(out _), Is.False,
								"Requested tab must be consumed once.");
						}

						if (tick == 174)
							Assert.That(runtime.GetLocalVariable(1), Is.False, "TR2 must wait 3s (75 ticks) after Local 0 changed.");

						if (tick == 175)
							Assert.That(runtime.GetLocalVariable(1), Is.True, "TR2 must fire at tick 175 (100 + 75).");
					}

					Assert.That(randomFireTick, Is.InRange(50, 150),
						"Event 51 (RandomDelay 4s) must fire in retail [2s..6s] = [50..150] tick window.");
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				Game.ModData = prevModData;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				TryDeleteDirectory(tempSupportDir);
			}
		}

		[Test]
		public void CampaignControlsAndOrderButtonsEnforceRetailDisabledEnabledTransitions()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-ctrl-parity-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempSupportDir);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevModData = Game.ModData;
			var prevRenderer = Game.Renderer;
			var prevRoot = Ui.Root;
			var prevHideCursor = Game.HideCursor;

			try
			{
				SetupHeadlessEnvironment();
				var installedMods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(installedMods["ra2"], installedMods);
				Game.ModData = modData;
				ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);
				Game.Renderer = CreateHeadlessRenderer();

				// Mission starts unlocked; TR1 locks (Local 0), TR2 unlocks (Local 1), TR3 wins (Local 2).
				const string MissionIni =
					"[Basic]\r\nName=Widget Control Parity\r\nPlayer=Americans\r\nFreeRadar=yes\r\n" +
					"[Map]\r\nSize=0,0,48,96\r\nLocalSize=4,10,40,76\r\n" +
					"[Countries]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Houses]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Americans]\r\nCountry=Americans\r\nColor=Blue\r\nCredits=50\r\nPlayerControl=yes\r\nAllies=Americans\r\n" +
					"[Russians]\r\nCountry=Russians\r\nColor=Red\r\nCredits=50\r\nAllies=Russians\r\n" +
					"[VariableNames]\r\n0=DoLock,0\r\n1=DoUnlock,0\r\n2=DoWin,0\r\n" +
					"[Tags]\r\n" +
					"T1=2,Lock,TR1\r\n" +
					"T2=2,Unlock,TR2\r\n" +
					"T3=0,Win,TR3\r\n" +
					"[Triggers]\r\n" +
					"TR1=Americans,<none>,Lock,0,1,1,1,0\r\n" +
					"TR2=Americans,<none>,Unlock,0,1,1,1,0\r\n" +
					"TR3=Americans,<none>,Win,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR1=1,36,0,0\r\n" +
					"TR2=1,36,0,1\r\n" +
					"TR3=1,36,0,2\r\n" +
					"[Actions]\r\n" +
					"TR1=1,46,0,0,0,0,0,0,A\r\n" +
					"TR2=1,47,0,0,0,0,0,0,A\r\n" +
					"TR3=1,1,0,0,0,0,0,0,A\r\n";

				var (world, orderManager, prevOm, wr) = CreateSyntheticCampaignWorld(modData, MissionIni, isCooperative: false);
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					var player = world.LocalPlayer;
					var enemy = world.Players.First(p => p.InternalName == "Russians");

					// Build realistic INGAME_ROOT widget hierarchy
					var root = new ContainerWidget { Id = "INGAME_ROOT", Bounds = new WidgetBounds(0, 0, 1280, 720) };
					var worldKeyHandler = new LogicKeyListenerWidget { Id = "WORLD_KEYHANDLER" };
					var worldKeyReceived = 0;
					worldKeyHandler.AddHandler(_ => { worldKeyReceived++; return true; });
					root.AddChild(worldKeyHandler);

					var worldRoot = new ContainerWidget { Id = "WORLD_ROOT", Bounds = new WidgetBounds(0, 0, 1280, 720) };
					var wic = new WorldInteractionControllerWidget(world, wr)
					{
						Id = "INTERACTION_CONTROLLER",
						Bounds = new WidgetBounds(0, 0, 1280, 720)
					};
					var vpc = new ViewportControllerWidget(modData, world, wr)
					{
						Id = "VIEWPORT_CONTROLLER",
						Bounds = new WidgetBounds(0, 0, 1280, 720)
					};
					var playerRoot = new ContainerWidget { Id = "PLAYER_ROOT", Bounds = new WidgetBounds(0, 0, 1280, 720) };

					var optionsOpened = 0;
					var menuRoot = new ContainerWidget { Id = "MENU_ROOT", Bounds = new WidgetBounds(0, 0, 1280, 720) };
					var optionsButton = new MenuButtonWidget(modData, world)
					{
						Id = "OPTIONS_BUTTON",
						Bounds = new WidgetBounds(1100, 20, 69, 23),
						OnClick = () =>
						{
							optionsOpened++;
							menuRoot.AddChild(new ContainerWidget { Id = "FAKE_MENU", Bounds = new WidgetBounds(0, 0, 1280, 720) });
						}
					};

					var repairButton = CreateOrderButton(modData, "REPAIR_BUTTON");
					var sellButton = CreateOrderButton(modData, "SELL_BUTTON");
					var beaconButton = CreateOrderButton(modData, "BEACON_BUTTON");

					var repairLogic = new RepairOrderButtonLogic(repairButton, world);
					var sellLogic = new SellOrderButtonLogic(sellButton, world);
					var beaconLogic = new BeaconOrderButtonLogic(beaconButton, world);

					var campaignHud = new ContainerWidget { Id = "CAMPAIGN_HUD", Bounds = new WidgetBounds(0, 0, 1280, 720) };
					var hudTicker = new LogicTickerWidget { Id = "CAMPAIGN_HUD_TICKER" };
					campaignHud.AddChild(hudTicker);

					playerRoot.AddChild(optionsButton);
					playerRoot.AddChild(repairButton);
					playerRoot.AddChild(sellButton);
					playerRoot.AddChild(beaconButton);
					playerRoot.AddChild(campaignHud);

					worldRoot.AddChild(wic);
					worldRoot.AddChild(vpc);
					worldRoot.AddChild(playerRoot);
					root.AddChild(worldRoot);
					root.AddChild(menuRoot);
					root.AddChild(new TooltipContainerWidget { Id = "TOOLTIP_CONTAINER" });

					Ui.Root = root;
					Game.HideCursor = false;

					var hudLogic = new RA2CampaignHudLogic(campaignHud, world);

					try
					{
						// 1. Contextual disabled states at mission start (0 owned buildings, SP campaign):
						Assert.That(repairButton.IsDisabled(), Is.True, "Repair button must be disabled when player owns 0 buildings.");
						Assert.That(sellButton.IsDisabled(), Is.True, "Sell button must be disabled when player owns 0 buildings.");
						Assert.That(beaconButton.IsDisabled(), Is.True, "Beacon button must be disabled in single-player campaigns.");
						Assert.That(repairButton.Get<ImageWidget>("ICON").GetImageName(), Is.EqualTo("repair-disabled"));
						Assert.That(sellButton.Get<ImageWidget>("ICON").GetImageName(), Is.EqualTo("sell-disabled"));
						Assert.That(beaconButton.Get<ImageWidget>("ICON").GetImageName(), Is.EqualTo("beacon-disabled"));

						// Clicking disabled Repair/Sell/Beacon buttons must NOT activate order modes
						Sync.RunUnsynced(world, () =>
						{
							repairButton.OnClick();
							Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>());
							sellButton.OnClick();
							Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>());
							beaconButton.OnClick();
							Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>());
						});

						// 2. Acquire a building (build / deploy / campaign ChangeHouse) -> Repair & Sell immediately enable!
						var bldg = world.CreateActor("gapowr", [new OwnerInit(player), new LocationInit(new CPos(20, 40))]);
						Assert.That(repairButton.IsDisabled(), Is.False, "Repair button must enable once player owns a building.");
						Assert.That(sellButton.IsDisabled(), Is.False, "Sell button must enable once player owns a building.");
						Assert.That(beaconButton.IsDisabled(), Is.True, "Beacon button remains disabled in single-player campaigns.");

						Sync.RunUnsynced(world, () =>
						{
							repairButton.OnClick();
							Assert.That(world.OrderGenerator, Is.TypeOf<RepairOrderGenerator>());
							Assert.That(repairButton.IsHighlighted(), Is.True);
						});

						// 3. Lose last building (transferred to another house via Action 14/36) -> active mode cancels & buttons disable!
						bldg.ChangeOwner(enemy);
						TickWorld(world, orderManager, 1);
						Sync.RunUnsynced(world, () =>
						{
							repairLogic.Tick();
							sellLogic.Tick();
						});
						Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>(), "Losing last building must cancel Repair mode.");
						Assert.That(repairButton.IsDisabled(), Is.True, "Repair button must disable again after losing last building.");
						Assert.That(sellButton.IsDisabled(), Is.True, "Sell button must disable again after losing last building.");

						// Regain building and enter Repair mode before testing Action 46 lock transition
						bldg.ChangeOwner(player);
						TickWorld(world, orderManager, 1);
						Assert.That(repairButton.IsDisabled(), Is.False);
						Sync.RunUnsynced(world, () =>
						{
							repairButton.OnClick();
							Assert.That(world.OrderGenerator, Is.TypeOf<RepairOrderGenerator>());
						});

						// 4. Trigger Action 46 (LockInput):
						runtime.SetLocalVariable(0, true);
						TickWorld(world, orderManager, 1);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());

						Assert.That(runtime.InputLocked, Is.True);
						Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>(), "Action 46 must cancel active order modes.");
						Assert.That(Game.HideCursor, Is.True, "Action 46 must hide mouse cursor during locked gameplay.");
						Assert.That(Ui.Root.GetCursorOuter(new int2(640, 360)), Is.Null, "Cursor over WORLD_ROOT must be null while locked.");
						Assert.That(vpc.GetCursor(new int2(640, 360)), Is.Null, "ViewportController cursor must be null while locked.");
						Assert.That(wic.GetCursor(new int2(640, 360)), Is.Null, "WorldInteractionController cursor must be null while locked.");

						// Gameplay keys must be swallowed by input lock overlay (WORLD_KEYHANDLER must NOT receive them)
						worldKeyReceived = 0;
						var keyHandled = Sync.RunUnsynced(world, () => Ui.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.H }));
						Assert.That(keyHandled, Is.True);
						Assert.That(worldKeyReceived, Is.EqualTo(0), "WORLD_KEYHANDLER must not receive hotkeys while input is locked.");

						// Clicking Repair button while locked must be blocked
						Sync.RunUnsynced(world, () => repairButton.OnClick());
						Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>(), "Repair button must not activate while locked.");

						// 5. Pressing ESC while locked opens Pause/Options menu (restoring cursor) WITHOUT unlocking InputLocked!
						var escHandled = Sync.RunUnsynced(world, () => Ui.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.ESCAPE }));
						Assert.That(escHandled, Is.True);
						Assert.That(optionsOpened, Is.EqualTo(1), "ESC must open Options/Pause menu even while input is locked.");
						Assert.That(runtime.InputLocked, Is.True, "ESC must NEVER bypass or clear scenario InputLocked (retail parity).");

						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(Game.HideCursor, Is.False, "Cursor must become visible while Pause/Options menu is open.");

						// Closing Pause/Options menu while InputLocked is still true re-hides cursor & keeps controls locked!
						menuRoot.RemoveChildren();
						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(runtime.InputLocked, Is.True);
						Assert.That(Game.HideCursor, Is.True, "Cursor must hide again when resuming from menu while still InputLocked.");

						// 6. Trigger Action 47 (UnlockInput):
						runtime.SetLocalVariable(0, false);
						runtime.SetLocalVariable(1, true);
						TickWorld(world, orderManager, 1);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());

						Assert.That(runtime.InputLocked, Is.False);
						Assert.That(Game.HideCursor, Is.False, "Action 47 must restore mouse cursor immediately.");

						// Controls work again!
						Sync.RunUnsynced(world, () => repairButton.OnClick());
						Assert.That(world.OrderGenerator, Is.TypeOf<RepairOrderGenerator>(), "Repair button must work again after Action 47.");

						// 7. Action 117 video pause lock + Mission Win cleanup:
						runtime.SetVideoPauseInputLocked(true);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(runtime.IsUserInputLocked, Is.True);
						Assert.That(Game.HideCursor, Is.True);
						Assert.That(world.OrderGenerator, Is.TypeOf<UnitOrderGenerator>());

						runtime.SetVideoPauseInputLocked(false);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(runtime.IsUserInputLocked, Is.False);
						Assert.That(Game.HideCursor, Is.False);

						// Lock again then trigger Mission Win -> must clear lock and restore cursor
						runtime.SetLocalVariable(1, false);
						runtime.SetLocalVariable(0, true);
						TickWorld(world, orderManager, 1);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(runtime.InputLocked, Is.True);
						Assert.That(Game.HideCursor, Is.True);

						runtime.SetLocalVariable(2, true);
						TickWorld(world, orderManager, 1);
						Sync.RunUnsynced(world, () => hudTicker.OnTick());
						Assert.That(runtime.MissionEnded, Is.True);
						Assert.That(runtime.InputLocked, Is.False);
						Assert.That(runtime.IsUserInputLocked, Is.False);
						Assert.That(Game.HideCursor, Is.False, "Mission end must unlock input and restore cursor.");
					}
					finally
					{
						hudLogic.Dispose();
						repairLogic.Dispose();
						sellLogic.Dispose();
						beaconLogic.Dispose();
					}
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				Game.HideCursor = prevHideCursor;
				Ui.Root = prevRoot;
				Game.Renderer = prevRenderer;
				Game.ModData = prevModData;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				TryDeleteDirectory(tempSupportDir);
			}
		}

		[Test]
		public void RetailAlliedMission1LocksThroughFullIntroAndUnlocksOnAction47()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "maps01.mix")))
				Assert.Ignore("Local retail RA2 content (.home/Content/ra2/maps01.mix) not present.");

			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-ctrl-all01-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempSupportDir);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);
			var prevModData = Game.ModData;

			try
			{
				SetupHeadlessEnvironment();
				var installedMods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(installedMods["ra2"], installedMods);
				Game.ModData = modData;
				ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				var preview = modData.MapCache.First(m =>
					m.Status == MapStatus.Available
					&& string.Equals(Path.GetFileName(m.Path), "all01t.map", StringComparison.OrdinalIgnoreCase));

				using var rawMap = preview.ToMap();
				Assert.That(rawMap.InvalidCustomRules, Is.False,
					$"Map `all01t.map` had invalid custom rules: {rawMap.InvalidCustomRulesException}");

				using var headlessPkg = BuildHeadlessMapPackage(rawMap, stripSyntheticActorSprites: false);
				using var map = new Map(modData, headlessPkg);
				Assert.That(map.InvalidCustomRules, Is.False,
					$"Headless map `all01t.map` had invalid custom rules: {map.InvalidCustomRulesException}");
				map.Sequences.LoadSprites();

				var (world, orderManager, prevOm, _) = StartHeadlessCampaignWorld(modData, map, "normal");
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					Assert.That(runtime.IsLoaded, Is.True);

					// Tick 1 executes Lock Input (Action 46)
					TextNotificationsManager.Clear();
					Assert.That(runtime.ForceClassicSuperweaponTimers, Is.True,
						"Campaigns must always disable the graphical circular superweapon display.");
					var dequeuedMessages = new List<RA2CampaignMessage>();
					TickWorld(world, orderManager, 1);
					Assert.That(runtime.InputLocked, Is.True, "Allied Mission 1 must lock input on intro start.");
					while (runtime.TryDequeueCampaignMessage(out var msg))
						dequeuedMessages.Add(msg);

					// Advance past the old broken 375-tick timeout (tick 450): must STILL be locked during the intro sequence!
					TickWorld(world, orderManager, 449);
					Assert.That(runtime.InputLocked, Is.True, "Allied Mission 1 intro must remain locked past tick 450 (no 15s timeout).");
					while (runtime.TryDequeueCampaignMessage(out var msg))
						dequeuedMessages.Add(msg);

					// Advance through full intro (~55s = 1375 ticks): Unlock Input 3 (Action 47) must unlock controls!
					var unlockTick = -1;
					for (var i = 450; i <= 1650; i++)
					{
						TickWorld(world, orderManager, 1);
						while (runtime.TryDequeueCampaignMessage(out var msg))
							dequeuedMessages.Add(msg);

						if (!runtime.InputLocked)
						{
							unlockTick = i + 1;
							break;
						}
					}

					TestContext.Out.WriteLine($"all01t.map unlocked controls cleanly at tick {unlockTick} ({unlockTick / 25.0:F1}s).");
					Assert.That(unlockTick, Is.GreaterThan(1000).And.LessThanOrEqualTo(1650),
						"Allied Mission 1 must unlock controls cleanly when Unlock Input 3 (Action 47) fires.");

					// Verify all 11 Statue of Liberty GIs (Other3 House) deployed into sandbags cleanly!
					var statueGis = world.Actors
						.Where(a => !a.IsDead && a.IsInWorld && a.Info.Name == "e1" && a.Owner.InternalName == "Other3 House")
						.ToList();
					Assert.That(statueGis.Count, Is.EqualTo(11), "Expected 11 Statue of Liberty GIs owned by Other3 House.");
					var deployedCount = statueGis.Count(g => g.TraitOrDefault<GrantConditionOnDeploy>()?.DeployState == DeployState.Deployed);
					TestContext.Out.WriteLine($"all01t.map Statue of Liberty GIs deployed: {deployedCount}/{statueGis.Count}.");
					Assert.That(deployedCount, Is.EqualTo(statueGis.Count),
						"All 11 Statue of Liberty GIs must automatically deploy into sandbags on mission start.");

					// Advance 200 more ticks so Tanya finishes moving from her off-map border spawn (62,108) to WP 36 (60,99)
					TickWorld(world, orderManager, 200);
					while (runtime.TryDequeueCampaignMessage(out var msg))
						dequeuedMessages.Add(msg);

					Assert.That(dequeuedMessages.Count, Is.GreaterThanOrEqualTo(1),
						"Expected retail campaign messages in top-left message queue.");
					Assert.That(
						dequeuedMessages.Any(m => m.Text.Contains("Battle Control Online", StringComparison.OrdinalIgnoreCase)),
						Is.True,
						"Allied Mission 1 must route --Battle Control Online-- to the retail top-left message list.");
					Assert.That(
						dequeuedMessages.All(m => m.Color == OpenRA.Mods.RA2.Widgets.RA2MessageListWidget.RetailAlliedColor
							&& m.IsTyping && !m.IsSilent
							&& m.DurationMs == OpenRA.Mods.RA2.Widgets.RA2MessageListWidget.DefaultDurationMs),
						Is.True,
						"Allied campaign messages must use retail Allied blue, typewriter reveal, incoming sound, and 8640 ms duration.");
					Assert.That(
						TextNotificationsManager.Notifications.Any(n => n.Pool == TextNotificationPool.Mission),
						Is.False,
						"Campaign messages must not duplicate into OpenRA's bottom-center Mission chat line.");
					var tanya = world.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld && a.Info.Name == "tany");
					Assert.That(tanya, Is.Not.Null, "Tanya must be alive in Allied Mission 1.");
					var tanyaMpos = tanya.Location.ToMPos(world.Map);
					TestContext.Out.WriteLine($"all01t.map Tanya reached {tanya.Location} (MPos {tanyaMpos}, inBounds={world.Map.Contains(tanya.Location)}).");
					Assert.That(world.Map.Contains(tanya.Location), Is.True,
						"Tanya must move off the border cordon into playable Map.Bounds (not stay stuck on map edge).");
					var wp36 = RA2CampaignDataHelper.DecodeWp36(world.Map.Grid.Type);
					Assert.That((tanya.Location - wp36).LengthSquared, Is.LessThanOrEqualTo(16),
						$"Tanya must reach Waypoint 36 ({wp36}), actual={tanya.Location}.");

					// Verify retail RA2 WorldViewportSizes (60x30 isometric scale: 1080p renders 1:1 at Medium)
					var vpSizes = modData.GetOrCreate<WorldViewportSizes>();
					Assert.That(vpSizes.MediumWindowHeights, Is.EqualTo(new int2(900, 1200)));
					Assert.That(vpSizes.CloseWindowHeights, Is.EqualTo(new int2(600, 800)));
					Assert.That(vpSizes.FarWindowHeights, Is.EqualTo(new int2(1200, 1600)));
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				Game.ModData = prevModData;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				TryDeleteDirectory(tempSupportDir);
			}
		}

		[Test]
		public void CampaignEvaVoiceoverPlaysUnattenuatedAndDucksWorldSfx()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "ra2.mix")))
				Assert.Ignore("Local retail RA2 content (.home/Content/ra2/ra2.mix) not present.");

			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-eva-audio-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempSupportDir);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);
			var prevModData = Game.ModData;

			try
			{
				Log.AddChannel("perf", null);
				Log.AddChannel("debug", null);
				Log.AddChannel("sound", null);
				Log.AddChannel("graphics", null);
				Log.AddChannel("client", null);

				Game.InitializeSettings(Arguments.Empty);
				var recordingEngine = new RecordingSoundEngine();
				Game.Sound?.Dispose();
				Game.Sound = new Sound(new RecordingPlatform(recordingEngine), Game.Settings.Sound);

				var installedMods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(installedMods["ra2"], installedMods);
				Game.ModData = modData;
				ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				// Check retail ambient sound.ini perceptual volume (< 0.30 linear vs old 1.0)
				var tables = RA2CampaignRetailTables.GetOrLoad(modData, isYurisRevenge: false);
				Assert.That(tables.Sounds.TryGetValue("_Amb_BirdsHarbor", out var birds), Is.True);
				Assert.That(tables.Sounds.TryGetValue("_Amb_OceanHeavy", out var ocean), Is.True);
				Assert.That(birds.Volume, Is.LessThan(0.25f), "Ambient birds (Volume=30) must use retail logarithmic attenuation.");
				Assert.That(ocean.Volume, Is.LessThan(0.30f), "Ambient ocean (Volume=40) must use retail logarithmic attenuation.");
				Assert.That(tables.EvaDialogs.TryGetValue("EVA_EstablishBattlefieldControl", out var critEva), Is.True);
				Assert.That(critEva.Priority, Is.EqualTo(2), "EVA_EstablishBattlefieldControl must parse Priority=CRITICAL (2).");

				// Trigger two non-critical EVA voiceovers at tick 1 & tick 2 + ambient ocean at tick 1
				const string MissionIni =
					"[Basic]\r\nName=EVA Audio Parity\r\nPlayer=Americans\r\nFreeRadar=yes\r\n" +
					"[Map]\r\nSize=0,0,48,96\r\nLocalSize=4,10,40,76\r\n" +
					"[Countries]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Houses]\r\n0=Americans\r\n1=Russians\r\n" +
					"[Americans]\r\nCountry=Americans\r\nColor=Blue\r\nCredits=50\r\nPlayerControl=yes\r\nAllies=Americans\r\n" +
					"[Russians]\r\nCountry=Russians\r\nColor=Red\r\nCredits=50\r\nAllies=Russians\r\n" +
					"[Waypoints]\r\n0=10010\r\n" +
					"[Tags]\r\nT1=0,Eva1,TR1\r\nT2=0,Eva2,TR2\r\n" +
					"[Triggers]\r\n" +
					"TR1=Americans,<none>,Eva1,0,1,1,1,0\r\n" +
					"TR2=Americans,<none>,Eva2,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR1=1,13,0,0\r\n" +
					"TR2=1,13,0,1\r\n" +
					"[Actions]\r\n" +
					"TR1=2,99,7,_Amb_OceanHeavy,0,0,0,0,A,21,6,Mis_A1_EvaProtectStatue,0,0,0,0,A\r\n" +
					"TR2=1,21,6,Mis_A1_EvaReachFort,0,0,0,0,A\r\n";

				var (world, orderManager, prevOm, _) = CreateSyntheticCampaignWorld(modData, MissionIni, isCooperative: false);
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					TickWorld(world, orderManager, 1);

					// 1. First EVA line starts playing unattenuated (attenuateVolume == false) at full SoundVolume!
					var speechCalls = recordingEngine.Calls.Where(c => !c.Attenuate).ToList();
					Assert.That(speechCalls.Count, Is.EqualTo(1), "First EVA line must start via PlaySpeech (unattenuated).");
					Assert.That(speechCalls[0].Volume, Is.EqualTo(Game.Sound.SoundVolume).Within(0.001f));
					Assert.That(runtime.IsEvaSpeaking, Is.True);
					Assert.That(Game.Sound.SoundVolumeModifier, Is.EqualTo(0.30f).Within(0.01f),
						"Active EVA voiceover must duck game SFX to 0.30 (-10.5 dB).");
					Assert.That(Game.Sound.MusicVolumeModifier, Is.EqualTo(0.45f).Within(0.01f),
						"Active EVA voiceover must duck music to 0.45.");
					Assert.That(speechCalls[0].Sound.Volume, Is.EqualTo(Game.Sound.SoundVolume).Within(0.001f),
						"EVA speech itself must stay immune to world-SFX ducking.");

					// 2. Second EVA line fires at 1s while first is still speaking -> must QUEUE, not talk over first!
					TickWorld(world, orderManager, 25);
					Assert.That(recordingEngine.Calls.Count(c => !c.Attenuate), Is.EqualTo(1),
						"Second non-critical EVA line must queue behind the active EVA line.");

					// 3. Complete first EVA line -> next tick dequeues and plays second EVA line!
					speechCalls[0].Sound.Complete = true;
					TickWorld(world, orderManager, 1);
					var afterQueue = recordingEngine.Calls.Where(c => !c.Attenuate).ToList();
					Assert.That(afterQueue.Count, Is.EqualTo(2), "Queued EVA line must play once the previous EVA line completes.");
					Assert.That(Game.Sound.SoundVolumeModifier, Is.EqualTo(0.30f).Within(0.01f));

					// 4. Radar video ducking overrides to 0.25 (-12 dB) while radar briefing plays, and restores to 1.0 when both finish
					runtime.SetCampaignVideoAudioState(fullscreen: false, radar: true);
					Assert.That(Game.Sound.SoundVolumeModifier, Is.EqualTo(0.25f).Within(0.01f));
					runtime.SetCampaignVideoAudioState(fullscreen: false, radar: false);
					afterQueue[1].Sound.Complete = true;
					TickWorld(world, orderManager, 1);
					Assert.That(Game.Sound.SoundVolumeModifier, Is.EqualTo(1.0f).Within(0.001f));
					Assert.That(Game.Sound.MusicVolumeModifier, Is.EqualTo(1.0f).Within(0.001f));
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				Game.ModData = prevModData;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				TryDeleteDirectory(tempSupportDir);
			}
		}

		static class RA2CampaignDataHelper
		{
			public static CPos DecodeWp36(MapGridType gridType) => CampaignMissionData.DecodeWestwoodCell(60, 99, 50, gridType);
		}

		sealed class RecordingPlatform(RecordingSoundEngine engine) : IPlatform
		{
			public IPlatformWindow CreateWindow(
				Size size, WindowMode windowMode, float scaleModifier, int vertexBatchSize, int indexBatchSize,
				int videoDisplay, GLProfile profile, string displayController = null)
				=> throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => engine;
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed record RecordedPlayCall(bool Loop, bool Relative, float Volume, bool Attenuate, RecordingSound Sound);

		sealed class RecordingSoundEngine : ISoundEngine
		{
			public readonly List<RecordedPlayCall> Calls = [];
			public SoundDevice[] AvailableDevices() => [new SoundDevice("Rec", "Rec")];
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new HeadlessSoundSource();
			public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume)
			{
				var s = new RecordingSound { Volume = volume, Complete = false };
				Calls.Add(new RecordedPlayCall(loop, relative, volume, attenuateVolume, s));
				return s;
			}

			public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
				=> new RecordingSound { Volume = volume, Complete = false };
			public float Volume { get; set; }
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound)
			{
				if (sound is RecordingSound rs)
					rs.Complete = true;
			}

			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds()
			{
				foreach (var c in Calls)
					c.Sound.Complete = true;
			}

			public void SetListenerPosition(WPos position) { }
			public void SetSoundVolume(float volume, ISound music, ISound video)
			{
				foreach (var c in Calls)
					if (!c.Sound.Complete && c.Sound != music && c.Sound != video)
						c.Sound.Volume = volume;
			}

			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public bool Dummy => false;
			public void Dispose() { }
		}

		sealed class RecordingSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0f;
			public bool Complete { get; set; }
			public void SetPosition(WPos pos) { }
		}

		static ButtonWidget CreateOrderButton(ModData modData, string id)
		{
			var btn = new ButtonWidget(modData)
			{
				Id = id,
				Bounds = new WidgetBounds(0, 0, 44, 34)
			};
			btn.AddChild(new ImageWidget { Id = "ICON", Bounds = new WidgetBounds(0, 0, 19, 19) });
			return btn;
		}

		static (World World, OrderManager OrderManager, OrderManager PreviousOrderManager, WorldRenderer WorldRenderer) CreateSyntheticCampaignWorld(
			ModData modData,
			string campaignIni,
			bool isCooperative)
		{
			var rulesYaml =
				"World:\r\n" +
				"\t-MapStartingLocations:\r\n" +
				"\t-RA2SpawnStartingUnits:\r\n" +
				"\t-CrateSpawner:\r\n" +
				"\t-TimeLimitManager:\r\n" +
				"\tRA2CampaignRuntime:\r\n" +
				"\t\tMissionFilename: synthetic.map\r\n" +
				$"\t\tIsCooperative: {(isCooperative ? "true" : "false")}\r\n" +
				"\t\tFreeRadar: true\r\n" +
				"\tScriptLobbyDropdown@difficulty:\r\n" +
				"\t\tID: difficulty\r\n" +
				"\t\tLabel: dropdown-difficulty.label\r\n" +
				"\t\tValues:\r\n" +
				"\t\t\teasy: options-difficulty.easy\r\n" +
				"\t\t\tnormal: options-difficulty.normal\r\n" +
				"\t\t\thard: options-difficulty.hard\r\n" +
				"\t\tDefault: normal\r\n";

			var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
			var grid = modData.GetOrCreate<MapGrid>();
			var mapSize = new Size(48, 96);
			var tiles = new CellLayer<TerrainTile>(grid.Type, mapSize);
			var height = new CellLayer<byte>(grid.Type, mapSize);
			var resources = new CellLayer<ResourceTile>(grid.Type, mapSize);
			tiles.Clear(terrainInfo.DefaultTerrainTile);

			var bounds = new Rectangle(4, 10, 40, 76);
			var players = new List<MiniYamlNode>
			{
				new("PlayerReference@Neutral", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Neutral",
					OwnsWorld = true,
					NonCombatant = true,
					Playable = false,
					Faction = "Random"
				}, new PlayerReference())),
				new("PlayerReference@Americans", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Americans",
					Playable = true,
					Required = true,
					AllowBots = false,
					LockFaction = true,
					LockColor = true,
					Faction = "america",
					Color = Color.Blue,
					Allies = ["Americans"],
					Enemies = ["Russians"]
				}, new PlayerReference())),
				new("PlayerReference@Russians", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Russians",
					Playable = false,
					AllowBots = false,
					Faction = "russia",
					Color = Color.Red,
					Allies = ["Russians"],
					Enemies = ["Americans"]
				}, new PlayerReference()))
			};

			var bin = EncodeMinimalMapBin(mapSize, tiles, height, resources);
			var mapYamlNodes = new List<MiniYamlNode>
			{
				new("MapFormat", "12"),
				new("RequiresMod", modData.Manifest.Id),
				new("Title", "Synthetic Controls Parity"),
				new("Author", "nuRA2 Tests"),
				new("Tileset", "TEMPERATE"),
				new("MapSize", FieldSaver.FormatValue(mapSize)),
				new("Bounds", FieldSaver.FormatValue(bounds)),
				new("Visibility", "MissionSelector"),
				new("Categories", "Allied Campaign"),
				new("Players", new MiniYaml("", players)),
				new("Actors", new MiniYaml("", [])),
				new("Rules", "rules.yaml")
			};

			var files = new Dictionary<string, byte[]>
			{
				["map.yaml"] = Encoding.UTF8.GetBytes(mapYamlNodes.WriteToString()),
				["map.bin"] = bin,
				["rules.yaml"] = Encoding.UTF8.GetBytes(rulesYaml),
				["campaign.ini"] = Encoding.Latin1.GetBytes(campaignIni)
			};

			using var rawPkg = new InMemoryReadOnlyPackage("synthetic.map", files);
			using var rawMap = new Map(modData, rawPkg);
			Assert.That(rawMap.InvalidCustomRules, Is.False, $"Synthetic map invalid rules: {rawMap.InvalidCustomRulesException}");

			using var headlessPkg = BuildHeadlessMapPackage(rawMap, stripSyntheticActorSprites: true);
			var map = new Map(modData, headlessPkg);
			Assert.That(map.InvalidCustomRules, Is.False, $"Headless synthetic map invalid rules: {map.InvalidCustomRulesException}");

			return StartHeadlessCampaignWorld(modData, map, "normal");
		}

		static (World World, OrderManager OrderManager, OrderManager PreviousOrderManager, WorldRenderer WorldRenderer) StartHeadlessCampaignWorld(
			ModData modData,
			Map map,
			string difficulty)
		{
			var conn = new HeadlessEchoConnection();
			var orderManager = new OrderManager(conn);

			var lobby = new Session();
			lobby.GlobalSettings.Map = map.Uid;
			lobby.GlobalSettings.RandomSeed = 424242;
			lobby.GlobalSettings.GameUid = "campaign-controls-test";
			lobby.GlobalSettings.LobbyOptions["difficulty"] = new Session.LobbyOptionState { Value = difficulty };

			var mapPlayers = new MapPlayers(map.PlayerDefinitions);
			var slotIdx = 0;
			foreach (var pr in mapPlayers.Players.Values)
			{
				if (!pr.Playable)
					continue;

				lobby.Slots[pr.Name] = new Session.Slot
				{
					PlayerReference = pr.Name,
					AllowBots = pr.AllowBots,
					LockFaction = pr.LockFaction,
					LockColor = pr.LockColor,
					LockTeam = pr.LockTeam,
					LockSpawn = pr.LockSpawn,
					Required = pr.Required
				};

				if (slotIdx == 0)
				{
					lobby.Clients.Add(new Session.Client
					{
						Index = 1,
						Name = "Commander",
						Slot = pr.Name,
						Faction = pr.Faction,
						Color = pr.Color,
						Team = pr.Team,
						SpawnPoint = pr.Spawn,
						State = Session.ClientState.Ready,
						IsAdmin = true
					});
				}

				slotIdx++;
			}

			orderManager.LobbyInfo = lobby;
			var prevOm = (OrderManager)GameOrderManagerField.GetValue(null);
			GameOrderManagerField.SetValue(null, orderManager);

			var world = new World(map, modData, orderManager, WorldType.Regular);
			orderManager.World = world;
			var wr = CreateHeadlessWorldRenderer(world);
			world.LoadComplete(null);
			orderManager.StartGame();

			return (world, orderManager, prevOm, wr);
		}

		static void TickWorld(World world, OrderManager orderManager, int ticks)
		{
			for (var i = 0; i < ticks; i++)
			{
				orderManager.TickImmediate();
				orderManager.TryTick();
				world.Tick();
			}
		}

		static WorldRenderer CreateHeadlessWorldRenderer(World world)
		{
			var wr = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
			typeof(WorldRenderer).GetField("World", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(wr, world);
			var vp = (Viewport)RuntimeHelpers.GetUninitializedObject(typeof(Viewport));
			typeof(Viewport).GetField("worldRenderer", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(vp, wr);
			typeof(Viewport).GetField("graphicSettings", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(vp, Game.Settings.Graphics);
			typeof(Viewport).GetField("zoom", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(vp, 1f);
			typeof(Viewport).GetField("<ViewportSize>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(vp, new Size(1280, 720));
			typeof(WorldRenderer).GetField("<Viewport>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(wr, vp);
			return wr;
		}

		static Renderer CreateHeadlessRenderer()
		{
			var r = (Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Renderer));
			typeof(Renderer).GetField("Fonts", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
				?.SetValue(r, new Dictionary<string, SpriteFont>());
			return r;
		}

		static InMemoryReadOnlyPackage BuildHeadlessMapPackage(Map sourceMap, bool stripSyntheticActorSprites)
		{
			var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in sourceMap.Package.Contents)
			{
				using var s = sourceMap.Package.GetStream(name);
				if (s == null)
					continue;
				using var ms = new MemoryStream();
				s.CopyTo(ms);
				files[name] = ms.ToArray();
			}

			var stripWorld = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
				"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
				"LoadWidgetAtGameStart", "ColorPickerManager", "DebugVisualizations", "CustomTerrainDebugOverlay",
				"WarheadDebugOverlay", "PathFinderOverlay", "HierarchicalPathFinderOverlay",
				"MenuPostProcessEffect", "FlashPostProcessEffect", "SmudgeLayer", "WeatherPaletteEffect"
			};
			var stripPlayer = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain"
			};

			var sb = new StringBuilder();
			var worldInfo = sourceMap.Rules.Actors[SystemActors.World];
			sb.AppendLine("World:");
			foreach (var ti in worldInfo.TraitInfos<TraitInfo>())
			{
				var n = ti.GetType().Name;
				if (n.EndsWith("Info", StringComparison.Ordinal))
					n = n[..^4];
				if (stripWorld.Contains(n))
				{
					var suffix = string.IsNullOrEmpty(ti.InstanceName) ? "" : "@" + ti.InstanceName;
					sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
				}
			}

			var playerInfo = sourceMap.Rules.Actors[SystemActors.Player];
			sb.AppendLine("Player:");
			foreach (var ti in playerInfo.TraitInfos<TraitInfo>())
			{
				var n = ti.GetType().Name;
				if (n.EndsWith("Info", StringComparison.Ordinal))
					n = n[..^4];
				if (stripPlayer.Contains(n))
				{
					var suffix = string.IsNullOrEmpty(ti.InstanceName) ? "" : "@" + ti.InstanceName;
					sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
				}
			}

			sb.AppendLine("^ExistsInWorld:");
			sb.AppendLine("\t-RenderDebugState:");
			foreach (var baseActor in new[] { "^Building", "^Infantry", "^Vehicle", "^Aircraft", "dlph", "sqd" })
			{
				sb.Append(baseActor).AppendLine(":");
				sb.AppendLine("\t-WithTextControlGroupDecoration:");
			}

			var voxelInheritSkipAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cdest", "dmisl", "amradr" };
			var voxelInheritOnlySelfRender = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"amcv.colorpicker", "pcv", "beag", "cmisl", "vlad", "yhvr"
			};

			foreach (var kv in sourceMap.Rules.Actors)
			{
				if (kv.Key.StartsWith('^') || kv.Key is "world" or "player")
					continue;
				if (voxelInheritSkipAll.Contains(kv.Key))
					continue;

				var voxelTraits = kv.Value.TraitInfos<TraitInfo>()
					.Where(t =>
					{
						var n = t.GetType().Name;
						if (n.EndsWith("Info", StringComparison.Ordinal))
							n = n[..^4];
						if (voxelInheritOnlySelfRender.Contains(kv.Key))
							return n is "RenderVoxels" or "WithTextDecoration";
						return n is "RenderVoxels" or "WithTextDecoration" || n.StartsWith("WithVoxel", StringComparison.Ordinal);
					})
					.ToList();

				if (voxelTraits.Count > 0)
				{
					sb.Append(kv.Key).AppendLine(":");
					foreach (var t in voxelTraits)
					{
						var n = t.GetType().Name;
						if (n.EndsWith("Info", StringComparison.Ordinal))
							n = n[..^4];
						var suffix = string.IsNullOrEmpty(t.InstanceName) ? "" : "@" + t.InstanceName;
						sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
					}
				}
			}

			if (stripSyntheticActorSprites)
			{
				foreach (var kv in sourceMap.Rules.Actors)
				{
					if (kv.Key is "e1" or "gapowr")
					{
						sb.Append(kv.Key).AppendLine(":");
						foreach (var t in kv.Value.TraitInfos<TraitInfo>())
						{
							var n = t.GetType().Name;
							if (n.EndsWith("Info", StringComparison.Ordinal))
								n = n[..^4];
							if (n is "RenderDebugState" or "WithTextControlGroupDecoration")
								continue;
							if (n.StartsWith("With", StringComparison.Ordinal)
								|| n.StartsWith("Render", StringComparison.Ordinal)
								|| n is "QuantizeFacingsFromSequence" or "DrawLineToTarget" or "SelectionDecorations" or "SupportPowerChargeBar")
							{
								var suffix = string.IsNullOrEmpty(t.InstanceName) ? "" : "@" + t.InstanceName;
								sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
							}
						}

						sb.AppendLine("\tBodyOrientation:");
						sb.AppendLine("\t\tQuantizedFacings: 0");
					}
				}
			}

			files["headless-strip.yaml"] = Encoding.UTF8.GetBytes(sb.ToString());

			if (files.TryGetValue("map.yaml", out var mapYamlBytes))
			{
				var nodes = MiniYaml.FromString(Encoding.UTF8.GetString(mapYamlBytes), "map.yaml").ToList();
				var rulesIdx = nodes.FindIndex(n => n.Key == "Rules");
				if (rulesIdx >= 0)
				{
					var cur = nodes[rulesIdx].Value.Value?.Trim();
					var next = string.IsNullOrEmpty(cur) ? "headless-strip.yaml" : cur + ", headless-strip.yaml";
					nodes[rulesIdx] = new MiniYamlNode("Rules", new MiniYaml(next, nodes[rulesIdx].Value.Nodes));
				}
				else
				{
					nodes.Add(new MiniYamlNode("Rules", "headless-strip.yaml"));
				}

				files["map.yaml"] = Encoding.UTF8.GetBytes(nodes.WriteToString());
			}

			return new InMemoryReadOnlyPackage(sourceMap.Package.Name, files);
		}

		static byte[] EncodeMinimalMapBin(
			Size mapSize,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			CellLayer<ResourceTile> resources)
		{
			using var ms = new MemoryStream();
			using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
			w.Write((byte)2);
			w.Write((ushort)mapSize.Width);
			w.Write((ushort)mapSize.Height);

			const int HeaderSize = 17;
			var tileBytes = mapSize.Width * mapSize.Height * 3;
			var heightOffset = (uint)(HeaderSize + tileBytes);
			var resOffset = (uint)(heightOffset + mapSize.Width * mapSize.Height);

			w.Write((uint)HeaderSize);
			w.Write(heightOffset);
			w.Write(resOffset);

			for (var x = 0; x < mapSize.Width; x++)
			{
				for (var y = 0; y < mapSize.Height; y++)
				{
					var t = tiles[new MPos(x, y)];
					w.Write(t.Type);
					w.Write(t.Index);
				}
			}

			for (var x = 0; x < mapSize.Width; x++)
				for (var y = 0; y < mapSize.Height; y++)
					w.Write(height[new MPos(x, y)]);

			for (var x = 0; x < mapSize.Width; x++)
			{
				for (var y = 0; y < mapSize.Height; y++)
				{
					var r = resources[new MPos(x, y)];
					w.Write(r.Type);
					w.Write(r.Index);
				}
			}

			return ms.ToArray();
		}

		static void SetupHeadlessEnvironment()
		{
			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound?.Dispose();
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(OpenRA.Mods.Cnc.Traits.Render.RenderVoxelsInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;
		}

		static void TryDeleteDirectory(string path)
		{
			try
			{
				if (Directory.Exists(path))
					Directory.Delete(path, true);
			}
			catch
			{
			}
		}

		sealed class InMemoryReadOnlyPackage : IReadOnlyPackage
		{
			readonly Dictionary<string, byte[]> files;

			public string Name { get; }
			public IEnumerable<string> Contents => files.Keys;

			public InMemoryReadOnlyPackage(string name, Dictionary<string, byte[]> files)
			{
				Name = name;
				this.files = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase);
			}

			public bool Contains(string filename) => files.ContainsKey(filename);
			public Stream GetStream(string filename) => files.TryGetValue(filename, out var bytes) ? new MemoryStream(bytes, false) : null;
			public IReadOnlyPackage OpenPackage(string filename, OpenRA.FileSystem.FileSystem context) => null;
			public void Dispose() { }
		}

		sealed class HeadlessEchoConnection : IConnection
		{
			const int LocalClientId = 1;
			readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = [];
			readonly Queue<(int Frame, OrderPacket Orders)> orders = [];
			readonly Queue<OrderPacket> immediateOrders = [];

			int IConnection.LocalClientId => LocalClientId;

			void IConnection.StartGame() => orders.Enqueue((0, new OrderPacket([])));
			void IConnection.Send(int frame, IEnumerable<Order> o) => orders.Enqueue((frame, new OrderPacket(o)));
			void IConnection.SendImmediate(IEnumerable<Order> o) => immediateOrders.Enqueue(new OrderPacket(o));
			void IConnection.SendSync(int frame, int syncHash, ulong defeatState) => sync.Enqueue((frame, syncHash, defeatState));

			void IConnection.Receive(OrderManager orderManager)
			{
				while (immediateOrders.TryDequeue(out var i))
					orderManager.ReceiveImmediateOrders(LocalClientId, i);
				while (orders.TryDequeue(out var o))
					orderManager.ReceiveOrders(LocalClientId, (o.Frame + 1, o.Orders));
				while (sync.TryDequeue(out var s))
					orderManager.ReceiveSync(s);
			}

			void IDisposable.Dispose() { }
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(
				Size size, WindowMode windowMode, float scaleModifier, int vertexBatchSize, int indexBatchSize,
				int videoDisplay, GLProfile profile, string displayController = null)
				=> throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new HeadlessSoundEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed class HeadlessSoundEngine : ISoundEngine
		{
			public SoundDevice[] AvailableDevices() => [new SoundDevice("Dummy", "Dummy")];
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new HeadlessSoundSource();
			public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => new HeadlessSound();
			public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
				=> new HeadlessSound();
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

		sealed class HeadlessSoundSource : ISoundSource
		{
			public void Dispose() { }
		}

		sealed class HeadlessSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0f;
			public bool Complete => true;
			public void SetPosition(WPos pos) { }
		}
	}
}

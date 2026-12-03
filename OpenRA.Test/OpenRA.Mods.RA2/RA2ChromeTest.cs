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
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2ChromeTest
	{
		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "RA2 chrome defines lobby-bits/bot and required UI chrome entries")]
		public void ChromeDefinesBotAndMenuCollections()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var chromePath = Path.Combine(root, "mods", "ra2", "chrome.yaml");
			var collections = MiniYaml.Merge([MiniYaml.FromFile(chromePath)])
				.ToDictionary(n => n.Key, n => n.Value.ToDictionary());

			Assert.That(collections, Does.ContainKey("lobby-bits"));
			var lobbyBits = collections["lobby-bits"];
			var lobbyRegions = lobbyBits["Regions"].ToDictionary();
			foreach (var regionName in new[]
			{
				"bot",
				"admin-registered",
				"admin-anonymous",
				"player-registered",
				"player-anonymous",
				"kick",
				"spawn-claimed",
				"spawn-unclaimed",
				"spawn-disabled",
				"protected",
				"protected-disabled",
				"authentication",
				"authentication-disabled"
			})
			{
				Assert.That(lobbyRegions, Does.ContainKey(regionName), $"lobby-bits is missing `{regionName}`.");
			}

			// Verify lobby-bits/bot sits inside spawnpoints.png and contains visible artwork.
			var botRect = FieldLoader.GetValue<Rectangle>("bot", lobbyRegions["bot"].Value);
			var spawnpointsPath = Path.Combine(root, "mods", "ra2", "uibits", lobbyBits["Image"].Value);
			Assert.That(File.Exists(spawnpointsPath), Is.True, $"Missing chrome image {spawnpointsPath}.");

			using var stream = File.OpenRead(spawnpointsPath);
			var png = new Png(stream);
			Assert.That(botRect.Left, Is.GreaterThanOrEqualTo(0));
			Assert.That(botRect.Top, Is.GreaterThanOrEqualTo(0));
			Assert.That(botRect.Right, Is.LessThanOrEqualTo(png.Width));
			Assert.That(botRect.Bottom, Is.LessThanOrEqualTo(png.Height));
			Assert.That(png.Type, Is.EqualTo(SpriteFrameType.Rgba32));

			var opaquePixels = 0;
			for (var y = botRect.Top; y < botRect.Bottom; y++)
			{
				for (var x = botRect.Left; x < botRect.Right; x++)
				{
					var alpha = png.Data[(y * png.Width + x) * 4 + 3];
					if (alpha > 0)
						opaquePixels++;
				}
			}

			Assert.That(opaquePixels, Is.GreaterThan(0), "lobby-bits/bot region in spawnpoints.png is completely transparent.");

			Assert.That(collections, Does.ContainKey("tooltip-separator"));
			Assert.That(collections, Does.ContainKey("loadscreen-stripe"));
			Assert.That(collections, Does.ContainKey("flags"));
			var flagRegions = collections["flags"]["Regions"].ToDictionary();
			Assert.That(flagRegions, Does.ContainKey("Random"));
			Assert.That(flagRegions, Does.ContainKey("random"));
		}

		static void CollectWidgetIds(IEnumerable<MiniYamlNode> nodes, HashSet<string> ids)
		{
			foreach (var node in nodes)
			{
				var atIndex = node.Key.IndexOf('@');
				if (atIndex >= 0)
					ids.Add(node.Key[(atIndex + 1)..]);

				var children = node.Value.Nodes.FirstOrDefault(n => n.Key == "Children");
				if (children != null)
					CollectWidgetIds(children.Value.Nodes, ids);
			}
		}

		[TestCase(TestName = "RA2 ChromeLayout registers full retail menu tree, settings, and in-game panels")]
		public void ModChromeLayoutRegistersAllSettingsAndMenuPanels()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var modNodes = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "mod.yaml")).ToList();
			var chromeLayoutNode = modNodes.Single(n => n.Key == "ChromeLayout");

			var definedTopLevelWidgets = new HashSet<string>();
			var allDefinedWidgets = new HashSet<string>();
			foreach (var entry in chromeLayoutNode.Value.Nodes)
			{
				var key = entry.Key;
				string fullPath;
				if (key.StartsWith("common|", StringComparison.Ordinal))
					fullPath = Path.Combine(root, "mods", "common", key["common|".Length..]);
				else if (key.StartsWith("ra2|", StringComparison.Ordinal))
					fullPath = Path.Combine(root, "mods", "ra2", key["ra2|".Length..]);
				else
					continue;

				Assert.That(File.Exists(fullPath), Is.True, $"ChromeLayout file `{key}` does not exist at {fullPath}.");
				var fileNodes = MiniYaml.FromFile(fullPath).ToList();
				foreach (var widgetNode in fileNodes)
				{
					var atIndex = widgetNode.Key.IndexOf('@');
					if (atIndex >= 0)
						definedTopLevelWidgets.Add(widgetNode.Key[(atIndex + 1)..]);
				}

				CollectWidgetIds(fileNodes, allDefinedWidgets);
			}

			// Verify every panel configured in RA2 settings.yaml is registered in RA2 ChromeLayout.
			var settingsNodes = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "settings.yaml"));
			var settingsPanelNode = settingsNodes.Single(n => n.Key == "Background@SETTINGS_PANEL");
			var logicNode = settingsPanelNode.Value.Nodes.Single(n => n.Key == "Logic");
			var panelsNode = logicNode.Value.Nodes.Single(n => n.Key == "Panels");

			foreach (var panelEntry in panelsNode.Value.Nodes)
			{
				Assert.That(
					definedTopLevelWidgets,
					Does.Contain(panelEntry.Key),
					$"Settings panel `{panelEntry.Key}` is missing from mods/ra2/mod.yaml ChromeLayout.");
			}

			foreach (var requiredWidget in new[]
			{
				"MAINMENU",
				"MAINMENU_INTRODUCTION_PROMPT",
				"CAMPAIGN_PANEL",
				"MOVIES_PANEL",
				"MULTIPLAYER_PANEL",
				"MULTIPLAYER_CREATESERVER_PANEL",
				"DIRECTCONNECT_PANEL",
				"CREDITS_PANEL",
				"MUSIC_PANEL",
				"MISSIONBROWSER_PANEL",
				"REPLAYBROWSER_PANEL",
				"ASSETBROWSER_PANEL",
				"MAPCHOOSER_PANEL",
				"INGAME_MENU",
				"GAME_INFO_PANEL",
				"SKIRMISH_STATS",
				"SETTINGS_PANEL",
				"LOAD_GAME_BROWSER_PANEL",
				"GAMESAVE_BROWSER_PANEL",
				"GAMESAVE_LOADING_SCREEN",
				"HPF_OVERLAY"
			})
			{
				Assert.That(
					definedTopLevelWidgets,
					Does.Contain(requiredWidget),
					$"Required menu widget `{requiredWidget}` is missing from mods/ra2/mod.yaml ChromeLayout.");
			}

			foreach (var requiredNestedWidget in new[]
			{
				"MAIN_MENU",
				"SINGLEPLAYER_MENU",
				"MOVIES_CREDITS_MENU",
				"EXTRAS_MENU",
				"MAP_EDITOR_MENU",
				"STATUS_BAR",
				"EXIT_KEYHANDLER"
			})
			{
				Assert.That(
					allDefinedWidgets,
					Does.Contain(requiredNestedWidget),
					$"Required RA2 menu node `{requiredNestedWidget}` is missing from RA2 ChromeLayout.");
			}
		}

		[TestCase(TestName = "RA2 menu tree and manifest exclude OpenRA project-specific services and forum UI")]
		public void RA2MenuTreeExcludesOpenRAProjectFeatures()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var modNodes = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "mod.yaml")).ToList();
			var chromeLayoutNode = modNodes.Single(n => n.Key == "ChromeLayout");

			var allDefinedWidgets = new HashSet<string>();
			foreach (var entry in chromeLayoutNode.Value.Nodes)
			{
				var key = entry.Key;
				string fullPath;
				if (key.StartsWith("common|", StringComparison.Ordinal))
					fullPath = Path.Combine(root, "mods", "common", key["common|".Length..]);
				else if (key.StartsWith("ra2|", StringComparison.Ordinal))
					fullPath = Path.Combine(root, "mods", "ra2", key["ra2|".Length..]);
				else
					continue;

				CollectWidgetIds(MiniYaml.FromFile(fullPath), allDefinedWidgets);
			}

			foreach (var forbiddenWidget in new[]
			{
				"NEWS_BG",
				"NEWS_PANEL",
				"UPDATE_NOTICE",
				"PLAYER_PROFILE_CONTAINER",
				"LOCAL_PROFILE_PANEL",
				"FORUM_SECTION_HEADER",
				"FORUM_BUTTON",
				"MAINMENU_SYSTEM_INFO_PROMPT",
				"FETCH_NEWS_CHECKBOX",
				"CHECK_VERSION_CHECKBOX",
				"SENDSYSINFO_CHECKBOX",
				"NOTICE_CONTAINER",
				"NOTICE_WATCHER",
				"REQUIRES_AUTHENTICATION"
			})
			{
				Assert.That(
					allDefinedWidgets,
					Does.Not.Contain(forbiddenWidget),
					$"OpenRA project-specific widget `{forbiddenWidget}` should not appear in RA2 ChromeLayout.");
			}

			var creditsPath = Path.Combine(root, "mods", "ra2", "CREDITS");
			Assert.That(File.Exists(creditsPath), Is.True, "mods/ra2/CREDITS should exist for View Credits.");

			var webServicesNode = modNodes.Single(n => n.Key == "WebServices");
			var webServices = FieldLoader.Load<WebServices>(webServicesNode.Value);
			Assert.That(string.IsNullOrEmpty(webServices.ServerList), Is.True);
			Assert.That(string.IsNullOrEmpty(webServices.ServerAdvertise), Is.True);
			Assert.That(string.IsNullOrEmpty(webServices.MapRepository), Is.True);
			Assert.That(string.IsNullOrEmpty(webServices.GameNews), Is.True);
			Assert.That(string.IsNullOrEmpty(webServices.VersionCheck), Is.True);

			var defaultWebServices = new WebServices();
			Assert.That(string.IsNullOrEmpty(defaultWebServices.ServerList), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultWebServices.ServerAdvertise), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultWebServices.MapRepository), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultWebServices.GameNews), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultWebServices.VersionCheck), Is.True);

			var playerDatabaseNode = modNodes.Single(n => n.Key == "PlayerDatabase");
			var playerDatabase = FieldLoader.Load<PlayerDatabase>(playerDatabaseNode.Value);
			Assert.That(string.IsNullOrEmpty(playerDatabase.Forum), Is.True);
			Assert.That(string.IsNullOrEmpty(playerDatabase.Profile), Is.True);
			Assert.That(string.IsNullOrEmpty(playerDatabase.Link), Is.True);

			var defaultPlayerDatabase = new PlayerDatabase();
			Assert.That(string.IsNullOrEmpty(defaultPlayerDatabase.Forum), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultPlayerDatabase.Profile), Is.True);
			Assert.That(string.IsNullOrEmpty(defaultPlayerDatabase.Link), Is.True);
		}

		static MiniYamlNode FindWidgetNodeById(IEnumerable<MiniYamlNode> nodes, string id)
		{
			foreach (var node in nodes)
			{
				var atIndex = node.Key.IndexOf('@');
				if (atIndex >= 0 && node.Key[(atIndex + 1)..] == id)
					return node;

				var children = node.Value.Nodes.FirstOrDefault(n => n.Key == "Children");
				if (children != null)
				{
					var found = FindWidgetNodeById(children.Value.Nodes, id);
					if (found != null)
						return found;
				}
			}

			return null;
		}

		[TestCase(TestName = "RA2 observer chrome matches ObserverShroudSelectorLogic and ObserverStatsLogic widget types")]
		public void ObserverChromeMatchesObserverLogicWidgetTypes()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var observerPath = Path.Combine(root, "mods", "ra2", "chrome", "ingame-observer.yaml");
			var observerNodes = MiniYaml.FromFile(observerPath).ToList();

			var shroudSelector = FindWidgetNodeById(observerNodes, "SHROUD_SELECTOR");
			Assert.That(shroudSelector, Is.Not.Null);
			var shroudLabel = FindWidgetNodeById(shroudSelector.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes, "LABEL");
			Assert.That(shroudLabel, Is.Not.Null);
			Assert.That(shroudLabel.Key, Is.EqualTo("LabelWithTooltip@LABEL"));
			Assert.That(shroudLabel.Value.ToDictionary(), Does.ContainKey("TooltipContainer"));
			Assert.That(shroudLabel.Value.ToDictionary(), Does.ContainKey("TooltipTemplate"));

			foreach (var templateId in new[]
			{
				"BASIC_PLAYER_TEMPLATE",
				"ECONOMY_PLAYER_TEMPLATE",
				"PRODUCTION_PLAYER_TEMPLATE",
				"SUPPORT_POWERS_PLAYER_TEMPLATE",
				"ARMY_PLAYER_TEMPLATE",
				"COMBAT_PLAYER_TEMPLATE"
			})
			{
				var template = FindWidgetNodeById(observerNodes, templateId);
				Assert.That(template, Is.Not.Null, $"Missing observer template `{templateId}`.");
				var playerLabel = FindWidgetNodeById(template.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes, "PLAYER");
				Assert.That(playerLabel, Is.Not.Null, $"Missing PLAYER label in `{templateId}`.");
				Assert.That(playerLabel.Key, Is.EqualTo("LabelWithTooltip@PLAYER"), $"`{templateId}` must use LabelWithTooltip@PLAYER.");
				Assert.That(playerLabel.Value.ToDictionary(), Does.ContainKey("TooltipContainer"));
				Assert.That(playerLabel.Value.ToDictionary(), Does.ContainKey("TooltipTemplate"));
			}

			var incomeGraph = FindWidgetNodeById(observerNodes, "INCOME_GRAPH");
			Assert.That(incomeGraph, Is.Not.Null);
			Assert.That(incomeGraph.Key, Is.EqualTo("ScrollableLineGraph@INCOME_GRAPH"));

			var armyValueGraph = FindWidgetNodeById(observerNodes, "ARMY_VALUE_GRAPH");
			Assert.That(armyValueGraph, Is.Not.Null);
			Assert.That(armyValueGraph.Key, Is.EqualTo("ScrollableLineGraph@ARMY_VALUE_GRAPH"));
		}

		[TestCase(TestName = "RA2 ingame-player chrome integrates timed abilities into Support build tab")]
		public void IngamePlayerChromeIntegratesSupportPowersIntoSupportBuildTab()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var playerChromePath = Path.Combine(root, "mods", "ra2", "chrome", "ingame-player.yaml");
			var playerNodes = MiniYaml.FromFile(playerChromePath).ToList();

			// Legacy floating top-left support power bin should not be detached from the build sidebar.
			Assert.That(FindWidgetNodeById(playerNodes, "SUPPORT_POWERS"), Is.Null);
			Assert.That(FindWidgetNodeById(playerNodes, "SUPPORT_PALETTE"), Is.Null);

			var timerNode = FindWidgetNodeById(playerNodes, "SUPPORT_POWER_TIMER");
			Assert.That(timerNode, Is.Not.Null);
			var timerFields = timerNode.Value.ToDictionary();
			Assert.That(timerFields["X"].Value, Is.EqualTo("10"));
			Assert.That(timerFields["Y"].Value, Is.EqualTo("10"));

			var supportTab = FindWidgetNodeById(playerNodes, "SUPPORT");
			Assert.That(supportTab, Is.Not.Null);
			Assert.That(supportTab.Value.ToDictionary()["ProductionGroup"].Value, Is.EqualTo("Support"));

			var paletteNode = FindWidgetNodeById(playerNodes, "PRODUCTION_PALETTE");
			Assert.That(paletteNode, Is.Not.Null);
			var paletteFields = paletteNode.Value.ToDictionary();
			Assert.That(paletteFields["SupportPowerQueue"].Value, Is.EqualTo("Support"));
			Assert.That(paletteFields["SupportPowerHotkeyPrefix"].Value, Is.EqualTo("SupportPower"));
			Assert.That(paletteFields["SupportPowerHotkeyCount"].Value, Is.EqualTo("6"));

			var lintErrors = new List<string>();
			var hotkeyNames = ProductionPaletteWidget.LinterHotkeyNames(paletteNode, lintErrors.Add).ToList();
			Assert.That(lintErrors, Is.Empty);
			Assert.That(hotkeyNames, Does.Contain("Production01"));
			Assert.That(hotkeyNames, Does.Contain("Production24"));
			Assert.That(hotkeyNames, Does.Contain("SupportPower01"));
			Assert.That(hotkeyNames, Does.Contain("SupportPower06"));
		}

		[TestCase(TestName = "RA2 and YR timed abilities define explicit sidebar palette order and valid icons")]
		public void TimedAbilitiesDefineExplicitPaletteOrderAndIcons()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			static Dictionary<string, Dictionary<string, MiniYaml>> LoadActorTraits(params string[] paths)
			{
				var result = new Dictionary<string, Dictionary<string, MiniYaml>>();
				foreach (var path in paths)
				{
					foreach (var actorNode in MiniYaml.FromFile(path))
					{
						if (!result.TryGetValue(actorNode.Key, out var traits))
						{
							traits = [];
							result.Add(actorNode.Key, traits);
						}

						foreach (var traitNode in actorNode.Value.Nodes)
							traits[traitNode.Key] = traitNode.Value;
					}
				}

				return result;
			}

			var ra2Rules = LoadActorTraits(
				Path.Combine(root, "mods", "ra2", "rules", "allied-structures.yaml"),
				Path.Combine(root, "mods", "ra2", "rules", "soviet-structures.yaml"),
				Path.Combine(root, "mods", "ra2", "rules", "tech-structures.yaml"),
				Path.Combine(root, "mods", "ra2", "rules", "proxy-actors.yaml"));

			var yrRules = LoadActorTraits(
				Path.Combine(root, "mods", "yr", "rules", "yr-allies.yaml"),
				Path.Combine(root, "mods", "yr", "rules", "yr-soviets.yaml"),
				Path.Combine(root, "mods", "yr", "rules", "yuri-structures.yaml"),
				Path.Combine(root, "mods", "yr", "rules", "yr-tech.yaml"));

			var iconSequences = LoadActorTraits(
				Path.Combine(root, "mods", "ra2", "sequences", "misc.yaml"),
				Path.Combine(root, "mods", "yr", "sequences", "yr-sequences.yaml"))["icon"];

			var expectedRa2Powers = new[]
			{
				("amradr", "ParatroopersPower@paratroopers", "airborne"),
				("caairp", "ParatroopersPower@Allies", "paradrop"),
				("caairp", "ParatroopersPower@Soviets", "paradrop"),
				("gacsph", "RA2ChronoshiftPower@chronoshift", "chrono"),
				("gaweat", "WeatherControlSupportPower@LightningStorm", "lightningstorm"),
				("nairon", "IronCurtainPower@IRONCURTAIN", "invuln"),
				("namisl", "NukePower", "abomb"),
				("crate.nuke", "NukePower", "abomb")
			};

			foreach (var (actor, trait, expectedIcon) in expectedRa2Powers)
			{
				var traitDict = ra2Rules[actor][trait].ToDictionary();
				Assert.That(traitDict["Icon"].Value, Is.EqualTo(expectedIcon), $"{actor}.{trait} icon mismatch.");
				Assert.That(iconSequences, Does.ContainKey(expectedIcon), $"Missing icon sequence `{expectedIcon}` for {actor}.{trait}.");
				Assert.That(traitDict, Does.ContainKey("SupportPowerPaletteOrder"), $"{actor}.{trait} should set SupportPowerPaletteOrder.");
				Assert.That(FieldLoader.GetValue<int>("SupportPowerPaletteOrder", traitDict["SupportPowerPaletteOrder"].Value), Is.GreaterThan(0));
			}

			var expectedYrPowers = new[]
			{
				("caairp", "ParatroopersPower@Yuri", "paradrop"),
				("gatech", "ForceShieldPower@ForceShield", "forcicon"),
				("naradr", "AirstrikePower@SpyPlane", "spypicon"),
				("natech", "ForceShieldPower@ForceShield", "forcicon"),
				("napsis", "SpawnActorPower@PsychicReveal", "psyricon"),
				("yatech", "ForceShieldPower@ForceShield", "forcicon"),
				("yagntc", "GeneticMutatorPower@GeneticMutator", "muteicon"),
				("yappet", "PsychicDominatorPower@PsychicDominator", "pdomicon")
			};

			foreach (var (actor, trait, expectedIcon) in expectedYrPowers)
			{
				var traitDict = yrRules[actor][trait].ToDictionary();
				Assert.That(traitDict["Icon"].Value, Is.EqualTo(expectedIcon), $"{actor}.{trait} icon mismatch.");
				Assert.That(iconSequences, Does.ContainKey(expectedIcon), $"Missing icon sequence `{expectedIcon}` for {actor}.{trait}.");
				Assert.That(traitDict, Does.ContainKey("SupportPowerPaletteOrder"), $"{actor}.{trait} should set SupportPowerPaletteOrder.");
				Assert.That(FieldLoader.GetValue<int>("SupportPowerPaletteOrder", traitDict["SupportPowerPaletteOrder"].Value), Is.GreaterThan(0));
			}
		}
	}
}

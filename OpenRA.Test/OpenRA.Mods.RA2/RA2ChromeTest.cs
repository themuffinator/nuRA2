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

		[TestCase(TestName = "RA2 ChromeLayout registers all Settings and in-game menu panels")]
		public void ModChromeLayoutRegistersAllSettingsAndMenuPanels()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null, "Could not locate repository root from test runner.");

			var modNodes = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "mod.yaml"));
			var chromeLayoutNode = modNodes.Single(n => n.Key == "ChromeLayout");

			var definedTopLevelWidgets = new HashSet<string>();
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
				foreach (var widgetNode in MiniYaml.FromFile(fullPath))
				{
					var atIndex = widgetNode.Key.IndexOf('@');
					if (atIndex >= 0)
						definedTopLevelWidgets.Add(widgetNode.Key[(atIndex + 1)..]);
				}
			}

			// Verify every panel configured in settings.yaml is registered in RA2 ChromeLayout.
			var settingsNodes = MiniYaml.FromFile(Path.Combine(root, "mods", "common", "chrome", "settings.yaml"));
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
		}
	}
}

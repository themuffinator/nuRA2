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
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class SupportPowerTimerWidgetTest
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

		[TestCase(TestName = "Circular superweapon timers are enabled by default and round-trip through settings")]
		public void SuperweaponTimerSettingDefaultsToCircularAndRoundTrips()
		{
			var defaults = new GameSettings();
			Assert.That(defaults.SuperweaponTimers, Is.EqualTo(SuperweaponTimerStyle.Circular));

			var tempPath = Path.Combine(Path.GetTempPath(), $"nura2-sw-timer-settings-{Guid.NewGuid():N}.yaml");
			try
			{
				var settings = new Settings(tempPath, Arguments.Empty);
				Assert.That(settings.Game.SuperweaponTimers, Is.EqualTo(SuperweaponTimerStyle.Circular));

				settings.Game.SuperweaponTimers = SuperweaponTimerStyle.Classic;
				settings.Save();

				var reloaded = new Settings(tempPath, Arguments.Empty);
				Assert.That(reloaded.Game.SuperweaponTimers, Is.EqualTo(SuperweaponTimerStyle.Classic));

				reloaded.Game.SuperweaponTimers = SuperweaponTimerStyle.Circular;
				reloaded.Save();

				var restored = new Settings(tempPath, Arguments.Empty);
				Assert.That(restored.Game.SuperweaponTimers, Is.EqualTo(SuperweaponTimerStyle.Circular));
			}
			finally
			{
				if (File.Exists(tempPath))
					File.Delete(tempPath);
			}
		}

		[TestCase(TestName = "CalculateProgress maps charge ticks cleanly to [0, 1] without divide-by-zero")]
		public void CalculateProgressClampsAndHandlesEdgeCases()
		{
			Assert.That(SupportPowerTimerWidget.CalculateProgress(1000, 1000, false), Is.EqualTo(0f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(750, 1000, false), Is.EqualTo(0.25f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(500, 1000, false), Is.EqualTo(0.5f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(0, 1000, false), Is.EqualTo(1f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(0, 0, true), Is.EqualTo(1f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(100, 0, false), Is.EqualTo(0f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(1500, 1000, false), Is.EqualTo(0f).Within(1e-5f));
			Assert.That(SupportPowerTimerWidget.CalculateProgress(-50, 1000, false), Is.EqualTo(1f).Within(1e-5f));
		}

		[TestCase(TestName = "CalculateTimerLabelColor transitions in bands from white to 90% under a minute to 100% when ready")]
		public void CalculateTimerLabelColorBands()
		{
			var playerColor = OpenRA.Primitives.Color.FromArgb(255, 59, 130, 246);

			// 4+ minutes left -> pure white
			Assert.That(SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 300, false, true), Is.EqualTo(OpenRA.Primitives.Color.White));
			Assert.That(SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 240, false, true), Is.EqualTo(OpenRA.Primitives.Color.White));

			// 2-4 minutes -> 30% player color
			var bandMid = SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 180, false, true);
			Assert.That(bandMid.R, Is.LessThan(255));
			Assert.That(bandMid.R, Is.GreaterThan(playerColor.R));

			// 1-2 minutes -> 60% player color (closer to playerColor than 2-4 min band)
			var bandSoon = SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 90, false, true);
			Assert.That(bandSoon.R, Is.LessThan(bandMid.R));
			Assert.That(bandSoon.R, Is.GreaterThan(playerColor.R));

			// Under 1 minute -> ~90% player color
			var bandUnderMinute = SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 45, false, true);
			Assert.That(bandUnderMinute.R, Is.EqualTo((byte)(255 + (playerColor.R - 255) * 0.90f)));
			Assert.That(bandUnderMinute.G, Is.EqualTo((byte)(255 + (playerColor.G - 255) * 0.90f)));
			Assert.That(bandUnderMinute.B, Is.EqualTo((byte)(255 + (playerColor.B - 255) * 0.90f)));

			// READY -> 100% player color
			Assert.That(SupportPowerTimerWidget.CalculateTimerLabelColor(playerColor, 0, true, true), Is.EqualTo(playerColor));
		}

		[TestCase(TestName = "ComputeCircularLayout left-aligns single and stacked timers cleanly across the top")]
		public void ComputeCircularLayoutLeftAlignsAndStacksWithoutOverlap()
		{
			Assert.That(SupportPowerTimerWidget.ComputeCircularLayout(0, 10, 10, 1026, 18f, 12, 8, 10), Is.Empty);

			// Single timer left-aligned at areaLeft + radius -> center X = 10 + 18 = 28
			var single = SupportPowerTimerWidget.ComputeCircularLayout(1, 10, 10, 1026, 18f, 12, 8, 10);
			Assert.That(single.Length, Is.EqualTo(1));
			Assert.That(single[0].Center.X, Is.EqualTo(28f).Within(0.5f));
			Assert.That(single[0].Center.Y, Is.EqualTo(29f).Within(0.5f));

			// 4 stacked timers: left-aligned starting at X = 28, non-overlapping, compact height
			var four = SupportPowerTimerWidget.ComputeCircularLayout(4, 10, 10, 1026, 18f, 12, 8, 10);
			Assert.That(four.Length, Is.EqualTo(4));
			Assert.That(four[0].Center.X, Is.EqualTo(28f).Within(0.5f));
			for (var i = 1; i < four.Length; i++)
			{
				Assert.That(four[i].Center.Y, Is.EqualTo(four[0].Center.Y));
				Assert.That(four[i].Center.X - four[i - 1].Center.X, Is.EqualTo(48f).Within(0.01f));
				Assert.That(four[i].HitBounds.IntersectsWith(four[i - 1].HitBounds), Is.False);
			}

			// Verify compact, unobtrusive total vertical footprint (< 65px)
			Assert.That(four[0].HitBounds.Bottom, Is.LessThan(65));
		}

		[TestCase(TestName = "ComputeCircularLayout wraps excess timers into left-aligned rows within playable width")]
		public void ComputeCircularLayoutWrapsWithinAvailableWidth()
		{
			// With width 160 -> fits 3 per row, so 5 timers become row 0 (3) + row 1 (2)
			var slots = SupportPowerTimerWidget.ComputeCircularLayout(5, 10, 10, 160, 18f, 12, 8, 10);
			Assert.That(slots.Length, Is.EqualTo(5));

			// First 3 on row 0, last 2 on row 1
			Assert.That(slots[0].Center.Y, Is.EqualTo(slots[2].Center.Y));
			Assert.That(slots[3].Center.Y, Is.GreaterThan(slots[0].Center.Y));
			Assert.That(slots[3].Center.Y, Is.EqualTo(slots[4].Center.Y));

			// Row 1 is also left-aligned with row 0 (X = 10 + 18 = 28)
			Assert.That(slots[3].Center.X, Is.EqualTo(slots[0].Center.X).Within(0.5f));

			// None of the slots spill outside [10, 170]
			foreach (var slot in slots)
			{
				Assert.That(slot.Center.X - 18f, Is.GreaterThanOrEqualTo(10f));
				Assert.That(slot.Center.X + 18f, Is.LessThanOrEqualTo(170f));
			}
		}

		[TestCase(TestName = "Display settings and player HUD chrome wire superweapon timer option and layout")]
		public void ChromeDefinesSuperweaponTimerOptionAndHudLayout()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null);

			var displaySettings = MiniYaml.FromFile(Path.Combine(root, "mods", "common", "chrome", "settings-display.yaml"));
			var displayIds = CollectWidgetIds(displaySettings);
			Assert.That(displayIds, Does.Contain("SUPERWEAPON_TIMERS_DROPDOWN"));

			var ingamePlayer = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "ingame-player.yaml"));
			var timerNode = FindWidgetNode(ingamePlayer, "SupportPowerTimer@SUPPORT_POWER_TIMER");
			Assert.That(timerNode, Is.Not.Null);
			var timerProps = timerNode.Value.ToDictionary();
			Assert.That(timerProps, Does.ContainKey("Width"));
			Assert.That(timerProps, Does.ContainKey("TooltipContainer"));
		}

		static System.Collections.Generic.HashSet<string> CollectWidgetIds(System.Collections.Generic.IEnumerable<MiniYamlNode> nodes)
		{
			var ids = new System.Collections.Generic.HashSet<string>();
			void Walk(System.Collections.Generic.IEnumerable<MiniYamlNode> current)
			{
				foreach (var node in current)
				{
					var at = node.Key.IndexOf('@');
					if (at >= 0)
						ids.Add(node.Key[(at + 1)..]);

					var children = node.Value.Nodes.FirstOrDefault(n => n.Key == "Children");
					if (children != null)
						Walk(children.Value.Nodes);
				}
			}

			Walk(nodes);
			return ids;
		}

		static MiniYamlNode FindWidgetNode(System.Collections.Generic.IEnumerable<MiniYamlNode> nodes, string key)
		{
			foreach (var node in nodes)
			{
				if (node.Key == key)
					return node;

				var children = node.Value.Nodes.FirstOrDefault(n => n.Key == "Children");
				if (children != null)
				{
					var found = FindWidgetNode(children.Value.Nodes, key);
					if (found != null)
						return found;
				}
			}

			return null;
		}
	}
}

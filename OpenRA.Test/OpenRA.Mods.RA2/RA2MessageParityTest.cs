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

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2MessageParityTest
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

		[TestCase(TestName = "RA2MessageListWidget types at 16 ms/char, caps at 6 lines, and expires at 8640 ms")]
		public void RetailTopLeftMessageTypewriterQueueAndExpiry()
		{
			var widget = new RA2MessageListWidget(null)
			{
				Bounds = new Widgets.WidgetBounds(4, 4, 800, 140)
			};

			widget.AddMessage("--Battle Control Online--", RA2MessageListWidget.RetailAlliedColor, nowMsOverride: 1000);
			Assert.That(widget.VisibleLines.Count, Is.EqualTo(1));
			var first = widget.VisibleLines[0];
			Assert.That(first.IsTyping, Is.True);
			Assert.That(first.CharsShown, Is.EqualTo(1));
			Assert.That(first.GetVisibleText(), Is.EqualTo("-"));
			Assert.That(first.ExpiresAtMs, Is.EqualTo(1000 + RA2MessageListWidget.DefaultDurationMs));

			// After 5 * 16 ms = 80 ms, 5 more characters are revealed (total 6)
			widget.AdvanceState(1080, allowAudio: false);
			Assert.That(first.CharsShown, Is.EqualTo(6));
			Assert.That(first.GetVisibleText(), Is.EqualTo("--Batt"));

			// After full typing duration (25 * 16 ms = 400 ms), full line is visible and typing completes
			widget.AdvanceState(1500, allowAudio: false);
			Assert.That(first.IsTyping, Is.False);
			Assert.That(first.GetVisibleText(), Is.EqualTo("--Battle Control Online--"));

			// Queue 6 more lines -> oldest line drops so max 6 lines remain visible
			for (var i = 1; i <= 6; i++)
				widget.AddMessage($"Message {i}", RA2MessageListWidget.RetailGoldColor, nowMsOverride: 2000 + i * 100);

			Assert.That(widget.VisibleLines.Count, Is.EqualTo(RA2MessageListWidget.MaxVisibleLines));
			Assert.That(widget.VisibleLines[0].FullText, Is.EqualTo("Message 1"));
			Assert.That(widget.VisibleLines[^1].FullText, Is.EqualTo("Message 6"));

			// Advance past Message 1 expiry (2100 + 8640 = 10740) -> Message 1 removed, remaining shift up
			widget.AdvanceState(10750, allowAudio: false);
			Assert.That(widget.VisibleLines.Count, Is.EqualTo(5));
			Assert.That(widget.VisibleLines[0].FullText, Is.EqualTo("Message 2"));
		}

		[TestCase(TestName = "RA2MessageListWidget positions below superweapon display in MP/skirmish and at top-left when clear")]
		public void MessageListOffsetsBelowSuperweaponDisplay()
		{
			Assert.That(RA2MessageListWidget.ComputeTopY(4, 0), Is.EqualTo(4));
			Assert.That(
				RA2MessageListWidget.ComputeTopY(4, 60),
				Is.EqualTo(60 + RA2MessageListWidget.SuperweaponDisplayGap));

			// Campaign side colors match retail ColorSchemes
			Assert.That(RA2MessageListWidget.ResolveCampaignMessageColor("Allies"), Is.EqualTo(RA2MessageListWidget.RetailAlliedColor));
			Assert.That(RA2MessageListWidget.ResolveCampaignMessageColor("Soviets"), Is.EqualTo(RA2MessageListWidget.RetailSovietColor));
			Assert.That(RA2MessageListWidget.ResolveCampaignMessageColor("Yuri"), Is.EqualTo(RA2MessageListWidget.RetailYuriColor));
			Assert.That(RA2MessageListWidget.ResolveCampaignMessageColor(""), Is.EqualTo(RA2MessageListWidget.RetailGoldColor));
		}

		[TestCase(TestName = "Graphical circular superweapon display is always disabled in campaigns and enabled by setting in MP/skirmish")]
		public void SuperweaponCircularDisplayDisabledInCampaigns()
		{
			Assert.That(SupportPowerTimerWidget.ShouldUseCircularStyle(SuperweaponTimerStyle.Circular, isCampaign: true), Is.False);
			Assert.That(SupportPowerTimerWidget.ShouldUseCircularStyle(SuperweaponTimerStyle.Classic, isCampaign: true), Is.False);
			Assert.That(SupportPowerTimerWidget.ShouldUseCircularStyle(SuperweaponTimerStyle.Circular, isCampaign: false), Is.True);
			Assert.That(SupportPowerTimerWidget.ShouldUseCircularStyle(SuperweaponTimerStyle.Classic, isCampaign: false), Is.False);
		}

		[TestCase(TestName = "Chrome scraps old banner/subtitle/chat-overlay outputs and wires retail top-left message list and audio")]
		public void ChromeAndAudioWireRetailMessageParity()
		{
			var root = FindRepoRoot();
			Assert.That(root, Is.Not.Null);

			var ingamePlayer = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "ingame-player.yaml"));
			var playerIds = CollectWidgetIds(ingamePlayer);
			Assert.That(playerIds, Does.Contain("RA2_MESSAGE_LIST"));
			Assert.That(playerIds, Does.Not.Contain("CAMPAIGN_BANNER"));
			Assert.That(playerIds, Does.Not.Contain("CAMPAIGN_BANNER_TEXT"));
			Assert.That(playerIds, Does.Not.Contain("CAMPAIGN_SUBTITLE_BOX"));
			Assert.That(playerIds, Does.Not.Contain("CAMPAIGN_SUBTITLE_TEXT"));

			var ingameObserver = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "ingame-observer.yaml"));
			Assert.That(CollectWidgetIds(ingameObserver), Does.Contain("RA2_MESSAGE_LIST"));

			var ingameChat = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "ingame-chat.yaml"));
			var chatDisplay = FindWidgetNode(ingameChat, "TextNotificationsDisplay@CHAT_DISPLAY");
			Assert.That(chatDisplay, Is.Not.Null);
			Assert.That(chatDisplay.Value.ToDictionary()["LogLength"].Value, Is.EqualTo("0"));

			var ingameTransients = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome", "ingame-transients.yaml"));
			var transientsDisplay = FindWidgetNode(ingameTransients, "TextNotificationsDisplay@TRANSIENTS_DISPLAY");
			Assert.That(transientsDisplay, Is.Not.Null);
			Assert.That(transientsDisplay.Value.ToDictionary()["LogLength"].Value, Is.EqualTo("0"));

			var notificationsYaml = File.ReadAllText(Path.Combine(root, "mods", "ra2", "audio", "notifications.yaml"));
			Assert.That(notificationsYaml, Does.Contain("MessageText: umessage"));
			Assert.That(notificationsYaml, Does.Contain("TextBleep: utext"));
		}

		static HashSet<string> CollectWidgetIds(IEnumerable<MiniYamlNode> nodes)
		{
			var ids = new HashSet<string>();
			void Walk(IEnumerable<MiniYamlNode> current)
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

		static MiniYamlNode FindWidgetNode(IEnumerable<MiniYamlNode> nodes, string key)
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

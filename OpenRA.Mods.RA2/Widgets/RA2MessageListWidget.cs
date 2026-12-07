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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	/// <summary>
	/// Authentic Red Alert 2 / Yuri's Revenge top-left message list (<c>MessageListClass</c> + <c>TextLabelClass</c>).
	/// Displays up to 6 stacked lines at the top-left of the playable viewport (or directly below the
	/// graphical superweapon timer display in MP/skirmish), with solid black per-line backdrops,
	/// 16 ms/char typewriter reveal transform, <c>umessage.wav</c> incoming chime, and single-channel
	/// interrupting <c>utext.wav</c> typing bleeps.
	/// </summary>
	public sealed class RA2MessageListWidget : Widget, INotificationHandler<TextNotification>
	{
		// Retail MessageListClass::Init (0x5D3A60) & TextLabelClass::Draw (0x72A4A0) constants
		public const int MaxVisibleLines = 6;
		public const int RetailLineHeight = 19;
		public const int CharRevealIntervalMs = 16; // Retail timeGetTime() >> 4 (~62.5 chars/sec)
		public const int DefaultDurationMs = 8640; // Retail MessageDelay (0.6) * 900 * 16 ms
		public const int ShortFeedbackDurationMs = 3840; // Retail UICmnds 240 * 16 ms
		public const int SuperweaponDisplayGap = 6;

		// Retail sound.ini Volume=60 on DirectSound logarithmic curve (0.6^1.6 ~= 0.442)
		const float RetailMessageAudioVolume = 0.45f;
		const string IncomingMessageWav = "umessage.wav";
		const string TypingBleepWav = "utext.wav";

		// Retail ColorScheme RGB values from rules.ini / rulesmd.ini [Colors]
		// Side 0 (Allies): DarkBlue (HSV 153,214,212 -> vivid Allied blue legible on pure black)
		// Side 1 (Soviets): DarkRed (HSV 0,230,255 -> #FF1818)
		// Side 2 (Yuri): DarkSky (HSV 131,200,230 -> #31D7E6)
		// Default/System: Gold (HSV 43,239,255 -> #FCFF10)
		public static readonly Color RetailAlliedColor = Color.FromArgb(46, 124, 236);
		public static readonly Color RetailSovietColor = Color.FromArgb(255, 24, 24);
		public static readonly Color RetailYuriColor = Color.FromArgb(49, 215, 230);
		public static readonly Color RetailGoldColor = Color.FromArgb(252, 255, 16);

		public readonly string Font = "Bold";
		public readonly string SupportPowerTimerId = "SUPPORT_POWER_TIMER";
		public readonly int LineHeight = RetailLineHeight;
		public readonly int MaxLines = MaxVisibleLines;

		readonly World world;
		readonly RA2CampaignRuntime campaignRuntime;
		readonly List<MessageLine> lines = [];
		readonly Lazy<SupportPowerTimerWidget> supportPowerTimer;

		SpriteFont font;
		ISound activeBleepSound;

		public override Rectangle EventBounds => Rectangle.Empty;

		public IReadOnlyList<MessageLine> VisibleLines => lines;

		public sealed class MessageLine
		{
			public string FullText { get; }
			public Color Color { get; }
			public long CreatedAtMs { get; }
			public long ExpiresAtMs { get; }
			public bool IsTyping { get; internal set; }
			public int CharsShown { get; internal set; }
			public long LastTypeAdvanceMs { get; internal set; }

			public MessageLine(string fullText, Color color, long createdAtMs, int durationMs, bool isTyping)
			{
				FullText = fullText;
				Color = color;
				CreatedAtMs = createdAtMs;
				ExpiresAtMs = createdAtMs + Math.Max(1000, durationMs);
				IsTyping = isTyping && fullText.Length > 0;
				CharsShown = IsTyping ? 0 : fullText.Length;
				LastTypeAdvanceMs = createdAtMs;
			}

			public string GetVisibleText()
			{
				if (!IsTyping || CharsShown >= FullText.Length)
					return FullText;

				return CharsShown <= 0 ? "" : FullText[..CharsShown];
			}
		}

		[ObjectCreator.UseCtor]
		public RA2MessageListWidget(World world)
		{
			this.world = world;
			campaignRuntime = world?.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			supportPowerTimer = Exts.Lazy(() =>
				string.IsNullOrEmpty(SupportPowerTimerId) ? null : Ui.Root?.GetOrNull<SupportPowerTimerWidget>(SupportPowerTimerId));
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);
			font = Game.Renderer?.Fonts[Font];

			if (world != null && !world.Disposing)
			{
				foreach (var notification in TextNotificationsManager.Notifications)
				{
					if (notification.Pool == TextNotificationPool.Transients
						|| notification.Pool == TextNotificationPool.Mission)
						HandleNotification(notification, suppressSound: true);
				}
			}
		}

		public static Color ResolveCampaignMessageColor(string side)
		{
			if (string.Equals(side, "Soviets", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(side, "Soviet", StringComparison.OrdinalIgnoreCase))
				return RetailSovietColor;

			if (string.Equals(side, "Yuri", StringComparison.OrdinalIgnoreCase))
				return RetailYuriColor;

			if (string.Equals(side, "Allies", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(side, "Allied", StringComparison.OrdinalIgnoreCase))
				return RetailAlliedColor;

			return RetailGoldColor;
		}

		public static int ComputeTopY(int defaultTopY, int supportPowerOccupiedBottomY)
		{
			return supportPowerOccupiedBottomY > 0
				? Math.Max(defaultTopY, supportPowerOccupiedBottomY + SuperweaponDisplayGap)
				: defaultTopY;
		}

		public void AddMessage(
			string text,
			Color color,
			int durationMs = DefaultDurationMs,
			bool isSilent = false,
			bool isTyping = true,
			long? nowMsOverride = null)
		{
			if (string.IsNullOrWhiteSpace(text))
				return;

			var nowMs = nowMsOverride ?? Game.RunTime;
			var maxWidth = Math.Max(160, Bounds.Width - 8);
			var wrappedLines = SplitAndWrap(text, maxWidth);
			if (wrappedLines.Count == 0)
				return;

			if (!isSilent)
				PlayIncomingMessageSound();

			var cap = Math.Max(1, MaxLines);
			for (var i = 0; i < wrappedLines.Count; i++)
			{
				var lineText = wrappedLines[i];
				if (string.IsNullOrWhiteSpace(lineText))
					continue;

				while (lines.Count >= cap)
					lines.RemoveAt(0);

				var line = new MessageLine(lineText, color, nowMs, durationMs, isTyping);
				if (line.IsTyping && !HasActiveTypingLine())
				{
					line.CharsShown = 1;
					line.LastTypeAdvanceMs = nowMs;
					PlayTypingBleepSound();
				}

				lines.Add(line);
			}
		}

		public void AdvanceState(long nowMs, bool allowAudio = true)
		{
			// Expire completed messages from top, shifting surviving messages upward (retail MessageListClass::Manage 0x5D4430)
			for (var i = lines.Count - 1; i >= 0; i--)
			{
				if (nowMs >= lines[i].ExpiresAtMs)
					lines.RemoveAt(i);
			}

			// Advance typewriter reveal sequentially across queued typing lines (retail TextLabelClass::Draw 0x72A4A0: 1 char / 16 ms)
			for (var i = 0; i < lines.Count; i++)
			{
				var line = lines[i];
				if (!line.IsTyping)
					continue;

				if (line.CharsShown <= 0)
				{
					line.CharsShown = 1;
					line.LastTypeAdvanceMs = nowMs;
					if (allowAudio)
						PlayTypingBleepSound();
					break;
				}

				var elapsed = nowMs - line.LastTypeAdvanceMs;
				var stepCount = (int)(elapsed / CharRevealIntervalMs);
				if (stepCount > 0)
				{
					var previous = line.CharsShown;
					line.CharsShown = Math.Min(line.FullText.Length, previous + stepCount);
					line.LastTypeAdvanceMs = nowMs;

					if (allowAudio && line.CharsShown > previous)
					{
						var revealedChar = line.FullText[line.CharsShown - 1];
						if (!char.IsWhiteSpace(revealedChar) || previous == 0)
							PlayTypingBleepSound();
					}

					if (line.CharsShown >= line.FullText.Length)
						line.IsTyping = false;
				}

				// Only type one line at a time so multi-line wrapped messages reveal cleanly top-to-bottom
				break;
			}
		}

		void INotificationHandler<TextNotification>.Handle(TextNotification notification)
		{
			HandleNotification(notification, suppressSound: false);
		}

		void HandleNotification(TextNotification notification, bool suppressSound)
		{
			if (world == null || world.Disposing)
				return;

			if (notification.ClientId != TextNotificationsManager.SystemClientId
				&& TextNotificationsManager.MutedPlayers.TryGetValue(notification.ClientId, out var isMuted)
				&& isMuted)
				return;

			if (Game.Settings.Game.HideReplayChat && world.IsReplay && notification.ClientId != TextNotificationsManager.SystemClientId)
				return;

			if (string.IsNullOrWhiteSpace(notification.Text))
				return;

			switch (notification.Pool)
			{
				case TextNotificationPool.Chat:
				{
					var text = string.IsNullOrEmpty(notification.Prefix)
						? notification.Text
						: $"{notification.Prefix}: {notification.Text}";
					var color = notification.PrefixColor ?? notification.TextColor ?? RetailGoldColor;
					AddMessage(text, color, DefaultDurationMs, isSilent: suppressSound, isTyping: true);
					break;
				}

				case TextNotificationPool.Mission:
				{
					var color = notification.PrefixColor ?? notification.TextColor ?? RetailGoldColor;
					AddMessage(notification.Text, color, DefaultDurationMs, isSilent: suppressSound, isTyping: true);
					break;
				}

				case TextNotificationPool.System:
				case TextNotificationPool.Join:
				case TextNotificationPool.Leave:
				{
					var color = notification.TextColor ?? RetailGoldColor;
					AddMessage(notification.Text, color, DefaultDurationMs, isSilent: suppressSound, isTyping: true);
					break;
				}

				case TextNotificationPool.Transients:
				case TextNotificationPool.Feedback:
				{
					var color = notification.TextColor
						?? (world.LocalPlayer != null ? world.LocalPlayer.Color : RetailGoldColor);
					var duration = notification.Pool == TextNotificationPool.Feedback
						? ShortFeedbackDurationMs
						: DefaultDurationMs;
					AddMessage(notification.Text, color, duration, isSilent: suppressSound, isTyping: true);
					break;
				}
			}
		}

		public override void Tick()
		{
			font ??= Game.Renderer?.Fonts[Font];

			if (campaignRuntime != null)
			{
				while (campaignRuntime.TryDequeueCampaignMessage(out var msg))
				{
					AddMessage(
						msg.Text,
						msg.Color,
						msg.DurationMs,
						isSilent: msg.IsSilent,
						isTyping: msg.IsTyping);
				}
			}

			AdvanceState(Game.RunTime, allowAudio: true);
		}

		public override void Draw()
		{
			if (!IsVisible() || lines.Count == 0)
				return;

			font ??= Game.Renderer?.Fonts[Font];
			if (font == null)
				return;

			// Advance typewriter timing at render cadence (~60+ FPS) so the 16 ms/char retail transform stays silky-smooth
			AdvanceState(Game.RunTime, allowAudio: true);
			if (lines.Count == 0)
				return;

			var colorRenderer = Game.Renderer.RgbaColorRenderer;
			var rb = RenderBounds;
			var occupiedBottom = supportPowerTimer.Value?.OccupiedTopLeftBottomY ?? 0;
			var startX = rb.X;
			var startY = ComputeTopY(rb.Y, occupiedBottom);
			var rowStride = Math.Max(LineHeight, font.Measure("Ag").Y + 3);

			for (var i = 0; i < lines.Count; i++)
			{
				var line = lines[i];
				var visibleText = line.GetVisibleText();
				if (visibleText.Length == 0)
					continue;

				var textSize = font.Measure(visibleText);
				var x = startX;
				var y = startY + i * rowStride;

				// Retail 0x6234EC: solid black background strip tightly hugging each line
				colorRenderer.FillRect(
					new Vector3(x - 2, y - 1, 0f),
					new Vector3(x + textSize.X + 4, y + textSize.Y + 2, 0f),
					Color.Black);

				font.DrawText(visibleText, new Vector2(x, y), line.Color);
			}
		}

		public override void Removed()
		{
			StopTypingBleep();
			base.Removed();
		}

		bool HasActiveTypingLine()
		{
			for (var i = 0; i < lines.Count; i++)
			{
				if (lines[i].IsTyping)
					return true;
			}

			return false;
		}

		List<string> SplitAndWrap(string text, int maxWidth)
		{
			var result = new List<string>();
			var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
			var paragraphs = normalized.Split('\n');
			for (var p = 0; p < paragraphs.Length; p++)
			{
				var para = paragraphs[p].Trim();
				if (para.Length == 0)
					continue;

				if (font != null)
				{
					var wrapped = WidgetUtils.WrapText(para, maxWidth, font);
					var split = wrapped.Split('\n');
					for (var s = 0; s < split.Length; s++)
					{
						var part = split[s].Trim();
						if (part.Length > 0)
							result.Add(part);
					}
				}
				else
				{
					// Headless / unit-test fallback: wrap at retail MaxCharacters (98 chars)
					const int MaxCharsFallback = 98;
					var remaining = para;
					while (remaining.Length > MaxCharsFallback)
					{
						var breakAt = remaining.LastIndexOf(' ', MaxCharsFallback);
						if (breakAt <= 0)
							breakAt = MaxCharsFallback;

						result.Add(remaining[..breakAt].Trim());
						remaining = remaining[breakAt..].TrimStart();
					}

					if (remaining.Length > 0)
						result.Add(remaining);
				}
			}

			return result;
		}

		static void PlayIncomingMessageSound()
		{
			if (Game.Sound == null || Game.Sound.DisableAllSounds)
				return;

			if (Game.ModData?.DefaultFileSystem.Exists(IncomingMessageWav) == true)
				Game.Sound.Play(SoundType.UI, IncomingMessageWav, RetailMessageAudioVolume);
		}

		void PlayTypingBleepSound()
		{
			if (Game.Sound == null || Game.Sound.DisableAllSounds)
				return;

			if (Game.ModData?.DefaultFileSystem.Exists(TypingBleepWav) != true)
				return;

			// Retail sound.ini [TextBleep]: Control=interrupt, Limit=1
			StopTypingBleep();
			activeBleepSound = Game.Sound.Play(SoundType.UI, TypingBleepWav, RetailMessageAudioVolume);
		}

		void StopTypingBleep()
		{
			if (activeBleepSound != null)
			{
				Game.Sound?.StopSound(activeBleepSound);
				activeBleepSound = null;
			}
		}
	}
}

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
using System.Globalization;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class RA2CampaignHudLogic : ChromeLogic
	{
		[FluentReference]
		const string DefaultTimerLabel = "label-ra2-campaign-timer-default";

		readonly World world;
		readonly RA2CampaignRuntime runtime;
		readonly Widget worldRoot;
		readonly Widget menuRoot;
		readonly TooltipContainerWidget tooltipContainer;
		readonly CampaignInputLockOverlayWidget inputLockOverlay;
		readonly HashSet<uint> reportedSelectedActors = [];
		string lastBannerRaw;
		string wrappedBanner = "";
		string lastSubtitleRaw;
		string wrappedSubtitle = "";
		bool lastInputLocked;
		int lastInputLockGeneration;
		bool hidCursorForInputLock;

		[ObjectCreator.UseCtor]
		public RA2CampaignHudLogic(Widget widget, World world)
		{
			this.world = world;
			runtime = world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			widget.IsVisible = () => runtime != null && runtime.IsLoaded;

			worldRoot = Ui.Root?.GetOrNull("WORLD_ROOT");
			menuRoot = Ui.Root?.GetOrNull("MENU_ROOT");
			tooltipContainer = Ui.Root?.GetOrNull<TooltipContainerWidget>("TOOLTIP_CONTAINER");

			if (worldRoot != null && runtime != null)
			{
				inputLockOverlay = new CampaignInputLockOverlayWidget(
					() => runtime.IsUserInputLocked && !IsMenuOpen(),
					TryOpenOptionsMenu);
				worldRoot.AddChild(inputLockOverlay);
				SyncOverlayBounds();
			}

			var defaultTimerLabel = FluentProvider.GetMessage(DefaultTimerLabel);

			var bannerBox = widget.GetOrNull<BackgroundWidget>("CAMPAIGN_BANNER");
			var bannerText = bannerBox?.GetOrNull<LabelWidget>("CAMPAIGN_BANNER_TEXT");
			var bannerFont = bannerText != null ? Game.Renderer.Fonts[bannerText.Font] : null;
			if (bannerBox != null && bannerText != null)
			{
				bannerBox.IsVisible = () => runtime != null && runtime.ActiveBannerTicks > 0 && !string.IsNullOrWhiteSpace(runtime.ActiveBannerText);
				bannerText.GetText = () => wrappedBanner;
				bannerText.GetColor = () => Color.FromArgb(255, 232, 120);
			}

			var timerBox = widget.GetOrNull<BackgroundWidget>("CAMPAIGN_TIMER_BOX");
			var timerLabel = timerBox?.GetOrNull<LabelWidget>("CAMPAIGN_TIMER_LABEL");
			var timerValue = timerBox?.GetOrNull<LabelWidget>("CAMPAIGN_TIMER_VALUE");
			if (timerBox != null && timerLabel != null && timerValue != null)
			{
				timerBox.IsVisible = () => runtime != null && (runtime.MissionTimerActive || runtime.MissionTimerTicks > 0);
				timerLabel.GetText = () => string.IsNullOrWhiteSpace(runtime?.MissionTimerLabel) ? defaultTimerLabel : runtime.MissionTimerLabel;
				timerValue.GetText = () => FormatMissionTimer(runtime?.MissionTimerTicks ?? 0);
				timerValue.GetColor = () => (runtime?.MissionTimerTicks ?? 0) < 1500
					? Color.FromArgb(255, 96, 96)
					: Color.FromArgb(255, 224, 96);
			}

			var subtitleBox = widget.GetOrNull<BackgroundWidget>("CAMPAIGN_SUBTITLE_BOX");
			var subtitleText = subtitleBox?.GetOrNull<LabelWidget>("CAMPAIGN_SUBTITLE_TEXT");
			var subtitleFont = subtitleText != null ? Game.Renderer.Fonts[subtitleText.Font] : null;
			if (subtitleBox != null && subtitleText != null)
			{
				subtitleBox.IsVisible = () => runtime != null && runtime.ActiveSubtitleTicks > 0 && !string.IsNullOrWhiteSpace(runtime.ActiveSubtitleText);
				subtitleText.GetText = () => wrappedSubtitle;
			}

			var flashBlock = widget.GetOrNull<ColorBlockWidget>("CAMPAIGN_SCREEN_FLASH");
			if (flashBlock != null)
			{
				flashBlock.IsVisible = () => runtime != null && runtime.ScreenFlashTicks > 0;
				flashBlock.GetColor = () =>
				{
					if (runtime == null || runtime.ScreenFlashTicks <= 0)
						return Color.Transparent;

					var baseColor = runtime.ScreenFlashColor;
					var alpha = Math.Clamp(runtime.ScreenFlashTicks * 6, 0, baseColor.A);
					return Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B);
				};
			}

			var ticker = widget.Get<LogicTickerWidget>("CAMPAIGN_HUD_TICKER");
			ticker.OnTick = () =>
			{
				if (runtime == null || !runtime.IsLoaded)
					return;

				UpdateInputLockPresentation();

				if (bannerBox != null && bannerText != null && bannerFont != null)
				{
					var rawBanner = runtime.ActiveBannerText ?? "";
					if (!string.Equals(rawBanner, lastBannerRaw, StringComparison.Ordinal))
					{
						lastBannerRaw = rawBanner;
						wrappedBanner = string.IsNullOrEmpty(rawBanner)
							? ""
							: WidgetUtils.WrapText(rawBanner, Math.Max(120, bannerText.Bounds.Width), bannerFont);
						var textSize = bannerFont.Measure(wrappedBanner);
						bannerBox.Bounds.Height = Math.Clamp(textSize.Y + 20, 38, 160);
						bannerText.Bounds.Height = bannerBox.Bounds.Height - 12;
					}
				}

				if (subtitleBox != null && subtitleText != null && subtitleFont != null)
				{
					var rawSub = runtime.ActiveSubtitleText ?? "";
					if (!string.Equals(rawSub, lastSubtitleRaw, StringComparison.Ordinal))
					{
						lastSubtitleRaw = rawSub;
						wrappedSubtitle = string.IsNullOrEmpty(rawSub)
							? ""
							: WidgetUtils.WrapText(rawSub, Math.Max(120, subtitleText.Bounds.Width), subtitleFont);
						var textSize = subtitleFont.Measure(wrappedSubtitle);
						subtitleBox.Bounds.Height = Math.Clamp(textSize.Y + 16, 34, 120);
						subtitleText.Bounds.Height = subtitleBox.Bounds.Height - 10;
					}

					var bannerVisible = bannerBox != null && bannerBox.IsVisible();
					subtitleBox.Bounds.Y = bannerVisible ? bannerBox.Bounds.Bottom + 8 : 16;
				}

				// Forward newly selected tagged actors via deterministic orders so E33 (SelectedByPlayer) triggers in lockstep
				if (world.LocalPlayer != null && !world.IsReplay && !runtime.IsUserInputLocked)
				{
					foreach (var actor in world.Selection.Actors)
					{
						if (actor == null || actor.IsDead || actor.Disposed)
							continue;

						if (runtime.IsActorTagged(actor) && reportedSelectedActors.Add(actor.ActorID))
							world.IssueOrder(new Order(RA2CampaignRuntime.SelectActorOrderName, world.WorldActor, Target.FromActor(actor), false));
					}
				}
			};
		}

		bool IsMenuOpen()
		{
			return menuRoot != null && menuRoot.Children.Count > 0;
		}

		void SyncOverlayBounds()
		{
			if (inputLockOverlay == null || worldRoot == null)
				return;

			var w = worldRoot.Bounds.Width > 0 ? worldRoot.Bounds.Width : (Game.Renderer?.Resolution.Width ?? 0);
			var h = worldRoot.Bounds.Height > 0 ? worldRoot.Bounds.Height : (Game.Renderer?.Resolution.Height ?? 0);
			if (inputLockOverlay.Bounds.Width != w || inputLockOverlay.Bounds.Height != h)
			{
				inputLockOverlay.Bounds.X = 0;
				inputLockOverlay.Bounds.Y = 0;
				inputLockOverlay.Bounds.Width = w;
				inputLockOverlay.Bounds.Height = h;
			}
		}

		void TryOpenOptionsMenu()
		{
			var optionsButton = worldRoot?.GetOrNull<MenuButtonWidget>("OPTIONS_BUTTON");
			if (optionsButton != null && !optionsButton.IsDisabled())
				optionsButton.OnClick();
		}

		void UpdateInputLockPresentation()
		{
			SyncOverlayBounds();

			var isLocked = runtime != null && runtime.IsUserInputLocked;
			var generation = runtime?.InputLockGeneration ?? 0;
			var menuOpen = IsMenuOpen();

			// Transition into locked state (matches retail 0x684240: cancel active modes, drags, focus, tooltips, and hide cursor)
			if (isLocked && (!lastInputLocked || generation != lastInputLockGeneration))
			{
				world.CancelInputMode();
				world.Selection.SetRollover([]);

				if (Ui.MouseFocusWidget != null && IsDescendantOf(Ui.MouseFocusWidget, worldRoot))
					Ui.MouseFocusWidget.YieldMouseFocus(default);

				if (Ui.KeyboardFocusWidget != null && IsDescendantOf(Ui.KeyboardFocusWidget, worldRoot))
					Ui.KeyboardFocusWidget.YieldKeyboardFocus();

				if (Ui.MouseOverWidget != null && IsDescendantOf(Ui.MouseOverWidget, worldRoot))
				{
					Ui.MouseOverWidget.MouseExited();
					Ui.MouseOverWidget = null;
				}

				tooltipContainer?.RemoveTooltip();
			}

			// Transition out of locked state (matches retail 0x684290: restore cursor and refresh hover state)
			if (lastInputLocked && !isLocked)
			{
				if (hidCursorForInputLock)
				{
					hidCursorForInputLock = false;
					Game.HideCursor = false;
				}

				if (!menuOpen && !world.Disposing)
					Ui.ResetTooltips();
			}

			// Keep cursor hidden while locked in gameplay, but visible while Pause/Options menu is open
			if (isLocked)
			{
				if (menuOpen)
				{
					if (hidCursorForInputLock)
					{
						hidCursorForInputLock = false;
						Game.HideCursor = false;
					}
				}
				else if (!Game.HideCursor)
				{
					Game.HideCursor = true;
					hidCursorForInputLock = true;
				}
			}

			lastInputLocked = isLocked;
			lastInputLockGeneration = generation;
		}

		static bool IsDescendantOf(Widget widget, Widget ancestor)
		{
			if (widget == null || ancestor == null)
				return false;

			for (var cur = widget; cur != null; cur = cur.Parent)
			{
				if (cur == ancestor)
					return true;
			}

			return false;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				if (inputLockOverlay != null && worldRoot != null)
					worldRoot.RemoveChild(inputLockOverlay);

				if (hidCursorForInputLock)
				{
					hidCursorForInputLock = false;
					Game.HideCursor = false;
				}
			}

			base.Dispose(disposing);
		}

		sealed class CampaignInputLockOverlayWidget : Widget
		{
			static readonly string[] AllowedGlobalHotkeys =
			[
				"TakeScreenshot",
				"ToggleMute",
				"StopMusic",
				"PauseMusic",
				"PrevMusic",
				"NextMusic"
			];

			readonly Action onEscapePressed;
			readonly HotkeyReference[] allowedHotkeys;

			public CampaignInputLockOverlayWidget(Func<bool> isActive, Action onEscapePressed)
			{
				IsVisible = isActive;
				this.onEscapePressed = onEscapePressed;
				allowedHotkeys = Game.ModData != null
					? Array.ConvertAll(AllowedGlobalHotkeys, k => Game.ModData.Hotkeys[k])
					: [];
			}

			public override string GetCursor(int2 pos)
			{
				return null;
			}

			public override bool HandleMouseInput(MouseInput mi)
			{
				return true;
			}

			public override bool HandleKeyPress(KeyInput e)
			{
				if (e.Event == KeyInputEvent.Down && e.Key == Keycode.ESCAPE && e.Modifiers == Modifiers.None)
				{
					onEscapePressed?.Invoke();
					return true;
				}

				for (var i = 0; i < allowedHotkeys.Length; i++)
				{
					if (allowedHotkeys[i].IsActivatedBy(e))
						return false;
				}

				return true;
			}

			public override bool HandleTextInput(string text)
			{
				return true;
			}
		}

		static string FormatMissionTimer(int ticks)
		{
			var totalSeconds = Math.Max(0, (ticks + 24) / 25);
			var hours = totalSeconds / 3600;
			var minutes = totalSeconds % 3600 / 60;
			var seconds = totalSeconds % 60;

			return hours > 0
				? string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, seconds)
				: string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, seconds);
		}
	}
}

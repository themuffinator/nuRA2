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

		readonly HashSet<uint> reportedSelectedActors = [];
		string lastBannerRaw;
		string wrappedBanner = "";
		string lastSubtitleRaw;
		string wrappedSubtitle = "";

		[ObjectCreator.UseCtor]
		public RA2CampaignHudLogic(Widget widget, World world)
		{
			var runtime = world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			widget.IsVisible = () => runtime != null && runtime.IsLoaded;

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

			var keyHandler = widget.GetOrNull<LogicKeyListenerWidget>("CAMPAIGN_KEYHANDLER");
			keyHandler?.AddHandler(e =>
			{
				if (runtime != null && runtime.InputLocked && e.Event == KeyInputEvent.Down && e.Key == Keycode.ESCAPE)
				{
					runtime.ForceUnlockInput();
					return true;
				}

				return false;
			});

			var ticker = widget.Get<LogicTickerWidget>("CAMPAIGN_HUD_TICKER");
			ticker.OnTick = () =>
			{
				if (runtime == null || !runtime.IsLoaded)
					return;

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
				if (world.LocalPlayer != null && !world.IsReplay)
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

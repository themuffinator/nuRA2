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
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	[IncludeStaticFluentReferences(typeof(RA2ExpansionToggleHelper))]
	public class RA2CampaignLogic : ChromeLogic
	{
		enum CampaignKind { Allied, Soviet, BootCamp }

		[FluentReference]
		const string AlliedName = "button-ra2-campaign-allied";

		[FluentReference]
		const string AlliedSubtitle = "label-ra2-campaign-allied-subtitle";

		[FluentReference]
		const string AlliedBriefing = "label-ra2-campaign-allied-briefing";

		[FluentReference]
		const string YrAlliedSubtitle = "label-yr-campaign-allied-subtitle";

		[FluentReference]
		const string YrAlliedBriefing = "label-yr-campaign-allied-briefing";

		[FluentReference]
		const string SovietName = "button-ra2-campaign-soviet";

		[FluentReference]
		const string SovietSubtitle = "label-ra2-campaign-soviet-subtitle";

		[FluentReference]
		const string SovietBriefing = "label-ra2-campaign-soviet-briefing";

		[FluentReference]
		const string YrSovietSubtitle = "label-yr-campaign-soviet-subtitle";

		[FluentReference]
		const string YrSovietBriefing = "label-yr-campaign-soviet-briefing";

		[FluentReference]
		const string BootCampName = "button-ra2-campaign-bootcamp";

		[FluentReference]
		const string BootCampSubtitle = "label-ra2-campaign-bootcamp-subtitle";

		[FluentReference]
		const string BootCampBriefing = "label-ra2-campaign-bootcamp-briefing";

		[FluentReference("count", "next", "difficulty")]
		const string CampaignReadyStatus = "label-ra2-campaign-status-ready";

		[FluentReference("count", "completed", "next", "difficulty")]
		const string CampaignProgressStatus = "label-ra2-campaign-status-progress";

		[FluentReference("difficulty")]
		const string CampaignInDevelopmentStatus = "label-ra2-campaign-status-in-development";

		[FluentReference]
		const string StartCampaignLabel = "button-ra2-campaign-start";

		[FluentReference]
		const string ContinueCampaignLabel = "button-ra2-campaign-continue";

		[FluentReference]
		const string StartDisabledTooltip = "tooltip-ra2-campaign-start-disabled";

		[FluentReference]
		const string MissionBrowserDisabledTooltip = "tooltip-ra2-campaign-mission-browser-disabled";

		[FluentReference]
		const string DifficultyEasy = "button-ra2-difficulty-easy";

		[FluentReference]
		const string DifficultyNormal = "button-ra2-difficulty-normal";

		[FluentReference]
		const string DifficultyHard = "button-ra2-difficulty-hard";

		static CampaignKind selectedCampaign = CampaignKind.Allied;
		static RA2CampaignDifficulty? selectedDifficulty;

		readonly ModData modData;
		readonly Action onStart;
		readonly bool isYurisRevenge;
		readonly RA2CampaignProgress progress;
		readonly ImageWidget flagWidget;
		readonly LabelWidget nameLabel;
		readonly LabelWidget subtitleLabel;
		readonly LabelWidget briefingLabel;
		readonly ScrollPanelWidget briefingScroll;
		readonly LabelWidget statusLabel;
		readonly SpriteFont briefingFont;
		readonly SpriteFont statusFont;
		readonly Dictionary<CampaignKind, List<MapPreview>> campaignMissions;
		readonly bool hasAnyMissions;
		readonly ButtonWidget startButton;
		readonly string startDisabledTooltip;
		readonly BackgroundWidget fullscreenVideoPlayer;

		float? cachedSoundVolumeModifier;
		bool playingIntroVideo;
		bool disposed;

		[ObjectCreator.UseCtor]
		public RA2CampaignLogic(Widget widget, ModData modData, World world, Action onExit, Action onStart, Action<string> openMissionBrowser)
		{
			this.modData = modData;
			this.onStart = onStart;
			isYurisRevenge = RA2ExpansionManager.IsYurisRevenge(modData);
			if (isYurisRevenge && selectedCampaign == CampaignKind.BootCamp)
				selectedCampaign = CampaignKind.Allied;

			progress = RA2CampaignProgress.Load();
			selectedDifficulty ??= progress.LastDifficulty;

			Game.BeforeGameStart += OnGameStart;

			fullscreenVideoPlayer = Ui.LoadWidget<BackgroundWidget>("FULLSCREEN_PLAYER", Ui.Root, new WidgetArgs { { "world", world } });

			RA2ExpansionToggleHelper.BindToggle(
				widget.GetOrNull("EXPANSION_TOGGLE"),
				modData,
				onBeforeSwitch: () =>
				{
					StopIntroVideo();
					Ui.CloseWindow();
					RA2MainMenuLogic.RequestResumeCampaignOnNextLoad();
				});

			var missionMaps = modData.MapCache
				.Where(p => p.Status == MapStatus.Available && p.Visibility.HasFlag(MapVisibility.MissionSelector))
				.ToList();

			hasAnyMissions = modData.Manifest.Missions.Length > 0 || missionMaps.Count > 0;

			campaignMissions = new Dictionary<CampaignKind, List<MapPreview>>
			{
				{ CampaignKind.Allied, OrderCampaignMaps(missionMaps, RA2CampaignTrack.Allied, ["allied", "allies", "all"]) },
				{ CampaignKind.Soviet, OrderCampaignMaps(missionMaps, RA2CampaignTrack.Soviet, ["soviet", "sov"]) },
				{ CampaignKind.BootCamp, OrderCampaignMaps(missionMaps, RA2CampaignTrack.BootCamp, ["bootcamp", "boot-camp", "tutorial", "trn"]) },
			};

			flagWidget = widget.Get<ImageWidget>("CAMPAIGN_FLAG");
			nameLabel = widget.Get<LabelWidget>("SELECTED_CAMPAIGN_NAME");
			subtitleLabel = widget.Get<LabelWidget>("SELECTED_CAMPAIGN_SUBTITLE");
			briefingScroll = widget.Get<ScrollPanelWidget>("BRIEFING_SCROLLPANEL");
			briefingLabel = briefingScroll.Get<LabelWidget>("CAMPAIGN_BRIEFING");
			briefingFont = Game.Renderer.Fonts[briefingLabel.Font];
			statusLabel = widget.Get<LabelWidget>("CAMPAIGN_STATUS");
			statusFont = Game.Renderer.Fonts[statusLabel.Font];

			var selectedColor = Color.FromArgb(255, 224, 96);

			var alliedButton = widget.Get<ButtonWidget>("ALLIED_CAMPAIGN_BUTTON");
			alliedButton.IsHighlighted = () => selectedCampaign == CampaignKind.Allied;
			alliedButton.Get<LabelWidget>("LABEL").GetColor = () => selectedCampaign == CampaignKind.Allied ? selectedColor : Color.White;
			alliedButton.OnClick = () => SelectCampaign(CampaignKind.Allied);

			var sovietButton = widget.Get<ButtonWidget>("SOVIET_CAMPAIGN_BUTTON");
			sovietButton.IsHighlighted = () => selectedCampaign == CampaignKind.Soviet;
			sovietButton.Get<LabelWidget>("LABEL").GetColor = () => selectedCampaign == CampaignKind.Soviet ? selectedColor : Color.White;
			sovietButton.OnClick = () => SelectCampaign(CampaignKind.Soviet);

			var bootCampButton = widget.Get<ButtonWidget>("BOOTCAMP_BUTTON");
			bootCampButton.IsVisible = () => !isYurisRevenge;
			bootCampButton.IsHighlighted = () => selectedCampaign == CampaignKind.BootCamp;
			bootCampButton.Get<LabelWidget>("LABEL").GetColor = () => selectedCampaign == CampaignKind.BootCamp ? selectedColor : Color.White;
			bootCampButton.OnClick = () => SelectCampaign(CampaignKind.BootCamp);

			var easyButton = widget.Get<ButtonWidget>("DIFFICULTY_EASY");
			easyButton.IsHighlighted = () => selectedDifficulty == RA2CampaignDifficulty.Easy;
			easyButton.GetColor = () => selectedDifficulty == RA2CampaignDifficulty.Easy ? selectedColor : Color.White;
			easyButton.OnClick = () => SelectDifficulty(RA2CampaignDifficulty.Easy);

			var normalButton = widget.Get<ButtonWidget>("DIFFICULTY_NORMAL");
			normalButton.IsHighlighted = () => selectedDifficulty == RA2CampaignDifficulty.Normal;
			normalButton.GetColor = () => selectedDifficulty == RA2CampaignDifficulty.Normal ? selectedColor : Color.White;
			normalButton.OnClick = () => SelectDifficulty(RA2CampaignDifficulty.Normal);

			var hardButton = widget.Get<ButtonWidget>("DIFFICULTY_HARD");
			hardButton.IsHighlighted = () => selectedDifficulty == RA2CampaignDifficulty.Hard;
			hardButton.GetColor = () => selectedDifficulty == RA2CampaignDifficulty.Hard ? selectedColor : Color.White;
			hardButton.OnClick = () => SelectDifficulty(RA2CampaignDifficulty.Hard);

			var missionBrowserDisabledTooltip = FluentProvider.GetMessage(MissionBrowserDisabledTooltip);
			var missionBrowserButton = widget.Get<ButtonWidget>("MISSION_BROWSER_BUTTON");
			missionBrowserButton.Disabled = !hasAnyMissions;
			missionBrowserButton.GetTooltipText = hasAnyMissions ? null : () => missionBrowserDisabledTooltip;
			missionBrowserButton.OnClick = () =>
			{
				StopIntroVideo();
				var nextMission = GetNextMissionToPlay();
				Ui.CloseWindow();
				openMissionBrowser(nextMission?.Uid);
			};

			startDisabledTooltip = FluentProvider.GetMessage(StartDisabledTooltip);
			startButton = widget.Get<ButtonWidget>("START_CAMPAIGN_BUTTON");
			startButton.IsDisabled = () => !HasSelectedCampaignMissions() || playingIntroVideo;
			startButton.OnClick = StartSelectedCampaign;

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				StopIntroVideo();
				Ui.CloseWindow();
				onExit();
			};

			RefreshDetails();
		}

		void OnGameStart()
		{
			StopIntroVideo();
			Ui.CloseWindow();
			DiscordService.UpdateStatus(DiscordState.PlayingCampaign);
			onStart?.Invoke();
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				StopIntroVideo();
				Game.BeforeGameStart -= OnGameStart;
				if (fullscreenVideoPlayer != null)
					Ui.Root.RemoveChild(fullscreenVideoPlayer);
			}

			base.Dispose(disposing);
		}

		List<MapPreview> OrderCampaignMaps(List<MapPreview> allMissionMaps, RA2CampaignTrack track, string[] fallbackTokens)
		{
			var ordered = new List<MapPreview>();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			var byFilename = new Dictionary<string, MapPreview>(StringComparer.OrdinalIgnoreCase);
			foreach (var p in allMissionMaps)
			{
				var fn = Path.GetFileName(p.Path);
				if (!string.IsNullOrEmpty(fn))
					byFilename.TryAdd(fn, p);
			}

			foreach (var entry in RA2CampaignCatalog.GetTrackMissions(isYurisRevenge, track))
			{
				if (byFilename.TryGetValue(entry.MapFilename, out var preview) && seen.Add(preview.Uid))
					ordered.Add(preview);
			}

			// Append any custom/loose missions belonging to this track
			foreach (var p in allMissionMaps.OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase))
			{
				if (seen.Contains(p.Uid))
					continue;

				if (ContainsWholeToken(p.Title, fallbackTokens) || p.Categories.Any(c => ContainsWholeToken(c, fallbackTokens)))
				{
					seen.Add(p.Uid);
					ordered.Add(p);
				}
			}

			return ordered;
		}

		static bool ContainsWholeToken(string text, string[] tokens)
		{
			if (string.IsNullOrEmpty(text))
				return false;

			var i = 0;
			while (i < text.Length)
			{
				while (i < text.Length && !char.IsLetterOrDigit(text[i]))
					i++;

				var start = i;
				while (i < text.Length && char.IsLetterOrDigit(text[i]))
					i++;

				if (i > start)
				{
					var word = text.AsSpan(start, i - start);
					for (var t = 0; t < tokens.Length; t++)
					{
						if (word.Equals(tokens[t], StringComparison.OrdinalIgnoreCase))
							return true;
					}
				}
			}

			return false;
		}

		bool HasSelectedCampaignMissions()
		{
			return campaignMissions[selectedCampaign].Count > 0;
		}

		int GetCompletedCount(CampaignKind kind)
		{
			var count = 0;
			foreach (var m in campaignMissions[kind])
			{
				if (progress.IsCompleted(Path.GetFileName(m.Path)))
					count++;
			}

			return count;
		}

		MapPreview GetNextMissionToPlay()
		{
			var missions = campaignMissions[selectedCampaign];
			if (missions.Count == 0)
				return null;

			foreach (var m in missions)
			{
				if (!progress.IsCompleted(Path.GetFileName(m.Path)))
					return m;
			}

			return missions[0];
		}

		void StartSelectedCampaign()
		{
			var target = GetNextMissionToPlay();
			if (target == null)
				return;

			var updatedUid = modData.MapCache.GetUpdatedMap(target.Uid);
			if (updatedUid == null)
				return;

			target = modData.MapCache[updatedUid];
			var difficulty = selectedDifficulty ?? RA2CampaignDifficulty.Normal;
			var diffKey = RA2CampaignCatalog.FormatDifficultyKey(difficulty);

			progress.RecordLaunched(Path.GetFileName(target.Path), difficulty);
			progress.Save();

			var orders = new List<Order>
			{
				Order.Command($"option difficulty {diffKey}"),
				Order.Command($"state {Session.ClientState.Ready}")
			};

			var missionData = target.WorldActorInfo?.TraitInfoOrDefault<MissionDataInfo>();
			if (missionData != null && !string.IsNullOrEmpty(missionData.StartVideo)
				&& modData.DefaultFileSystem.Exists(missionData.StartVideo))
			{
				PlayIntroThenLaunch(missionData.StartVideo, () => Game.CreateAndStartLocalServer(target.Uid, orders));
			}
			else
			{
				Game.Sound.StopMusic();
				Game.CreateAndStartLocalServer(target.Uid, orders);
			}
		}

		void PlayIntroThenLaunch(string videoPath, Action onComplete)
		{
			var fsPlayer = fullscreenVideoPlayer.Get<VideoPlayerWidget>("PLAYER");
			StopIntroVideo();

			// Cut menu music and mute background sounds before loading the FMV (matching retail Theme.Stop(false))
			cachedSoundVolumeModifier ??= Game.Sound.SoundVolumeModifier;
			Game.Sound.SoundVolumeModifier = 0f;
			Game.Sound.StopMusic();

			playingIntroVideo = true;
			fullscreenVideoPlayer.Visible = true;
			fsPlayer.DrawBackdrop = true;
			fsPlayer.SkipOnSpace = true;
			fsPlayer.SkipOnMouseClick = true;
			fsPlayer.LoadAndPlay(videoPath);

			if (fsPlayer.Video == null)
			{
				StopIntroVideo();
				onComplete();
				return;
			}

			fsPlayer.PlayThen(() =>
			{
				StopIntroVideo();
				onComplete();
			});
		}

		void StopIntroVideo()
		{
			if (!playingIntroVideo)
				return;

			playingIntroVideo = false;
			if (cachedSoundVolumeModifier.HasValue)
			{
				Game.Sound.SoundVolumeModifier = cachedSoundVolumeModifier.Value;
				cachedSoundVolumeModifier = null;
			}

			var fsPlayer = fullscreenVideoPlayer?.GetOrNull<VideoPlayerWidget>("PLAYER");
			fsPlayer?.Stop();
			if (fullscreenVideoPlayer != null)
				fullscreenVideoPlayer.Visible = false;
		}

		void SelectCampaign(CampaignKind campaign)
		{
			selectedCampaign = campaign;
			RefreshDetails();
		}

		void SelectDifficulty(RA2CampaignDifficulty difficulty)
		{
			selectedDifficulty = difficulty;
			RefreshDetails();
		}

		static string GetDifficultyLabel(RA2CampaignDifficulty difficulty)
		{
			return difficulty switch
			{
				RA2CampaignDifficulty.Easy => FluentProvider.GetMessage(DifficultyEasy),
				RA2CampaignDifficulty.Hard => FluentProvider.GetMessage(DifficultyHard),
				_ => FluentProvider.GetMessage(DifficultyNormal),
			};
		}

		void RefreshDetails()
		{
			string flagName;
			string titleKey;
			string subtitleKey;
			string briefingKey;

			switch (selectedCampaign)
			{
				case CampaignKind.Soviet:
					flagName = "russia";
					titleKey = SovietName;
					subtitleKey = isYurisRevenge ? YrSovietSubtitle : SovietSubtitle;
					briefingKey = isYurisRevenge ? YrSovietBriefing : SovietBriefing;
					break;

				case CampaignKind.BootCamp:
					flagName = "random-allies";
					titleKey = BootCampName;
					subtitleKey = BootCampSubtitle;
					briefingKey = BootCampBriefing;
					break;

				default:
					flagName = "america";
					titleKey = AlliedName;
					subtitleKey = isYurisRevenge ? YrAlliedSubtitle : AlliedSubtitle;
					briefingKey = isYurisRevenge ? YrAlliedBriefing : AlliedBriefing;
					break;
			}

			flagWidget.GetImageName = () => flagName;

			var title = FluentProvider.GetMessage(titleKey);
			nameLabel.GetText = () => title;

			var subtitle = FluentProvider.GetMessage(subtitleKey);
			subtitleLabel.GetText = () => subtitle;

			var briefing = WidgetUtils.WrapText(FluentProvider.GetMessage(briefingKey), briefingLabel.Bounds.Width, briefingFont);
			briefingLabel.GetText = () => briefing;
			briefingLabel.Bounds.Height = briefingFont.Measure(briefing).Y;
			briefingScroll.Layout.AdjustChildren();
			briefingScroll.ScrollToTop();

			var diff = selectedDifficulty ?? RA2CampaignDifficulty.Normal;
			var difficultyLabel = GetDifficultyLabel(diff);
			var missions = campaignMissions[selectedCampaign];
			var missionCount = missions.Count;
			var completedCount = GetCompletedCount(selectedCampaign);
			var nextMission = GetNextMissionToPlay();

			string statusRaw;
			if (missionCount == 0)
			{
				statusRaw = FluentProvider.GetMessage(CampaignInDevelopmentStatus, "difficulty", difficultyLabel);
			}
			else if (completedCount > 0)
			{
				statusRaw = FluentProvider.GetMessage(
					CampaignProgressStatus,
					"count", missionCount,
					"completed", completedCount,
					"next", nextMission?.Title ?? "",
					"difficulty", difficultyLabel);
			}
			else
			{
				statusRaw = FluentProvider.GetMessage(
					CampaignReadyStatus,
					"count", missionCount,
					"next", nextMission?.Title ?? "",
					"difficulty", difficultyLabel);
			}

			var status = WidgetUtils.WrapText(statusRaw, statusLabel.Bounds.Width, statusFont);
			statusLabel.GetText = () => status;

			var startText = FluentProvider.GetMessage(completedCount > 0 && completedCount < missionCount ? ContinueCampaignLabel : StartCampaignLabel);
			startButton.GetText = () => startText;
			startButton.GetTooltipText = HasSelectedCampaignMissions() ? null : () => startDisabledTooltip;
		}
	}
}

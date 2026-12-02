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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	[IncludeStaticFluentReferences(typeof(RA2ExpansionToggleHelper))]
	public class RA2CampaignLogic : ChromeLogic
	{
		enum CampaignKind { Allied, Soviet, BootCamp }
		enum CampaignDifficulty { Easy, Normal, Hard }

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

		[FluentReference("count", "difficulty")]
		const string CampaignReadyStatus = "label-ra2-campaign-status-ready";

		[FluentReference("difficulty")]
		const string CampaignInDevelopmentStatus = "label-ra2-campaign-status-in-development";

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
		static CampaignDifficulty selectedDifficulty = CampaignDifficulty.Normal;

		readonly bool isYurisRevenge;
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

		[ObjectCreator.UseCtor]
		public RA2CampaignLogic(Widget widget, ModData modData, Action onExit, Action<string> openMissionBrowser)
		{
			isYurisRevenge = RA2ExpansionManager.IsYurisRevenge(modData);
			if (isYurisRevenge && selectedCampaign == CampaignKind.BootCamp)
				selectedCampaign = CampaignKind.Allied;

			RA2ExpansionToggleHelper.BindToggle(
				widget.GetOrNull("EXPANSION_TOGGLE"),
				modData,
				onBeforeSwitch: () =>
				{
					Ui.CloseWindow();
					RA2MainMenuLogic.RequestResumeCampaignOnNextLoad();
				});

			var missionMaps = modData.MapCache
				.Where(p => p.Status == MapStatus.Available && p.Visibility.HasFlag(MapVisibility.MissionSelector))
				.OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
				.ToList();

			hasAnyMissions = modData.Manifest.Missions.Length > 0 || missionMaps.Count > 0;

			campaignMissions = new Dictionary<CampaignKind, List<MapPreview>>
			{
				{ CampaignKind.Allied, FilterCampaignMaps(missionMaps, ["allied", "allies", "all"]) },
				{ CampaignKind.Soviet, FilterCampaignMaps(missionMaps, ["soviet", "sov"]) },
				{ CampaignKind.BootCamp, FilterCampaignMaps(missionMaps, ["bootcamp", "boot-camp", "tutorial", "trn"]) },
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
			easyButton.IsHighlighted = () => selectedDifficulty == CampaignDifficulty.Easy;
			easyButton.GetColor = () => selectedDifficulty == CampaignDifficulty.Easy ? selectedColor : Color.White;
			easyButton.OnClick = () => SelectDifficulty(CampaignDifficulty.Easy);

			var normalButton = widget.Get<ButtonWidget>("DIFFICULTY_NORMAL");
			normalButton.IsHighlighted = () => selectedDifficulty == CampaignDifficulty.Normal;
			normalButton.GetColor = () => selectedDifficulty == CampaignDifficulty.Normal ? selectedColor : Color.White;
			normalButton.OnClick = () => SelectDifficulty(CampaignDifficulty.Normal);

			var hardButton = widget.Get<ButtonWidget>("DIFFICULTY_HARD");
			hardButton.IsHighlighted = () => selectedDifficulty == CampaignDifficulty.Hard;
			hardButton.GetColor = () => selectedDifficulty == CampaignDifficulty.Hard ? selectedColor : Color.White;
			hardButton.OnClick = () => SelectDifficulty(CampaignDifficulty.Hard);

			var missionBrowserDisabledTooltip = FluentProvider.GetMessage(MissionBrowserDisabledTooltip);
			var missionBrowserButton = widget.Get<ButtonWidget>("MISSION_BROWSER_BUTTON");
			missionBrowserButton.Disabled = !hasAnyMissions;
			missionBrowserButton.GetTooltipText = hasAnyMissions ? null : () => missionBrowserDisabledTooltip;
			missionBrowserButton.OnClick = () =>
			{
				Ui.CloseWindow();
				openMissionBrowser(null);
			};

			startDisabledTooltip = FluentProvider.GetMessage(StartDisabledTooltip);
			startButton = widget.Get<ButtonWidget>("START_CAMPAIGN_BUTTON");
			startButton.IsDisabled = () => !HasSelectedCampaignMissions();
			startButton.OnClick = () =>
			{
				var firstMission = GetSelectedCampaignFirstMission();
				if (firstMission == null)
					return;

				Ui.CloseWindow();
				openMissionBrowser(firstMission.Uid);
			};

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				Ui.CloseWindow();
				onExit();
			};

			RefreshDetails();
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

		static List<MapPreview> FilterCampaignMaps(IEnumerable<MapPreview> maps, string[] tokens)
		{
			return maps.Where(m =>
				ContainsWholeToken(m.Title, tokens) ||
				m.Categories.Any(c => ContainsWholeToken(c, tokens))).ToList();
		}

		bool HasSelectedCampaignMissions()
		{
			return campaignMissions[selectedCampaign].Count > 0;
		}

		MapPreview GetSelectedCampaignFirstMission()
		{
			var matching = campaignMissions[selectedCampaign];
			return matching.Count > 0 ? matching[0] : null;
		}

		void SelectCampaign(CampaignKind campaign)
		{
			selectedCampaign = campaign;
			RefreshDetails();
		}

		void SelectDifficulty(CampaignDifficulty difficulty)
		{
			selectedDifficulty = difficulty;
			RefreshDetails();
		}

		static string GetDifficultyLabel(CampaignDifficulty difficulty)
		{
			return difficulty switch
			{
				CampaignDifficulty.Easy => FluentProvider.GetMessage(DifficultyEasy),
				CampaignDifficulty.Hard => FluentProvider.GetMessage(DifficultyHard),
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

			var difficultyLabel = GetDifficultyLabel(selectedDifficulty);
			var missionCount = campaignMissions[selectedCampaign].Count;
			var statusRaw = missionCount > 0
				? FluentProvider.GetMessage(CampaignReadyStatus, "count", missionCount, "difficulty", difficultyLabel)
				: FluentProvider.GetMessage(CampaignInDevelopmentStatus, "difficulty", difficultyLabel);

			var status = WidgetUtils.WrapText(statusRaw, statusLabel.Bounds.Width, statusFont);
			statusLabel.GetText = () => status;
			startButton.GetTooltipText = HasSelectedCampaignMissions() ? null : () => startDisabledTooltip;
		}
	}
}

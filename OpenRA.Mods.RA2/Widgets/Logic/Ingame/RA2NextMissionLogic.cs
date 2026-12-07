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
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class RA2NextMissionLogic : ChromeLogic
	{
		[FluentReference("title")]
		const string NextMissionLabel = "label-ra2-next-mission";

		bool launching;

		[ObjectCreator.UseCtor]
		public RA2NextMissionLogic(Widget widget, ModData modData, World world)
		{
			var runtime = world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			var nextFilename = runtime?.Info.NextMissionFilename;
			MapPreview nextMission = null;

			if (!string.IsNullOrWhiteSpace(nextFilename))
			{
				nextMission = modData.MapCache.FirstOrDefault(p =>
					p.Status == MapStatus.Available
					&& string.Equals(Path.GetFileName(p.Path), nextFilename, StringComparison.OrdinalIgnoreCase));
			}

			var menuButtons = widget.Parent?.GetOrNull("MENU_BUTTONS");
			widget.IsVisible = () => !launching
				&& nextMission != null
				&& world.LocalPlayer != null
				&& world.LocalPlayer.WinState == WinState.Won
				&& (menuButtons == null || menuButtons.IsVisible());

			if (nextMission == null)
				return;

			var titleLabel = widget.Get<LabelWidget>("NEXT_MISSION_LABEL");
			var labelText = FluentProvider.GetMessage(NextMissionLabel, "title", nextMission.Title);
			titleLabel.GetText = () => labelText;
			titleLabel.GetColor = () => Color.FromArgb(255, 224, 96);

			var continueButton = widget.Get<ButtonWidget>("NEXT_MISSION_BUTTON");
			continueButton.IsDisabled = () => launching;
			continueButton.OnClick = () =>
			{
				if (launching)
					return;

				launching = true;
				var updatedUid = modData.MapCache.GetUpdatedMap(nextMission.Uid);
				if (updatedUid == null)
				{
					launching = false;
					return;
				}

				var target = modData.MapCache[updatedUid];
				var difficulty = runtime?.Difficulty ?? RA2CampaignDifficulty.Normal;
				var diffKey = RA2CampaignCatalog.FormatDifficultyKey(difficulty);

				var progress = RA2CampaignProgress.Load();
				progress.RecordLaunched(Path.GetFileName(target.Path), difficulty);
				progress.Save();

				var orders = new List<Order>
				{
					Order.Command($"option difficulty {diffKey}"),
					Order.Command($"state {Session.ClientState.Ready}")
				};

				void LaunchNext()
				{
					Game.Disconnect();
					Ui.ResetAll();
					Game.CreateAndStartLocalServer(target.Uid, orders);
				}

				var missionData = target.WorldActorInfo?.TraitInfoOrDefault<MissionDataInfo>();
				if (missionData != null && !string.IsNullOrEmpty(missionData.StartVideo)
					&& modData.DefaultFileSystem.Exists(missionData.StartVideo))
				{
					Game.Sound.StopMusic();
					Ui.CloseWindow();
					Media.PlayFMVFullscreen(world, missionData.StartVideo, LaunchNext, resumeMusicOnComplete: false);
				}
				else
				{
					Game.Sound.StopMusic();
					LaunchNext();
				}
			};
		}
	}
}

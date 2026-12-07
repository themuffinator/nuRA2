#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class LoadIngamePlayerOrObserverUILogic : ChromeLogic
	{
		bool loadingObserverWidgets = false;

		[ObjectCreator.UseCtor]
		public LoadIngamePlayerOrObserverUILogic(Widget widget, World world)
		{
			var ingameRoot = widget.Get("INGAME_ROOT");
			var worldRoot = ingameRoot.Get("WORLD_ROOT");
			var menuRoot = ingameRoot.Get("MENU_ROOT");
			var playerRoot = worldRoot.Get("PLAYER_ROOT");

			if (world.LocalPlayer == null)
				Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, []);
			else
			{
				var playerWidgets = Game.LoadWidget(world, "PLAYER_WIDGETS", playerRoot, []);
				var sidebarTicker = playerWidgets.Get<LogicTickerWidget>("SIDEBAR_TICKER");
				var objectives = world.LocalPlayer.PlayerActor.Info.TraitInfoOrDefault<MissionObjectivesInfo>();

				sidebarTicker.OnTick = () =>
				{
					// Switch to observer mode after win/loss
					if (world.LocalPlayer.WinState != WinState.Undefined && !loadingObserverWidgets)
					{
						loadingObserverWidgets = true;
						Game.RunAfterDelay(objectives?.GameOverDelay ?? 0, () =>
						{
							if (!Game.IsCurrentWorld(world))
								return;

							playerRoot.RemoveChildren();
							Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, []);
						});
					}
				};
			}

			Game.LoadWidget(world, "DEBUG_WIDGETS", worldRoot, []);
			Game.LoadWidget(world, "TRANSIENTS_PANEL", worldRoot, []);

			world.GameOver += () =>
			{
				Ui.CloseWindow();
				menuRoot.RemoveChildren();

				if (world.LocalPlayer != null)
				{
					var scriptContext = world.WorldActor.TraitOrDefault<LuaScript>();
					var missionData = world.WorldActor.Info.TraitInfoOrDefault<MissionDataInfo>();
					if (missionData != null && !(scriptContext != null && scriptContext.FatalErrorOccurred))
					{
						var fs = Game.ModData?.DefaultFileSystem;
						var videos = new List<string>(2);
						if (world.LocalPlayer.WinState == WinState.Won)
						{
							if (!string.IsNullOrEmpty(missionData.WinVideo) && (fs == null || fs.Exists(missionData.WinVideo)))
								videos.Add(missionData.WinVideo);

							if (!string.IsNullOrEmpty(missionData.PostWinVideo)
								&& !string.Equals(missionData.PostWinVideo, missionData.WinVideo, StringComparison.OrdinalIgnoreCase)
								&& (fs == null || fs.Exists(missionData.PostWinVideo)))
								videos.Add(missionData.PostWinVideo);
						}
						else if (!string.IsNullOrEmpty(missionData.LossVideo) && (fs == null || fs.Exists(missionData.LossVideo)))
						{
							videos.Add(missionData.LossVideo);
						}

						if (videos.Count > 0)
						{
							var index = 0;
							void PlayNextGameOverVideo()
							{
								if (world.Disposing || !Game.IsCurrentWorld(world))
									return;

								if (index >= videos.Count)
								{
									world.WorldActor.TraitOrDefault<MusicPlaylist>()?.PlayBackgroundMusic();
									return;
								}

								var nextVideo = videos[index++];
								Media.PlayFMVFullscreen(world, nextVideo, PlayNextGameOverVideo, resumeMusicOnComplete: false);
							}

							PlayNextGameOverVideo();
						}
					}
				}

				var optionsButton = playerRoot.GetOrNull<MenuButtonWidget>("OPTIONS_BUTTON");
				if (optionsButton != null)
					Sync.RunUnsynced(world, optionsButton.OnClick);
			};
		}
	}
}

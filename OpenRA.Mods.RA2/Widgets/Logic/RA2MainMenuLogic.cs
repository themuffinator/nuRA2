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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.FileSystem;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	[IncludeStaticFluentReferences(typeof(RA2ExpansionToggleHelper))]
	public class RA2MainMenuLogic : ChromeLogic
	{
		[FluentReference]
		const string DefaultStatus = "label-ra2-status-default";

		[FluentReference]
		const string StatusSingleplayer = "label-ra2-status-singleplayer";

		[FluentReference]
		const string StatusInternet = "label-ra2-status-internet";

		[FluentReference]
		const string StatusNetwork = "label-ra2-status-network";

		[FluentReference]
		const string StatusOptions = "label-ra2-status-options";

		[FluentReference]
		const string StatusMoviesCredits = "label-ra2-status-movies-credits";

		[FluentReference]
		const string StatusExtras = "label-ra2-status-extras";

		[FluentReference]
		const string StatusExit = "label-ra2-status-exit";

		[FluentReference]
		const string StatusNewCampaign = "label-ra2-status-new-campaign";

		[FluentReference]
		const string StatusLoadSavedGame = "label-ra2-status-load-saved-game";

		[FluentReference]
		const string StatusSkirmish = "label-ra2-status-skirmish";

		[FluentReference]
		const string StatusReplays = "label-ra2-status-replays";

		[FluentReference]
		const string StatusPlayMovies = "label-ra2-status-play-movies";

		[FluentReference]
		const string StatusMusic = "label-ra2-status-music";

		[FluentReference]
		const string StatusCredits = "label-ra2-status-credits";

		[FluentReference]
		const string StatusMapEditor = "label-ra2-status-map-editor";

		[FluentReference]
		const string StatusAssetBrowser = "label-ra2-status-asset-browser";

		[FluentReference]
		const string StatusManageContent = "label-ra2-status-manage-content";

		[FluentReference]
		const string StatusNewMap = "label-ra2-status-new-map";

		[FluentReference]
		const string StatusLoadMap = "label-ra2-status-load-map";

		[FluentReference]
		const string StatusBackMain = "label-ra2-status-back-main";

		[FluentReference]
		const string StatusBackExtras = "label-ra2-status-back-extras";

		[FluentReference]
		const string ExitDialogTitle = "dialog-ra2-exit.title";

		[FluentReference]
		const string ExitDialogPrompt = "dialog-ra2-exit.prompt";

		[FluentReference]
		const string ExitDialogConfirm = "dialog-ra2-exit.confirm";

		[FluentReference]
		const string ExitDialogCancel = "dialog-ra2-exit.cancel";

		protected enum MenuType { Main, Singleplayer, MoviesAndCredits, Extras, MapEditor, StartupPrompts, None }

		protected enum MenuPanel { None, Campaign, Missions, Skirmish, Internet, Network, MapEditor, Replays, GameSaves }

		protected static MenuPanel lastGameState = MenuPanel.None;

		public static void RequestResumeSkirmishOnNextLoad()
		{
			lastGameState = MenuPanel.Skirmish;
		}

		public static void RequestResumeCampaignOnNextLoad()
		{
			lastGameState = MenuPanel.Campaign;
		}

		protected MenuType menuType = MenuType.Main;
		readonly Widget rootMenu;
		readonly ModData modData;
		readonly Dictionary<Widget, string> buttonDescriptions = [];

		void SwitchMenu(MenuType type)
		{
			menuType = type;

			DiscordService.UpdateStatus(DiscordState.InMenu);

			// Update button mouseover
			Game.RunAfterTick(Ui.ResetTooltips);
		}

		void RegisterStatus(Widget button, string fluentKey)
		{
			if (button != null)
				buttonDescriptions[button] = FluentProvider.GetMessage(fluentKey);
		}

		[ObjectCreator.UseCtor]
		public RA2MainMenuLogic(Widget widget, World world, ModData modData)
		{
			this.modData = modData;
			rootMenu = widget;

			var hasMaps = modData.MapCache.Any(p => p.Visibility.HasFlag(MapVisibility.Lobby));

			var brandHeader = widget.GetOrNull("BRAND_HEADER");
			if (brandHeader != null)
				brandHeader.IsVisible = () => menuType != MenuType.None;

			// Main menu
			var mainMenu = widget.Get("MAIN_MENU");
			mainMenu.IsVisible = () => menuType == MenuType.Main;

			var expansionToggle = mainMenu.GetOrNull("EXPANSION_TOGGLE") ?? widget.GetOrNull("EXPANSION_TOGGLE");
			RA2ExpansionToggleHelper.BindToggle(expansionToggle, modData, RegisterStatus);

			var singleplayerButton = mainMenu.Get<ButtonWidget>("SINGLEPLAYER_BUTTON");
			singleplayerButton.OnClick = () => SwitchMenu(MenuType.Singleplayer);
			RegisterStatus(singleplayerButton, StatusSingleplayer);

			var internetButton = mainMenu.Get<ButtonWidget>("INTERNET_BUTTON");
			internetButton.OnClick = () => OpenMultiplayerPanel(lanOnly: false);
			RegisterStatus(internetButton, StatusInternet);

			var networkButton = mainMenu.Get<ButtonWidget>("NETWORK_BUTTON");
			networkButton.OnClick = () => OpenMultiplayerPanel(lanOnly: true);
			RegisterStatus(networkButton, StatusNetwork);

			var settingsButton = mainMenu.Get<ButtonWidget>("SETTINGS_BUTTON");
			settingsButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Game.OpenWindow("SETTINGS_PANEL", new WidgetArgs
				{
					{ "onExit", () => SwitchMenu(MenuType.Main) }
				});
			};
			RegisterStatus(settingsButton, StatusOptions);

			var moviesCreditsButton = mainMenu.Get<ButtonWidget>("MOVIES_CREDITS_BUTTON");
			moviesCreditsButton.OnClick = () => SwitchMenu(MenuType.MoviesAndCredits);
			RegisterStatus(moviesCreditsButton, StatusMoviesCredits);

			var extrasButton = mainMenu.Get<ButtonWidget>("EXTRAS_BUTTON");
			extrasButton.OnClick = () => SwitchMenu(MenuType.Extras);
			RegisterStatus(extrasButton, StatusExtras);

			var quitButton = mainMenu.Get<ButtonWidget>("QUIT_BUTTON");
			quitButton.OnClick = Game.Exit;
			RegisterStatus(quitButton, StatusExit);

			var exitKeyHandler = widget.GetOrNull<LogicKeyListenerWidget>("EXIT_KEYHANDLER");
			exitKeyHandler?.AddHandler(e =>
			{
				if (e.Event != KeyInputEvent.Down || e.IsRepeat || e.Key != Keycode.ESCAPE)
					return false;

				if (menuType != MenuType.Main || Ui.CurrentWindow() != null)
					return false;

				ShowExitConfirmation();
				return true;
			});

			// Single Player menu
			var singleplayerMenu = widget.Get("SINGLEPLAYER_MENU");
			singleplayerMenu.IsVisible = () => menuType == MenuType.Singleplayer;

			var newCampaignButton = singleplayerMenu.Get<ButtonWidget>("NEW_CAMPAIGN_BUTTON");
			newCampaignButton.OnClick = OpenCampaignPanel;
			RegisterStatus(newCampaignButton, StatusNewCampaign);

			var loadButton = singleplayerMenu.Get<ButtonWidget>("LOAD_BUTTON");
			loadButton.OnClick = OpenGameSaveBrowserPanel;
			RegisterStatus(loadButton, StatusLoadSavedGame);

			var skirmishButton = singleplayerMenu.Get<ButtonWidget>("SKIRMISH_BUTTON");
			skirmishButton.OnClick = StartSkirmishGame;
			skirmishButton.Disabled = !hasMaps;
			RegisterStatus(skirmishButton, StatusSkirmish);

			var replaysButton = singleplayerMenu.Get<ButtonWidget>("REPLAYS_BUTTON");
			replaysButton.OnClick = OpenReplayBrowserPanel;
			RegisterStatus(replaysButton, StatusReplays);

			var singleplayerBackButton = singleplayerMenu.Get<ButtonWidget>("BACK_BUTTON");
			singleplayerBackButton.OnClick = () => SwitchMenu(MenuType.Main);
			RegisterStatus(singleplayerBackButton, StatusBackMain);

			// Movies & Credits menu
			var moviesCreditsMenu = widget.Get("MOVIES_CREDITS_MENU");
			moviesCreditsMenu.IsVisible = () => menuType == MenuType.MoviesAndCredits;

			var playMoviesButton = moviesCreditsMenu.Get<ButtonWidget>("PLAY_MOVIES_BUTTON");
			playMoviesButton.OnClick = OpenMoviesPanel;
			RegisterStatus(playMoviesButton, StatusPlayMovies);

			var musicButton = moviesCreditsMenu.Get<ButtonWidget>("MUSIC_BUTTON");
			musicButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Ui.OpenWindow("MUSIC_PANEL", new WidgetArgs
				{
					{ "onExit", () => SwitchMenu(MenuType.MoviesAndCredits) },
					{ "world", world }
				});
			};
			RegisterStatus(musicButton, StatusMusic);

			var creditsButton = moviesCreditsMenu.Get<ButtonWidget>("CREDITS_BUTTON");
			creditsButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Ui.OpenWindow("CREDITS_PANEL", new WidgetArgs
				{
					{ "onExit", () => SwitchMenu(MenuType.MoviesAndCredits) },
				});
			};
			RegisterStatus(creditsButton, StatusCredits);

			var moviesCreditsBackButton = moviesCreditsMenu.Get<ButtonWidget>("BACK_BUTTON");
			moviesCreditsBackButton.OnClick = () => SwitchMenu(MenuType.Main);
			RegisterStatus(moviesCreditsBackButton, StatusBackMain);

			// Extras menu
			var extrasMenu = widget.Get("EXTRAS_MENU");
			extrasMenu.IsVisible = () => menuType == MenuType.Extras;

			var mapEditorButton = extrasMenu.Get<ButtonWidget>("MAP_EDITOR_BUTTON");
			mapEditorButton.OnClick = () => SwitchMenu(MenuType.MapEditor);
			RegisterStatus(mapEditorButton, StatusMapEditor);

			var assetBrowserButton = extrasMenu.GetOrNull<ButtonWidget>("ASSETBROWSER_BUTTON");
			if (assetBrowserButton != null)
			{
				assetBrowserButton.OnClick = () =>
				{
					SwitchMenu(MenuType.None);
					Game.OpenWindow("ASSETBROWSER_PANEL", new WidgetArgs
					{
						{ "onExit", () => SwitchMenu(MenuType.Extras) },
					});
				};
				RegisterStatus(assetBrowserButton, StatusAssetBrowser);
			}

			var contentButton = extrasMenu.GetOrNull<ButtonWidget>("CONTENT_BUTTON");
			if (contentButton != null)
			{
				var contentInstaller = modData.FileSystemLoader as IFileSystemExternalContent;
				contentButton.Disabled = contentInstaller == null;
				contentButton.OnClick = () => contentInstaller?.ManageContent(modData);
				RegisterStatus(contentButton, StatusManageContent);
			}

			var extrasBackButton = extrasMenu.Get<ButtonWidget>("BACK_BUTTON");
			extrasBackButton.OnClick = () => SwitchMenu(MenuType.Main);
			RegisterStatus(extrasBackButton, StatusBackMain);

			// Map Editor menu
			var mapEditorMenu = widget.Get("MAP_EDITOR_MENU");
			mapEditorMenu.IsVisible = () => menuType == MenuType.MapEditor;

			var onSelect = new Action<string>(uid =>
			{
				if (modData.MapCache[uid].Status != MapStatus.Available)
					SwitchMenu(MenuType.Extras);
				else
					LoadMapIntoEditor(modData.MapCache[uid].Uid);
			});

			var newMapButton = mapEditorMenu.Get<ButtonWidget>("NEW_MAP_BUTTON");
			newMapButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Game.OpenWindow("NEW_MAP_BG", new WidgetArgs
				{
					{ "onSelect", onSelect },
					{ "onExit", () => SwitchMenu(MenuType.MapEditor) }
				});
			};
			RegisterStatus(newMapButton, StatusNewMap);

			var loadMapButton = mapEditorMenu.Get<ButtonWidget>("LOAD_MAP_BUTTON");
			loadMapButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Game.OpenWindow("MAPCHOOSER_PANEL", new WidgetArgs
				{
					{ "initialMap", null },
					{ "initialGeneratedMap", (MapGenerationArgs)null },
					{ "remoteMapPool", null },
					{ "initialTab", MapClassification.User },
					{ "onExit", () => SwitchMenu(MenuType.MapEditor) },
					{ "onSelect", onSelect },
					{ "onSelectGenerated", null },
					{ "filter", MapVisibility.Lobby | MapVisibility.Shellmap | MapVisibility.MissionSelector },
				});
			};
			loadMapButton.Disabled = !hasMaps;
			RegisterStatus(loadMapButton, StatusLoadMap);

			var mapEditorBackButton = mapEditorMenu.Get<ButtonWidget>("BACK_BUTTON");
			mapEditorBackButton.OnClick = () => SwitchMenu(MenuType.Extras);
			RegisterStatus(mapEditorBackButton, StatusBackExtras);

			// Bottom retail-style status bar
			var statusBar = widget.GetOrNull("STATUS_BAR");
			if (statusBar != null)
			{
				statusBar.IsVisible = () => menuType != MenuType.None && menuType != MenuType.StartupPrompts;
				var defaultStatus = FluentProvider.GetMessage(DefaultStatus);
				var statusText = statusBar.Get<LabelWidget>("STATUS_TEXT");
				statusText.GetText = () =>
				{
					var hovered = Ui.MouseOverWidget;
					return hovered != null && buttonDescriptions.TryGetValue(hovered, out var description)
						? description
						: defaultStatus;
				};
			}

			Game.BeforeGameStart += RemoveShellmapUI;
			Game.OnRemoteDirectConnect += OnRemoteDirectConnect;
			Game.OnShellmapLoaded += OpenMenuBasedOnLastGame;

			menuType = MenuType.StartupPrompts;

			if (IntroductionPromptLogic.ShouldShowPrompt())
			{
				Game.OpenWindow("MAINMENU_INTRODUCTION_PROMPT", new WidgetArgs
				{
					{ "onComplete", () => SwitchMenu(MenuType.Main) }
				});
			}
			else
				SwitchMenu(MenuType.Main);

			DiscordService.UpdateStatus(DiscordState.InMenu);
		}

		void ShowExitConfirmation()
		{
			SwitchMenu(MenuType.None);
			ConfirmationDialogs.ButtonPrompt(modData,
				title: ExitDialogTitle,
				text: ExitDialogPrompt,
				onConfirm: Game.Exit,
				confirmText: ExitDialogConfirm,
				onCancel: () => SwitchMenu(MenuType.Main),
				cancelText: ExitDialogCancel);
		}

		void OnRemoteDirectConnect(ConnectionTarget endpoint)
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
			{
				{ "onStart", RemoveShellmapUI },
				{ "onExit", () => SwitchMenu(MenuType.Main) },
				{ "directConnectEndPoint", endpoint },
				{ "lanOnly", false },
			});
		}

		static void LoadMapIntoEditor(string uid)
		{
			Game.LoadEditor(uid);

			DiscordService.UpdateStatus(DiscordState.InMapEditor);

			lastGameState = MenuPanel.MapEditor;
		}

		void RemoveShellmapUI()
		{
			rootMenu.Parent?.RemoveChild(rootMenu);
		}

		void StartSkirmishGame()
		{
			SwitchMenu(MenuType.None);

			var map = modData.MapCache.ChooseInitialMap(
				modData.MapCache.PickLastModifiedMap(MapVisibility.Lobby) ?? Game.Settings.Server.Map,
				Game.CosmeticRandom);
			Game.Settings.Server.Map = map;
			Game.Settings.Save();

			ConnectionLogic.Connect(Game.CreateLocalServer(map, isSkirmish: true),
				"",
				OpenSkirmishLobbyPanel,
				() => { Game.CloseServer(); SwitchMenu(MenuType.Singleplayer); });
		}

		void OpenCampaignPanel()
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("CAMPAIGN_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.Singleplayer) },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Campaign; } },
				{ "openMissionBrowser", (Action<string>)OpenMissionBrowserPanel },
			});
		}

		void OpenMissionBrowserPanel(string map)
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("MISSIONBROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => { Game.Disconnect(); OpenCampaignPanel(); } },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Missions; } },
				{ "initialMap", map ?? modData.MapCache.PickLastModifiedMap(MapVisibility.MissionSelector) }
			});
		}

		void OpenMoviesPanel()
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("MOVIES_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.MoviesAndCredits) },
			});
		}

		void OpenSkirmishLobbyPanel()
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
			{
				{ "onExit", () => { Game.Disconnect(); SwitchMenu(MenuType.Singleplayer); } },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Skirmish; } },
				{ "skirmishMode", true }
			});
		}

		void OpenMultiplayerPanel(bool lanOnly)
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
			{
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = lanOnly ? MenuPanel.Network : MenuPanel.Internet; } },
				{ "onExit", () => SwitchMenu(MenuType.Main) },
				{ "directConnectEndPoint", null },
				{ "lanOnly", lanOnly },
			});
		}

		void OpenReplayBrowserPanel()
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("REPLAYBROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.Singleplayer) },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Replays; } }
			});
		}

		void OpenGameSaveBrowserPanel()
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("LOAD_GAME_BROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.Singleplayer) },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.GameSaves; } },
			});
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				Game.OnRemoteDirectConnect -= OnRemoteDirectConnect;
				Game.BeforeGameStart -= RemoveShellmapUI;
			}

			Game.OnShellmapLoaded -= OpenMenuBasedOnLastGame;
			base.Dispose(disposing);
		}

		void OpenMenuBasedOnLastGame()
		{
			switch (lastGameState)
			{
				case MenuPanel.Campaign:
					OpenCampaignPanel();
					break;

				case MenuPanel.Missions:
					OpenMissionBrowserPanel(null);
					break;

				case MenuPanel.Replays:
					OpenReplayBrowserPanel();
					break;

				case MenuPanel.Skirmish:
					StartSkirmishGame();
					break;

				case MenuPanel.Internet:
					OpenMultiplayerPanel(lanOnly: false);
					break;

				case MenuPanel.Network:
					OpenMultiplayerPanel(lanOnly: true);
					break;

				case MenuPanel.MapEditor:
					SwitchMenu(MenuType.MapEditor);
					break;

				case MenuPanel.GameSaves:
					SwitchMenu(MenuType.Singleplayer);
					break;
			}

			lastGameState = MenuPanel.None;
		}
	}
}

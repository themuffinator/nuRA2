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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class DisplaySettingsLogic : ChromeLogic
	{
		[FluentReference]
		const string Close = "options-camera.close";

		[FluentReference]
		const string Medium = "options-camera.medium";

		[FluentReference]
		const string Far = "options-camera.far";

		[FluentReference]
		const string Furthest = "options-camera.furthest";

		[FluentReference]
		const string Windowed = "options-display-mode.windowed";

		[FluentReference]
		const string LegacyFullscreen = "options-display-mode.legacy-fullscreen";

		[FluentReference]
		const string Fullscreen = "options-display-mode.fullscreen";

		[FluentReference("number")]
		const string Display = "label-video-display-index";

		[FluentReference]
		const string DisplayControllerAuto = "options-display-controller.automatic";

		[FluentReference]
		const string SelectPreset = "dropdownbutton-resolution-select-preset";

		[FluentReference]
		const string Standard = "options-status-bars.standard";

		[FluentReference]
		const string ShowOnDamage = "options-status-bars.show-on-damage";

		[FluentReference]
		const string AlwaysShow = "options-status-bars.always-show";

		[FluentReference]
		const string Automatic = "options-target-lines.automatic";

		[FluentReference]
		const string Manual = "options-target-lines.manual";

		[FluentReference]
		const string Disabled = "options-target-lines.disabled";

		[FluentReference("fps")]
		const string FrameLimiter = "checkbox-frame-limiter";

		[FluentReference]
		const string AntiAliasingOff = "options-antialiasing.off";

		[FluentReference]
		const string AntiAliasingVoxelSSAA = "options-antialiasing.voxel-ssaa";

		[FluentReference]
		const string AntiAliasingFXAA = "options-antialiasing.fxaa";

		[FluentReference]
		const string AntiAliasingSMAA = "options-antialiasing.smaa";

		[FluentReference]
		const string AntiAliasingOffDesc = "options-antialiasing-desc.off";

		[FluentReference]
		const string AntiAliasingVoxelSSAADesc = "options-antialiasing-desc.voxel-ssaa";

		[FluentReference]
		const string AntiAliasingFXAADesc = "options-antialiasing-desc.fxaa";

		[FluentReference]
		const string AntiAliasingSMAADesc = "options-antialiasing-desc.smaa";

		[FluentReference]
		const string SuperweaponTimersCircular = "options-superweapon-timers.circular";

		[FluentReference]
		const string SuperweaponTimersClassic = "options-superweapon-timers.classic";

		static readonly FrozenSet<Size> CommonResolutions = new Size[]
		{
			new(1024, 720),   // OpenRA minimum
			new(1024, 768),   // XGA
			new(1280, 720),   // HD 720p
			new(1366, 768),   // HD (laptop standard)
			new(1440, 900),   // WXGA+
			new(1600, 900),   // HD+
			new(1920, 1080),  // Full HD
			new(2560, 1440),  // QHD
			new(3840, 2160),  // 4K UHD
		}.ToFrozenSet();

		static readonly float[] UIScalePresets = [1f, 1.25f, 1.5f, 1.75f, 2f];

		readonly ModData modData;
		readonly WorldRenderer worldRenderer;
		readonly WorldViewportSizes viewportSizes;
		readonly GameSettings gameSettings;
		readonly GraphicSettings graphicSettings;

		readonly string showOnDamage;
		readonly string alwaysShow;

		readonly string automatic;
		readonly string manual;
		readonly string disabled;

		readonly string legacyFullscreen;
		readonly string fullscreen;
		readonly string selectPreset;

		[ObjectCreator.UseCtor]
		public DisplaySettingsLogic(ModData modData, SettingsLogic settingsLogic, string panelID, string label, WorldRenderer worldRenderer)
		{
			this.worldRenderer = worldRenderer;
			this.modData = modData;
			viewportSizes = modData.GetOrCreate<WorldViewportSizes>();
			gameSettings = modData.GetSettings<GameSettings>();
			graphicSettings = modData.GetSettings<GraphicSettings>();

			legacyFullscreen = FluentProvider.GetMessage(LegacyFullscreen);
			fullscreen = FluentProvider.GetMessage(Fullscreen);
			selectPreset = FluentProvider.GetMessage(SelectPreset);

			settingsLogic.RegisterSettingsPanel(panelID, label, InitPanel, ResetPanel);

			showOnDamage = FluentProvider.GetMessage(ShowOnDamage);
			alwaysShow = FluentProvider.GetMessage(AlwaysShow);

			automatic = FluentProvider.GetMessage(Automatic);
			manual = FluentProvider.GetMessage(Manual);
			disabled = FluentProvider.GetMessage(Disabled);
		}

		public static string GetAntiAliasingName(AntiAliasingMode mode)
		{
			switch (mode)
			{
				case AntiAliasingMode.Off:
					return FluentProvider.GetMessage(AntiAliasingOff);
				case AntiAliasingMode.VoxelSSAA:
					return FluentProvider.GetMessage(AntiAliasingVoxelSSAA);
				case AntiAliasingMode.FXAA:
					return FluentProvider.GetMessage(AntiAliasingFXAA);
				case AntiAliasingMode.SMAA:
					return FluentProvider.GetMessage(AntiAliasingSMAA);
				default:
					return mode.ToString();
			}
		}

		public static string GetAntiAliasingDescription(AntiAliasingMode mode)
		{
			switch (mode)
			{
				case AntiAliasingMode.Off:
					return FluentProvider.GetMessage(AntiAliasingOffDesc);
				case AntiAliasingMode.VoxelSSAA:
					return FluentProvider.GetMessage(AntiAliasingVoxelSSAADesc);
				case AntiAliasingMode.FXAA:
					return FluentProvider.GetMessage(AntiAliasingFXAADesc);
				case AntiAliasingMode.SMAA:
					return FluentProvider.GetMessage(AntiAliasingSMAADesc);
				default:
					return "";
			}
		}

		public static string GetSuperweaponTimerStyleName(SuperweaponTimerStyle style)
		{
			switch (style)
			{
				case SuperweaponTimerStyle.Circular:
					return FluentProvider.GetMessage(SuperweaponTimersCircular);
				case SuperweaponTimerStyle.Classic:
					return FluentProvider.GetMessage(SuperweaponTimersClassic);
				default:
					return style.ToString();
			}
		}

		public static string GetViewportSizeName(ModData modData, WorldViewport worldViewport)
		{
			switch (worldViewport)
			{
				case WorldViewport.Close:
					return FluentProvider.GetMessage(Close);
				case WorldViewport.Medium:
					return FluentProvider.GetMessage(Medium);
				case WorldViewport.Far:
					return FluentProvider.GetMessage(Far);
				case WorldViewport.Native:
					return FluentProvider.GetMessage(Furthest);
				default:
					return "";
			}
		}

		Func<bool> InitPanel(Widget panel)
		{
			var world = worldRenderer.World;
			var scrollPanel = panel.Get<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");

			SettingsUtils.BindCheckboxPref(panel, "CURSORDOUBLE_CHECKBOX", graphicSettings, "CursorDouble");
			SettingsUtils.BindCheckboxPref(panel, "VSYNC_CHECKBOX", graphicSettings, "VSync");
			SettingsUtils.BindCheckboxPref(panel, "FRAME_LIMIT_CHECKBOX", graphicSettings, "CapFramerate");
			SettingsUtils.BindCheckboxPref(panel, "FRAME_LIMIT_GAMESPEED_CHECKBOX", graphicSettings, "CapFramerateToGameFps");
			SettingsUtils.BindIntSliderPref(panel, "FRAME_LIMIT_SLIDER", graphicSettings, "MaxFramerate");
			SettingsUtils.BindCheckboxPref(panel, "PLAYER_STANCE_COLORS_CHECKBOX", gameSettings, "UsePlayerStanceColors");

			var cb = panel.Get<CheckboxWidget>("PLAYER_STANCE_COLORS_CHECKBOX");
			cb.IsChecked = () => gameSettings.UsePlayerStanceColors;
			cb.OnClick = () =>
			{
				gameSettings.UsePlayerStanceColors = cb.IsChecked() ^ true;
				Player.SetupRelationshipColors(world.Players, world.LocalPlayer, worldRenderer, false);
			};

			if (panel.GetOrNull<CheckboxWidget>("PAUSE_SHELLMAP_CHECKBOX") != null)
				SettingsUtils.BindCheckboxPref(panel, "PAUSE_SHELLMAP_CHECKBOX", gameSettings, "PauseShellmap");

			if (panel.GetOrNull<CheckboxWidget>("SMOOTH_SHROUD_CHECKBOX") != null)
				SettingsUtils.BindCheckboxPref(panel, "SMOOTH_SHROUD_CHECKBOX", graphicSettings, "SmoothShroud");

			var windowModeDropdown = panel.Get<DropDownButtonWidget>("MODE_DROPDOWN");
			windowModeDropdown.OnMouseDown = _ => ShowWindowModeDropdown(windowModeDropdown, graphicSettings, viewportSizes, scrollPanel);
			windowModeDropdown.GetText = () => graphicSettings.Mode == WindowMode.Windowed
				? FluentProvider.GetMessage(Windowed)
				: graphicSettings.Mode == WindowMode.Fullscreen ? legacyFullscreen : fullscreen;

			var displaySelectionDropDown = panel.Get<DropDownButtonWidget>("DISPLAY_SELECTION_DROPDOWN");
			displaySelectionDropDown.OnMouseDown = _ => ShowDisplaySelectionDropdown(displaySelectionDropDown, graphicSettings, viewportSizes, scrollPanel);
			var displaySelectionLabel = new CachedTransform<int, string>(i => FluentProvider.GetMessage(Display, "number", i + 1));
			displaySelectionDropDown.GetText = () => displaySelectionLabel.Update(graphicSettings.VideoDisplay);
			displaySelectionDropDown.IsDisabled = () => Game.Renderer.DisplayCount < 2;

			var glProfileLabel = new CachedTransform<GLProfile, string>(p => p.ToString());
			var glProfileDropdown = panel.Get<DropDownButtonWidget>("GL_PROFILE_DROPDOWN");
			var disableProfile = Game.Renderer.SupportedGLProfiles.Length < 2 && graphicSettings.GLProfile == GLProfile.Automatic;
			glProfileDropdown.OnMouseDown = _ => ShowGLProfileDropdown(glProfileDropdown, graphicSettings);
			glProfileDropdown.GetText = () => glProfileLabel.Update(graphicSettings.GLProfile);
			glProfileDropdown.IsDisabled = () => disableProfile;

			var displayControllerDropdown = panel.GetOrNull<DropDownButtonWidget>("DISPLAY_CONTROLLER_DROPDOWN");
			if (displayControllerDropdown != null)
			{
				var controllers = Game.Renderer.AvailableDisplayControllers;
				var autoLabel = FluentProvider.GetMessage(DisplayControllerAuto);
				var controllerFont = Game.Renderer.Fonts[displayControllerDropdown.Font];
				var controllerLabel = new CachedTransform<string, string>(
					id => WidgetUtils.TruncateText(
						string.IsNullOrEmpty(id)
							? autoLabel
							: controllers.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id,
						displayControllerDropdown.UsableWidth,
						controllerFont));
				displayControllerDropdown.OnMouseDown = _ => ShowDisplayControllerDropdown(displayControllerDropdown, controllers, autoLabel, graphicSettings);
				displayControllerDropdown.GetText = () => controllerLabel.Update(graphicSettings.DisplayController);
				displayControllerDropdown.IsDisabled = () => controllers.Length == 0 && string.IsNullOrEmpty(graphicSettings.DisplayController);
			}

			var antiAliasingDropdown = panel.GetOrNull<DropDownButtonWidget>("ANTIALIASING_DROPDOWN");
			if (antiAliasingDropdown != null)
			{
				var antiAliasingLabel = new CachedTransform<AntiAliasingMode, string>(GetAntiAliasingName);
				antiAliasingDropdown.OnMouseDown = _ => ShowAntiAliasingDropdown(antiAliasingDropdown, graphicSettings);
				antiAliasingDropdown.GetText = () => antiAliasingLabel.Update(graphicSettings.AntiAliasing);
			}

			var antiAliasingDesc = panel.GetOrNull<LabelWidget>("ANTIALIASING_DESC");
			if (antiAliasingDesc != null)
			{
				var descLabel = new CachedTransform<AntiAliasingMode, string>(GetAntiAliasingDescription);
				antiAliasingDesc.GetText = () => descLabel.Update(graphicSettings.AntiAliasing);
			}

			var statusBarsDropDown = panel.Get<DropDownButtonWidget>("STATUS_BAR_DROPDOWN");
			statusBarsDropDown.OnMouseDown = _ => ShowStatusBarsDropdown(statusBarsDropDown, gameSettings);
			statusBarsDropDown.GetText = () => gameSettings.StatusBars == StatusBarsType.Standard
				? FluentProvider.GetMessage(Standard)
				: gameSettings.StatusBars == StatusBarsType.DamageShow
					? showOnDamage
					: alwaysShow;

			var targetLinesDropDown = panel.Get<DropDownButtonWidget>("TARGET_LINES_DROPDOWN");
			targetLinesDropDown.OnMouseDown = _ => ShowTargetLinesDropdown(targetLinesDropDown, gameSettings);
			targetLinesDropDown.GetText = () => gameSettings.TargetLines == TargetLinesType.Automatic
				? automatic
				: gameSettings.TargetLines == TargetLinesType.Manual
					? manual
					: disabled;

			var superweaponTimersDropDown = panel.GetOrNull<DropDownButtonWidget>("SUPERWEAPON_TIMERS_DROPDOWN");
			if (superweaponTimersDropDown != null)
			{
				var superweaponTimersLabel = new CachedTransform<SuperweaponTimerStyle, string>(GetSuperweaponTimerStyleName);
				superweaponTimersDropDown.OnMouseDown = _ => ShowSuperweaponTimersDropdown(superweaponTimersDropDown, gameSettings);
				superweaponTimersDropDown.GetText = () => superweaponTimersLabel.Update(gameSettings.SuperweaponTimers);
			}

			var battlefieldCameraDropDown = panel.Get<DropDownButtonWidget>("BATTLEFIELD_CAMERA_DROPDOWN");
			var battlefieldCameraLabel = new CachedTransform<WorldViewport, string>(vs => GetViewportSizeName(modData, vs));
			battlefieldCameraDropDown.OnMouseDown = _ => ShowBattlefieldCameraDropdown(modData, battlefieldCameraDropDown, viewportSizes, graphicSettings);
			battlefieldCameraDropDown.GetText = () => battlefieldCameraLabel.Update(graphicSettings.ViewportDistance);

			BindTextNotificationPoolFilterSettings(panel, gameSettings);

			// Update vsync immediately
			var vsyncCheckbox = panel.Get<CheckboxWidget>("VSYNC_CHECKBOX");
			var vsyncOnClick = vsyncCheckbox.OnClick;
			vsyncCheckbox.OnClick = () =>
			{
				vsyncOnClick();
				Game.Renderer.SetVSyncEnabled(graphicSettings.VSync);
			};

			var uiScaleDropdown = panel.Get<DropDownButtonWidget>("UI_SCALE_DROPDOWN");
			var uiScaleLabel = new CachedTransform<float, string>(s => $"{(int)(100 * s)}%");
			uiScaleDropdown.OnMouseDown = _ => ShowUIScaleDropdown(uiScaleDropdown, graphicSettings);
			uiScaleDropdown.GetText = () => uiScaleLabel.Update(graphicSettings.UIScale);

			uiScaleDropdown.IsDisabled = () =>
			{
				var minRes = viewportSizes.MinEffectiveResolution;
				var nativeRes = Game.Renderer.NativeResolution;
				return nativeRes.Width < 1.25f * minRes.Width || nativeRes.Height < 1.25f * minRes.Height;
			};

			panel.Get("DISPLAY_SELECTION_CONTAINER").IsVisible = () => graphicSettings.Mode != WindowMode.Windowed;
			panel.Get("WINDOW_RESOLUTION_CONTAINER").IsVisible = () => graphicSettings.Mode == WindowMode.Windowed;
			var windowWidth = panel.Get<TextFieldWidget>("WINDOW_WIDTH");
			windowWidth.Text = graphicSettings.WindowedSize.X.ToString(NumberFormatInfo.CurrentInfo);

			var windowHeight = panel.Get<TextFieldWidget>("WINDOW_HEIGHT");
			windowHeight.Text = graphicSettings.WindowedSize.Y.ToString(NumberFormatInfo.CurrentInfo);

			void CommitWindowedSize(bool applyLive)
			{
				if (!int.TryParse(windowWidth.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var x) ||
					!int.TryParse(windowHeight.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var y))
				{
					windowWidth.Text = graphicSettings.WindowedSize.X.ToString(NumberFormatInfo.CurrentInfo);
					windowHeight.Text = graphicSettings.WindowedSize.Y.ToString(NumberFormatInfo.CurrentInfo);
					return;
				}

				var clamped = ClampWindowedSize(new int2(x, y), viewportSizes.MinEffectiveResolution);
				windowWidth.Text = clamped.X.ToString(NumberFormatInfo.CurrentInfo);
				windowHeight.Text = clamped.Y.ToString(NumberFormatInfo.CurrentInfo);

				if (graphicSettings.WindowedSize != clamped)
				{
					graphicSettings.WindowedSize = clamped;
					if (applyLive && graphicSettings.Mode == WindowMode.Windowed)
						ApplyDisplayModeLive(graphicSettings, viewportSizes, scrollPanel);
				}
			}

			windowWidth.OnEnterKey = _ => { CommitWindowedSize(true); return true; };
			windowWidth.OnLoseFocus = () => CommitWindowedSize(true);
			windowHeight.OnEnterKey = _ => { CommitWindowedSize(true); return true; };
			windowHeight.OnLoseFocus = () => CommitWindowedSize(true);

			var resolutionPresetDropdown = panel.GetOrNull<DropDownButtonWidget>("RESOLUTION_PRESET_DROPDOWN");
			if (resolutionPresetDropdown != null)
			{
				resolutionPresetDropdown.GetText = () =>
				{
					if (int.TryParse(windowWidth.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var w)
						&& int.TryParse(windowHeight.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var h)
						&& CommonResolutions.Contains(new Size(w, h)))
						return $"{w}x{h}";

					return selectPreset;
				};

				resolutionPresetDropdown.OnMouseDown = _ => ShowResolutionPresetDropdown(
					resolutionPresetDropdown, windowWidth, windowHeight, graphicSettings, viewportSizes, scrollPanel);
			}

			bool NeedsRestart() => RequiresRestart(
				graphicSettings,
				Game.Renderer.GLProfile,
				Game.Renderer.SupportedGLProfiles,
				Game.Renderer.ActiveDisplayController,
				Game.Renderer.AvailableDisplayControllers);

			var restartDesc = panel.Get("VIDEO_RESTART_REQUIRED_DESC");
			restartDesc.IsVisible = NeedsRestart;

			var frameLimitGamespeedCheckbox = panel.Get<CheckboxWidget>("FRAME_LIMIT_GAMESPEED_CHECKBOX");
			var frameLimitCheckbox = panel.Get<CheckboxWidget>("FRAME_LIMIT_CHECKBOX");
			var frameLimitLabel = new CachedTransform<int, string>(fps => FluentProvider.GetMessage(FrameLimiter, "fps", fps));
			frameLimitCheckbox.GetText = () => frameLimitLabel.Update(graphicSettings.MaxFramerate);
			frameLimitCheckbox.IsDisabled = () => graphicSettings.CapFramerateToGameFps;

			panel.Get<SliderWidget>("FRAME_LIMIT_SLIDER").IsDisabled = () => !frameLimitCheckbox.IsChecked() || frameLimitGamespeedCheckbox.IsChecked();

			SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);

			return () =>
			{
				CommitWindowedSize(true);
				return NeedsRestart();
			};
		}

		Action ResetPanel(Widget panel)
		{
			var defaultGameSettings = new GameSettings();
			var defaultGraphicSettings = new GraphicSettings();
			var scrollPanel = panel.Get<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			var windowWidth = panel.Get<TextFieldWidget>("WINDOW_WIDTH");
			var windowHeight = panel.Get<TextFieldWidget>("WINDOW_HEIGHT");
			return () =>
			{
				graphicSettings.VSync = defaultGraphicSettings.VSync;
				graphicSettings.CapFramerate = defaultGraphicSettings.CapFramerate;
				graphicSettings.MaxFramerate = defaultGraphicSettings.MaxFramerate;
				graphicSettings.CapFramerateToGameFps = defaultGraphicSettings.CapFramerateToGameFps;
				graphicSettings.GLProfile = defaultGraphicSettings.GLProfile;
				graphicSettings.DisplayController = defaultGraphicSettings.DisplayController;
				graphicSettings.Mode = defaultGraphicSettings.Mode;
				graphicSettings.VideoDisplay = defaultGraphicSettings.VideoDisplay;
				graphicSettings.WindowedSize = defaultGraphicSettings.WindowedSize;
				graphicSettings.FullscreenSize = defaultGraphicSettings.FullscreenSize;
				graphicSettings.CursorDouble = defaultGraphicSettings.CursorDouble;
				graphicSettings.ViewportDistance = defaultGraphicSettings.ViewportDistance;
				graphicSettings.SmoothShroud = defaultGraphicSettings.SmoothShroud;
				graphicSettings.AntiAliasing = defaultGraphicSettings.AntiAliasing;

				windowWidth.Text = graphicSettings.WindowedSize.X.ToString(NumberFormatInfo.CurrentInfo);
				windowHeight.Text = graphicSettings.WindowedSize.Y.ToString(NumberFormatInfo.CurrentInfo);

				Game.Renderer.SetVSyncEnabled(graphicSettings.VSync);

				if (graphicSettings.UIScale != defaultGraphicSettings.UIScale)
				{
					var oldScale = graphicSettings.UIScale;
					graphicSettings.UIScale = defaultGraphicSettings.UIScale;
					Game.Renderer.SetUIScale(defaultGraphicSettings.UIScale);
					Viewport.LastMousePos = int2.FromVector(Viewport.LastMousePos.ToVector2() * oldScale / graphicSettings.UIScale);
				}

				ApplyDisplayModeLive(graphicSettings, viewportSizes, scrollPanel);

				gameSettings.TextNotificationPoolFilters = defaultGameSettings.TextNotificationPoolFilters;
				gameSettings.SuperweaponTimers = defaultGameSettings.SuperweaponTimers;
			};
		}

		public static float ClampUIScale(float requestedScale, Size nativeResolution, Size minEffectiveResolution)
		{
			if (!float.IsFinite(requestedScale) || requestedScale <= 0f)
				requestedScale = 1f;

			var minW = Math.Max(1, minEffectiveResolution.Width);
			var minH = Math.Max(1, minEffectiveResolution.Height);
			var maxScale = Math.Min(nativeResolution.Width / (float)minW, nativeResolution.Height / (float)minH);
			if (requestedScale <= maxScale)
				return requestedScale;

			var best = 1f;
			foreach (var preset in UIScalePresets)
				if (preset <= maxScale)
					best = preset;

			return best;
		}

		public static int2 ClampWindowedSize(int2 requestedSize, Size minEffectiveResolution)
		{
			var minWidth = Math.Max(640, minEffectiveResolution.Width);
			var minHeight = Math.Max(480, minEffectiveResolution.Height);
			return new int2(
				Math.Clamp(requestedSize.X, minWidth, 16384),
				Math.Clamp(requestedSize.Y, minHeight, 16384));
		}

		public static bool RequiresRestart(
			GraphicSettings graphicSettings,
			GLProfile activeProfile,
			GLProfile[] supportedProfiles,
			string activeDisplayController,
			DisplayController[] availableControllers)
		{
			var effectiveRequestedProfile = graphicSettings.GLProfile == GLProfile.Automatic
				? (supportedProfiles != null && supportedProfiles.Length > 0 ? supportedProfiles[0] : activeProfile)
				: graphicSettings.GLProfile;
			if (effectiveRequestedProfile != activeProfile)
				return true;

			var defaultControllerId = availableControllers != null && availableControllers.Length > 0
				? availableControllers[0].Id
				: activeDisplayController;
			var effectiveRequestedController = string.IsNullOrEmpty(graphicSettings.DisplayController)
				? defaultControllerId
				: graphicSettings.DisplayController;
			if (!string.IsNullOrEmpty(effectiveRequestedController) &&
				!string.Equals(effectiveRequestedController, activeDisplayController, StringComparison.OrdinalIgnoreCase))
				return true;

			return false;
		}

		static void ApplyDisplayModeLive(GraphicSettings graphicSettings, WorldViewportSizes viewportSizes, ScrollPanelWidget scrollPanel)
		{
			Game.RunAfterTick(() =>
			{
				if (Game.Renderer == null)
					return;

				if (!Game.Renderer.SetDisplayMode(
					graphicSettings.Mode,
					graphicSettings.WindowedSize,
					graphicSettings.FullscreenSize,
					graphicSettings.VideoDisplay))
					return;

				var clampedScale = ClampUIScale(
					graphicSettings.UIScale,
					Game.Renderer.NativeResolution,
					viewportSizes.MinEffectiveResolution);
				if (Math.Abs(clampedScale - graphicSettings.UIScale) > 0.001f)
				{
					var oldScale = graphicSettings.UIScale;
					graphicSettings.UIScale = clampedScale;
					Game.Renderer.SetUIScale(clampedScale);
					Viewport.LastMousePos = int2.FromVector(Viewport.LastMousePos.ToVector2() * oldScale / clampedScale);
				}

				Ui.RecalculateLayout();

				if (scrollPanel != null && scrollPanel.Parent != null)
					SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);

				Game.Settings.Save();
			});
		}

		static void ShowWindowModeDropdown(
			DropDownButtonWidget dropdown,
			GraphicSettings graphicSettings,
			WorldViewportSizes viewportSizes,
			ScrollPanelWidget scrollPanel)
		{
			var options = new Dictionary<string, WindowMode>()
			{
				{ FluentProvider.GetMessage(Fullscreen), WindowMode.PseudoFullscreen },
				{ FluentProvider.GetMessage(LegacyFullscreen), WindowMode.Fullscreen },
				{ FluentProvider.GetMessage(Windowed), WindowMode.Windowed },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.Mode == options[o],
					() =>
					{
						var selectedMode = options[o];
						if (graphicSettings.Mode == selectedMode)
							return;

						graphicSettings.Mode = selectedMode;
						SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);
						ApplyDisplayModeLive(graphicSettings, viewportSizes, scrollPanel);
					});

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		public static void BindTextNotificationPoolFilterSettings(Widget panel, GameSettings gameSettings)
		{
			void ToggleFilterFlag(TextNotificationPoolFilters f)
			{
				gameSettings.TextNotificationPoolFilters ^= f;
				gameSettings.Save();
			}

			var feedbackCheckbox = panel.GetOrNull<CheckboxWidget>("UI_FEEDBACK_CHECKBOX");
			if (feedbackCheckbox != null)
			{
				feedbackCheckbox.IsChecked = () => gameSettings.TextNotificationPoolFilters.HasFlag(TextNotificationPoolFilters.Feedback);
				feedbackCheckbox.OnClick = () => ToggleFilterFlag(TextNotificationPoolFilters.Feedback);
			}

			var transientsCheckbox = panel.GetOrNull<CheckboxWidget>("TRANSIENTS_CHECKBOX");
			if (transientsCheckbox != null)
			{
				transientsCheckbox.IsChecked = () => gameSettings.TextNotificationPoolFilters.HasFlag(TextNotificationPoolFilters.Transients);
				transientsCheckbox.OnClick = () => ToggleFilterFlag(TextNotificationPoolFilters.Transients);
			}
		}

		static void ShowStatusBarsDropdown(DropDownButtonWidget dropdown, GameSettings gameSettings)
		{
			var options = new Dictionary<string, StatusBarsType>()
			{
				{ FluentProvider.GetMessage(Standard), StatusBarsType.Standard },
				{ FluentProvider.GetMessage(ShowOnDamage), StatusBarsType.DamageShow },
				{ FluentProvider.GetMessage(AlwaysShow), StatusBarsType.AlwaysShow },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => gameSettings.StatusBars == options[o],
					() => gameSettings.StatusBars = options[o]);

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		static void ShowDisplaySelectionDropdown(
			DropDownButtonWidget dropdown,
			GraphicSettings graphicSettings,
			WorldViewportSizes viewportSizes,
			ScrollPanelWidget scrollPanel)
		{
			ScrollItemWidget SetupItem(int o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.VideoDisplay == o,
					() =>
					{
						if (graphicSettings.VideoDisplay == o)
							return;

						graphicSettings.VideoDisplay = o;
						ApplyDisplayModeLive(graphicSettings, viewportSizes, scrollPanel);
					});

				var label = $"Display {o + 1}";
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, Enumerable.Range(0, Game.Renderer.DisplayCount), SetupItem);
		}

		static void ShowResolutionPresetDropdown(
			DropDownButtonWidget dropdown,
			TextFieldWidget windowWidth,
			TextFieldWidget windowHeight,
			GraphicSettings graphicSettings,
			WorldViewportSizes viewportSizes,
			ScrollPanelWidget scrollPanel)
		{
			var sortedModes = CommonResolutions
				.OrderBy(res => res.Width)
					.ThenBy(res => res.Height)
				.ToArray();

			ScrollItemWidget SetupItem(Size resolution, ScrollItemWidget itemTemplate)
			{
				var currentWidth = int.TryParse(windowWidth.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var w) ? w : 0;
				var currentHeight = int.TryParse(windowHeight.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var h) ? h : 0;

				var item = ScrollItemWidget.Setup(itemTemplate,
					() => currentWidth == resolution.Width && currentHeight == resolution.Height,
					() =>
					{
						var clamped = ClampWindowedSize(new int2(resolution.Width, resolution.Height), viewportSizes.MinEffectiveResolution);
						windowWidth.Text = clamped.X.ToString(NumberFormatInfo.CurrentInfo);
						windowHeight.Text = clamped.Y.ToString(NumberFormatInfo.CurrentInfo);
						graphicSettings.WindowedSize = clamped;
						if (graphicSettings.Mode == WindowMode.Windowed)
							ApplyDisplayModeLive(graphicSettings, viewportSizes, scrollPanel);
					});

				var label = $"{resolution.Width}x{resolution.Height}";
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 300, sortedModes, SetupItem);
		}

		static void ShowGLProfileDropdown(DropDownButtonWidget dropdown, GraphicSettings graphicSettings)
		{
			ScrollItemWidget SetupItem(GLProfile o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.GLProfile == o,
					() => graphicSettings.GLProfile = o);

				var label = o.ToString();
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var profiles = new[] { GLProfile.Automatic }.Concat(Game.Renderer.SupportedGLProfiles);
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, profiles, SetupItem);
		}

		static void ShowDisplayControllerDropdown(
			DropDownButtonWidget dropdown,
			DisplayController[] controllers,
			string autoLabel,
			GraphicSettings graphicSettings)
		{
			var options = new List<(string Id, string Label)> { (null, autoLabel) };
			foreach (var controller in controllers)
				options.Add((controller.Id, controller.Name));

			ScrollItemWidget SetupItem((string Id, string Label) o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => string.IsNullOrEmpty(o.Id)
						? string.IsNullOrEmpty(graphicSettings.DisplayController)
						: string.Equals(graphicSettings.DisplayController, o.Id, StringComparison.OrdinalIgnoreCase),
					() => graphicSettings.DisplayController = o.Id);

				var labelWidget = item.Get<LabelWidget>("LABEL");
				var font = Game.Renderer.Fonts[labelWidget.Font];
				var label = WidgetUtils.TruncateText(o.Label, labelWidget.Bounds.Width, font);
				labelWidget.GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options, SetupItem);
		}

		static void ShowAntiAliasingDropdown(DropDownButtonWidget dropdown, GraphicSettings graphicSettings)
		{
			var modes = new[]
			{
				AntiAliasingMode.Off,
				AntiAliasingMode.VoxelSSAA,
				AntiAliasingMode.FXAA,
				AntiAliasingMode.SMAA
			};

			ScrollItemWidget SetupItem(AntiAliasingMode mode, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.AntiAliasing == mode,
					() => graphicSettings.AntiAliasing = mode);

				var label = GetAntiAliasingName(mode);
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, modes, SetupItem);
		}

		static void ShowSuperweaponTimersDropdown(DropDownButtonWidget dropdown, GameSettings gameSettings)
		{
			var styles = new[]
			{
				SuperweaponTimerStyle.Circular,
				SuperweaponTimerStyle.Classic
			};

			ScrollItemWidget SetupItem(SuperweaponTimerStyle style, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => gameSettings.SuperweaponTimers == style,
					() => gameSettings.SuperweaponTimers = style);

				var label = GetSuperweaponTimerStyleName(style);
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, styles, SetupItem);
		}

		static void ShowTargetLinesDropdown(DropDownButtonWidget dropdown, GameSettings gameSettings)
		{
			var options = new Dictionary<string, TargetLinesType>()
			{
				{ FluentProvider.GetMessage(Automatic), TargetLinesType.Automatic },
				{ FluentProvider.GetMessage(Manual), TargetLinesType.Manual },
				{ FluentProvider.GetMessage(Disabled), TargetLinesType.Disabled },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => gameSettings.TargetLines == options[o],
					() => gameSettings.TargetLines = options[o]);

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		public static void ShowBattlefieldCameraDropdown(ModData modData, DropDownButtonWidget dropdown,
			WorldViewportSizes viewportSizes, GraphicSettings graphicSettings)
		{
			ScrollItemWidget SetupItem(WorldViewport o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.ViewportDistance == o,
					() => graphicSettings.ViewportDistance = o);

				var label = GetViewportSizeName(modData, o);
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var windowHeight = Game.Renderer.SurfaceSize.Height;

			var validSizes = new List<WorldViewport>() { WorldViewport.Close };
			if (viewportSizes.GetSizeRange(WorldViewport.Medium).X < windowHeight)
				validSizes.Add(WorldViewport.Medium);

			var farRange = viewportSizes.GetSizeRange(WorldViewport.Far);
			if (farRange.X < windowHeight)
				validSizes.Add(WorldViewport.Far);

			if (viewportSizes.AllowNativeZoom && farRange.Y < windowHeight)
				validSizes.Add(WorldViewport.Native);

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, validSizes, SetupItem);
		}

		public static void ShowUIScaleDropdown(DropDownButtonWidget dropdown, GraphicSettings graphicSettings)
		{
			ScrollItemWidget SetupItem(float o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => graphicSettings.UIScale == o,
					() =>
					{
						Game.RunAfterTick(() =>
						{
							var oldScale = graphicSettings.UIScale;
							graphicSettings.UIScale = o;

							Game.Renderer.SetUIScale(o);
							Ui.RecalculateLayout();
							Viewport.LastMousePos = int2.FromVector(Viewport.LastMousePos.ToVector2() * oldScale / graphicSettings.UIScale);
							Game.Settings.Save();
						});
					});

				var label = $"{(int)(100 * o)}%";
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var viewportSizes = Game.ModData.GetOrCreate<WorldViewportSizes>();
			var maxScales = Game.Renderer.NativeResolution.ToVector2() / viewportSizes.MinEffectiveResolution.ToVector2();
			var maxScale = Math.Min(maxScales.X, maxScales.Y);

			var validScales = UIScalePresets.Where(x => x <= maxScale);
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, validScales, SetupItem);
		}
	}
}

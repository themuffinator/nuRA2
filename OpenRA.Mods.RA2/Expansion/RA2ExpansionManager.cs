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
using System.Linq;
using OpenRA.Mods.RA2.FileSystem;

namespace OpenRA.Mods.RA2.Expansion
{
	public static class RA2ExpansionManager
	{
		public const string BaseModId = "ra2";
		public const string YurisRevengeModId = "yr";

		static bool suppressStartupRedirect;
		static bool switchPending;

		public static bool IsYurisRevenge(ModData modData)
		{
			if (modData == null)
				return false;

			if (modData.FileSystemLoader is RA2FileSystemLoader loader && loader.IsYurisRevenge)
				return true;

			return string.Equals(modData.Manifest?.Id, YurisRevengeModId, StringComparison.OrdinalIgnoreCase);
		}

		public static bool IsYurisRevengeInstalled(ModData modData)
		{
			return modData?.FileSystemLoader is RA2FileSystemLoader loader && loader.IsYurisRevengeAvailable;
		}

		public static bool CanSwitchToYurisRevenge(ModData modData)
		{
			return IsYurisRevengeInstalled(modData)
				&& Game.Mods != null
				&& Game.Mods.ContainsKey(YurisRevengeModId);
		}

		public static bool CanSwitchToBaseGame()
		{
			return Game.Mods != null && Game.Mods.ContainsKey(BaseModId);
		}

		public static string NormalizeMode(string mode)
		{
			return string.Equals(mode, YurisRevengeModId, StringComparison.OrdinalIgnoreCase)
				? YurisRevengeModId
				: BaseModId;
		}

		public static string GetPreferredMode(ModData modData)
		{
			if (modData == null || Game.Settings == null)
				return BaseModId;

			var settings = modData.GetSettings<RA2ExpansionSettings>();
			return NormalizeMode(settings.ActiveMode);
		}

		public static void SavePreferredMode(ModData modData, bool enableYurisRevenge)
		{
			if (modData == null || Game.Settings == null)
				return;

			var settings = modData.GetSettings<RA2ExpansionSettings>();
			settings.ActiveMode = enableYurisRevenge ? YurisRevengeModId : BaseModId;
			settings.Save();
		}

		public static bool SwitchMode(ModData currentModData, bool enableYurisRevenge, bool persistPreference = true, Action onBeforeSwitch = null)
		{
			if (switchPending || currentModData == null || Game.Mods == null)
				return false;

			var currentlyYr = IsYurisRevenge(currentModData);
			if (currentlyYr == enableYurisRevenge)
				return false;

			if (enableYurisRevenge && !CanSwitchToYurisRevenge(currentModData))
				return false;

			var targetId = enableYurisRevenge ? YurisRevengeModId : BaseModId;
			if (!Game.Mods.TryGetValue(targetId, out var targetManifest))
				return false;

			if (persistPreference)
				SavePreferredMode(currentModData, enableYurisRevenge);

			suppressStartupRedirect = true;
			switchPending = true;
			Game.RunAfterTick(() =>
			{
				try
				{
					onBeforeSwitch?.Invoke();
					Game.InitializeMod(targetManifest, Arguments.Empty);
				}
				finally
				{
					switchPending = false;
				}
			});
			return true;
		}

		static Arguments ForwardCommandLineArguments()
		{
			try
			{
				var raw = Environment.GetCommandLineArgs();
				if (raw.Length <= 1)
					return Arguments.Empty;

				var forwarded = raw.Skip(1)
					.Where(a => !a.StartsWith("Game.Mod=", StringComparison.OrdinalIgnoreCase))
					.ToArray();
				return forwarded.Length > 0 ? new Arguments(forwarded) : Arguments.Empty;
			}
			catch
			{
				return Arguments.Empty;
			}
		}

		public static bool TryRedirectOnStartup(ModData modData)
		{
			if (modData == null || Game.Mods == null)
				return false;

			var currentlyYr = IsYurisRevenge(modData);

			// Always fall back to base Red Alert 2 if YR was requested without retail YR archives installed.
			if (currentlyYr && !IsYurisRevengeInstalled(modData))
			{
				suppressStartupRedirect = false;
				Log.Write("debug", "nuRA2 Yuri's Revenge retail archives (ra2md.mix, langmd.mix) not found; falling back to base Red Alert 2.");
				SavePreferredMode(modData, enableYurisRevenge: false);
				if (Game.Mods.TryGetValue(BaseModId, out var baseManifest))
				{
					Game.InitializeMod(baseManifest, ForwardCommandLineArguments());
					return true;
				}

				return false;
			}

			if (suppressStartupRedirect)
			{
				suppressStartupRedirect = false;
				return false;
			}

			// Do not redirect away from explicit launch actions (maps, replays, direct connect, URIs, benchmarks).
			if (HasExplicitLaunchActionArgument())
				return false;

			// If launching the unified 'ra2' entry point while the user's saved toggle is Yuri's Revenge,
			// boot seamlessly into Yuri's Revenge when YR retail files are present.
			if (!currentlyYr
				&& string.Equals(GetPreferredMode(modData), YurisRevengeModId, StringComparison.OrdinalIgnoreCase)
				&& CanSwitchToYurisRevenge(modData)
				&& Game.Mods.TryGetValue(YurisRevengeModId, out var yrManifest))
			{
				suppressStartupRedirect = true;
				Game.InitializeMod(yrManifest, ForwardCommandLineArguments());
				return true;
			}

			return false;
		}

		static bool HasExplicitLaunchActionArgument()
		{
			try
			{
				return Environment.GetCommandLineArgs().Any(arg =>
					arg.StartsWith("Launch.Map=", StringComparison.OrdinalIgnoreCase)
					|| arg.StartsWith("Launch.Replay=", StringComparison.OrdinalIgnoreCase)
					|| arg.StartsWith("Launch.Connect=", StringComparison.OrdinalIgnoreCase)
					|| arg.StartsWith("Launch.URI=", StringComparison.OrdinalIgnoreCase)
					|| arg.StartsWith("Launch.Benchmark=", StringComparison.OrdinalIgnoreCase));
			}
			catch
			{
				return false;
			}
		}
	}
}

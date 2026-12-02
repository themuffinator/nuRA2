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

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Radar;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class RA2RadarDisplayLogic : ChromeLogic
	{
		[ObjectCreator.UseCtor]
		public RA2RadarDisplayLogic(Widget widget, World world)
		{
			var radarEnabled = false;
			var hasOfflineRadar = false;
			var cachedRadarEnabled = false;
			var blockColor = Color.Transparent;
			var radar = widget.Get<RadarWidget>("RADAR_MINIMAP");
			radar.IsEnabled = () => radarEnabled;

			var ticker = widget.Get<LogicTickerWidget>("RADAR_TICKER");
			ticker.OnTick = () =>
			{
				var renderPlayer = world.RenderPlayer;
				if (renderPlayer == null)
				{
					radarEnabled = true;
					hasOfflineRadar = false;
					cachedRadarEnabled = true;
					return;
				}

				var devMode = renderPlayer.PlayerActor.TraitOrDefault<DeveloperMode>();
				var anyOwnedRadar = false;
				var activeRadar = devMode != null && devMode.DisableShroud;
				foreach (var tp in world.ActorsWithTrait<ProvidesRadar>())
				{
					if (tp.Actor.Owner != renderPlayer)
						continue;

					anyOwnedRadar = true;
					if (!tp.Trait.IsTraitDisabled)
					{
						activeRadar = true;
						break;
					}
				}

				radarEnabled = activeRadar;
				hasOfflineRadar = anyOwnedRadar && !radarEnabled;

				if (radarEnabled != cachedRadarEnabled)
					Game.Sound.PlayNotification(world.Map.Rules, null, "Sounds", radarEnabled ? radar.SoundUp : radar.SoundDown, null);
				cachedRadarEnabled = radarEnabled;
			};

			var staticOverlay = widget.GetOrNull<RadarStaticOverlayWidget>("RADAR_OFFLINE_STATIC");
			if (staticOverlay != null)
				staticOverlay.IsVisible = () => hasOfflineRadar;

			var block = widget.GetOrNull<ColorBlockWidget>("RADAR_FADETOBLACK");
			if (block != null)
			{
				radar.Animating = x => blockColor = Color.FromArgb((int)(255 * x), Color.Black);
				block.IsVisible = () => blockColor.A != 0 && !hasOfflineRadar;
				block.GetColor = () => blockColor;
			}
		}
	}
}

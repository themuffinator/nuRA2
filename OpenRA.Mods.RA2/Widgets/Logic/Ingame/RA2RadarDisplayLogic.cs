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

using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Radar;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class RA2RadarDisplayLogic : ChromeLogic
	{
		readonly World world;
		readonly RA2CampaignRuntime campaignRuntime;
		readonly VideoPlayerWidget radarPlayer;

		bool playingMovie;
		bool playingRadarMovie;
		bool musicPausedForCampaignVideo;
		float? cachedSoundVolumeModifier;
		bool pausedGameForRadarMovie;
		bool cachedWorldPaused;

		[ObjectCreator.UseCtor]
		public RA2RadarDisplayLogic(Widget widget, World world)
		{
			this.world = world;

			var radarEnabled = false;
			var hasOfflineRadar = false;
			var cachedRadarEnabled = false;
			var blockColor = Color.Transparent;
			var radar = widget.Get<RadarWidget>("RADAR_MINIMAP");
			radar.IsEnabled = () => radarEnabled;

			campaignRuntime = world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			radarPlayer = widget.GetOrNull<VideoPlayerWidget>("PLAYER");
			if (radarPlayer != null)
				radarPlayer.IsVisible = () => playingRadarMovie && radarPlayer.Video != null;
			radar.IsInputBlocked = () => playingRadarMovie && radarPlayer?.Video != null;

			world.GameOver += OnGameOver;

			var ticker = widget.Get<LogicTickerWidget>("RADAR_TICKER");
			ticker.OnTick = () =>
			{
				// Dequeue and play any pending campaign fullscreen (Action 10) or sidebar radar (Action 100/117) movie
				if (!playingMovie && !world.IsGameOver && campaignRuntime != null
					&& campaignRuntime.TryDequeueMovie(out var movieRequest))
				{
					StartCampaignMovie(movieRequest);
				}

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
				var activeRadar = (devMode != null && devMode.DisableShroud)
					|| (campaignRuntime != null && campaignRuntime.HasFreeRadar);
				if (!activeRadar)
				{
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
				}

				var radarBlackout = campaignRuntime != null && campaignRuntime.RadarBlackoutTicks > 0;
				radarEnabled = activeRadar && !radarBlackout;
				hasOfflineRadar = (anyOwnedRadar || radarBlackout) && !radarEnabled;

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

		void StartCampaignMovie(CampaignMovieRequest request)
		{
			if (string.IsNullOrEmpty(request.MoviePath) || Game.ModData?.DefaultFileSystem.Exists(request.MoviePath) != true)
			{
				OnSingleMovieCompleted();
				return;
			}

			if (!request.Fullscreen && radarPlayer == null)
			{
				OnSingleMovieCompleted();
				return;
			}

			BeginCampaignVideoSession();

			if (request.Fullscreen)
			{
				playingMovie = true;
				playingRadarMovie = false;
				if (campaignRuntime != null)
					campaignRuntime.SetCampaignVideoAudioState(fullscreen: true, radar: false);
				else
					Game.Sound.SoundVolumeModifier = 0f;
				Media.PlayFMVFullscreen(world, request.MoviePath, OnSingleMovieCompleted, resumeMusicOnComplete: false);
				return;
			}

			playingMovie = true;
			playingRadarMovie = true;

			// Match retail RA2/YR FUN_005BF580: cut/pause music and duck world SFX to -12 dB (0x2000 on logarithmic curve = 0.25 linear)
			if (campaignRuntime != null)
				campaignRuntime.SetCampaignVideoAudioState(fullscreen: false, radar: true);
			else
				Game.Sound.SoundVolumeModifier = (cachedSoundVolumeModifier ?? 1f) * 0.25f;

			if (request.PauseGame && !pausedGameForRadarMovie)
			{
				cachedWorldPaused = world.Paused;
				pausedGameForRadarMovie = true;
				campaignRuntime?.SetVideoPauseInputLocked(true);
				world.SetPauseState(true);
			}

			radarPlayer.LoadAndPlayAsync(request.MoviePath, OnSingleMovieCompleted);
		}

		void BeginCampaignVideoSession()
		{
			campaignRuntime?.NotifyVideoStarted();

			cachedSoundVolumeModifier ??= Game.Sound.SoundVolumeModifier;

			if (!musicPausedForCampaignVideo && Game.Sound.MusicPlaying)
			{
				musicPausedForCampaignVideo = true;
				Game.Sound.PauseMusic();
			}
		}

		void OnSingleMovieCompleted()
		{
			playingMovie = false;
			playingRadarMovie = false;

			if (pausedGameForRadarMovie)
			{
				pausedGameForRadarMovie = false;
				campaignRuntime?.SetVideoPauseInputLocked(false);
				if (!world.Disposing)
					world.SetPauseState(cachedWorldPaused);
			}

			if (world.Disposing || world.IsGameOver)
			{
				EndCampaignVideoSession(resumeMusic: false);
				return;
			}

			// Chain any back-to-back queued campaign movies without briefly resuming music in between
			if (campaignRuntime != null && campaignRuntime.TryDequeueMovie(out var next))
			{
				StartCampaignMovie(next);
				return;
			}

			EndCampaignVideoSession(resumeMusic: true);
		}

		void EndCampaignVideoSession(bool resumeMusic)
		{
			if (campaignRuntime == null && cachedSoundVolumeModifier.HasValue)
				Game.Sound.SoundVolumeModifier = cachedSoundVolumeModifier.Value;
			cachedSoundVolumeModifier = null;

			string pendingTheme = null;
			var hasPendingTheme = campaignRuntime != null
				&& campaignRuntime.NotifyVideoFinishedAndConsumePendingTheme(out pendingTheme);

			var shouldResume = resumeMusic && musicPausedForCampaignVideo;
			musicPausedForCampaignVideo = false;

			if (resumeMusic && !world.Disposing && !world.IsGameOver)
			{
				if (hasPendingTheme)
					campaignRuntime.TryPlayMissionTheme(pendingTheme);
				else if (shouldResume)
					Game.Sound.PlayMusic();
			}
		}

		void OnGameOver()
		{
			if (playingRadarMovie)
				radarPlayer?.CloseVideo();

			playingMovie = false;
			playingRadarMovie = false;

			if (pausedGameForRadarMovie)
			{
				pausedGameForRadarMovie = false;
				campaignRuntime?.SetVideoPauseInputLocked(false);
				if (!world.Disposing)
					world.SetPauseState(cachedWorldPaused);
			}

			EndCampaignVideoSession(resumeMusic: false);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				world.GameOver -= OnGameOver;

				if (playingRadarMovie)
					radarPlayer?.CloseVideo();

				playingMovie = false;
				playingRadarMovie = false;

				if (pausedGameForRadarMovie)
				{
					pausedGameForRadarMovie = false;
					if (!world.Disposing)
						world.SetPauseState(cachedWorldPaused);
				}

				EndCampaignVideoSession(resumeMusic: false);
			}

			base.Dispose(disposing);
		}
	}
}

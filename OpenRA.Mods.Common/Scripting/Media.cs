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
using System.IO;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Scripting
{
	public static class Media
	{
		public static void PlayFMVFullscreen(World w, string videoFileName, Action onComplete)
		{
			PlayFMVFullscreen(w, videoFileName, onComplete, true);
		}

		public static void PlayFMVFullscreen(World w, string videoFileName, Action onComplete, bool resumeMusicOnComplete)
		{
			// Cut/pause music and mute world sounds before loading the FMV so no audio bleeds during decode
			var oldModifier = Game.Sound.SoundVolumeModifier;
			Game.Sound.SoundVolumeModifier = 0f;

			var musicWasPlaying = Game.Sound.MusicPlaying;
			if (musicWasPlaying)
			{
				if (!resumeMusicOnComplete)
					Game.Sound.StopMusic();
				else
					Game.Sound.PauseMusic();
			}

			var wasPaused = w.Paused;
			w.SetPauseState(true);

			var playerRoot = Game.OpenWindow(w, "FMVPLAYER");
			var player = playerRoot.Get<VideoPlayerWidget>("PLAYER");

			var restored = false;
			void RestoreState(bool closeWindow)
			{
				if (restored)
					return;

				restored = true;
				player.OnRemoved = null;
				player.CloseVideo();
				if (resumeMusicOnComplete && musicWasPlaying && !w.Disposing && !w.IsGameOver)
					Game.Sound.PlayMusic();

				if (closeWindow)
					Ui.CloseWindow();

				Game.Sound.SoundVolumeModifier = oldModifier;
				if (!w.Disposing)
					w.SetPauseState(wasPaused);

				onComplete?.Invoke();
			}

			try
			{
				player.DrawBackdrop = true;
				player.SkipOnSpace = true;
				player.SkipOnMouseClick = true;
				player.LoadAndPlay(videoFileName);
			}
			catch (FileNotFoundException)
			{
				RestoreState(true);
				return;
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"{nameof(Media)}.{nameof(PlayFMVFullscreen)}: Failed to open '{videoFileName}': {ex.Message}");
				RestoreState(true);
				return;
			}

			if (player.Video == null)
			{
				RestoreState(true);
				return;
			}

			player.OnRemoved = () => RestoreState(false);
			player.PlayThen(() => RestoreState(true));
		}

		public static void PlayFMVInRadar(string videoFileName, Action onComplete)
		{
			var player = Ui.Root.GetOrNull<VideoPlayerWidget>("PLAYER");
			if (player == null)
			{
				onComplete?.Invoke();
				return;
			}

			var oldModifier = Game.Sound.SoundVolumeModifier;
			Game.Sound.SoundVolumeModifier = oldModifier * 0.5f;

			var musicWasPlaying = Game.Sound.MusicPlaying;
			if (musicWasPlaying)
				Game.Sound.PauseMusic();

			var restored = false;
			void Restore()
			{
				if (restored)
					return;

				restored = true;
				Game.Sound.SoundVolumeModifier = oldModifier;
				if (musicWasPlaying)
					Game.Sound.PlayMusic();
			}

			var prevOnRemoved = player.OnRemoved;
			player.OnRemoved = () =>
			{
				Restore();
				prevOnRemoved?.Invoke();
			};

			player.DrawBackdrop = true;
			player.LoadAndPlayAsync(videoFileName, () =>
			{
				player.OnRemoved = prevOnRemoved;
				Restore();
				onComplete?.Invoke();
			});
		}
	}
}

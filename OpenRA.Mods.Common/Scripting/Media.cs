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
			var playerRoot = Game.OpenWindow(w, "FMVPLAYER");
			var player = playerRoot.Get<VideoPlayerWidget>("PLAYER");

			try
			{
				player.DrawBackdrop = true;
				player.SkipOnSpace = true;
				player.SkipOnMouseClick = true;
				player.LoadAndPlay(videoFileName);
			}
			catch (FileNotFoundException)
			{
				Ui.CloseWindow();
				onComplete?.Invoke();
				return;
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"{nameof(Media)}.{nameof(PlayFMVFullscreen)}: Failed to open '{videoFileName}': {ex.Message}");
				Ui.CloseWindow();
				onComplete?.Invoke();
				return;
			}

			if (player.Video == null)
			{
				Ui.CloseWindow();
				onComplete?.Invoke();
				return;
			}

			var wasPaused = w.Paused;
			w.SetPauseState(true);

			// Mute world sounds while preserving FMV audio track volume
			var oldModifier = Game.Sound.SoundVolumeModifier;
			Game.Sound.SoundVolumeModifier = 0f;

			// Stop music while fmv plays
			var music = Game.Sound.MusicPlaying;
			if (music)
				Game.Sound.PauseMusic();

			var restored = false;
			void RestoreState(bool closeWindow)
			{
				if (restored)
					return;

				restored = true;
				player.OnRemoved = null;
				player.CloseVideo();
				if (music)
					Game.Sound.PlayMusic();

				if (closeWindow)
					Ui.CloseWindow();

				Game.Sound.SoundVolumeModifier = oldModifier;
				if (!w.Disposing)
					w.SetPauseState(wasPaused);

				onComplete?.Invoke();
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

			player.DrawBackdrop = true;
			player.LoadAndPlayAsync(videoFileName, onComplete);
		}
	}
}

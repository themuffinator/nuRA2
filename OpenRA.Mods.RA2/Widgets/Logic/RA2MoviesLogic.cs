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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.FileSystem;
using OpenRA.Video;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public class RA2MoviesLogic : ChromeLogic
	{
		[FluentReference]
		const string HeaderIntro = "label-ra2-movies-header-intro";

		[FluentReference]
		const string HeaderAllied = "label-ra2-movies-header-allied";

		[FluentReference]
		const string HeaderSoviet = "label-ra2-movies-header-soviet";

		[FluentReference]
		const string HeaderYr = "label-ra2-movies-header-yr";

		[FluentReference]
		const string HeaderPlayableVideos = "label-ra2-movies-header-playable";

		[FluentReference]
		const string HeaderMissingArchives = "label-ra2-movies-header-missing";

		[FluentReference]
		const string MovieWestwoodLogoTitle = "label-ra2-movie-westwood-logo-title";

		[FluentReference]
		const string MovieWestwoodLogoDesc = "label-ra2-movie-westwood-logo-desc";

		[FluentReference]
		const string MovieEaWestwoodLogoTitle = "label-ra2-movie-ea-westwood-logo-title";

		[FluentReference]
		const string MovieEaWestwoodLogoDesc = "label-ra2-movie-ea-westwood-logo-desc";

		[FluentReference]
		const string MovieIntroTitle = "label-ra2-movie-intro-title";

		[FluentReference]
		const string MovieIntroDesc = "label-ra2-movie-intro-desc";

		[FluentReference]
		const string MovieYrIntroTitle = "label-ra2-movie-yr-intro-title";

		[FluentReference]
		const string MovieYrIntroDesc = "label-ra2-movie-yr-intro-desc";

		[FluentReference]
		const string MovieTrailerTitle = "label-ra2-movie-trailer-title";

		[FluentReference]
		const string MovieTrailerDesc = "label-ra2-movie-trailer-desc";

		[FluentReference("variant")]
		const string MovieTitleLoopTitle = "label-ra2-movie-title-loop-title";

		[FluentReference]
		const string MovieTitleLoopDesc = "label-ra2-movie-title-loop-desc";

		[FluentReference("mission")]
		const string MovieAlliedBriefing = "label-ra2-movie-allied-mission-briefing";

		[FluentReference("mission")]
		const string MovieAlliedBriefingDesc = "label-ra2-movie-allied-mission-briefing-desc";

		[FluentReference("mission", "part")]
		const string MovieAlliedScene = "label-ra2-movie-allied-mission-scene";

		[FluentReference]
		const string MovieAlliedSceneDesc = "label-ra2-movie-allied-mission-scene-desc";

		[FluentReference("part")]
		const string MovieAlliedEnding = "label-ra2-movie-allied-ending";

		[FluentReference]
		const string MovieAlliedEndingDesc = "label-ra2-movie-allied-ending-desc";

		[FluentReference("mission", "part")]
		const string MovieAlliedRadar = "label-ra2-movie-allied-radar";

		[FluentReference("mission")]
		const string MovieAlliedRadarDesc = "label-ra2-movie-allied-radar-desc";

		[FluentReference("mission")]
		const string MovieSovietBriefing = "label-ra2-movie-soviet-mission-briefing";

		[FluentReference("mission")]
		const string MovieSovietBriefingDesc = "label-ra2-movie-soviet-mission-briefing-desc";

		[FluentReference("mission", "part")]
		const string MovieSovietScene = "label-ra2-movie-soviet-mission-scene";

		[FluentReference]
		const string MovieSovietSceneDesc = "label-ra2-movie-soviet-mission-scene-desc";

		[FluentReference("part")]
		const string MovieSovietEnding = "label-ra2-movie-soviet-ending";

		[FluentReference]
		const string MovieSovietEndingDesc = "label-ra2-movie-soviet-ending-desc";

		[FluentReference("mission", "part")]
		const string MovieSovietRadar = "label-ra2-movie-soviet-radar";

		[FluentReference("mission")]
		const string MovieSovietRadarDesc = "label-ra2-movie-soviet-radar-desc";

		[FluentReference("mission")]
		const string MovieYrAlliedBriefing = "label-ra2-movie-yr-allied-briefing";

		[FluentReference("mission")]
		const string MovieYrAlliedBriefingDesc = "label-ra2-movie-yr-allied-briefing-desc";

		[FluentReference("mission", "part")]
		const string MovieYrAlliedScene = "label-ra2-movie-yr-allied-scene";

		[FluentReference]
		const string MovieYrAlliedSceneDesc = "label-ra2-movie-yr-allied-scene-desc";

		[FluentReference]
		const string MovieYrAlliedEnding = "label-ra2-movie-yr-allied-ending";

		[FluentReference]
		const string MovieYrAlliedEndingDesc = "label-ra2-movie-yr-allied-ending-desc";

		[FluentReference("mission", "part")]
		const string MovieYrAlliedRadar = "label-ra2-movie-yr-allied-radar";

		[FluentReference("mission")]
		const string MovieYrAlliedRadarDesc = "label-ra2-movie-yr-allied-radar-desc";

		[FluentReference("mission")]
		const string MovieYrSovietBriefing = "label-ra2-movie-yr-soviet-briefing";

		[FluentReference("mission")]
		const string MovieYrSovietBriefingDesc = "label-ra2-movie-yr-soviet-briefing-desc";

		[FluentReference("mission", "part")]
		const string MovieYrSovietScene = "label-ra2-movie-yr-soviet-scene";

		[FluentReference]
		const string MovieYrSovietSceneDesc = "label-ra2-movie-yr-soviet-scene-desc";

		[FluentReference]
		const string MovieYrSovietEnding = "label-ra2-movie-yr-soviet-ending";

		[FluentReference]
		const string MovieYrSovietEndingDesc = "label-ra2-movie-yr-soviet-ending-desc";

		[FluentReference("mission", "part")]
		const string MovieYrSovietRadar = "label-ra2-movie-yr-soviet-radar";

		[FluentReference("mission")]
		const string MovieYrSovietRadarDesc = "label-ra2-movie-yr-soviet-radar-desc";

		[FluentReference]
		const string MovieAlliedTitle = "label-ra2-movie-allied-title";

		[FluentReference]
		const string MovieAlliedDesc = "label-ra2-movie-allied-desc";

		[FluentReference]
		const string MovieSovietTitle = "label-ra2-movie-soviet-title";

		[FluentReference]
		const string MovieSovietDesc = "label-ra2-movie-soviet-desc";

		[FluentReference]
		const string MovieYrTitle = "label-ra2-movie-yr-title";

		[FluentReference]
		const string MovieYrDesc = "label-ra2-movie-yr-desc";

		[FluentReference("archive", "file")]
		const string SourceArchive = "label-ra2-movie-source-archive";

		[FluentReference("archive")]
		const string SourceMissing = "label-ra2-movie-source-missing";

		[FluentReference("file")]
		const string SourcePlayable = "label-ra2-movie-source-playable";

		[FluentReference("width", "height", "fps", "duration", "rate", "channels")]
		const string SpecsBinkAudio = "label-ra2-movie-specs-bink-audio";

		[FluentReference("width", "height", "fps", "duration")]
		const string SpecsBinkSilent = "label-ra2-movie-specs-bink-silent";

		[FluentReference]
		const string ChannelsStereo = "label-ra2-movie-channels-stereo";

		[FluentReference]
		const string ChannelsMono = "label-ra2-movie-channels-mono";

		[FluentReference]
		const string StatusReady = "label-ra2-movie-status-ready";

		[FluentReference]
		const string StatusLoading = "label-ra2-movie-status-loading";

		[FluentReference("archive")]
		const string StatusArchiveMissing = "label-ra2-movie-status-archive-missing";

		[FluentReference]
		const string ScaleBilinear = "button-ra2-movies-scale-bilinear";

		[FluentReference]
		const string ScaleInteger = "button-ra2-movies-scale-integer";

		[FluentReference]
		const string ScaleNearest = "button-ra2-movies-scale-nearest";

		[FluentReference]
		const string CantPlayTitle = "dialog-cant-play-video.title";

		[FluentReference]
		const string CantPlayPrompt = "dialog-cant-play-video.prompt";

		[FluentReference]
		const string CantPlayCancel = "dialog-cant-play-video.cancel";

		enum MovieCategory
		{
			Intro,
			Allied,
			Soviet,
			YurisRevenge,
			Other
		}

		sealed record MovieEntry(
			MovieCategory Category,
			int SortOrder,
			string Title,
			string SourceLabel,
			string SpecsText,
			string Description,
			string StatusText,
			string PlayablePath);

		readonly ModData modData;
		readonly ScrollPanelWidget movieList;
		readonly ScrollItemWidget headerTemplate;
		readonly ScrollItemWidget itemTemplate;
		readonly VideoPlayerWidget videoPlayer;
		readonly Widget movieInfo;
		readonly LabelWidget nameLabel;
		readonly LabelWidget sourceLabel;
		readonly LabelWidget specsLabel;
		readonly LabelWidget descLabel;
		readonly LabelWidget statusLabel;
		readonly SpriteFont descFont;
		readonly SpriteFont statusFont;
		readonly List<MovieEntry> entries = [];
		static readonly Lock MovieIoLock = new();

		MovieEntry selectedMovie;
		Widget fullscreenOverlay;
		VideoPlayerWidget activePlayer;
		bool isPlaying;
		bool isLoading;
		int loadGeneration;
		float? cachedSoundVolumeModifier;
		bool musicPausedByMovie;
		bool soundsMuted;
		VideoScaleMode scaleMode = VideoScaleMode.Bilinear;
		bool showSubtitles = true;

		[ObjectCreator.UseCtor]
		public RA2MoviesLogic(Widget widget, ModData modData, Action onExit)
		{
			this.modData = modData;

			movieList = widget.Get<ScrollPanelWidget>("MOVIE_LIST");
			headerTemplate = movieList.Get<ScrollItemWidget>("HEADER");
			itemTemplate = movieList.Get<ScrollItemWidget>("TEMPLATE");

			videoPlayer = widget.Get<VideoPlayerWidget>("MOVIE_VIDEO");
			videoPlayer.IsVisible = () => isPlaying && fullscreenOverlay == null;

			movieInfo = widget.Get("MOVIE_INFO");
			movieInfo.IsVisible = () => (!isPlaying || fullscreenOverlay != null) && selectedMovie != null;

			nameLabel = movieInfo.Get<LabelWidget>("MOVIE_NAME");
			sourceLabel = movieInfo.Get<LabelWidget>("MOVIE_SOURCE");
			specsLabel = movieInfo.GetOrNull<LabelWidget>("MOVIE_SPECS");
			descLabel = movieInfo.Get<LabelWidget>("MOVIE_DESC");
			descFont = Game.Renderer.Fonts[descLabel.Font];
			statusLabel = movieInfo.Get<LabelWidget>("MOVIE_STATUS");
			statusFont = Game.Renderer.Fonts[statusLabel.Font];

			var scaleButton = widget.GetOrNull<ButtonWidget>("SCALE_BUTTON");
			if (scaleButton != null)
			{
				scaleButton.GetText = () => scaleMode switch
				{
					VideoScaleMode.Integer => FluentProvider.GetMessage(ScaleInteger),
					VideoScaleMode.Nearest => FluentProvider.GetMessage(ScaleNearest),
					_ => FluentProvider.GetMessage(ScaleBilinear),
				};
				scaleButton.OnClick = CycleScaleMode;
			}

			var subtitlesCheckbox = widget.GetOrNull<CheckboxWidget>("SUBTITLES_CHECKBOX");
			if (subtitlesCheckbox != null)
			{
				subtitlesCheckbox.IsChecked = () => showSubtitles;
				subtitlesCheckbox.OnClick = () =>
				{
					showSubtitles = !showSubtitles;
					videoPlayer.ShowSubtitles = showSubtitles;
					if (activePlayer != null)
						activePlayer.ShowSubtitles = showSubtitles;
				};
			}

			var playButton = widget.Get<ButtonWidget>("PLAY_BUTTON");
			playButton.IsVisible = () => !isPlaying;
			playButton.IsDisabled = () => isLoading || selectedMovie == null || string.IsNullOrEmpty(selectedMovie.PlayablePath);
			playButton.OnClick = () => PlaySelectedMovie(fullscreen: false);

			var pauseButton = widget.GetOrNull<ButtonWidget>("PAUSE_BUTTON");
			if (pauseButton != null)
			{
				pauseButton.IsVisible = () => isPlaying && fullscreenOverlay == null && activePlayer != null && !activePlayer.Paused;
				pauseButton.OnClick = () => activePlayer?.Pause();
			}

			var resumeButton = widget.GetOrNull<ButtonWidget>("RESUME_BUTTON");
			if (resumeButton != null)
			{
				resumeButton.IsVisible = () => isPlaying && fullscreenOverlay == null && activePlayer != null && activePlayer.Paused;
				resumeButton.OnClick = () => activePlayer?.Resume();
			}

			var stopButton = widget.Get<ButtonWidget>("STOP_BUTTON");
			stopButton.IsVisible = () => isPlaying || isLoading;
			stopButton.OnClick = StopMovie;

			var fullscreenButton = widget.GetOrNull<ButtonWidget>("FULLSCREEN_BUTTON");
			if (fullscreenButton != null)
			{
				fullscreenButton.IsDisabled = () => isLoading || selectedMovie == null || string.IsNullOrEmpty(selectedMovie.PlayablePath);
				fullscreenButton.OnClick = () => PlaySelectedMovie(fullscreen: true);
			}

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				StopMovie();
				Ui.CloseWindow();
				onExit();
			};

			var keyHandler = widget.GetOrNull<LogicKeyListenerWidget>("MOVIES_KEYHANDLER");
			keyHandler?.AddHandler(HandleKeyPress);

			PopulateMovies();
		}

		bool HandleKeyPress(KeyInput e)
		{
			if (e.Event != KeyInputEvent.Down || e.Modifiers != Modifiers.None)
				return false;

			if (e.Key == Keycode.ESCAPE && (isPlaying || isLoading))
			{
				StopMovie();
				return true;
			}

			if (fullscreenOverlay != null)
				return false;

			if (e.Key == Keycode.UP && !isPlaying && !isLoading)
				return SelectAdjacentMovie(-1);

			if (e.Key == Keycode.DOWN && !isPlaying && !isLoading)
				return SelectAdjacentMovie(1);

			if (e.Key == Keycode.P && isPlaying && activePlayer != null)
			{
				if (activePlayer.Paused)
					activePlayer.Resume();
				else
					activePlayer.Pause();
				return true;
			}

			if (e.Key == Keycode.F && !isLoading && selectedMovie != null && !string.IsNullOrEmpty(selectedMovie.PlayablePath))
			{
				PlaySelectedMovie(fullscreen: true);
				return true;
			}

			return false;
		}

		bool SelectAdjacentMovie(int delta)
		{
			if (entries.Count == 0)
				return false;

			var currentIndex = selectedMovie != null ? entries.IndexOf(selectedMovie) : -1;
			var nextIndex = currentIndex < 0 ? 0 : Math.Clamp(currentIndex + delta, 0, entries.Count - 1);
			if (nextIndex == currentIndex)
				return true;

			SelectMovie(entries[nextIndex]);
			movieList.ScrollToSelectedItem();
			return true;
		}

		void CycleScaleMode()
		{
			scaleMode = scaleMode switch
			{
				VideoScaleMode.Bilinear => VideoScaleMode.Integer,
				VideoScaleMode.Integer => VideoScaleMode.Nearest,
				_ => VideoScaleMode.Bilinear,
			};

			videoPlayer.ScaleMode = scaleMode;
			if (activePlayer != null)
				activePlayer.ScaleMode = scaleMode;
		}

		void PopulateMovies()
		{
			movieList.RemoveChildren();
			entries.Clear();

			var assetBrowser = modData.GetOrCreate<AssetBrowser>();
			var allowedVideoExtensions = assetBrowser.VideoExtensions
				.Select(e => e.ToLowerInvariant())
				.ToHashSet();

			var fs = modData.DefaultFileSystem as OpenRA.FileSystem.FileSystem;
			var discovered = new List<MovieEntry>();
			var seenBaseShared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var seenExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			var hasMountedMovies01 = false;
			var hasMountedMovies02 = false;
			var hasMountedMovMd03 = false;

			foreach (var package in modData.ModFiles.MountedPackages)
			{
				var prefix = fs?.GetPrefix(package);
				var archiveName = Path.GetFileName(package.Name);
				if (string.Equals(archiveName, "movies01.mix", StringComparison.OrdinalIgnoreCase))
					hasMountedMovies01 = true;
				else if (string.Equals(archiveName, "movies02.mix", StringComparison.OrdinalIgnoreCase))
					hasMountedMovies02 = true;
				else if (string.Equals(archiveName, "movmd03.mix", StringComparison.OrdinalIgnoreCase))
					hasMountedMovMd03 = true;

				foreach (var content in package.Contents)
				{
					var ext = Path.GetExtension(content).ToLowerInvariant();
					if (!allowedVideoExtensions.Contains(ext))
						continue;

					var fullPath = prefix != null ? prefix + "|" + content : content;
					if (!seenExact.Add(fullPath))
						continue;

					// Deduplicate identical shared RA2 disc intros/logos across movies01.mix and movies02.mix
					var isSharedRa2File = string.Equals(prefix, "movies01", StringComparison.OrdinalIgnoreCase)
						|| string.Equals(prefix, "movies02", StringComparison.OrdinalIgnoreCase);
					if (isSharedRa2File && IsSharedBaseMovie(content) && !seenBaseShared.Add(content))
						continue;

					discovered.Add(BuildPlayableEntry(package, prefix, archiveName, content, fullPath));
				}
			}

			AddSortedCategory(HeaderIntro, discovered.Where(e => e.Category == MovieCategory.Intro));
			AddSortedCategory(HeaderAllied, discovered.Where(e => e.Category == MovieCategory.Allied));
			AddSortedCategory(HeaderSoviet, discovered.Where(e => e.Category == MovieCategory.Soviet));
			AddSortedCategory(HeaderYr, discovered.Where(e => e.Category == MovieCategory.YurisRevenge));
			AddSortedCategory(HeaderPlayableVideos, discovered.Where(e => e.Category == MovieCategory.Other));

			var install = (modData.FileSystemLoader as RA2FileSystemLoader)?.DiscoveredInstall;
			var missingEntries = new List<MovieEntry>();
			if (!hasMountedMovies01)
				missingEntries.Add(BuildMissingArchiveEntry(MovieAlliedTitle, MovieAlliedDesc, "movies01.mix"));
			if (!hasMountedMovies02)
				missingEntries.Add(BuildMissingArchiveEntry(MovieSovietTitle, MovieSovietDesc, "movies02.mix"));
			if (!hasMountedMovMd03 && (install?.HasYurisRevenge ?? false))
				missingEntries.Add(BuildMissingArchiveEntry(MovieYrTitle, MovieYrDesc, "movmd03.mix"));

			if (missingEntries.Count > 0)
				AddGroup(FluentProvider.GetMessage(HeaderMissingArchives), missingEntries);

			if (entries.Count > 0)
				SelectMovie(entries[0]);
		}

		static bool IsSharedBaseMovie(string filename)
		{
			return filename.Equals("a00_f00e.bik", StringComparison.OrdinalIgnoreCase)
				|| filename.Equals("westlogo.bik", StringComparison.OrdinalIgnoreCase)
				|| filename.Equals("emprtrlr.bik", StringComparison.OrdinalIgnoreCase);
		}

		void AddSortedCategory(string headerKey, IEnumerable<MovieEntry> items)
		{
			var sorted = items
				.OrderBy(e => e.SortOrder)
				.ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
				.ToList();
			if (sorted.Count > 0)
				AddGroup(FluentProvider.GetMessage(headerKey), sorted);
		}

		static MovieEntry BuildPlayableEntry(IReadOnlyPackage package, string prefix, string archiveName, string content, string fullPath)
		{
			var isYrArchive = string.Equals(prefix, "movmd03", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(prefix, "langmd", StringComparison.OrdinalIgnoreCase);
			var (category, sortOrder, title, desc) = DescribeMovie(content, prefix, isYrArchive);
			var source = !string.IsNullOrEmpty(archiveName) && archiveName.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)
				? FluentProvider.GetMessage(SourceArchive, "archive", archiveName, "file", content)
				: FluentProvider.GetMessage(SourcePlayable, "file", content);

			var specs = ReadSpecsText(package, content);
			var status = FluentProvider.GetMessage(StatusReady);
			return new MovieEntry(category, sortOrder, title, source, specs, desc, status, fullPath);
		}

		static string ReadSpecsText(IReadOnlyPackage package, string content)
		{
			try
			{
				using var stream = package.GetStream(content);
				if (stream != null && BinkVideo.TryReadHeader(stream, out var header))
				{
					var duration = FormatDuration(header.DurationSeconds);
					var fps = Math.Round(header.ExactFramerate, 2).ToString(CultureInfo.InvariantCulture);
					if (header.AudioTracks.Length > 0)
					{
						var track = header.AudioTracks[0];
						var ch = FluentProvider.GetMessage(track.IsStereo ? ChannelsStereo : ChannelsMono);
						return FluentProvider.GetMessage(
							SpecsBinkAudio,
							"width", header.Width,
							"height", header.Height,
							"fps", fps,
							"duration", duration,
							"rate", track.SampleRate,
							"channels", ch);
					}

					return FluentProvider.GetMessage(
						SpecsBinkSilent,
						"width", header.Width,
						"height", header.Height,
						"fps", fps,
						"duration", duration);
				}
			}
			catch
			{
				// Ignore unreadable header metadata in list view; playback will validate.
			}

			return "";
		}

		static string FormatDuration(double seconds)
		{
			var total = Math.Max(0, (int)Math.Round(seconds));
			var mins = total / 60;
			var secs = total % 60;
			return $"{mins}:{secs:D2}";
		}

		static (MovieCategory Category, int SortOrder, string Title, string Description) DescribeMovie(string filename, string prefix, bool isYr)
		{
			var stem = Path.GetFileNameWithoutExtension(filename).ToLowerInvariant();
			if (stem == "westlogo")
				return (MovieCategory.Intro, 10, FluentProvider.GetMessage(MovieWestwoodLogoTitle), FluentProvider.GetMessage(MovieWestwoodLogoDesc));

			if (stem == "ea_wwlogo")
				return (MovieCategory.Intro, 15, FluentProvider.GetMessage(MovieEaWestwoodLogoTitle), FluentProvider.GetMessage(MovieEaWestwoodLogoDesc));

			if (stem == "a00_f00e" || stem.StartsWith("a00_f00", StringComparison.Ordinal))
			{
				if (isYr)
					return (MovieCategory.Intro, 30, FluentProvider.GetMessage(MovieYrIntroTitle), FluentProvider.GetMessage(MovieYrIntroDesc));

				return (MovieCategory.Intro, 20, FluentProvider.GetMessage(MovieIntroTitle), FluentProvider.GetMessage(MovieIntroDesc));
			}

			if (stem == "emprtrlr")
				return (MovieCategory.Intro, 40, FluentProvider.GetMessage(MovieTrailerTitle), FluentProvider.GetMessage(MovieTrailerDesc));

			if (stem is "ra2ts_l" or "ra2ts_s")
			{
				var variant = isYr ? "YR" : (stem == "ra2ts_l" ? "High-Res" : "Low-Res");
				return (MovieCategory.Intro, isYr ? 52 : 50,
					FluentProvider.GetMessage(MovieTitleLoopTitle, "variant", variant),
					FluentProvider.GetMessage(MovieTitleLoopDesc));
			}

			// Pattern: [a|s][01..13]_[f|p][00..04][lang]
			if (stem.Length >= 7 && (stem[0] == 'a' || stem[0] == 's') && stem[3] == '_' && (stem[4] == 'f' || stem[4] == 'p')
				&& int.TryParse(stem.AsSpan(1, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mission)
				&& int.TryParse(stem.AsSpan(5, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var part))
			{
				var isAllied = stem[0] == 'a';
				var isFullscreen = stem[4] == 'f';

				if (isYr)
				{
					var baseOrder = (isAllied ? 0 : 1000) + mission * 20 + (isFullscreen ? 0 : 10) + part;
					if (isAllied)
					{
						if (mission == 8)
							return (MovieCategory.YurisRevenge, baseOrder, FluentProvider.GetMessage(MovieYrAlliedEnding), FluentProvider.GetMessage(MovieYrAlliedEndingDesc));

						if (isFullscreen)
						{
							if (part == 0)
								return (MovieCategory.YurisRevenge, baseOrder,
									FluentProvider.GetMessage(MovieYrAlliedBriefing, "mission", mission),
									FluentProvider.GetMessage(MovieYrAlliedBriefingDesc, "mission", mission));

							return (MovieCategory.YurisRevenge, baseOrder,
								FluentProvider.GetMessage(MovieYrAlliedScene, "mission", mission, "part", part),
								FluentProvider.GetMessage(MovieYrAlliedSceneDesc));
						}

						return (MovieCategory.YurisRevenge, baseOrder,
							FluentProvider.GetMessage(MovieYrAlliedRadar, "mission", mission, "part", part),
							FluentProvider.GetMessage(MovieYrAlliedRadarDesc, "mission", mission));
					}
					else
					{
						if (mission == 8)
							return (MovieCategory.YurisRevenge, baseOrder, FluentProvider.GetMessage(MovieYrSovietEnding), FluentProvider.GetMessage(MovieYrSovietEndingDesc));

						if (isFullscreen)
						{
							if (part == 0)
								return (MovieCategory.YurisRevenge, baseOrder,
									FluentProvider.GetMessage(MovieYrSovietBriefing, "mission", mission),
									FluentProvider.GetMessage(MovieYrSovietBriefingDesc, "mission", mission));

							return (MovieCategory.YurisRevenge, baseOrder,
								FluentProvider.GetMessage(MovieYrSovietScene, "mission", mission, "part", part),
								FluentProvider.GetMessage(MovieYrSovietSceneDesc));
						}

						return (MovieCategory.YurisRevenge, baseOrder,
							FluentProvider.GetMessage(MovieYrSovietRadar, "mission", mission, "part", part),
							FluentProvider.GetMessage(MovieYrSovietRadarDesc, "mission", mission));
					}
				}
				else
				{
					var category = isAllied ? MovieCategory.Allied : MovieCategory.Soviet;
					var baseOrder = mission * 20 + (isFullscreen ? 0 : 10) + part;
					if (isAllied)
					{
						if (mission == 13)
							return (category, baseOrder,
								FluentProvider.GetMessage(MovieAlliedEnding, "part", part + 1),
								FluentProvider.GetMessage(MovieAlliedEndingDesc));

						if (isFullscreen)
						{
							if (part == 0)
								return (category, baseOrder,
									FluentProvider.GetMessage(MovieAlliedBriefing, "mission", mission),
									FluentProvider.GetMessage(MovieAlliedBriefingDesc, "mission", mission));

							return (category, baseOrder,
								FluentProvider.GetMessage(MovieAlliedScene, "mission", mission, "part", part),
								FluentProvider.GetMessage(MovieAlliedSceneDesc));
						}

						return (category, baseOrder,
							FluentProvider.GetMessage(MovieAlliedRadar, "mission", mission, "part", part),
							FluentProvider.GetMessage(MovieAlliedRadarDesc, "mission", mission));
					}
					else
					{
						if (mission == 13)
							return (category, baseOrder,
								FluentProvider.GetMessage(MovieSovietEnding, "part", part + 1),
								FluentProvider.GetMessage(MovieSovietEndingDesc));

						if (isFullscreen)
						{
							if (part == 0)
								return (category, baseOrder,
									FluentProvider.GetMessage(MovieSovietBriefing, "mission", mission),
									FluentProvider.GetMessage(MovieSovietBriefingDesc, "mission", mission));

							return (category, baseOrder,
								FluentProvider.GetMessage(MovieSovietScene, "mission", mission, "part", part),
								FluentProvider.GetMessage(MovieSovietSceneDesc));
						}

						return (category, baseOrder,
							FluentProvider.GetMessage(MovieSovietRadar, "mission", mission, "part", part),
							FluentProvider.GetMessage(MovieSovietRadarDesc, "mission", mission));
					}
				}
			}

			var fallbackName = string.IsNullOrEmpty(prefix) ? Path.GetFileNameWithoutExtension(filename) : $"{prefix}: {Path.GetFileNameWithoutExtension(filename)}";
			return (MovieCategory.Other, 1000, fallbackName, filename);
		}

		static MovieEntry BuildMissingArchiveEntry(string titleKey, string descKey, string archiveName)
		{
			var title = FluentProvider.GetMessage(titleKey);
			var desc = FluentProvider.GetMessage(descKey);
			var source = FluentProvider.GetMessage(SourceMissing, "archive", archiveName);
			var status = FluentProvider.GetMessage(StatusArchiveMissing, "archive", archiveName);
			return new MovieEntry(MovieCategory.Other, 9999, title, source, "", desc, status, null);
		}

		void AddGroup(string headerTitle, IEnumerable<MovieEntry> groupEntries)
		{
			var header = ScrollItemWidget.Setup(headerTemplate, () => false, () => { });
			header.Get<LabelWidget>("LABEL").GetText = () => headerTitle;
			movieList.AddChild(header);

			foreach (var entry in groupEntries)
			{
				entries.Add(entry);
				var current = entry;
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => selectedMovie == current,
					() => SelectMovie(current),
					() =>
					{
						SelectMovie(current);
						if (!string.IsNullOrEmpty(current.PlayablePath))
							PlaySelectedMovie(fullscreen: false);
					});

				var label = item.Get<LabelWithTooltipWidget>("TITLE");
				WidgetUtils.TruncateLabelToTooltip(label, current.Title);
				movieList.AddChild(item);
			}
		}

		void SelectMovie(MovieEntry entry)
		{
			if (isPlaying || isLoading)
				StopMovie();

			selectedMovie = entry;
			if (entry == null)
				return;

			nameLabel.GetText = () => entry.Title;
			sourceLabel.GetText = () => entry.SourceLabel;
			if (specsLabel != null)
				specsLabel.GetText = () => entry.SpecsText;

			var wrappedDesc = WidgetUtils.WrapText(entry.Description, descLabel.Bounds.Width, descFont);
			descLabel.GetText = () => wrappedDesc;

			UpdateStatusLabel(entry.StatusText);
		}

		void UpdateStatusLabel(string text)
		{
			var wrappedStatus = WidgetUtils.WrapText(text, statusLabel.Bounds.Width, statusFont);
			statusLabel.GetText = () => wrappedStatus;
		}

		void PlaySelectedMovie(bool fullscreen)
		{
			if (selectedMovie == null || string.IsNullOrEmpty(selectedMovie.PlayablePath))
				return;

			var moviePath = selectedMovie.PlayablePath;
			StopMovie();

			isLoading = true;
			var generation = Interlocked.Increment(ref loadGeneration);
			UpdateStatusLabel(FluentProvider.GetMessage(StatusLoading));

			Task.Run(() =>
			{
				IVideo video = null;
				VideoSubtitleTrack subtitles = null;
				Stream stream = null;
				try
				{
					// Serialize MIX FileStream access so rapid movie switching cannot concurrently seek the same archive stream.
					lock (MovieIoLock)
					{
						if (Volatile.Read(ref loadGeneration) != generation)
							return;

						stream = modData.DefaultFileSystem.Open(moviePath);
						video = VideoLoader.GetVideo(stream, true, modData.VideoLoaders);
						if (video == null)
						{
							stream.Dispose();
							stream = null;
						}
						else
						{
							// Video owns stream once constructed.
							stream = null;

							if (Volatile.Read(ref loadGeneration) == generation && video.HasAudio)
								_ = video.AudioData;

							if (Volatile.Read(ref loadGeneration) == generation)
							{
								var isYrMovie = moviePath.StartsWith("movmd03|", StringComparison.OrdinalIgnoreCase)
									|| moviePath.StartsWith("langmd|", StringComparison.OrdinalIgnoreCase);
								subtitles = VideoSubtitleTrack.TryLoadForVideo(
									modData.DefaultFileSystem,
									moviePath,
									allowUnprefixedFallback: !isYrMovie);
							}
						}
					}
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"{nameof(RA2MoviesLogic)}: Failed to load '{moviePath}': {ex.Message}");
					(video as IDisposable)?.Dispose();
					video = null;
					stream?.Dispose();
				}

				if (Volatile.Read(ref loadGeneration) != generation)
				{
					(video as IDisposable)?.Dispose();
					return;
				}

				Game.RunAfterTick(() =>
				{
					if (Volatile.Read(ref loadGeneration) != generation)
					{
						(video as IDisposable)?.Dispose();
						return;
					}

					isLoading = false;
					if (selectedMovie != null)
						UpdateStatusLabel(selectedMovie.StatusText);

					if (video == null)
					{
						ConfirmationDialogs.ButtonPrompt(modData,
							title: CantPlayTitle,
							text: CantPlayPrompt,
							onCancel: () => { },
							cancelText: CantPlayCancel);
						return;
					}

					VideoPlayerWidget targetPlayer;
					if (fullscreen)
					{
						fullscreenOverlay = Ui.LoadWidget("FMVPLAYER", Ui.Root, []);
						targetPlayer = fullscreenOverlay.Get<VideoPlayerWidget>("PLAYER");
						targetPlayer.DrawBackdrop = true;
						targetPlayer.SkipOnSpace = true;
						targetPlayer.SkipOnMouseClick = true;
					}
					else
					{
						targetPlayer = videoPlayer;
					}

					MuteSounds();
					targetPlayer.ScaleMode = scaleMode;
					targetPlayer.ShowSubtitles = showSubtitles;
					targetPlayer.Subtitles = subtitles;
					targetPlayer.Play(video);

					activePlayer = targetPlayer;
					isPlaying = true;
					targetPlayer.PlayThen(StopMovie);
				});
			});
		}

		void StopMovie()
		{
			Interlocked.Increment(ref loadGeneration);
			isLoading = false;

			if (selectedMovie != null)
				UpdateStatusLabel(selectedMovie.StatusText);

			activePlayer?.CloseVideo();
			activePlayer = null;

			fullscreenOverlay?.Parent?.RemoveChild(fullscreenOverlay);
			fullscreenOverlay = null;

			isPlaying = false;
			UnMuteSounds();
		}

		void MuteSounds()
		{
			if (soundsMuted)
				return;

			cachedSoundVolumeModifier = Game.Sound.SoundVolumeModifier;
			Game.Sound.SoundVolumeModifier = 0f;
			if (Game.Sound.MusicPlaying)
			{
				musicPausedByMovie = true;
				Game.Sound.PauseMusic();
			}

			soundsMuted = true;
		}

		void UnMuteSounds()
		{
			if (!soundsMuted)
				return;

			if (cachedSoundVolumeModifier.HasValue)
			{
				Game.Sound.SoundVolumeModifier = cachedSoundVolumeModifier.Value;
				cachedSoundVolumeModifier = null;
			}

			if (musicPausedByMovie)
			{
				musicPausedByMovie = false;
				Game.Sound.PlayMusic();
			}

			soundsMuted = false;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				StopMovie();

			base.Dispose(disposing);
		}
	}
}

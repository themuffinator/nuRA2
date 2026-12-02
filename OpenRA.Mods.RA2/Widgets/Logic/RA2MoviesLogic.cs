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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.FileSystem;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public class RA2MoviesLogic : ChromeLogic
	{
		[FluentReference]
		const string HeaderPlayableVideos = "label-ra2-movies-header-playable";

		[FluentReference]
		const string HeaderRetailCinematics = "label-ra2-movies-header-retail";

		[FluentReference]
		const string MovieIntroTitle = "label-ra2-movie-intro-title";

		[FluentReference]
		const string MovieIntroDesc = "label-ra2-movie-intro-desc";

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

		[FluentReference("archive")]
		const string SourceDetected = "label-ra2-movie-source-detected";

		[FluentReference("archive")]
		const string SourceMissing = "label-ra2-movie-source-missing";

		[FluentReference]
		const string SourcePlayable = "label-ra2-movie-source-playable";

		[FluentReference]
		const string StatusReady = "label-ra2-movie-status-ready";

		[FluentReference("archive")]
		const string StatusBinkPending = "label-ra2-movie-status-bink-pending";

		[FluentReference("archive")]
		const string StatusArchiveMissing = "label-ra2-movie-status-archive-missing";

		[FluentReference]
		const string CantPlayTitle = "dialog-cant-play-video.title";

		[FluentReference]
		const string CantPlayPrompt = "dialog-cant-play-video.prompt";

		[FluentReference]
		const string CantPlayCancel = "dialog-cant-play-video.cancel";

		sealed record MovieEntry(
			string Title,
			string SourceLabel,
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
		readonly LabelWidget descLabel;
		readonly LabelWidget statusLabel;
		readonly SpriteFont descFont;
		readonly SpriteFont statusFont;
		readonly List<MovieEntry> entries = [];

		MovieEntry selectedMovie;
		bool isPlaying;
		float cachedSoundVolume;
		float cachedMusicVolume;
		bool soundsMuted;

		[ObjectCreator.UseCtor]
		public RA2MoviesLogic(Widget widget, ModData modData, Action onExit)
		{
			this.modData = modData;

			movieList = widget.Get<ScrollPanelWidget>("MOVIE_LIST");
			headerTemplate = movieList.Get<ScrollItemWidget>("HEADER");
			itemTemplate = movieList.Get<ScrollItemWidget>("TEMPLATE");

			videoPlayer = widget.Get<VideoPlayerWidget>("MOVIE_VIDEO");
			videoPlayer.IsVisible = () => isPlaying;

			movieInfo = widget.Get("MOVIE_INFO");
			movieInfo.IsVisible = () => !isPlaying && selectedMovie != null;

			nameLabel = movieInfo.Get<LabelWidget>("MOVIE_NAME");
			sourceLabel = movieInfo.Get<LabelWidget>("MOVIE_SOURCE");
			descLabel = movieInfo.Get<LabelWidget>("MOVIE_DESC");
			descFont = Game.Renderer.Fonts[descLabel.Font];
			statusLabel = movieInfo.Get<LabelWidget>("MOVIE_STATUS");
			statusFont = Game.Renderer.Fonts[statusLabel.Font];

			var playButton = widget.Get<ButtonWidget>("PLAY_BUTTON");
			playButton.IsVisible = () => !isPlaying;
			playButton.IsDisabled = () => selectedMovie == null || string.IsNullOrEmpty(selectedMovie.PlayablePath);
			playButton.OnClick = PlaySelectedMovie;

			var stopButton = widget.Get<ButtonWidget>("STOP_BUTTON");
			stopButton.IsVisible = () => isPlaying;
			stopButton.OnClick = StopMovie;

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				StopMovie();
				Ui.CloseWindow();
				onExit();
			};

			PopulateMovies();
		}

		void PopulateMovies()
		{
			movieList.RemoveChildren();
			entries.Clear();

			var assetBrowser = modData.GetOrCreate<AssetBrowser>();
			var allowedVideoExtensions = assetBrowser.VideoExtensions
				.Select(e => e.ToLowerInvariant())
				.ToHashSet();

			var playableEntries = new List<MovieEntry>();
			var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var playableSource = FluentProvider.GetMessage(SourcePlayable);
			var readyStatus = FluentProvider.GetMessage(StatusReady);

			foreach (var package in modData.ModFiles.MountedPackages)
			{
				foreach (var content in package.Contents)
				{
					var ext = Path.GetExtension(content).ToLowerInvariant();
					if (!allowedVideoExtensions.Contains(ext) || !seenFiles.Add(content))
						continue;

					var prefix = "";
					if (modData.DefaultFileSystem is OpenRA.FileSystem.FileSystem fs)
					{
						var p = fs.GetPrefix(package);
						if (p != null)
							prefix = p + "|";
					}

					var displayName = Path.GetFileNameWithoutExtension(content);
					playableEntries.Add(new MovieEntry(
						displayName,
						playableSource,
						content,
						readyStatus,
						prefix + content));
				}
			}

			if (playableEntries.Count > 0)
			{
				AddGroup(FluentProvider.GetMessage(HeaderPlayableVideos),
					playableEntries.OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase));
			}

			var install = (modData.FileSystemLoader as RA2FileSystemLoader)?.DiscoveredInstall;
			var hasMovies01 = HasRetailArchive(install, "movies01.mix");
			var hasMovies02 = HasRetailArchive(install, "movies02.mix");
			var hasMovMd03 = HasRetailArchive(install, "movmd03.mix");

			var retailEntries = new List<MovieEntry>
			{
				BuildRetailEntry(MovieIntroTitle, MovieIntroDesc, "movies01.mix", hasMovies01),
				BuildRetailEntry(MovieAlliedTitle, MovieAlliedDesc, "movies01.mix", hasMovies01),
				BuildRetailEntry(MovieSovietTitle, MovieSovietDesc, "movies02.mix", hasMovies02),
			};

			if (hasMovMd03 || (install?.HasYurisRevenge ?? false))
				retailEntries.Add(BuildRetailEntry(MovieYrTitle, MovieYrDesc, "movmd03.mix", hasMovMd03));

			AddGroup(FluentProvider.GetMessage(HeaderRetailCinematics), retailEntries);

			if (entries.Count > 0)
				SelectMovie(entries[0]);
		}

		static bool HasRetailArchive(RetailInstallInfo install, string archiveName)
		{
			if (install == null || string.IsNullOrEmpty(install.RootDirectory))
				return false;

			var path = RetailInstallLocator.FindFileCaseInsensitive(install.RootDirectory, archiveName);
			return path != null && RetailInstallLocator.IsValidMixHeader(path);
		}

		static MovieEntry BuildRetailEntry(string titleKey, string descKey, string archiveName, bool detected)
		{
			var title = FluentProvider.GetMessage(titleKey);
			var desc = FluentProvider.GetMessage(descKey);
			var source = FluentProvider.GetMessage(detected ? SourceDetected : SourceMissing, "archive", archiveName);
			var status = FluentProvider.GetMessage(detected ? StatusBinkPending : StatusArchiveMissing, "archive", archiveName);
			return new MovieEntry(title, source, desc, status, null);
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
							PlaySelectedMovie();
					});

				var label = item.Get<LabelWithTooltipWidget>("TITLE");
				WidgetUtils.TruncateLabelToTooltip(label, current.Title);
				movieList.AddChild(item);
			}
		}

		void SelectMovie(MovieEntry entry)
		{
			if (isPlaying)
				StopMovie();

			selectedMovie = entry;
			if (entry == null)
				return;

			nameLabel.GetText = () => entry.Title;
			sourceLabel.GetText = () => entry.SourceLabel;

			var wrappedDesc = WidgetUtils.WrapText(entry.Description, descLabel.Bounds.Width, descFont);
			descLabel.GetText = () => wrappedDesc;

			var wrappedStatus = WidgetUtils.WrapText(entry.StatusText, statusLabel.Bounds.Width, statusFont);
			statusLabel.GetText = () => wrappedStatus;
		}

		void PlaySelectedMovie()
		{
			if (selectedMovie == null || string.IsNullOrEmpty(selectedMovie.PlayablePath))
				return;

			StopMovie();

			isPlaying = true;
			videoPlayer.LoadAndPlay(selectedMovie.PlayablePath);

			if (videoPlayer.Video == null)
			{
				StopMovie();
				ConfirmationDialogs.ButtonPrompt(modData,
					title: CantPlayTitle,
					text: CantPlayPrompt,
					onCancel: () => { },
					cancelText: CantPlayCancel);
				return;
			}

			MuteSounds();
			videoPlayer.PlayThen(StopMovie);
		}

		void StopMovie()
		{
			if (!isPlaying)
				return;

			videoPlayer.Stop();
			isPlaying = false;
			UnMuteSounds();
		}

		void MuteSounds()
		{
			if (soundsMuted)
				return;

			cachedSoundVolume = Game.Sound.SoundVolume;
			cachedMusicVolume = Game.Sound.MusicVolume;
			Game.Sound.SoundVolume = 0;
			Game.Sound.MusicVolume = 0;
			soundsMuted = true;
		}

		void UnMuteSounds()
		{
			if (!soundsMuted)
				return;

			if (cachedSoundVolume > 0)
				Game.Sound.SoundVolume = cachedSoundVolume;

			if (cachedMusicVolume > 0)
				Game.Sound.MusicVolume = cachedMusicVolume;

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

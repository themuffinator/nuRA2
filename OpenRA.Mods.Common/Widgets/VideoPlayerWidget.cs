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
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Video;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public enum VideoScaleMode
	{
		Bilinear,
		Integer,
		Nearest
	}

	public class VideoPlayerWidget : Widget
	{
		public Hotkey CancelKey = new(Keycode.ESCAPE, Modifiers.None);
		public float AspectRatio = 1.2f;
		public bool DrawOverlay = true;
		public bool DrawBackdrop = false;
		public bool Skippable = true;
		public bool SkipOnSpace = false;
		public bool SkipOnMouseClick = false;
		public VideoScaleMode ScaleMode = VideoScaleMode.Bilinear;
		public bool ShowSubtitles = true;
		public string SubtitleFont = "Regular";

		public bool Paused => !playTime.IsRunning;
		public IVideo Video { get; private set; } = null;
		public VideoSubtitleTrack Subtitles { get; set; }

		public int TotalFrames => (Video as IVideoMetadata)?.TotalFrames ?? Video?.FrameCount ?? 0;
		public double ExactFramerate => (Video as IVideoMetadata)?.ExactFramerate ?? Video?.Framerate ?? 0;
		public double TotalDurationSeconds => ExactFramerate > 0 ? TotalFrames / ExactFramerate : 0;
		public double CurrentTimeSeconds
		{
			get
			{
				if (Video == null)
					return 0;

				if (!Paused && useAudioClock)
				{
					var seek = Game.Sound.VideoSeekPosition;
					if (!float.IsNaN(seek) && seek > 0)
						return seek;
				}

				if (!Paused)
					return playTime.Elapsed.TotalSeconds;

				return ExactFramerate > 0 ? Video.CurrentFrameIndex / ExactFramerate : 0;
			}
		}

		Sprite videoSprite, overlaySprite;
		Sheet overlaySheet;
		string cachedVideoFileName;
		double exactFramerate;
		int totalFrames;
		float effectiveAspectRatio;
		bool useOverlay;
		bool useSubDataUpload;
		bool useAudioClock;
		Vector2 videoOrigin, videoSize;
		Vector2 overlayOrigin, overlaySize;
		float overlayScale;
		Rectangle lastLayoutBounds;
		VideoScaleMode lastScaleMode;
		readonly Stopwatch playTime = new();
		int textureWidth;
		int textureHeight;
		Sheet videoSheet;
		int loadGeneration;

		string lastSubtitleText;
		int lastSubtitleMaxWidth;
		SpriteFont lastSubtitleFont;
		string[] cachedSubtitleLines;
		int[] cachedSubtitleLineWidths;
		int2 cachedSubtitleTextSize;

		Action onComplete;
		public Action OnRemoved;

		/// <summary>
		/// Tries to load a video from the specified file and play it. Does nothing if the file name matches the already loaded video.
		/// </summary>
		/// <param name="filename">Name of the file, including the extension.</param>
		public void LoadAndPlay(string filename)
		{
			if (filename == cachedVideoFileName && Video != null)
				return;

			CloseVideo();
			cachedVideoFileName = filename;
			Stream stream = null;
			IVideo video;
			try
			{
				stream = Game.ModData.DefaultFileSystem.Open(filename);
				video = VideoLoader.GetVideo(stream, true, Game.ModData.VideoLoaders);
			}
			catch
			{
				stream?.Dispose();
				cachedVideoFileName = null;
				throw;
			}

			if (video == null)
			{
				stream.Dispose();
				cachedVideoFileName = null;
				return;
			}

			Subtitles = VideoSubtitleTrack.TryLoadForVideo(Game.ModData.DefaultFileSystem, filename);
			Play(video);
		}

		/// <summary>
		/// Tries to load a video from the specified file and play it. Does nothing if the file name matches the already loaded video.
		/// </summary>
		/// <param name="filename">Name of the file, including the extension.</param>
		/// <param name="after">Action to perform after the video ends.</param>
		public void LoadAndPlayAsync(string filename, Action after)
		{
			if (filename == cachedVideoFileName && Video != null)
				return;

			if (Video != null)
				CloseVideo();

			var gen = Interlocked.Increment(ref loadGeneration);
			cachedVideoFileName = filename;

			Task.Run(() =>
			{
				Stream stream = null;
				try
				{
					stream = Game.ModData.DefaultFileSystem.Open(filename);
					var video = VideoLoader.GetVideo(stream, true, Game.ModData.VideoLoaders);
					if (video == null)
					{
						stream.Dispose();
						stream = null;
						Game.RunAfterTick(() =>
						{
							if (Volatile.Read(ref loadGeneration) == gen)
								cachedVideoFileName = null;
							after?.Invoke();
						});
						return;
					}

					// Ownership of stream now belongs to video.
					stream = null;

					// Pre-decode audio on background thread so playback starts smoothly without UI hitching.
					if (Volatile.Read(ref loadGeneration) == gen && video.HasAudio)
						_ = video.AudioData;

					var subtitles = Volatile.Read(ref loadGeneration) == gen
						? VideoSubtitleTrack.TryLoadForVideo(Game.ModData.DefaultFileSystem, filename)
						: null;

					// Safeguard against race conditions with two videos being loaded at the same time - prefer to play only the last one.
					if (Volatile.Read(ref loadGeneration) != gen)
					{
						(video as IDisposable)?.Dispose();
						Game.RunAfterTick(() => after?.Invoke());
						return;
					}

					Game.RunAfterTick(() =>
					{
						if (Volatile.Read(ref loadGeneration) != gen)
						{
							(video as IDisposable)?.Dispose();
							after?.Invoke();
							return;
						}

						Subtitles = subtitles;
						Play(video);
						PlayThen(() =>
						{
							CloseVideo();
							after?.Invoke();
						});
					});
				}
				catch (FileNotFoundException)
				{
					stream?.Dispose();
					Game.RunAfterTick(() =>
					{
						if (Volatile.Read(ref loadGeneration) == gen)
							cachedVideoFileName = null;
						after?.Invoke();
					});
				}
				catch (Exception ex)
				{
					stream?.Dispose();
					Log.Write("debug", $"{nameof(VideoPlayerWidget)}: Failed to load '{filename}': {ex.Message}");
					Game.RunAfterTick(() =>
					{
						if (Volatile.Read(ref loadGeneration) == gen)
							cachedVideoFileName = null;
						after?.Invoke();
					});
				}
			});
		}

		/// <summary>
		/// Plays the given <see cref="IVideo"/>.
		/// </summary>
		/// <param name="video">An <see cref="IVideo"/> instance.</param>
		public void Play(IVideo video)
		{
			if (!ReferenceEquals(Video, video))
			{
				var previous = Video;
				Video = null;
				(previous as IDisposable)?.Dispose();
			}

			Video = video;

			if (video == null)
				return;

			playTime.Reset();
			Game.Sound.StopVideo();
			onComplete = () => { };
			useAudioClock = false;

			var metadata = video as IVideoMetadata;
			totalFrames = metadata?.TotalFrames ?? video.FrameCount;
			exactFramerate = metadata?.ExactFramerate ?? video.Framerate;
			if (exactFramerate <= 0)
				exactFramerate = 15.0;

			effectiveAspectRatio = metadata?.PixelAspectRatio ?? AspectRatio;
			useOverlay = DrawOverlay && (metadata?.PreferScanlines ?? true);
			useSubDataUpload = metadata?.UseSubDataUpload ?? false;

			textureWidth = Exts.NextPowerOf2(video.Width);
			textureHeight = Exts.NextPowerOf2(video.Height);
			videoSheet?.Dispose();
			videoSheet = new Sheet(SheetType.BGRA, new Size(textureWidth, textureHeight));

			var texture = videoSheet.GetTexture();
			texture.ScaleFilter = ScaleMode == VideoScaleMode.Bilinear ? TextureScaleFilter.Linear : TextureScaleFilter.Nearest;
			texture.SetData(video.CurrentFrameData, textureWidth, textureHeight);

			videoSprite = new Sprite(videoSheet,
				new Rectangle(
					0,
					0,
					video.Width,
					video.Height),
				TextureChannel.RGBA);

			overlaySheet?.Dispose();
			overlaySheet = null;
			UpdateVideoLayout();
		}

		void UpdateVideoLayout()
		{
			if (Video == null || Video.Width == 0 || Video.Height == 0 || effectiveAspectRatio <= 0f || RenderBounds.Width <= 0 || RenderBounds.Height <= 0)
				return;

			lastLayoutBounds = RenderBounds;
			lastScaleMode = ScaleMode;

			var texture = videoSheet?.GetTexture();
			if (texture != null)
				texture.ScaleFilter = ScaleMode == VideoScaleMode.Bilinear ? TextureScaleFilter.Linear : TextureScaleFilter.Nearest;

			var fitScale = Math.Min((float)RenderBounds.Width / Video.Width, RenderBounds.Height / (Video.Height * effectiveAspectRatio));
			float scale;
			if (ScaleMode == VideoScaleMode.Integer && fitScale >= 1f)
				scale = MathF.Floor(fitScale);
			else
				scale = fitScale;

			var scaledW = (int)Math.Ceiling(Video.Width * scale);
			var scaledH = (int)Math.Ceiling(Video.Height * effectiveAspectRatio * scale);
			videoSize = new Vector2(scaledW, scaledH);
			videoOrigin = new Vector2(
				RenderBounds.X + (RenderBounds.Width - scaledW) / 2,
				RenderBounds.Y + (RenderBounds.Height - scaledH) / 2);
		}

		void UploadCurrentFrame()
		{
			if (videoSprite == null || Video == null)
				return;

			var texture = videoSprite.Sheet.GetTexture();
			if (useSubDataUpload)
				texture.SetSubData(Video.CurrentFrameData, 0, 0, Video.Width, Video.Height);
			else
				texture.SetData(Video.CurrentFrameData, textureWidth, textureHeight);
		}

		public override void Draw()
		{
			if (Video == null)
				return;

			if (RenderBounds != lastLayoutBounds || ScaleMode != lastScaleMode)
			{
				UpdateVideoLayout();
				overlaySheet?.Dispose();
				overlaySheet = null;
			}

			var playbackSeconds = 0.0;
			if (!Paused)
			{
				int nextFrame;
				if (useAudioClock)
				{
					var seekPos = Game.Sound.VideoSeekPosition;
					if (Game.Sound.VideoComplete || float.IsNaN(seekPos))
					{
						Stop();
						return;
					}

					// If OpenAL failed to advance audio after startup grace period, fall back cleanly to wall clock.
					if (seekPos <= 0f && Video.CurrentFrameIndex == 0 && playTime.Elapsed.TotalSeconds > 0.35)
					{
						useAudioClock = false;
						playbackSeconds = playTime.Elapsed.TotalSeconds;
					}
					else
					{
						playbackSeconds = seekPos;
					}
				}
				else
				{
					playbackSeconds = playTime.Elapsed.TotalSeconds;
				}

				nextFrame = (int)(playbackSeconds * exactFramerate);

				// Without the 2nd check the sound playback sometimes ends before the final frame is displayed which causes the player to be stuck on the first frame
				if (nextFrame >= totalFrames || nextFrame < Video.CurrentFrameIndex)
				{
					Stop();
					return;
				}

				var skippedFrames = 0;
				while (nextFrame > Video.CurrentFrameIndex)
				{
					Video.AdvanceFrame();
					skippedFrames++;
				}

				if (skippedFrames > 0)
					UploadCurrentFrame();

				if (skippedFrames > 1)
					Log.Write("perf", $"{nameof(VideoPlayerWidget)}: {cachedVideoFileName} skipped {skippedFrames} frames at position {Video.CurrentFrameIndex}");
			}
			else
			{
				playbackSeconds = exactFramerate > 0 ? Video.CurrentFrameIndex / exactFramerate : 0.0;
			}

			if (DrawBackdrop)
				Game.Renderer.RgbaColorRenderer.FillRect(
					new Vector3(RenderBounds.Left, RenderBounds.Top, 0),
					new Vector3(RenderBounds.Right, RenderBounds.Bottom, 0),
					Color.Black);

			WidgetUtils.DrawSprite(videoSprite, videoOrigin, videoSize);

			if (useOverlay)
			{
				// Create the scan line grid to render over the video
				// To avoid aliasing, this must be an integer number of screen pixels.
				var scale = Game.Renderer.WindowScale;
				if (overlaySheet == null || overlayScale != scale)
				{
					overlaySheet?.Dispose();

					var videoScale = Math.Min((float)RenderBounds.Width / Video.Width, RenderBounds.Height / (Video.Height * effectiveAspectRatio));
					var halfRowHeight = (int)(videoScale * scale / 2 + 0.5f);

					var overlayHeight = halfRowHeight > 0 ? (int)(RenderBounds.Height * scale / halfRowHeight) : 0;

					// If the video is "too tightly packed" into the player and there is no room for drawing an overlay disable it.
					if (halfRowHeight <= 0 || overlayHeight <= 0)
					{
						useOverlay = false;
					}
					else
					{
						var overlaySheetSize = new Size(1, Exts.NextPowerOf2(overlayHeight));
						var overlay = new byte[4 * Exts.NextPowerOf2(overlayHeight)];
						overlaySheet = new Sheet(SheetType.BGRA, overlaySheetSize);

						// Every second pixel is the scan line - set alpha to 128 to make the lines less harsh
						for (var i = 3; i < 4 * overlayHeight; i += 8)
							overlay[i] = 128;

						overlaySheet.GetTexture().SetData(overlay, overlaySheetSize.Width, overlaySheetSize.Height);
						overlaySprite = new Sprite(overlaySheet, new Rectangle(0, 0, 1, overlayHeight), TextureChannel.RGBA);

						overlayOrigin = new Vector2((int)(RenderBounds.X * scale + 0.5f), (int)(RenderBounds.Y * scale + 0.5f)) / scale;
						overlaySize = new Vector2(RenderBounds.Width, overlayHeight * halfRowHeight / scale);
						overlayScale = scale;
					}
				}

				if (useOverlay && overlaySprite != null)
					WidgetUtils.DrawSprite(overlaySprite, overlayOrigin, overlaySize);
			}

			if (ShowSubtitles && Subtitles != null)
				DrawSubtitle(playbackSeconds);
		}

		void DrawSubtitle(double playbackSeconds)
		{
			var text = Subtitles.GetTextAt(playbackSeconds);
			if (string.IsNullOrWhiteSpace(text))
				return;

			if (!Game.Renderer.Fonts.TryGetValue(SubtitleFont, out var font))
				return;

			var maxWidth = Math.Max((int)videoSize.X - 32, 120);
			if (!string.Equals(text, lastSubtitleText, StringComparison.Ordinal) ||
				maxWidth != lastSubtitleMaxWidth ||
				!ReferenceEquals(font, lastSubtitleFont))
			{
				var wrapped = WidgetUtils.WrapText(text, maxWidth, font);
				cachedSubtitleTextSize = font.Measure(wrapped);
				cachedSubtitleLines = wrapped.Split('\n');
				cachedSubtitleLineWidths = new int[cachedSubtitleLines.Length];
				for (var i = 0; i < cachedSubtitleLines.Length; i++)
					cachedSubtitleLineWidths[i] = font.Measure(cachedSubtitleLines[i]).X;

				lastSubtitleText = text;
				lastSubtitleMaxWidth = maxWidth;
				lastSubtitleFont = font;
			}

			const int PaddingX = 12;
			const int PaddingY = 6;
			var boxWidth = cachedSubtitleTextSize.X + PaddingX * 2;
			var boxHeight = cachedSubtitleTextSize.Y + PaddingY * 2;
			var boxX = (int)(videoOrigin.X + (videoSize.X - boxWidth) / 2);
			var boxY = (int)(videoOrigin.Y + videoSize.Y - boxHeight - 16);

			Game.Renderer.RgbaColorRenderer.FillRect(
				new Vector3(boxX, boxY, 0),
				new Vector3(boxX + boxWidth, boxY + boxHeight, 0),
				Color.FromArgb(196, 0, 0, 0));

			var lines = cachedSubtitleLines;
			var lineHeight = lines.Length > 0 ? cachedSubtitleTextSize.Y / lines.Length : cachedSubtitleTextSize.Y;
			var y = boxY + PaddingY;
			for (var i = 0; i < lines.Length; i++)
			{
				var lineX = boxX + (boxWidth - cachedSubtitleLineWidths[i]) / 2;
				font.DrawTextWithContrast(lines[i], new Vector2(lineX, y), Color.White, Color.Black, 1);
				y += lineHeight;
			}
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (e.Event != KeyInputEvent.Down || !Skippable)
				return false;

			var hotkey = Hotkey.FromKeyInput(e);
			if (hotkey != CancelKey && (!SkipOnSpace || e.Key != Keycode.SPACE || e.Modifiers != Modifiers.None))
				return false;

			Stop();
			return true;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (!RenderBounds.Contains(mi.Location) || !Skippable)
				return false;

			if (SkipOnMouseClick && mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left && Video != null)
				Stop();

			return true;
		}

		public override string GetCursor(int2 pos)
		{
			return null;
		}

		public void Play()
		{
			PlayThen(onComplete ?? (() => { }));
		}

		public void Resume()
		{
			if (!Paused || Video == null)
				return;

			PlayThen(onComplete);
		}

		public void PlayThen(Action after)
		{
			if (Video == null)
				return;

			onComplete = after;
			if (playTime.ElapsedTicks == 0 && Video.HasAudio)
			{
				var audioData = Video.AudioData;
				if (audioData != null && audioData.Length > 0)
				{
					Game.Sound.PlayVideo(audioData, Video.AudioChannels, Video.SampleBits, Video.SampleRate);
					useAudioClock = !Game.Sound.DummyEngine;
				}
				else
				{
					useAudioClock = false;
				}
			}
			else
			{
				Game.Sound.PlayVideo();
			}

			playTime.Start();
		}

		public void Pause()
		{
			if (Paused || Video == null)
				return;

			playTime.Stop();
			Game.Sound.PauseVideo();
		}

		public void Stop()
		{
			if (Video == null)
				return;

			playTime.Reset();
			useAudioClock = false;
			Game.Sound.StopVideo();
			Video.Reset();
			UploadCurrentFrame();
			var callback = onComplete;
			onComplete = null;
			if (callback != null)
				Game.RunAfterTick(callback);
		}

		public void CloseVideo()
		{
			Interlocked.Increment(ref loadGeneration);
			var videoToDispose = Video;
			if (videoToDispose != null)
			{
				playTime.Reset();
				useAudioClock = false;
				Game.Sound.StopVideo();
				onComplete = null;
				Video = null;
				(videoToDispose as IDisposable)?.Dispose();
			}

			cachedVideoFileName = null;
			Subtitles = null;
			lastSubtitleText = null;
		}

		public override void Removed()
		{
			var onRemoved = OnRemoved;
			OnRemoved = null;
			onRemoved?.Invoke();

			CloseVideo();
			videoSheet?.Dispose();
			videoSheet = null;
			overlaySheet?.Dispose();
			overlaySheet = null;
		}
	}
}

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
using System.Text;
using System.Text.RegularExpressions;
using OpenRA.FileSystem;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed record VideoSubtitleCue(double StartSeconds, double EndSeconds, string Text);

	public sealed class VideoSubtitleTrack
	{
		static readonly Regex HtmlTagRegex = new("<[^>]+>", RegexOptions.Compiled);

		readonly VideoSubtitleCue[] cues;
		readonly double[] maxEndPrefix;

		public IReadOnlyList<VideoSubtitleCue> Cues => cues;

		public VideoSubtitleTrack(VideoSubtitleCue[] cues)
		{
			this.cues = cues ?? [];
			maxEndPrefix = new double[this.cues.Length];
			var runningMax = double.NegativeInfinity;
			for (var i = 0; i < this.cues.Length; i++)
			{
				if (this.cues[i].EndSeconds > runningMax)
					runningMax = this.cues[i].EndSeconds;
				maxEndPrefix[i] = runningMax;
			}
		}

		public string GetTextAt(double timeSeconds)
		{
			if (cues.Length == 0 || !double.IsFinite(timeSeconds) || timeSeconds < 0)
				return null;

			// Binary search for the last cue whose start <= timeSeconds
			var lo = 0;
			var hi = cues.Length - 1;
			var candidate = -1;
			while (lo <= hi)
			{
				var mid = lo + ((hi - lo) >> 1);
				if (cues[mid].StartSeconds <= timeSeconds)
				{
					candidate = mid;
					lo = mid + 1;
				}
				else
				{
					hi = mid - 1;
				}
			}

			if (candidate < 0)
				return null;

			// Handle overlapping cues accurately using prefix-max end times so long overlapping cues are never dropped
			for (var i = candidate; i >= 0; i--)
			{
				if (maxEndPrefix[i] < timeSeconds)
					break;

				if (timeSeconds <= cues[i].EndSeconds)
					return cues[i].Text;
			}

			return null;
		}

		public static VideoSubtitleTrack TryLoadForVideo(
			IReadOnlyFileSystem fileSystem,
			string videoFilename,
			bool allowUnprefixedFallback = true)
		{
			if (fileSystem == null || string.IsNullOrWhiteSpace(videoFilename))
				return null;

			string prefix = null;
			string prefixName = null;
			var bare = videoFilename;
			var pipeIdx = videoFilename.IndexOf('|');
			if (pipeIdx > 0)
			{
				prefixName = videoFilename[..pipeIdx];
				prefix = videoFilename[..(pipeIdx + 1)];
				bare = videoFilename[(pipeIdx + 1)..];
			}

			var stem = Path.ChangeExtension(bare, null);
			if (string.IsNullOrWhiteSpace(stem))
				return null;

			var fileStem = Path.GetFileName(stem);
			var candidates = new List<string>(6);
			if (prefix != null)
			{
				candidates.Add(prefix + stem + ".srt");
				candidates.Add("subtitles/" + prefixName + "/" + fileStem + ".srt");
				candidates.Add("ra2|subtitles/" + prefixName + "/" + fileStem + ".srt");
			}

			if (allowUnprefixedFallback || prefix == null)
			{
				candidates.Add(stem + ".srt");
				candidates.Add("subtitles/" + fileStem + ".srt");
				candidates.Add("ra2|subtitles/" + fileStem + ".srt");
			}

			foreach (var candidate in candidates)
			{
				if (!fileSystem.TryOpen(candidate, out var stream))
					continue;

				using (stream)
				using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
				{
					var track = ParseSrt(reader.ReadToEnd());
					if (track.Cues.Count > 0)
						return track;
				}
			}

			return null;
		}

		public static VideoSubtitleTrack ParseSrt(string content)
		{
			if (string.IsNullOrWhiteSpace(content))
				return new VideoSubtitleTrack([]);

			var cues = new List<VideoSubtitleCue>();
			var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
			var lines = normalized.Split('\n');
			var i = 0;

			while (i < lines.Length)
			{
				while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i]))
					i++;

				if (i >= lines.Length)
					break;

				// Optional numeric sequence index line
				if (!lines[i].Contains("-->", StringComparison.Ordinal))
					i++;

				if (i >= lines.Length)
					break;

				var timingLine = lines[i++];
				if (!TryParseTimingLine(timingLine, out var start, out var end))
				{
					while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
						i++;
					continue;
				}

				var sb = new StringBuilder();
				while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
				{
					var textLine = StripFormatting(lines[i++]).Trim();
					if (textLine.Length == 0)
						continue;

					if (sb.Length > 0)
						sb.Append('\n');
					sb.Append(textLine);
				}

				if (sb.Length > 0 && end > start)
					cues.Add(new VideoSubtitleCue(start, end, sb.ToString()));
			}

			cues.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));
			return new VideoSubtitleTrack(cues.ToArray());
		}

		static string StripFormatting(string line)
		{
			return HtmlTagRegex.Replace(line, "");
		}

		static bool TryParseTimingLine(string line, out double start, out double end)
		{
			start = 0;
			end = 0;
			var arrow = line.IndexOf("-->", StringComparison.Ordinal);
			if (arrow < 0)
				return false;

			var left = line[..arrow].Trim();
			var right = line[(arrow + 3)..].Trim();

			// Strip optional SRT cue positioning metadata after timestamp
			var rightSpace = right.IndexOfAny([' ', '\t']);
			if (rightSpace > 0)
				right = right[..rightSpace];

			return TryParseTimestamp(left, out start) && TryParseTimestamp(right, out end);
		}

		static bool TryParseTimestamp(string text, out double seconds)
		{
			seconds = 0;
			var parts = text.Split(':');
			if (parts.Length != 3)
				return false;

			if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
				return false;
			if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
				return false;

			var secPart = parts[2].Replace(',', '.');
			if (!double.TryParse(secPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs))
				return false;

			if (hours < 0 || minutes < 0 || !double.IsFinite(secs) || secs < 0)
				return false;

			seconds = hours * 3600.0 + minutes * 60.0 + secs;
			return true;
		}
	}
}

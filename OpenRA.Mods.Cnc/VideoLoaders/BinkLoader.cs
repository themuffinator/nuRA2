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

using System.IO;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Video;

namespace OpenRA.Mods.Cnc.VideoLoaders
{
	public class BinkLoader : IVideoLoader
	{
		public bool TryParseVideo(Stream s, bool useFramePadding, out IVideo video)
		{
			video = null;

			if (s == null || !s.CanSeek || s.Length - s.Position < 44)
				return false;

			var startPos = s.Position;
			if (!BinkVideo.TryReadHeader(s, out var header))
				return false;

			try
			{
				video = new BinkVideo(s, useFramePadding, header);
				return true;
			}
			catch (InvalidDataException)
			{
				s.Position = startPos;
				return false;
			}
		}
	}
}

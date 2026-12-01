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
using System.Collections.Generic;
using System.IO;
using System.Text;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Primitives;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Mods.Cnc.FileSystem
{
	public class AudioBagLoader : IPackageLoader
	{
		sealed class BagFile : IReadOnlyPackage
		{
			public string Name { get; private set; }
			public IEnumerable<string> Contents => index.Keys;

			readonly Stream s;
			readonly Dictionary<string, IdxEntry> index;

			public BagFile(Stream s, List<IdxEntry> entries, string filename)
			{
				Name = filename;
				this.s = s;

				index = entries.ToDictionaryWithConflictLog(x => x.Filename, $"{filename} (bag format)", null, x => $"(offs={x.Offset}, len={x.Length})");
			}

			public Stream GetStream(string filename)
			{
				if (!index.TryGetValue(filename, out var entry))
					return null;

				var waveHeaderMemoryStream = new MemoryStream();
				var channels = (ushort)((entry.Flags & 1) > 0 ? 2 : 1);

				if ((entry.Flags & 8) > 0)
				{
					// IMA ADPCM
					var chunkSize = entry.ChunkSize > entry.Length ? entry.Length : entry.ChunkSize;
					var samplesPerChunk = (ushort)(2 * (entry.ChunkSize / channels - 4) + 1);
					var bytesPerSec = (uint)Math.Floor((double)(2 * entry.ChunkSize) / samplesPerChunk * ((double)entry.SampleRate / 2));

					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("RIFF"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)(entry.Length + 52)));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("WAVE"));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fmt "));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)20));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)17));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(channels));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.SampleRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(bytesPerSec));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)chunkSize));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)4));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)2));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(samplesPerChunk));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fact"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)4));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)(4 * entry.Length)));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("data"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length));
				}
				else if ((entry.Flags & 2) > 0)
				{
					// 16-bit PCM
					var blockAlign = (ushort)(2 * channels);
					var byteRate = (uint)(blockAlign * entry.SampleRate);

					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("RIFF"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)(entry.Length + 36)));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("WAVE"));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fmt "));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((uint)16));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)1));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(channels));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.SampleRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(byteRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(blockAlign));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)16));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("data"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length));
				}

				waveHeaderMemoryStream.Seek(0, SeekOrigin.Begin);

				// Construct a merged stream
				var waveStream = SegmentStream.CreateWithoutOwningStream(s, entry.Offset, (int)entry.Length);
				return new MergedStream(waveHeaderMemoryStream, waveStream);
			}

			public bool Contains(string filename)
			{
				return index.ContainsKey(filename);
			}

			public IReadOnlyPackage OpenPackage(string filename, FS context)
			{
				// Not implemented
				return null;
			}

			public void Dispose()
			{
				s.Dispose();
			}
		}

		bool IPackageLoader.TryParsePackage(Stream s, string filename, FS context, out IReadOnlyPackage package)
		{
			if (!filename.EndsWith(".bag", StringComparison.InvariantCultureIgnoreCase))
			{
				package = null;
				return false;
			}

			// A bag file is always accompanied with an .idx counterpart
			// For example: audio.bag requires the audio.idx file
			var indexFilename = Path.ChangeExtension(filename, ".idx");
			List<IdxEntry> entries = null;

			try
			{
				// Build the index and dispose the stream, it is no longer needed after this
				using (var indexStream = context.Open(indexFilename))
					entries = new IdxReader(indexStream).Entries;
			}
			catch
			{
				package = null;
				return false;
			}

			package = new BagFile(s, entries, filename);
			return true;
		}
	}
}

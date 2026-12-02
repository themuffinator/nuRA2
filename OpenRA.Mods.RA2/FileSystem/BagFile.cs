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
			public string Name { get; }
			public IEnumerable<string> Contents => index.Keys;

			readonly Stream s;
			readonly SharedFileHandle sharedFileHandle;
			readonly Dictionary<string, IdxEntry> index;

			public BagFile(Stream s, List<IdxEntry> entries, string filename)
			{
				Name = filename;
				this.s = s;
				if (s.GetType() == typeof(FileStream))
					sharedFileHandle = new SharedFileHandle(((FileStream)s).Name);

				// Populate directly with a case-insensitive comparer so case-variant duplicates in .idx never throw.
				index = new Dictionary<string, IdxEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
				foreach (var entry in entries)
					index.TryAdd(entry.Filename, entry);
			}

			public Stream GetStream(string filename)
			{
				if (!index.TryGetValue(filename, out var entry))
					return null;

				if (entry.Length == 0 || entry.Length > int.MaxValue || entry.SampleRate == 0)
					return null;

				if (entry.Offset > s.Length || entry.Length > s.Length - entry.Offset)
					return null;

				var waveHeaderMemoryStream = new MemoryStream(60);
				var channels = (ushort)((entry.Flags & 1) > 0 ? 2 : 1);

				if ((entry.Flags & 8) > 0)
				{
					// IMA ADPCM
					var headerSize = (uint)(channels * 4);
					var chunkSize = entry.ChunkSize > entry.Length ? entry.Length : entry.ChunkSize;
					if (chunkSize < headerSize || chunkSize > ushort.MaxValue)
					{
						waveHeaderMemoryStream.Dispose();
						return null;
					}

					var rawSamplesPerChunk = 2u * (chunkSize / channels - 4) + 1;
					if (rawSamplesPerChunk > ushort.MaxValue)
					{
						waveHeaderMemoryStream.Dispose();
						return null;
					}

					var samplesPerChunk = (ushort)rawSamplesPerChunk;
					var bytesPerSec = samplesPerChunk > 0
						? (uint)Math.Floor((double)(2 * chunkSize) / samplesPerChunk * ((double)entry.SampleRate / 2))
						: 0u;

					var fullBlocks = entry.Length / chunkSize;
					var remainder = entry.Length % chunkSize;
					var totalSamples = fullBlocks * samplesPerChunk;
					if (remainder >= headerSize)
						totalSamples += 2 * (remainder / channels - 4) + 1;

					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("RIFF"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length + 52));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("WAVE"));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fmt "));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(20u));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)17));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(channels));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.SampleRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(bytesPerSec));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)chunkSize));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)4));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)2));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(samplesPerChunk));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fact"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(4u));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(totalSamples));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("data"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length));
				}
				else if ((entry.Flags & 2) > 0)
				{
					// 16-bit PCM
					var blockAlign = (ushort)(2 * channels);
					var byteRate = blockAlign * entry.SampleRate;

					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("RIFF"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length + 36));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("WAVE"));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("fmt "));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(16u));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)1));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(channels));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.SampleRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(byteRate));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(blockAlign));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes((ushort)16));
					waveHeaderMemoryStream.Write(Encoding.ASCII.GetBytes("data"));
					waveHeaderMemoryStream.Write(BitConverter.GetBytes(entry.Length));
				}
				else
				{
					waveHeaderMemoryStream.Dispose();
					return null;
				}

				waveHeaderMemoryStream.Seek(0, SeekOrigin.Begin);

				// Construct a merged stream
				var waveStream = sharedFileHandle != null
					? new SharedFileSegmentStream(sharedFileHandle, entry.Offset, (int)entry.Length)
					: SegmentStream.CreateWithoutOwningStream(s, entry.Offset, (int)entry.Length);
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
				sharedFileHandle?.Dispose();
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
			if (!context.Exists(indexFilename))
			{
				var upperIdx = Path.ChangeExtension(filename, ".IDX");
				if (context.Exists(upperIdx))
					indexFilename = upperIdx;
				else
				{
					var lowerIdx = Path.ChangeExtension(filename.ToLowerInvariant(), ".idx");
					if (context.Exists(lowerIdx))
						indexFilename = lowerIdx;
				}
			}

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

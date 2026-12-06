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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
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

				var channels = (ushort)((entry.Flags & 1) > 0 ? 2 : 1);
				byte[] headerBytes;

				if ((entry.Flags & 8) > 0)
				{
					// IMA ADPCM
					var headerSize = (uint)(channels * 4);
					var chunkSize = entry.ChunkSize > entry.Length ? entry.Length : entry.ChunkSize;
					if (chunkSize < headerSize || chunkSize > ushort.MaxValue)
						return null;

					var rawSamplesPerChunk = 2u * (chunkSize / channels - 4) + 1;
					if (rawSamplesPerChunk > ushort.MaxValue)
						return null;

					var samplesPerChunk = (ushort)rawSamplesPerChunk;
					var bytesPerSec = samplesPerChunk > 0
						? (uint)Math.Floor((double)(2 * chunkSize) / samplesPerChunk * ((double)entry.SampleRate / 2))
						: 0u;

					var fullBlocks = entry.Length / chunkSize;
					var remainder = entry.Length % chunkSize;
					var totalSamples = fullBlocks * samplesPerChunk;
					if (remainder >= headerSize)
						totalSamples += 2 * (remainder / channels - 4) + 1;

					headerBytes = new byte[60];
					var h = headerBytes.AsSpan();
					"RIFF"u8.CopyTo(h[0..4]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[4..8], entry.Length + 52);
					"WAVE"u8.CopyTo(h[8..12]);
					"fmt "u8.CopyTo(h[12..16]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[16..20], 20u);
					BinaryPrimitives.WriteUInt16LittleEndian(h[20..22], 17);
					BinaryPrimitives.WriteUInt16LittleEndian(h[22..24], channels);
					BinaryPrimitives.WriteUInt32LittleEndian(h[24..28], entry.SampleRate);
					BinaryPrimitives.WriteUInt32LittleEndian(h[28..32], bytesPerSec);
					BinaryPrimitives.WriteUInt16LittleEndian(h[32..34], (ushort)chunkSize);
					BinaryPrimitives.WriteUInt16LittleEndian(h[34..36], 4);
					BinaryPrimitives.WriteUInt16LittleEndian(h[36..38], 2);
					BinaryPrimitives.WriteUInt16LittleEndian(h[38..40], samplesPerChunk);
					"fact"u8.CopyTo(h[40..44]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[44..48], 4u);
					BinaryPrimitives.WriteUInt32LittleEndian(h[48..52], totalSamples);
					"data"u8.CopyTo(h[52..56]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[56..60], entry.Length);
				}
				else if ((entry.Flags & 2) > 0)
				{
					// 16-bit PCM
					var blockAlign = (ushort)(2 * channels);
					var byteRate = blockAlign * entry.SampleRate;

					headerBytes = new byte[44];
					var h = headerBytes.AsSpan();
					"RIFF"u8.CopyTo(h[0..4]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[4..8], entry.Length + 36);
					"WAVE"u8.CopyTo(h[8..12]);
					"fmt "u8.CopyTo(h[12..16]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[16..20], 16u);
					BinaryPrimitives.WriteUInt16LittleEndian(h[20..22], 1);
					BinaryPrimitives.WriteUInt16LittleEndian(h[22..24], channels);
					BinaryPrimitives.WriteUInt32LittleEndian(h[24..28], entry.SampleRate);
					BinaryPrimitives.WriteUInt32LittleEndian(h[28..32], byteRate);
					BinaryPrimitives.WriteUInt16LittleEndian(h[32..34], blockAlign);
					BinaryPrimitives.WriteUInt16LittleEndian(h[34..36], 16);
					"data"u8.CopyTo(h[36..40]);
					BinaryPrimitives.WriteUInt32LittleEndian(h[40..44], entry.Length);
				}
				else
					return null;

				var waveHeaderMemoryStream = new MemoryStream(headerBytes, writable: false);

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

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
using System.Runtime.InteropServices;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.FileFormats
{
	public static class WavReader
	{
		enum WaveType : short { Pcm = 0x1, MsAdpcm = 0x2, ImaAdpcm = 0x11 }

		public static bool LoadSound(Stream s, out Func<Stream> result, out short channels, out int sampleBits, out int sampleRate, out float lengthInSeconds)
		{
			result = null;
			channels = -1;
			sampleBits = -1;
			sampleRate = -1;
			lengthInSeconds = -1;

			if (s.Length - s.Position < 12)
				return false;

			var type = s.ReadASCII(4);
			if (type != "RIFF")
				return false;

			s.ReadInt32(); // File-size
			var format = s.ReadASCII(4);
			if (format != "WAVE")
				return false;

			WaveType audioType = 0;
			var hasFmt = false;
			var dataOffset = -1L;
			var dataSize = -1;
			var uncompressedSize = -1;
			short blockAlign = -1;
			while (s.Position < s.Length)
			{
				if ((s.Position & 1) == 1)
					s.ReadUInt8(); // Alignment

				if (s.Length - s.Position < 8)
					break; // Break if remaining trailing bytes cannot form a chunk header

				var blockType = s.ReadASCII(4);
				var chunkSize = s.ReadUInt32();

				switch (blockType)
				{
					case "fmt ":
						if (chunkSize < 16 || s.Position + chunkSize > s.Length)
							return false;

						var audioFormat = s.ReadInt16();
						audioType = (WaveType)audioFormat;

						if (!Enum.IsDefined(audioType))
							throw new NotSupportedException($"Compression type {audioFormat} is not supported.");

						channels = s.ReadInt16();
						sampleRate = s.ReadInt32();
						s.ReadInt32(); // Byte Rate
						blockAlign = s.ReadInt16();
						sampleBits = s.ReadInt16();
						if (channels <= 0 || sampleRate <= 0 || sampleBits <= 0)
							return false;

						hasFmt = true;
						lengthInSeconds = (float)(s.Length * 8L) / ((long)channels * sampleRate * sampleBits);
						s.Position += chunkSize - 16; // Ignoring any optional extra params
						break;
					case "fact":
						if (chunkSize < 4 || s.Position + chunkSize > s.Length)
							return false;

						uncompressedSize = s.ReadInt32();
						s.Position += chunkSize - 4; // Ignoring other formats than ADPCM, fact chunk not in standard PCM files
						break;
					case "data":
						if (s.Position + chunkSize > s.Length)
							chunkSize = (uint)(s.Length - s.Position); // Handle defective data chunk size by assuming it's the remainder of the file

						if (chunkSize > int.MaxValue)
							return false;

						dataOffset = s.Position;
						dataSize = (int)chunkSize;
						s.Position += chunkSize;
						break;
					case "LIST":
					case "cue ":
					default:
						if (s.Position + chunkSize > s.Length)
							s.Position = s.Length;
						else
							s.Position += chunkSize; // Ignoring chunks we don't want to/know how to handle
						break;
				}
			}

			if (!hasFmt || dataOffset < 0 || dataSize < 0)
				return false;

			// sampleBits refers to the output bitrate, which is always 16 for adpcm.
			if (audioType != WaveType.Pcm)
				sampleBits = 16;

			if (channels != 1 && channels != 2)
				throw new NotSupportedException($"Expected 1 or 2 channels only for WAV file, received: {channels}");

			if (audioType == WaveType.MsAdpcm && (blockAlign <= 0 || blockAlign < channels * 7))
				return false;

			if (audioType == WaveType.ImaAdpcm && (blockAlign <= 0 || blockAlign < channels * 4))
				return false;

			var chan = channels;
			result = () =>
			{
				var audioStream = SegmentStream.CreateWithoutOwningStream(s, dataOffset, dataSize);
				if (audioType == WaveType.ImaAdpcm)
					return new WavStreamImaAdpcm(audioStream, dataSize, blockAlign, chan, uncompressedSize);
				if (audioType == WaveType.MsAdpcm)
					return new WavStreamMsAdpcm(audioStream, dataSize, blockAlign, chan);

				return audioStream; // Data is already PCM format.
			};

			return true;
		}

		sealed class WavStreamImaAdpcm : ReadOnlyAdapterStream
		{
			readonly short channels;
			readonly int dataSize;
			readonly short blockAlign;
			readonly int numBlocks;
			readonly int blockDataSize;
			readonly long outputSize;
			readonly long decodedLength;
			readonly byte[] blockData;

			long outOffset;
			int currentBlock;

			public override long Length => decodedLength;

			public WavStreamImaAdpcm(Stream stream, int dataSize, short blockAlign, short channels, int uncompressedSize)
				: base(stream)
			{
				this.channels = channels;
				this.dataSize = Math.Max(0, dataSize);
				this.blockAlign = blockAlign;
				numBlocks = blockAlign > 0 ? (int)(((long)this.dataSize + blockAlign - 1) / blockAlign) : 0;
				blockDataSize = Math.Max(0, blockAlign - channels * 4);
				outputSize = uncompressedSize > 0 ? (long)uncompressedSize * channels * 2 : long.MaxValue;
				decodedLength = ComputeDecodedLength(this.dataSize, blockAlign, blockDataSize, channels, outputSize);

				blockData = new byte[blockDataSize];
			}

			static long ComputeBlockOutputBytes(int payloadSize, short channels)
			{
				var bytes = (long)channels * 2;
				if (payloadSize > 0)
				{
					var stepBytes = channels * 4;
					bytes += (long)(payloadSize / stepBytes) * 16 * channels;
					if (channels == 1)
						bytes += payloadSize % 4 * 4;
				}

				return bytes;
			}

			static long ComputeDecodedLength(int dataSize, short blockAlign, int blockDataSize, short channels, long outputSize)
			{
				if (blockAlign <= 0 || channels <= 0 || dataSize <= 0)
					return 0;

				var headerSize = channels * 4;
				var fullBlocks = dataSize / blockAlign;
				var total = fullBlocks * ComputeBlockOutputBytes(blockDataSize, channels);
				var trailingBytes = dataSize % blockAlign;
				if (trailingBytes >= headerSize)
					total += ComputeBlockOutputBytes(trailingBytes - headerSize, channels);

				return Math.Min(total, outputSize);
			}

			protected override bool BufferData(Stream baseStream)
			{
				if (currentBlock >= numBlocks)
					return true;

				var headerSize = channels * 4;
				var remaining = dataSize - (long)currentBlock * blockAlign;
				if (remaining < headerSize)
					return true;

				// Decode each block of IMA ADPCM data
				// Each block starts with an initial state per-channel
				Span<int> predictor = stackalloc int[channels];
				Span<int> index = stackalloc int[channels];

				Span<byte> channelData = stackalloc byte[headerSize];
				baseStream.ReadBytes(channelData);
				var cd = 0;
				for (var c = 0; c < channels; c++)
				{
					predictor[c] = (short)(channelData[cd++] | channelData[cd++] << 8);
					index[c] = ((int)channelData[cd++]).Clamp(0, 88);
					cd++; // Unknown/Reserved

					// Output first sample from input
					WriteBufferedInt16((short)predictor[c]);
					outOffset += 2;

					if (outOffset >= outputSize)
						return true;
				}

				// Decode and output remaining data in this block (supporting partial trailing blocks)
				var payloadSize = (int)Math.Min(blockDataSize, remaining - headerSize);
				if (payloadSize > 0)
				{
					Span<byte> decoded = stackalloc byte[16];
					Span<byte> interleaveBuffer = stackalloc byte[channels * 16];
					var blockDataSpan = blockData.AsSpan(0, payloadSize);
					baseStream.ReadBytes(blockDataSpan);
					var blockOffset = 0;
					var stepBytes = channels * 4;
					while (blockOffset + stepBytes <= payloadSize)
					{
						for (var c = 0; c < channels; c++)
						{
							// Decode 4 bytes (to 16 bytes of output) per channel
							ImaAdpcmReader.LoadImaAdpcmSound(blockDataSpan.Slice(blockOffset, 4), ref index[c], ref predictor[c], decoded);

							// Interleave output, one sample per channel
							var interleaveChannelOffset = 2 * c;
							for (var i = 0; i < decoded.Length; i += 2)
							{
								var interleaveSampleOffset = interleaveChannelOffset + i;
								interleaveBuffer[interleaveSampleOffset] = decoded[i];
								interleaveBuffer[interleaveSampleOffset + 1] = decoded[i + 1];
								interleaveChannelOffset += 2 * (channels - 1);
							}

							blockOffset += 4;
						}

						var outputRemaining = outputSize - outOffset;
						var toCopy = (int)Math.Min(outputRemaining, interleaveBuffer.Length);
						WriteBufferedBytes(interleaveBuffer[..toCopy]);

						outOffset += 16 * channels;

						if (outOffset >= outputSize)
							return true;
					}

					// Handle 1..3 leftover mono payload bytes in a partial trailing block
					if (channels == 1 && blockOffset < payloadSize && outOffset < outputSize)
					{
						var tailBytes = payloadSize - blockOffset;
						var tailDecoded = decoded[..(tailBytes * 4)];
						ImaAdpcmReader.LoadImaAdpcmSound(blockDataSpan.Slice(blockOffset, tailBytes), ref index[0], ref predictor[0], tailDecoded);

						var outputRemaining = outputSize - outOffset;
						var toCopy = (int)Math.Min(outputRemaining, tailDecoded.Length);
						WriteBufferedBytes(tailDecoded[..toCopy]);

						outOffset += tailDecoded.Length;

						if (outOffset >= outputSize)
							return true;
					}
				}

				return ++currentBlock >= numBlocks;
			}
		}

		// Format docs https://wiki.multimedia.cx/index.php/Microsoft_ADPCM
		public sealed class WavStreamMsAdpcm : ReadOnlyAdapterStream
		{
			static readonly int[] AdaptationTable =
			[
				230, 230, 230, 230, 307, 409, 512, 614,
				768, 614, 512, 409, 307, 230, 230, 230
			];

			static readonly int[] AdaptCoeff1 = [256, 512, 0, 192, 240, 460, 392];

			static readonly int[] AdaptCoeff2 = [0, -256, 0, 64, 0, -208, -232];

			readonly short channels;
			readonly int blockDataSize;
			readonly int numBlocks;
			readonly long decodedLength;
			readonly byte[] blockData;

			int currentBlock;

			public override long Length => decodedLength;

			public WavStreamMsAdpcm(Stream stream, int dataSize, short blockAlign, short channels)
				: base(stream)
			{
				if (channels != 1 && channels != 2)
					throw new InvalidDataException($"Unsupported MS-ADPCM channel count: {channels}.");

				if (blockAlign <= 0 || blockAlign < channels * 7)
					throw new InvalidDataException($"Invalid MS-ADPCM blockAlign {blockAlign} for {channels} channels.");

				if (dataSize < 0)
					throw new InvalidDataException($"Invalid MS-ADPCM data size {dataSize}.");

				this.channels = channels;
				blockDataSize = blockAlign - channels * 7;
				numBlocks = dataSize / blockAlign;
				decodedLength = (long)numBlocks * (channels + blockDataSize) * 4;

				blockData = new byte[blockDataSize];
			}

			protected override bool BufferData(Stream baseStream)
			{
				if (currentBlock >= numBlocks)
					return true;

				Span<byte> bpred = stackalloc byte[channels];
				Span<short> chanIdelta = stackalloc short[channels];

				Span<short> s1 = stackalloc short[channels];
				Span<short> s2 = stackalloc short[channels];

				baseStream.ReadBytes(bpred);
				for (var c = 0; c < channels; c++)
				{
					if (bpred[c] >= AdaptCoeff1.Length)
						throw new InvalidDataException($"Invalid MS-ADPCM predictor index {bpred[c]}.");
				}

				baseStream.ReadBytes(MemoryMarshal.Cast<short, byte>(chanIdelta));
				baseStream.ReadBytes(MemoryMarshal.Cast<short, byte>(s1));
				baseStream.ReadBytes(MemoryMarshal.Cast<short, byte>(s2));

				EnsureWriteCapacity((channels * 2 + blockDataSize * 2) * 2);

				for (var c = 0; c < channels; c++)
					WriteBufferedInt16(s2[c]);

				for (var c = 0; c < channels; c++)
					WriteBufferedInt16(s1[c]);

				var channelNumber = channels > 1 ? 1 : 0;

				baseStream.ReadBytes(blockData);
				for (var blockindx = 0; blockindx < blockDataSize; blockindx++)
				{
					var bytecode = blockData[blockindx];

					// Decode the first nibble, this is always left channel
					WriteBufferedInt16(DecodeNibble((short)((bytecode >> 4) & 0x0F), bpred[0], ref chanIdelta[0], ref s1[0], ref s2[0]));

					// Decode the second nibble, for stereo this will be the right channel
					WriteBufferedInt16(
						DecodeNibble(
							(short)(bytecode & 0x0F),
							bpred[channelNumber],
							ref chanIdelta[channelNumber],
							ref s1[channelNumber],
							ref s2[channelNumber]));
				}

				return ++currentBlock >= numBlocks;
			}

			// This code contains elements from libsndfile
			static short DecodeNibble(short nibble, byte bpred, ref short idelta, ref short s1, ref short s2)
			{
				var predict = (s1 * AdaptCoeff1[bpred] + s2 * AdaptCoeff2[bpred]) >> 8;

				var twosCompliment = (nibble & 0x8) > 0
					? nibble - 0x10
					: nibble;

				s2 = s1;
				s1 = (short)(twosCompliment * idelta + predict).Clamp(-32768, 32767);

				// Compute next Adaptive Scale Factor (ASF), saturating to lower bound of 16
				idelta = (short)((AdaptationTable[nibble] * idelta) >> 8);
				if (idelta < 16)
					idelta = 16;

				return s1;
			}
		}
	}
}

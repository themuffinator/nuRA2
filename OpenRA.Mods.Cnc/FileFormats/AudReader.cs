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
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.FileFormats
{
	[Flags]
	enum SoundFlags : byte
	{
		Stereo = 0x1,
		_16Bit = 0x2,
	}

	enum SoundFormat : byte
	{
		WestwoodCompressed = 1,
		ImaAdpcm = 99,
	}

	struct AudChunk
	{
		public int CompressedSize;
		public int OutputSize;

		public static AudChunk Read(Stream s)
		{
			AudChunk c;
			c.CompressedSize = s.ReadUInt16();
			c.OutputSize = s.ReadUInt16();

			if (s.ReadUInt32() != 0xdeaf)
				throw new InvalidDataException("Chunk header is bogus");

			return c;
		}
	}

	public static class AudReader
	{
		public static bool LoadSound(Stream s, out Func<Stream> result, out int sampleRate, out int sampleBits, out int channels, out float lengthInSeconds)
		{
			result = null;
			sampleRate = 0;
			sampleBits = 0;
			channels = 0;
			lengthInSeconds = 0;

			var startPosition = s.Position;
			try
			{
				if (s.Length - startPosition < 12)
					return false;

				sampleRate = s.ReadUInt16();
				var dataSize = s.ReadInt32();
				var outputSize = s.ReadInt32();
				var audioFlags = (SoundFlags)s.ReadUInt8();
				sampleBits = (audioFlags & SoundFlags._16Bit) == 0 ? 8 : 16;
				channels = (audioFlags & SoundFlags.Stereo) == 0 ? 1 : 2;
				if (sampleRate <= 0 || dataSize < 0 || outputSize < 0)
					return false;

				lengthInSeconds = (float)(outputSize * 8L) / ((long)channels * sampleBits * sampleRate);

				var readFormat = s.ReadUInt8();
				if (!Enum.IsDefined(typeof(SoundFormat), readFormat))
					return false;

				var offsetPosition = s.Position;
				var streamLength = s.Length;
				var remainingBytes = streamLength - offsetPosition;
				if (remainingBytes < 0 || remainingBytes > int.MaxValue)
					return false;

				var segmentLength = (int)remainingBytes;

				result = () =>
				{
					var audioStream = SegmentStream.CreateWithoutOwningStream(s, offsetPosition, segmentLength);

					switch (readFormat)
					{
						case (int)SoundFormat.ImaAdpcm:
							return new ImaAdpcmAudStream(audioStream, outputSize, dataSize);

						case (int)SoundFormat.WestwoodCompressed:
							return new WestwoodCompressedAudStream(audioStream, outputSize, dataSize);

						default:
							throw new NotImplementedException();
					}
				};
			}
			finally
			{
				s.Position = startPosition;
			}

			return true;
		}

		sealed class ImaAdpcmAudStream : ReadOnlyAdapterStream
		{
			readonly int outputSize;
			int dataSize;
			byte[] inputBuffer;

			int currentSample;
			int baseOffset;
			int index;

			public ImaAdpcmAudStream(Stream stream, int outputSize, int dataSize)
				: base(stream)
			{
				this.outputSize = outputSize;
				this.dataSize = dataSize;
			}

			public override long Length => outputSize;

			protected override bool BufferData(Stream baseStream)
			{
				if (dataSize <= 0 || baseOffset >= outputSize || baseStream.Length - baseStream.Position < 8)
					return true;

				var chunk = AudChunk.Read(baseStream);
				if (chunk.CompressedSize > baseStream.Length - baseStream.Position)
					throw new InvalidDataException($"AUD chunk size {chunk.CompressedSize} exceeds remaining stream length.");

				var input = EnsureArraySize(ref inputBuffer, chunk.CompressedSize);
				baseStream.ReadBytes(input);

				EnsureWriteCapacity(chunk.CompressedSize * 4);
				for (var n = 0; n < chunk.CompressedSize && baseOffset < outputSize; n++)
				{
					var b = input[n];

					var t = ImaAdpcmReader.DecodeImaAdpcmSample(b, ref index, ref currentSample);
					WriteBufferedInt16(t);
					baseOffset += 2;

					if (baseOffset < outputSize)
					{
						/* possible that only half of the final byte is used! */
						t = ImaAdpcmReader.DecodeImaAdpcmSample((byte)(b >> 4), ref index, ref currentSample);
						WriteBufferedInt16(t);
						baseOffset += 2;
					}
				}

				dataSize -= 8 + chunk.CompressedSize;

				return dataSize <= 0 || baseOffset >= outputSize;
			}

			static Span<byte> EnsureArraySize(ref byte[] array, int desiredSize)
			{
				if (array == null || array.Length < desiredSize)
					array = new byte[desiredSize];
				return array.AsSpan(..desiredSize);
			}
		}

		sealed class WestwoodCompressedAudStream : ReadOnlyAdapterStream
		{
			readonly int outputSize;
			int dataSize;
			byte[] inputBuffer;
			byte[] outputBuffer;

			public WestwoodCompressedAudStream(Stream stream, int outputSize, int dataSize)
				: base(stream)
			{
				this.outputSize = outputSize;
				this.dataSize = dataSize;
			}

			public override long Length => outputSize;

			protected override bool BufferData(Stream baseStream)
			{
				if (dataSize <= 0 || baseStream.Length - baseStream.Position < 8)
					return true;

				var chunk = AudChunk.Read(baseStream);
				if (chunk.CompressedSize > baseStream.Length - baseStream.Position)
					throw new InvalidDataException($"AUD chunk size {chunk.CompressedSize} exceeds remaining stream length.");

				var input = EnsureArraySize(ref inputBuffer, chunk.CompressedSize);
				var output = EnsureArraySize(ref outputBuffer, chunk.OutputSize);

				baseStream.ReadBytes(input);
				WestwoodCompressedReader.DecodeWestwoodCompressedSample(input, output);

				WriteBufferedBytes(output);

				dataSize -= 8 + chunk.CompressedSize;

				return dataSize <= 0;
			}

			static Span<byte> EnsureArraySize(ref byte[] array, int desiredSize)
			{
				if (array == null || array.Length < desiredSize)
					array = new byte[desiredSize];
				return array.AsSpan(..desiredSize);
			}
		}
	}
}

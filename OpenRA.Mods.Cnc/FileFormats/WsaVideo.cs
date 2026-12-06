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
using OpenRA.Video;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public class WsaVideo : IVideo, IDisposable
	{
		public ushort FrameCount { get; }
		public byte Framerate => 15;
		public ushort Width { get; }
		public ushort Height { get; }

		public byte[] CurrentFrameData { get; }
		public int CurrentFrameIndex { get; private set; }

		public bool HasAudio => false;
		public byte[] AudioData => null;
		public int AudioChannels => 0;
		public int SampleBits => 0;
		public int SampleRate => 0;

		readonly Stream stream;
		readonly byte[] paletteBytes;
		readonly uint[] frameOffsets;
		readonly ushort totalFrameWidth;
		readonly byte[] intermediateData;
		readonly byte[] framePaletteIndexData;

		byte[] rawFrameBuffer = [];
		bool hasPreviousFrame;
		bool disposed;

		public WsaVideo(Stream stream, bool useFramePadding)
		{
			this.stream = stream;

			if (stream.Length - stream.Position < 14)
				throw new InvalidDataException("Invalid WSA header: stream is too short.");

			FrameCount = stream.ReadUInt16();

			stream.ReadUInt16(); // x
			stream.ReadUInt16(); // y

			Width = stream.ReadUInt16();
			Height = stream.ReadUInt16();

			stream.ReadUInt16(); // delta (+37)
			var flags = stream.ReadUInt16();

			if (Width == 0 || Height == 0)
				throw new InvalidDataException($"Invalid WSA dimensions {Width}x{Height}.");

			var offsetTableCount = FrameCount + 2;
			if (stream.Length - stream.Position < offsetTableCount * 4L)
				throw new InvalidDataException("Invalid WSA frame offset table (truncated).");

			frameOffsets = new uint[offsetTableCount];
			for (var i = 0; i < frameOffsets.Length; i++)
				frameOffsets[i] = stream.ReadUInt32();

			paletteBytes = new byte[1024];
			if (flags == 1)
			{
				if (stream.Length - stream.Position < 768)
					throw new InvalidDataException("Invalid WSA palette data (truncated).");

				for (var i = 0; i < paletteBytes.Length;)
				{
					var r = (byte)(stream.ReadUInt8() << 2);
					var g = (byte)(stream.ReadUInt8() << 2);
					var b = (byte)(stream.ReadUInt8() << 2);

					// Replicate high bits into the (currently zero) low bits.
					r |= (byte)(r >> 6);
					g |= (byte)(g >> 6);
					b |= (byte)(b >> 6);

					paletteBytes[i++] = b;
					paletteBytes[i++] = g;
					paletteBytes[i++] = r;
					paletteBytes[i++] = 255;
				}

				for (var i = 0; i < frameOffsets.Length; i++)
					frameOffsets[i] += 768;
			}

			var pixelCount = Width * Height;
			intermediateData = new byte[pixelCount];
			framePaletteIndexData = new byte[pixelCount];

			if (useFramePadding)
			{
				var frameSize = Exts.NextPowerOf2(Math.Max(Width, Height));
				if (frameSize <= 0 || frameSize > ushort.MaxValue || (long)frameSize * frameSize * 4 > int.MaxValue)
					throw new InvalidDataException($"Invalid WSA padded frame size {frameSize}.");

				CurrentFrameData = new byte[frameSize * frameSize * 4];
				totalFrameWidth = (ushort)frameSize;
			}
			else
			{
				if ((long)pixelCount * 4 > int.MaxValue)
					throw new InvalidDataException($"Invalid WSA frame size {Width}x{Height}.");

				CurrentFrameData = new byte[pixelCount * 4];
				totalFrameWidth = Width;
			}

			Reset();
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			stream.Dispose();
			GC.SuppressFinalize(this);
		}

		public void Reset()
		{
			CurrentFrameIndex = 0;
			hasPreviousFrame = false;
			LoadFrame();
		}

		public void AdvanceFrame()
		{
			hasPreviousFrame = true;
			CurrentFrameIndex++;
			LoadFrame();
		}

		void LoadFrame()
		{
			if (CurrentFrameIndex >= FrameCount)
				return;

			var startOffset = frameOffsets[CurrentFrameIndex];
			var endOffset = frameOffsets[CurrentFrameIndex + 1];
			if (endOffset < startOffset || endOffset > stream.Length)
				throw new InvalidDataException($"Invalid WSA frame {CurrentFrameIndex} offset range ({startOffset}..{endOffset}).");

			stream.Seek(startOffset, SeekOrigin.Begin);

			var dataLength = (int)(endOffset - startOffset);
			if (rawFrameBuffer.Length < dataLength)
				rawFrameBuffer = new byte[dataLength];

			stream.ReadBytes(rawFrameBuffer.AsSpan(0, dataLength));

			// Format80 decompression
			LCWCompression.DecodeInto(rawFrameBuffer, intermediateData, 0, srcLength: dataLength);

			// and Format40 decompression
			if (!hasPreviousFrame)
				Array.Clear(framePaletteIndexData, 0, framePaletteIndexData.Length);

			XORDeltaCompression.DecodeInto(intermediateData, framePaletteIndexData, 0);

			var c = 0;
			var position = 0;
			for (var y = 0; y < Height; y++)
			{
				for (var x = 0; x < Width; x++)
				{
					var colorIndex = framePaletteIndexData[c++];
					CurrentFrameData[position++] = paletteBytes[colorIndex * 4];
					CurrentFrameData[position++] = paletteBytes[colorIndex * 4 + 1];
					CurrentFrameData[position++] = paletteBytes[colorIndex * 4 + 2];
					CurrentFrameData[position++] = paletteBytes[colorIndex * 4 + 3];
				}

				// Recalculate the position in the byte array to the start of the next pixel row just in case there is padding in the frame.
				position = (y + 1) * totalFrameWidth * 4;
			}
		}
	}
}

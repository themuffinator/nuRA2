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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.SpriteLoaders
{
	public class ShpTSLoader : ISpriteLoader
	{
		sealed class ShpTSFrame : ISpriteFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size { get; }
			public Size FrameSize { get; }
			public Vector2 Offset { get; }
			public byte[] Data { get; set; }
			public bool DisableExportPadding => false;

			public readonly uint FileOffset;
			public readonly byte Format;

			public ShpTSFrame(Stream s, long streamStart, Size frameSize, ref byte[] scratch)
			{
				var x = s.ReadUInt16();
				var y = s.ReadUInt16();
				var width = s.ReadUInt16();
				var height = s.ReadUInt16();

				// Pad the dimensions to an even number to avoid issues with half-integer offsets
				var dataWidth = (int)width;
				var dataHeight = (int)height;
				if (dataWidth % 2 == 1)
					dataWidth++;

				if (dataHeight % 2 == 1)
					dataHeight++;

				if (dataWidth > 16384 || dataHeight > 16384)
					throw new InvalidDataException($"Invalid SHP TS frame dimensions ({dataWidth}x{dataHeight}).");

				Offset = new Vector2(x + (dataWidth - frameSize.Width) / 2, y + (dataHeight - frameSize.Height) / 2);
				Size = new Size(dataWidth, dataHeight);
				FrameSize = frameSize;

				Format = s.ReadUInt8();
				s.Position += 11;
				FileOffset = s.ReadUInt32();

				var pixelCount = checked(dataWidth * dataHeight);
				if (FileOffset == 0)
				{
					Data = pixelCount > 0 ? new byte[pixelCount] : [];
					return;
				}

				var framePos = streamStart + FileOffset;
				if (framePos < 0 || framePos > s.Length)
					throw new InvalidDataException($"Invalid SHP TS frame offset {FileOffset}.");

				// Parse the frame data as we go (but remember to jump back to the header before returning!)
				var start = s.Position;
				s.Position = framePos;

				Data = new byte[pixelCount];

				if (Format == 3)
				{
					// Format 3 provides RLE-zero compressed scanlines
					for (var j = 0; j < height; j++)
					{
						if (s.Length - s.Position < 2)
							throw new InvalidDataException("Unexpected end of stream in SHP TS Format 3 scanline header.");

						var rawLength = s.ReadUInt16();
						if (rawLength < 2)
							throw new InvalidDataException($"Invalid SHP TS scanline length {rawLength}.");

						var length = rawLength - 2;
						if (s.Length - s.Position < length)
							throw new InvalidDataException($"SHP TS scanline length {length} exceeds remaining stream bytes.");

						if (scratch.Length < length)
							scratch = new byte[length];

						s.ReadBytes(scratch, 0, length);
						RLEZerosCompression.DecodeInto(scratch.AsSpan(0, length), Data.AsSpan(), dataWidth * j);
					}
				}
				else
				{
					// Format 2 provides uncompressed length-prefixed scanlines
					// Formats 1 and 0 provide an uncompressed full-width row
					for (var j = 0; j < height; j++)
					{
						int length;
						if (Format == 2)
						{
							if (s.Length - s.Position < 2)
								throw new InvalidDataException("Unexpected end of stream in SHP TS Format 2 scanline header.");

							var rawLength = s.ReadUInt16();
							if (rawLength < 2)
								throw new InvalidDataException($"Invalid SHP TS scanline length {rawLength}.");

							length = rawLength - 2;
						}
						else
							length = width;

						if (length > dataWidth || s.Length - s.Position < length)
							throw new InvalidDataException($"SHP TS scanline length {length} exceeds frame width {dataWidth} or stream length.");

						s.ReadBytes(Data, dataWidth * j, length);
					}
				}

				s.Position = start;
			}
		}

		static bool IsShpTS(Stream s)
		{
			var start = s.Position;
			try
			{
				if (s.Length - start < 8)
					return false;

				// First word is zero
				if (s.ReadUInt16() != 0)
					return false;

				// Sanity Check the image count
				s.Position += 4;
				var imageCount = s.ReadUInt16();
				if (imageCount == 0 || s.Position + 24L * imageCount > s.Length)
					return false;

				// Check the image size and compression type format flag
				// Some files define bogus frames, so loop until we find a valid one
				s.Position += 4;
				ushort w, h;
				var f = 0;
				byte type;
				do
				{
					w = s.ReadUInt16();
					h = s.ReadUInt16();
					type = s.ReadUInt8();

					// Zero sized frames always define a non-zero type
					if ((w == 0 || h == 0) && type == 0)
						return false;

					if (++f >= imageCount || s.Length - s.Position < 19)
						break;

					s.Position += 19;
				}
				while (w == 0 && h == 0);

				return f == imageCount || type < 4;
			}
			finally
			{
				s.Position = start;
			}
		}

		static ShpTSFrame[] ParseFrames(Stream s)
		{
			var start = s.Position;

			s.ReadUInt16();
			var width = s.ReadUInt16();
			var height = s.ReadUInt16();
			var size = new Size(width, height);
			var frameCount = s.ReadUInt16();

			var scratch = Array.Empty<byte>();
			var frames = new ShpTSFrame[frameCount];
			for (var i = 0; i < frames.Length; i++)
				frames[i] = new ShpTSFrame(s, start, size, ref scratch);

			s.Position = start;
			return frames;
		}

		public bool TryParseSprite(Stream s, string filename, out ISpriteFrame[] frames, out TypeDictionary metadata)
		{
			metadata = null;
			if (!IsShpTS(s))
			{
				frames = null;
				return false;
			}

			frames = ParseFrames(s);
			return true;
		}
	}
}

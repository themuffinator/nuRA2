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
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.SpriteLoaders
{
	public class TmpTSLoader : ISpriteLoader
	{
		sealed class TmpTSDepthFrame : ISpriteFrame
		{
			readonly TmpTSFrame parent;

			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size => parent.Size;
			public Size FrameSize => Size;
			public Vector2 Offset => parent.Offset;
			public byte[] Data => parent.DepthData;
			public bool DisableExportPadding => false;

			public TmpTSDepthFrame(TmpTSFrame parent)
			{
				this.parent = parent;
			}
		}

		sealed class TmpTSFrame : ISpriteFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size { get; }
			public Size FrameSize => Size;
			public Vector2 Offset { get; }
			public byte[] Data { get; set; }
			public byte[] DepthData { get; set; }
			public bool DisableExportPadding => false;

			public TmpTSFrame(Stream s, bool hasData, Size size, int u, int v, ref byte[] scratch)
			{
				if (hasData)
				{
					Size = size;

					// Skip unnecessary header data
					s.Position += 20;

					// Extra data is specified relative to the top-left of the template
					var extraX = s.ReadInt32() - (u - v) * size.Width / 2;
					var extraY = s.ReadInt32() - (u + v) * size.Height / 2;
					var extraWidth = s.ReadInt32();
					var extraHeight = s.ReadInt32();
					var flags = s.ReadUInt32();

					var bounds = new Rectangle(0, 0, size.Width, size.Height);
					if ((flags & 0x01) != 0)
					{
						if (extraWidth < 0 || extraHeight < 0 || extraWidth > 4096 || extraHeight > 4096)
							throw new InvalidDataException($"Invalid TMP TS extra bounds ({extraWidth}x{extraHeight}).");

						var extraBounds = new Rectangle(extraX, extraY, extraWidth, extraHeight);
						bounds = Rectangle.Union(bounds, extraBounds);
						if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Width > 8192 || bounds.Height > 8192)
							throw new InvalidDataException($"Invalid TMP TS combined frame bounds ({bounds.Width}x{bounds.Height}).");

						Offset = new Vector2(bounds.X + 0.5f * (bounds.Width - size.Width), bounds.Y + 0.5f * (bounds.Height - size.Height));
						Size = new Size(bounds.Width, bounds.Height);
					}

					// Skip unnecessary header data
					s.Position += 12;

					var pixelCount = checked(bounds.Width * bounds.Height);
					Data = new byte[pixelCount];
					DepthData = new byte[pixelCount];

					UnpackTileData(s, Data, size, bounds);
					UnpackTileData(s, DepthData, size, bounds);

					if ((flags & 0x01) == 0 || extraWidth == 0 || extraHeight == 0)
						return;

					var extraCount = checked(extraWidth * extraHeight);
					if (s.Length - s.Position < extraCount * 2L)
						throw new InvalidDataException($"TMP TS extra data ({extraCount * 2L} bytes) exceeds remaining stream bytes.");

					if (scratch.Length < extraCount)
						scratch = new byte[extraCount];

					// Load extra data (cliff faces, etc) in bulk
					s.ReadBytes(scratch, 0, extraCount);
					var srcIdx = 0;
					for (var j = 0; j < extraHeight; j++)
					{
						var start = (j + extraY - bounds.Y) * bounds.Width + extraX - bounds.X;
						for (var i = 0; i < extraWidth; i++)
						{
							var extra = scratch[srcIdx++];
							if (extra != 0)
								Data[start + i] = extra;
						}
					}

					// Extra data depth in bulk
					s.ReadBytes(scratch, 0, extraCount);
					srcIdx = 0;
					for (var j = 0; j < extraHeight; j++)
					{
						var start = (j + extraY - bounds.Y) * bounds.Width + extraX - bounds.X;
						for (var i = 0; i < extraWidth; i++)
						{
							var extra = scratch[srcIdx++];

							// XCC source indicates that there are only 32 valid values
							if (extra < 32)
								DepthData[start + i] = extra;
						}
					}
				}
				else
				{
					Data = [];
					DepthData = [];
				}
			}
		}

		static void UnpackTileData(Stream s, byte[] data, Size size, Rectangle frameBounds)
		{
			var width = 4;
			for (var j = 0; j < size.Height; j++)
			{
				var start = (j - frameBounds.Y) * frameBounds.Width + (size.Width - width) / 2 - frameBounds.X;
				if (width < 0 || start < 0 || start + width > data.Length || s.Length - s.Position < width)
					throw new InvalidDataException($"Invalid TMP TS scanline unpack range (row={j}, start={start}, width={width}).");

				if (width > 0)
					s.ReadBytes(data, start, width);

				width += (j < size.Height / 2 - 1 ? 1 : -1) * 4;
			}
		}

		static bool IsTmpTS(Stream s)
		{
			var start = s.Position;
			try
			{
				if (s.Length - start < 20)
					return false;

				var templateWidth = s.ReadUInt32();
				var templateHeight = s.ReadUInt32();
				var sx = s.ReadUInt32();
				var sy = s.ReadUInt32();
				if (sx == 0 || sy == 0 || sx > 4096 || sy > 4096)
					return false;

				var tileCount = (long)templateWidth * templateHeight;
				if (tileCount <= 0 || tileCount > 1024 || start + 16 + tileCount * 4 > s.Length)
					return false;

				// Find the first non-empty frame
				uint offset = 0;
				for (var i = 0; i < tileCount && offset == 0; i++)
					offset = s.ReadUInt32();

				if (offset == 0 || start + offset > s.Length - 52)
					return false;

				s.Position = start + offset + 12;
				var test = s.ReadUInt32();

				return test == sx * sy / 2 + 52;
			}
			finally
			{
				s.Position = start;
			}
		}

		static ISpriteFrame[] ParseFrames(Stream s)
		{
			var start = s.Position;
			var templateWidth = s.ReadUInt32();
			var templateHeight = s.ReadUInt32();
			var tileWidth = s.ReadInt32();
			var tileHeight = s.ReadInt32();
			var size = new Size(tileWidth, tileHeight);
			var offsets = new uint[templateWidth * templateHeight];
			for (var i = 0; i < offsets.Length; i++)
				offsets[i] = s.ReadUInt32();

			// Depth information are stored as a second set of frames (like split shadows)
			var stride = offsets.Length;
			var tiles = new ISpriteFrame[stride * 2];
			var scratch = Array.Empty<byte>();

			for (var j = 0; j < templateHeight; j++)
			{
				for (var i = 0; i < templateWidth; i++)
				{
					var k = j * templateWidth + i;
					var hasData = offsets[k] != 0;
					if (hasData)
					{
						var tilePos = start + offsets[k];
						if (tilePos > s.Length - 52)
							throw new InvalidDataException($"Invalid TMP TS tile offset {offsets[k]}.");

						s.Position = tilePos;
					}

					var frame = new TmpTSFrame(s, hasData, size, i, j, ref scratch);
					tiles[k] = frame;
					tiles[k + stride] = new TmpTSDepthFrame(frame);
				}
			}

			s.Position = start;
			return tiles;
		}

		public bool TryParseSprite(Stream s, string filename, out ISpriteFrame[] frames, out TypeDictionary metadata)
		{
			metadata = null;
			if (!IsTmpTS(s))
			{
				frames = null;
				return false;
			}

			frames = ParseFrames(s);
			return true;
		}
	}
}

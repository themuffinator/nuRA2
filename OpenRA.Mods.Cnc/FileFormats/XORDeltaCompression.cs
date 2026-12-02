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

using System.IO;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.Cnc.FileFormats
{
	// Data that is to be XORed against another set of data (aka Format40)
	public static class XORDeltaCompression
	{
		public static int DecodeInto(byte[] src, byte[] dest, int srcOffset)
		{
			if (srcOffset < 0 || srcOffset > src.Length)
				throw new InvalidDataException($"XOR delta source offset {srcOffset} is out of bounds for length {src.Length}.");

			var ctx = new FastByteReader(src, srcOffset);
			var destIndex = 0;

			while (true)
			{
				if (ctx.Remaining() < 1)
					throw new InvalidDataException("Truncated XOR delta stream.");

				var i = ctx.ReadByte();
				if ((i & 0x80) == 0)
				{
					var count = i & 0x7F;
					if (count == 0)
					{
						// case 6
						if (ctx.Remaining() < 2)
							throw new InvalidDataException("Truncated XOR delta RLE command.");

						count = ctx.ReadByte();
						var value = ctx.ReadByte();
						if (destIndex + count > dest.Length)
							throw new InvalidDataException("XOR delta RLE command exceeds destination buffer.");

						for (var end = destIndex + count; destIndex < end; destIndex++)
							dest[destIndex] ^= value;
					}
					else
					{
						// case 5
						if (ctx.Remaining() < count)
							throw new InvalidDataException("Truncated XOR delta literal command.");
						if (destIndex + count > dest.Length)
							throw new InvalidDataException("XOR delta literal command exceeds destination buffer.");

						for (var end = destIndex + count; destIndex < end; destIndex++)
							dest[destIndex] ^= ctx.ReadByte();
					}
				}
				else
				{
					var count = i & 0x7F;
					if (count == 0)
					{
						if (ctx.Remaining() < 2)
							throw new InvalidDataException("Truncated XOR delta extended command.");

						count = ctx.ReadWord();
						if (count == 0)
							return destIndex;

						if ((count & 0x8000) == 0)
						{
							// case 2
							var skip = count & 0x7FFF;
							if (destIndex + skip > dest.Length)
								throw new InvalidDataException("XOR delta skip exceeds destination buffer.");

							destIndex += skip;
						}
						else if ((count & 0x4000) == 0)
						{
							// case 3
							var len = count & 0x3FFF;
							if (ctx.Remaining() < len)
								throw new InvalidDataException("Truncated XOR delta long literal command.");
							if (destIndex + len > dest.Length)
								throw new InvalidDataException("XOR delta long literal command exceeds destination buffer.");

							for (var end = destIndex + len; destIndex < end; destIndex++)
								dest[destIndex] ^= ctx.ReadByte();
						}
						else
						{
							// case 4
							var len = count & 0x3FFF;
							if (ctx.Remaining() < 1)
								throw new InvalidDataException("Truncated XOR delta long RLE command.");
							if (destIndex + len > dest.Length)
								throw new InvalidDataException("XOR delta long RLE command exceeds destination buffer.");

							var value = ctx.ReadByte();
							for (var end = destIndex + len; destIndex < end; destIndex++)
								dest[destIndex] ^= value;
						}
					}
					else
					{
						// case 1
						if (destIndex + count > dest.Length)
							throw new InvalidDataException("XOR delta short skip exceeds destination buffer.");

						destIndex += count;
					}
				}
			}
		}
	}
}

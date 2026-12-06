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

namespace OpenRA.Mods.Cnc.FileFormats
{
	// Lempel - Castle - Welch algorithm (aka Format80)
	public static class LCWCompression
	{
		static void ReplicatePrevious(byte[] dest, int destIndex, int srcIndex, int count)
		{
			if (srcIndex < 0 || srcIndex > destIndex)
				throw new InvalidDataException($"LCW lookbehind out of bounds: srcIndex={srcIndex}, destIndex={destIndex}.");

			if (destIndex - srcIndex == 1)
				dest.AsSpan(destIndex, count).Fill(dest[destIndex - 1]);
			else if (destIndex - srcIndex >= count)
				Buffer.BlockCopy(dest, srcIndex, dest, destIndex, count);
			else
			{
				for (var i = 0; i < count; i++)
					dest[destIndex + i] = dest[srcIndex + i];
			}
		}

		public static int DecodeInto(byte[] src, byte[] dest, int srcOffset = 0, bool reverse = false, int srcLength = -1)
		{
			if (srcOffset < 0 || srcOffset > src.Length)
				throw new InvalidDataException($"LCW source offset {srcOffset} is out of bounds for length {src.Length}.");

			if (srcLength >= 0 && srcLength > src.Length - srcOffset)
				throw new InvalidDataException($"LCW source slice ({srcOffset}+{srcLength}) exceeds length {src.Length}.");

			var ctx = new FastByteReader(src, srcOffset, srcLength);
			var destIndex = 0;
			while (true)
			{
				if (ctx.Remaining() < 1)
					throw new InvalidDataException("Truncated LCW stream.");

				var i = ctx.ReadByte();
				if ((i & 0x80) == 0)
				{
					// case 2
					if (ctx.Remaining() < 1)
						throw new InvalidDataException("Truncated LCW stream.");

					var secondByte = ctx.ReadByte();
					var count = ((i & 0x70) >> 4) + 3;
					var rpos = ((i & 0xf) << 8) + secondByte;

					if (destIndex + count > dest.Length)
						return destIndex;

					ReplicatePrevious(dest, destIndex, destIndex - rpos, count);
					destIndex += count;
				}
				else if ((i & 0x40) == 0)
				{
					// case 1
					var count = i & 0x3F;
					if (count == 0)
						return destIndex;

					if (ctx.Remaining() < count)
						throw new InvalidDataException("Truncated LCW literal copy.");
					if (destIndex + count > dest.Length)
						throw new InvalidDataException("LCW literal copy exceeds destination buffer.");

					ctx.CopyTo(dest, destIndex, count);
					destIndex += count;
				}
				else
				{
					var count3 = i & 0x3F;
					if (count3 == 0x3E)
					{
						// case 4
						if (ctx.Remaining() < 3)
							throw new InvalidDataException("Truncated LCW RLE command.");

						var count = ctx.ReadWord();
						var color = ctx.ReadByte();
						if (destIndex + count > dest.Length)
							throw new InvalidDataException("LCW RLE fill exceeds destination buffer.");

						dest.AsSpan(destIndex, count).Fill(color);
						destIndex += count;
					}
					else
					{
						// If count3 == 0x3F it's case 5, else case 3
						var needed = count3 == 0x3F ? 4 : 2;
						if (ctx.Remaining() < needed)
							throw new InvalidDataException("Truncated LCW copy command.");

						var count = count3 == 0x3F ? ctx.ReadWord() : count3 + 3;
						var srcIndex = reverse ? destIndex - ctx.ReadWord() : ctx.ReadWord();
						if (srcIndex < 0 || srcIndex >= destIndex)
							throw new InvalidDataException($"LCW copy source out of bounds: srcIndex={srcIndex}, destIndex={destIndex}.");
						if (destIndex + count > dest.Length)
							throw new InvalidDataException("LCW copy exceeds destination buffer.");

						for (var end = destIndex + count; destIndex < end; destIndex++)
							dest[destIndex] = dest[srcIndex++];
					}
				}
			}
		}

		static int CountSame(byte[] src, int offset, int maxCount)
		{
			maxCount = Math.Min(src.Length - offset, maxCount);
			if (maxCount <= 0)
				return 0;

			var first = src[offset++];
			var count = 1;

			while (count < maxCount && src[offset++] == first)
				count++;

			return count;
		}

		static void WriteCopyBlocks(byte[] src, int offset, int count, MemoryStream output)
		{
			while (count > 0)
			{
				var writeNow = Math.Min(count, 0x3F);
				output.WriteByte((byte)(0x80 | writeNow));
				output.Write(src, offset, writeNow);

				count -= writeNow;
				offset += writeNow;
			}
		}

		// Quick and dirty LCW encoder version 2
		// Uses raw copy and RLE compression
		public static byte[] Encode(byte[] src)
		{
			using (var ms = new MemoryStream())
			{
				var offset = 0;
				var left = src.Length;
				var blockStart = 0;

				while (offset < left)
				{
					var repeatCount = CountSame(src, offset, 0xFFFF);
					if (repeatCount >= 4)
					{
						// Write what we haven't written up to now
						WriteCopyBlocks(src, blockStart, offset - blockStart, ms);

						// Command 4: Repeat byte n times
						ms.WriteByte(0xFE);

						// Low byte
						ms.WriteByte((byte)(repeatCount & 0xFF));

						// High byte
						ms.WriteByte((byte)(repeatCount >> 8));

						// Value to repeat
						ms.WriteByte(src[offset]);

						offset += repeatCount;
						blockStart = offset;
					}
					else
						offset++;
				}

				// Write what we haven't written up to now
				WriteCopyBlocks(src, blockStart, offset - blockStart, ms);

				// Write terminator
				ms.WriteByte(0x80);

				return ms.ToArray();
			}
		}
	}
}

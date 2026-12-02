#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace OpenRA.Mods.Cnc.FileFormats
{
	/// <summary>
	/// Little-endian (LSB-first) bitstream reader for Bink video and audio streams.
	/// </summary>
	public ref struct BinkBitReader
	{
		readonly ReadOnlySpan<byte> data;
		readonly long totalBits;
		int bytePos;
		ulong bitBuf;
		int bitCount;

		public BinkBitReader(ReadOnlySpan<byte> data)
		{
			this.data = data;
			totalBits = data.Length * 8L;
			bytePos = 0;
			BitsRead = 0;
			bitBuf = 0;
			bitCount = 0;
		}

		public long BitsRead { get; private set; }

		public readonly long BitsLeft => totalBits - BitsRead;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		void EnsureBits(int count)
		{
			while (bitCount < count)
			{
				if (bytePos + 4 <= data.Length)
				{
					var word = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(bytePos, 4));
					bitBuf |= (ulong)word << bitCount;
					bitCount += 32;
					bytePos += 4;
				}
				else if (bytePos < data.Length)
				{
					bitBuf |= (ulong)data[bytePos++] << bitCount;
					bitCount += 8;
				}
				else
				{
					// Pad with zero bits past end of packet, matching FFmpeg's padded bitstream semantics.
					bitCount = 64;
					break;
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int ReadBit()
		{
			if (bitCount == 0)
				EnsureBits(1);

			var bit = (int)(bitBuf & 1UL);
			bitBuf >>= 1;
			bitCount--;
			BitsRead++;
			return bit;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int ReadBits(int count)
		{
			if (count <= 0)
				return 0;

			if (bitCount < count)
				EnsureBits(count);

			var mask = count == 32 ? 0xFFFFFFFFUL : (1UL << count) - 1UL;
			var result = (int)(bitBuf & mask);
			bitBuf >>= count;
			bitCount -= count;
			BitsRead += count;
			return result;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public uint ReadBitsUInt32(int count)
		{
			return (uint)ReadBits(count);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int PeekBits(int count)
		{
			if (count <= 0)
				return 0;

			if (bitCount < count)
				EnsureBits(count);

			var mask = count == 32 ? 0xFFFFFFFFUL : (1UL << count) - 1UL;
			return (int)(bitBuf & mask);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void SkipBits(int count)
		{
			if (count <= 0)
				return;

			BitsRead += count;
			if (count <= bitCount)
			{
				bitBuf >>= count;
				bitCount -= count;
				return;
			}

			count -= bitCount;
			bitBuf = 0;
			bitCount = 0;

			var wholeBytes = count >> 3;
			bytePos = Math.Min(bytePos + wholeBytes, data.Length);
			var remBits = count & 7;
			if (remBits > 0)
			{
				EnsureBits(remBits);
				bitBuf >>= remBits;
				bitCount -= remBits;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Align32()
		{
			var rem = (int)((-BitsRead) & 31);
			if (rem > 0)
				SkipBits(rem);
		}
	}
}

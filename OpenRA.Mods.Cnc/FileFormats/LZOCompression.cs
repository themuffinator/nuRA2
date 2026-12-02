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
#region Additional Copyright & License Information
/*
 * C# port of the crude minilzo source version 2.06 by Frank Razenberg
 * The full LZO package can be found at https://www.oberhumer.com/opensource/lzo/
 *
 * Beware, you should never want to see C# code like this. You were warned.
 * I simply ran the MSVC preprocessor on the original source, changed the datatypes
 * to their C# counterpart and fixed changed some control flow stuff to amend for
 * the different goto semantics between C and C#.
 *
 * Original copyright notice is included below.
*/

/*
 * minilzo.c -- mini subset of the LZO real-time data compression library
 *
 * This file is part of the LZO real-time data compression library.
 *
 * Copyright (C) 2011 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2010 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2009 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2008 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2007 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2006 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2005 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2004 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2003 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2002 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2001 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 2000 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 1999 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 1998 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 1997 Markus Franz Xaver Johannes Oberhumer
 * Copyright (C) 1996 Markus Franz Xaver Johannes Oberhumer
 * All Rights Reserved.
 *
 * The LZO library is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License as
 * published by the Free Software Foundation; either version 2 of
 * the License, or (at your option) any later version.
 *
 * The LZO library is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with the LZO library; see the file COPYING.
 * If not, write to the Free Software Foundation, Inc.,
 * 51 Franklin Street, Fifth Floor, Boston, MA 02110-1301, USA.
 *
 * Markus F.X.J. Oberhumer
 * <markus@oberhumer.com>
 * https://www.oberhumer.com/opensource/lzo/
 */
#endregion

using System;
using System.Buffers.Binary;
using System.IO;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public static class LZOCompression
	{
		const int LzoOk = 0;
		const int LzoInputOverrun = -4;
		const int LzoOutputOverrun = -5;
		const int LzoLookbehindOverrun = -6;
		const int LzoInputNotConsumed = -8;

		static int LZO1xDecompressSafe(ReadOnlySpan<byte> src, Span<byte> dst, out uint outLen)
		{
			outLen = 0;
			var inLen = src.Length;
			var outCap = dst.Length;
			if (inLen == 0)
				return LzoInputOverrun;

			var ip = 0;
			var op = 0;
			uint t = 0;
			int mPos;

			var gtFirstLiteralRun = false;
			var gtMatchNext = false;

			if (src[ip] > 17)
			{
				t = (uint)(src[ip++] - 17);
				if (t < 4)
					gtMatchNext = true;
				else
				{
					var litLen = (int)t;
					if (ip + litLen > inLen)
						return LzoInputOverrun;
					if (op + litLen > outCap)
						return LzoOutputOverrun;

					src.Slice(ip, litLen).CopyTo(dst.Slice(op, litLen));
					ip += litLen;
					op += litLen;
					gtFirstLiteralRun = true;
				}
			}

			while (true)
			{
				if (gtMatchNext)
				{
					gtMatchNext = false;
					goto match_next;
				}

				if (gtFirstLiteralRun)
				{
					gtFirstLiteralRun = false;
					goto first_literal_run;
				}

				if (ip >= inLen)
					return LzoInputOverrun;

				t = src[ip++];
				if (t >= 16)
					goto match;

				if (t == 0)
				{
					while (true)
					{
						if (ip >= inLen)
							return LzoInputOverrun;

						var b = src[ip++];
						if (b != 0)
						{
							t += (uint)(15 + b);
							break;
						}

						t += 255;
						if (t > (uint)outCap)
							return LzoOutputOverrun;
					}
				}

				if ((ulong)t + 3 > (ulong)(inLen - ip))
					return LzoInputOverrun;
				if ((ulong)t + 3 > (ulong)(outCap - op))
					return LzoOutputOverrun;

				var runLen = (int)(t + 3);
				src.Slice(ip, runLen).CopyTo(dst.Slice(op, runLen));
				ip += runLen;
				op += runLen;

			first_literal_run:
				if (ip >= inLen)
					return LzoInputOverrun;

				t = src[ip++];
				if (t >= 16)
					goto match;

				if (ip >= inLen)
					return LzoInputOverrun;

				mPos = op - (1 + 0x0800) - (int)(t >> 2) - (src[ip++] << 2);
				if (mPos < 0)
					return LzoLookbehindOverrun;
				if (op + 3 > outCap)
					return LzoOutputOverrun;

				dst[op++] = dst[mPos++];
				dst[op++] = dst[mPos++];
				dst[op++] = dst[mPos];
				goto match_done;

			match:
				if (t >= 64)
				{
					if (ip >= inLen)
						return LzoInputOverrun;

					mPos = op - 1 - (int)((t >> 2) & 7) - (src[ip++] << 3);
					t = (t >> 5) - 1;
					if (mPos < 0)
						return LzoLookbehindOverrun;

					var copyLen = (int)(t + 2);
					if (copyLen > outCap - op)
						return LzoOutputOverrun;

					for (var i = 0; i < copyLen; i++)
						dst[op++] = dst[mPos++];
					goto match_done;
				}
				else if (t >= 32)
				{
					t &= 31;
					if (t == 0)
					{
						while (true)
						{
							if (ip >= inLen)
								return LzoInputOverrun;

							var b = src[ip++];
							if (b != 0)
							{
								t += (uint)(31 + b);
								break;
							}

							t += 255;
							if (t > (uint)outCap)
								return LzoOutputOverrun;
						}
					}

					if (ip + 2 > inLen)
						return LzoInputOverrun;

					mPos = op - 1 - (BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(ip, 2)) >> 2);
					ip += 2;
				}
				else if (t >= 16)
				{
					mPos = op - (int)((t & 8) << 11);
					t &= 7;
					if (t == 0)
					{
						while (true)
						{
							if (ip >= inLen)
								return LzoInputOverrun;

							var b = src[ip++];
							if (b != 0)
							{
								t += (uint)(7 + b);
								break;
							}

							t += 255;
							if (t > (uint)outCap)
								return LzoOutputOverrun;
						}
					}

					if (ip + 2 > inLen)
						return LzoInputOverrun;

					mPos -= BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(ip, 2)) >> 2;
					ip += 2;
					if (mPos == op)
						goto eof_found;
					mPos -= 0x4000;
				}
				else
				{
					if (ip >= inLen)
						return LzoInputOverrun;

					mPos = op - 1 - (int)(t >> 2) - (src[ip++] << 2);
					if (mPos < 0)
						return LzoLookbehindOverrun;
					if (op + 2 > outCap)
						return LzoOutputOverrun;

					dst[op++] = dst[mPos++];
					dst[op++] = dst[mPos];
					goto match_done;
				}

				if (mPos < 0)
					return LzoLookbehindOverrun;
				if ((ulong)t + 2 > (ulong)(outCap - op))
					return LzoOutputOverrun;

				var matchLen = (int)(t + 2);
				if (op - mPos >= matchLen)
				{
					dst.Slice(mPos, matchLen).CopyTo(dst.Slice(op, matchLen));
					op += matchLen;
				}
				else
				{
					for (var i = 0; i < matchLen; i++)
						dst[op++] = dst[mPos++];
				}

			match_done:
				if (ip < 2)
					return LzoInputOverrun;

				t = (uint)(src[ip - 2] & 3);
				if (t == 0)
					continue;

			match_next:
				if (ip + (int)t + 1 > inLen)
					return LzoInputOverrun;
				if (op + (int)t > outCap)
					return LzoOutputOverrun;

				for (var i = 0; i < (int)t; i++)
					dst[op++] = src[ip++];

				t = src[ip++];
				goto match;
			}

		eof_found:
			outLen = (uint)op;
			return ip == inLen ? LzoOk : (ip < inLen ? LzoInputNotConsumed : LzoInputOverrun);
		}

		public static void DecodeInto(byte[] src, uint srcOffset, uint srcLength, byte[] dest, uint destOffset, ref uint destLength)
		{
			ArgumentNullException.ThrowIfNull(src);
			ArgumentNullException.ThrowIfNull(dest);

			if ((ulong)srcOffset + srcLength > (ulong)src.Length)
				throw new InvalidDataException($"LZO source range ({srcOffset}..{(ulong)srcOffset + srcLength}) exceeds buffer length {src.Length}.");

			if (destOffset > (uint)dest.Length)
				throw new InvalidDataException($"LZO destination offset {destOffset} exceeds buffer length {dest.Length}.");

			var status = LZO1xDecompressSafe(
				src.AsSpan((int)srcOffset, (int)srcLength),
				dest.AsSpan((int)destOffset),
				out destLength);

			if (status != LzoOk && status != LzoInputNotConsumed)
				throw new InvalidDataException($"LZO decompression failed with error code {status}.");
		}
	}
}

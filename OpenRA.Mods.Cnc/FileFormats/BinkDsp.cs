#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * Portions adapted from FFmpeg's Bink DSP routines (LGPL v2.1+):
 *   Copyright (c) 2009 Konstantin Shishkov
 *
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Runtime.CompilerServices;

namespace OpenRA.Mods.Cnc.FileFormats
{
	static class BinkDsp
	{
		const int A1 = 2896; // (1 / sqrt(2)) << 12
		const int A2 = 2217;
		const int A3 = 3784;
		const int A4 = -5352;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static int Mul(int x, int y)
		{
			return unchecked((int)((uint)x * (uint)y)) >> 11;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static void IdctCol(int[] dest, int destOffset, int[] src, int srcOffset)
		{
			var s1 = src[srcOffset + 8];
			var s2 = src[srcOffset + 16];
			var s3 = src[srcOffset + 24];
			var s4 = src[srcOffset + 32];
			var s5 = src[srcOffset + 40];
			var s6 = src[srcOffset + 48];
			var s7 = src[srcOffset + 56];

			if ((s1 | s2 | s3 | s4 | s5 | s6 | s7) == 0)
			{
				var dc = src[srcOffset];
				dest[destOffset] = dc;
				dest[destOffset + 8] = dc;
				dest[destOffset + 16] = dc;
				dest[destOffset + 24] = dc;
				dest[destOffset + 32] = dc;
				dest[destOffset + 40] = dc;
				dest[destOffset + 48] = dc;
				dest[destOffset + 56] = dc;
				return;
			}

			var s0 = src[srcOffset];
			var a0 = s0 + s4;
			var a1 = s0 - s4;
			var a2 = s2 + s6;
			var a3 = Mul(A1, s2 - s6);
			var a4 = s5 + s3;
			var a5 = s5 - s3;
			var a6 = s1 + s7;
			var a7 = s1 - s7;
			var b0 = a4 + a6;
			var b1 = Mul(A3, a5 + a7);
			var b2 = Mul(A4, a5) - b0 + b1;
			var b3 = Mul(A1, a6 - a4) - b2;
			var b4 = Mul(A2, a7) + b3 - b1;

			dest[destOffset] = a0 + a2 + b0;
			dest[destOffset + 8] = a1 + a3 - a2 + b2;
			dest[destOffset + 16] = a1 - a3 + a2 + b3;
			dest[destOffset + 24] = a0 - a2 - b4;
			dest[destOffset + 32] = a0 - a2 + b4;
			dest[destOffset + 40] = a1 - a3 + a2 - b3;
			dest[destOffset + 48] = a1 + a3 - a2 - b2;
			dest[destOffset + 56] = a0 + a2 - b0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static void IdctRowToBytes(byte[] dest, int destOffset, int[] src, int srcOffset)
		{
			var s0 = src[srcOffset];
			var s1 = src[srcOffset + 1];
			var s2 = src[srcOffset + 2];
			var s3 = src[srcOffset + 3];
			var s4 = src[srcOffset + 4];
			var s5 = src[srcOffset + 5];
			var s6 = src[srcOffset + 6];
			var s7 = src[srcOffset + 7];

			var a0 = s0 + s4;
			var a1 = s0 - s4;
			var a2 = s2 + s6;
			var a3 = Mul(A1, s2 - s6);
			var a4 = s5 + s3;
			var a5 = s5 - s3;
			var a6 = s1 + s7;
			var a7 = s1 - s7;
			var b0 = a4 + a6;
			var b1 = Mul(A3, a5 + a7);
			var b2 = Mul(A4, a5) - b0 + b1;
			var b3 = Mul(A1, a6 - a4) - b2;
			var b4 = Mul(A2, a7) + b3 - b1;

			dest[destOffset] = unchecked((byte)((a0 + a2 + b0 + 0x7F) >> 8));
			dest[destOffset + 1] = unchecked((byte)((a1 + a3 - a2 + b2 + 0x7F) >> 8));
			dest[destOffset + 2] = unchecked((byte)((a1 - a3 + a2 + b3 + 0x7F) >> 8));
			dest[destOffset + 3] = unchecked((byte)((a0 - a2 - b4 + 0x7F) >> 8));
			dest[destOffset + 4] = unchecked((byte)((a0 - a2 + b4 + 0x7F) >> 8));
			dest[destOffset + 5] = unchecked((byte)((a1 - a3 + a2 - b3 + 0x7F) >> 8));
			dest[destOffset + 6] = unchecked((byte)((a1 + a3 - a2 - b2 + 0x7F) >> 8));
			dest[destOffset + 7] = unchecked((byte)((a0 + a2 - b0 + 0x7F) >> 8));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static void IdctRowAddToBytes(byte[] dest, int destOffset, int[] src, int srcOffset)
		{
			var s0 = src[srcOffset];
			var s1 = src[srcOffset + 1];
			var s2 = src[srcOffset + 2];
			var s3 = src[srcOffset + 3];
			var s4 = src[srcOffset + 4];
			var s5 = src[srcOffset + 5];
			var s6 = src[srcOffset + 6];
			var s7 = src[srcOffset + 7];

			var a0 = s0 + s4;
			var a1 = s0 - s4;
			var a2 = s2 + s6;
			var a3 = Mul(A1, s2 - s6);
			var a4 = s5 + s3;
			var a5 = s5 - s3;
			var a6 = s1 + s7;
			var a7 = s1 - s7;
			var b0 = a4 + a6;
			var b1 = Mul(A3, a5 + a7);
			var b2 = Mul(A4, a5) - b0 + b1;
			var b3 = Mul(A1, a6 - a4) - b2;
			var b4 = Mul(A2, a7) + b3 - b1;

			dest[destOffset] = unchecked((byte)(dest[destOffset] + ((a0 + a2 + b0 + 0x7F) >> 8)));
			dest[destOffset + 1] = unchecked((byte)(dest[destOffset + 1] + ((a1 + a3 - a2 + b2 + 0x7F) >> 8)));
			dest[destOffset + 2] = unchecked((byte)(dest[destOffset + 2] + ((a1 - a3 + a2 + b3 + 0x7F) >> 8)));
			dest[destOffset + 3] = unchecked((byte)(dest[destOffset + 3] + ((a0 - a2 - b4 + 0x7F) >> 8)));
			dest[destOffset + 4] = unchecked((byte)(dest[destOffset + 4] + ((a0 - a2 + b4 + 0x7F) >> 8)));
			dest[destOffset + 5] = unchecked((byte)(dest[destOffset + 5] + ((a1 - a3 + a2 - b3 + 0x7F) >> 8)));
			dest[destOffset + 6] = unchecked((byte)(dest[destOffset + 6] + ((a1 + a3 - a2 - b2 + 0x7F) >> 8)));
			dest[destOffset + 7] = unchecked((byte)(dest[destOffset + 7] + ((a0 + a2 - b0 + 0x7F) >> 8)));
		}

		public static void IdctPut(byte[] dest, int destOffset, int stride, int[] block, int[] temp)
		{
			for (var i = 0; i < 8; i++)
				IdctCol(temp, i, block, i);

			for (var i = 0; i < 8; i++)
				IdctRowToBytes(dest, destOffset + i * stride, temp, i * 8);
		}

		public static void IdctAdd(byte[] dest, int destOffset, int stride, int[] block, int[] temp)
		{
			for (var i = 0; i < 8; i++)
				IdctCol(temp, i, block, i);

			for (var i = 0; i < 8; i++)
				IdctRowAddToBytes(dest, destOffset + i * stride, temp, i * 8);
		}

		public static void ScaleBlock(byte[] src, byte[] dst, int dstOffset, int stride)
		{
			var srcOffset = 0;
			var row1 = dstOffset;
			var row2 = dstOffset + stride;
			var rowStep = stride * 2;

			for (var j = 0; j < 8; j++)
			{
				for (var i = 0; i < 8; i++)
				{
					var v = src[srcOffset + i];
					var x = i * 2;
					dst[row1 + x] = v;
					dst[row1 + x + 1] = v;
					dst[row2 + x] = v;
					dst[row2 + x + 1] = v;
				}

				srcOffset += 8;
				row1 += rowStep;
				row2 += rowStep;
			}
		}

		public static void AddPixels8(byte[] pixels, int offset, int stride, short[] block)
		{
			var b = 0;
			for (var i = 0; i < 8; i++)
			{
				pixels[offset] = unchecked((byte)(pixels[offset] + block[b]));
				pixels[offset + 1] = unchecked((byte)(pixels[offset + 1] + block[b + 1]));
				pixels[offset + 2] = unchecked((byte)(pixels[offset + 2] + block[b + 2]));
				pixels[offset + 3] = unchecked((byte)(pixels[offset + 3] + block[b + 3]));
				pixels[offset + 4] = unchecked((byte)(pixels[offset + 4] + block[b + 4]));
				pixels[offset + 5] = unchecked((byte)(pixels[offset + 5] + block[b + 5]));
				pixels[offset + 6] = unchecked((byte)(pixels[offset + 6] + block[b + 6]));
				pixels[offset + 7] = unchecked((byte)(pixels[offset + 7] + block[b + 7]));
				offset += stride;
				b += 8;
			}
		}

		public static void CopyBlock8x8(byte[] dst, int dstOffset, byte[] src, int srcOffset, int stride)
		{
			for (var i = 0; i < 8; i++)
			{
				Buffer.BlockCopy(src, srcOffset, dst, dstOffset, 8);
				srcOffset += stride;
				dstOffset += stride;
			}
		}

		public static void CopyBlock8x8Overlapped(byte[] plane, int dstOffset, int srcOffset, int stride, byte[] scratch)
		{
			for (var i = 0; i < 8; i++)
				Buffer.BlockCopy(plane, srcOffset + i * stride, scratch, i * 8, 8);

			for (var i = 0; i < 8; i++)
				Buffer.BlockCopy(scratch, i * 8, plane, dstOffset + i * stride, 8);
		}

		public static void FillBlock(byte[] dst, int dstOffset, int stride, byte value, int size)
		{
			for (var i = 0; i < size; i++)
			{
				dst.AsSpan(dstOffset, size).Fill(value);
				dstOffset += stride;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static byte ClampByte(int value)
		{
			return (uint)value <= 255u ? (byte)value : (value < 0 ? (byte)0 : (byte)255);
		}

		/// <summary>
		/// Converts planar YUV420 (with optional alpha plane) to 32-bit BGRA.
		/// Uses BT.601 studio range for BIKb-BIKi and full range for BIKk.
		/// </summary>
		public static void ConvertYuv420ToBgra(
			byte[] yPlane, int yStride,
			byte[] uPlane, byte[] vPlane, int uvStride,
			byte[] aPlane, int aStride,
			byte[] bgra, int bgraStridePixels,
			int width, int height,
			bool fullRange)
		{
			var bgraStrideBytes = bgraStridePixels * 4;
			if (fullRange)
			{
				for (var y = 0; y < height; y++)
				{
					var yRow = y * yStride;
					var uvRow = (y >> 1) * uvStride;
					var aRow = aPlane != null ? y * aStride : 0;
					var dst = y * bgraStrideBytes;

					for (var x = 0; x < width; x++)
					{
						var luma = yPlane[yRow + x];
						var uvIdx = uvRow + (x >> 1);
						var d = uPlane[uvIdx] - 128;
						var e = vPlane[uvIdx] - 128;

						var r = luma + ((359 * e + 128) >> 8);
						var g = luma - ((88 * d + 183 * e - 128) >> 8);
						var b = luma + ((454 * d + 128) >> 8);

						bgra[dst] = ClampByte(b);
						bgra[dst + 1] = ClampByte(g);
						bgra[dst + 2] = ClampByte(r);
						bgra[dst + 3] = aPlane != null ? aPlane[aRow + x] : (byte)255;
						dst += 4;
					}
				}
			}
			else
			{
				// BT.601 limited (MPEG/studio) range: Y in [16..235], U/V in [16..240]
				for (var y = 0; y < height; y++)
				{
					var yRow = y * yStride;
					var uvRow = (y >> 1) * uvStride;
					var aRow = aPlane != null ? y * aStride : 0;
					var dst = y * bgraStrideBytes;

					for (var x = 0; x < width; x++)
					{
						var c = 298 * (yPlane[yRow + x] - 16) + 128;
						var uvIdx = uvRow + (x >> 1);
						var d = uPlane[uvIdx] - 128;
						var e = vPlane[uvIdx] - 128;

						var r = (c + 409 * e) >> 8;
						var g = (c - 100 * d - 208 * e) >> 8;
						var b = (c + 516 * d) >> 8;

						bgra[dst] = ClampByte(b);
						bgra[dst + 1] = ClampByte(g);
						bgra[dst + 2] = ClampByte(r);
						bgra[dst + 3] = aPlane != null ? aPlane[aRow + x] : (byte)255;
						dst += 4;
					}
				}
			}
		}
	}
}

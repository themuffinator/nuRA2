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
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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
			ref var dstBase = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(pixels), offset);
			ref var blkBase = ref MemoryMarshal.GetArrayDataReference(block);
			for (var i = 0; i < 8; i++)
			{
				ref var row = ref Unsafe.Add(ref dstBase, i * stride);
				ref var b = ref Unsafe.Add(ref blkBase, i * 8);
				row = unchecked((byte)(row + b));
				Unsafe.Add(ref row, 1) = unchecked((byte)(Unsafe.Add(ref row, 1) + Unsafe.Add(ref b, 1)));
				Unsafe.Add(ref row, 2) = unchecked((byte)(Unsafe.Add(ref row, 2) + Unsafe.Add(ref b, 2)));
				Unsafe.Add(ref row, 3) = unchecked((byte)(Unsafe.Add(ref row, 3) + Unsafe.Add(ref b, 3)));
				Unsafe.Add(ref row, 4) = unchecked((byte)(Unsafe.Add(ref row, 4) + Unsafe.Add(ref b, 4)));
				Unsafe.Add(ref row, 5) = unchecked((byte)(Unsafe.Add(ref row, 5) + Unsafe.Add(ref b, 5)));
				Unsafe.Add(ref row, 6) = unchecked((byte)(Unsafe.Add(ref row, 6) + Unsafe.Add(ref b, 6)));
				Unsafe.Add(ref row, 7) = unchecked((byte)(Unsafe.Add(ref row, 7) + Unsafe.Add(ref b, 7)));
			}
		}

		public static void CopyBlock8x8(byte[] dst, int dstOffset, byte[] src, int srcOffset, int stride)
		{
			ref var dstBase = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(dst), dstOffset);
			ref var srcBase = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(src), srcOffset);
			for (var i = 0; i < 8; i++)
			{
				var rowOff = i * stride;
				var val = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcBase, rowOff));
				Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstBase, rowOff), val);
			}
		}

		public static void CopyBlock8x8Overlapped(byte[] plane, int dstOffset, int srcOffset, int stride, byte[] scratch)
		{
			ref var planeBase = ref MemoryMarshal.GetArrayDataReference(plane);
			Span<ulong> rows = stackalloc ulong[8];
			for (var i = 0; i < 8; i++)
				rows[i] = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref planeBase, srcOffset + i * stride));

			for (var i = 0; i < 8; i++)
				Unsafe.WriteUnaligned(ref Unsafe.Add(ref planeBase, dstOffset + i * stride), rows[i]);
		}

		public static void FillBlock(byte[] dst, int dstOffset, int stride, byte value, int size)
		{
			if (size == 8)
			{
				var packed = value * 0x0101010101010101UL;
				ref var dstBase = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(dst), dstOffset);
				for (var i = 0; i < 8; i++)
					Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstBase, i * stride), packed);
				return;
			}

			if (size == 16)
			{
				var packed = Vector128.Create(value);
				ref var dstBase = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(dst), dstOffset);
				for (var i = 0; i < 16; i++)
					Vector128.StoreUnsafe(packed, ref Unsafe.Add(ref dstBase, i * stride));
				return;
			}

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
		/// Reusable L1-sized scratch buffers for <see cref="DeinterlaceYuv420"/>.
		/// </summary>
		public sealed class DeinterlaceScratch
		{
			public readonly int Width;
			public readonly byte[][] PeakRows = new byte[5][];
			public readonly byte[][] TroughRows = new byte[5][];
			public readonly byte[][] MotionRows = new byte[5][];
			public readonly byte[] CombRaw;
			public readonly byte[] MotionRaw;
			public readonly byte[][] AlphaRows = new byte[2][];

			public DeinterlaceScratch(int width)
			{
				Width = width;
				for (var i = 0; i < 5; i++)
				{
					PeakRows[i] = new byte[width];
					TroughRows[i] = new byte[width];
					MotionRows[i] = new byte[width];
				}

				CombRaw = new byte[width];
				MotionRaw = new byte[width];
				AlphaRows[0] = new byte[width];
				AlphaRows[1] = new byte[width];
			}
		}

		/// <summary>
		/// Applies a motion- and comb-adaptive vertical deinterlacer to decoded YUV420 planes without mutating
		/// the source reference planes. Uses a 5-row peak/trough alternation detector gated by inter-frame luma
		/// motion and a 5-tap [1, 4, 6, 4, 1]/16 vertical kernel (with 3-tap [1, 2, 1]/4 chroma filtering) so
		/// both native 480i combing (0.50 cycles/px) and vertically scaled 480i->600p combing (0.40 cycles/px,
		/// as in Yuri's Revenge 800x600 FMVs) are cleanly suppressed while static detail, progressive CGI/UI,
		/// and single-row horizontal lines remain untouched.
		/// </summary>
		public static void DeinterlaceYuv420(
			byte[] ySrc, int ySrcStride,
			byte[] prevY, int prevYStride,
			byte[] uSrc, byte[] vSrc, int uvSrcStride,
			byte[] yDst, int yDstStride,
			byte[] uDst, byte[] vDst, int uvDstStride,
			int width, int height,
			DeinterlaceScratch scratch)
		{
			if (width <= 0 || height <= 0)
				return;

			var chromaW = (width + 1) >> 1;
			var chromaH = (height + 1) >> 1;

			if (height < 5 || width < 3)
			{
				for (var y = 0; y < height; y++)
					ySrc.AsSpan(y * ySrcStride, width).CopyTo(yDst.AsSpan(y * yDstStride, width));

				for (var cy = 0; cy < chromaH; cy++)
				{
					uSrc.AsSpan(cy * uvSrcStride, chromaW).CopyTo(uDst.AsSpan(cy * uvDstStride, chromaW));
					vSrc.AsSpan(cy * uvSrcStride, chromaW).CopyTo(vDst.AsSpan(cy * uvDstStride, chromaW));
				}

				return;
			}

			// Thresholds are scaled by 4 to match the unnormalized [1, 2, 1] horizontal sum.
			const int CombLo4 = 14; // 3.5 luma levels
			const int CombHi4 = 40; // 10.0 luma levels
			const int CombSpan4 = CombHi4 - CombLo4;
			const int MotLo4 = 12; // 3.0 luma levels
			const int MotHi4 = 36; // 9.0 luma levels
			const int MotSpan4 = MotHi4 - MotLo4;
			const int NoPrevCombLo4 = 40; // 10.0 luma levels on Frame 0 / BIKb
			const int NoPrevCombHi4 = 96; // 24.0 luma levels
			const int NoPrevCombSpan4 = NoPrevCombHi4 - NoPrevCombLo4;

			var hasPrev = prevY != null;
			var combMinThreshold = hasPrev ? CombLo4 : NoPrevCombLo4;
			var peakRows = scratch.PeakRows;
			var troughRows = scratch.TroughRows;
			var motionRows = scratch.MotionRows;
			var combRaw = scratch.CombRaw;
			var motionRaw = scratch.MotionRaw;
			var alphaRows = scratch.AlphaRows;

			// Prime rows 0, 1, 2 into ring slots 0, 1, 2.
			ComputeDeinterlaceRowMetrics(ySrc, ySrcStride, prevY, prevYStride, width, height, 0, peakRows[0], troughRows[0], motionRows[0]);
			ComputeDeinterlaceRowMetrics(ySrc, ySrcStride, prevY, prevYStride, width, height, 1, peakRows[1], troughRows[1], motionRows[1]);
			ComputeDeinterlaceRowMetrics(ySrc, ySrcStride, prevY, prevYStride, width, height, 2, peakRows[2], troughRows[2], motionRows[2]);

			var evenRowHadComb = false;

			for (var y = 0; y < height; y++)
			{
				if (y >= 1 && y + 2 < height)
				{
					var rNew = y + 2;
					var slot = rNew % 5;
					ComputeDeinterlaceRowMetrics(
						ySrc, ySrcStride, prevY, prevYStride, width, height, rNew,
						peakRows[slot], troughRows[slot], motionRows[slot]);
				}

				var r0 = y >= 2 ? y - 2 : 0;
				var r1 = y >= 1 ? y - 1 : 0;
				var r2 = y;
				var r3 = y + 1 < height ? y + 1 : height - 1;
				var r4 = y + 2 < height ? y + 2 : height - 1;

				var s0 = r0 % 5;
				var s1 = r1 % 5;
				var s2 = r2 % 5;
				var s3 = r3 % 5;
				var s4 = r4 % 5;

				var p0 = peakRows[s0];
				var p1 = peakRows[s1];
				var p2 = peakRows[s2];
				var p3 = peakRows[s3];
				var p4 = peakRows[s4];

				var t0 = troughRows[s0];
				var t1 = troughRows[s1];
				var t2 = troughRows[s2];
				var t3 = troughRows[s3];
				var t4 = troughRows[s4];

				var maxCombInRow = 0;
				var simdWidth = width & ~15;
				var xComb = 0;
				if (simdWidth > 0)
				{
					ref var p0Base = ref MemoryMarshal.GetArrayDataReference(p0);
					ref var p1Base = ref MemoryMarshal.GetArrayDataReference(p1);
					ref var p2Base = ref MemoryMarshal.GetArrayDataReference(p2);
					ref var p3Base = ref MemoryMarshal.GetArrayDataReference(p3);
					ref var p4Base = ref MemoryMarshal.GetArrayDataReference(p4);
					ref var t0Base = ref MemoryMarshal.GetArrayDataReference(t0);
					ref var t1Base = ref MemoryMarshal.GetArrayDataReference(t1);
					ref var t2Base = ref MemoryMarshal.GetArrayDataReference(t2);
					ref var t3Base = ref MemoryMarshal.GetArrayDataReference(t3);
					ref var t4Base = ref MemoryMarshal.GetArrayDataReference(t4);
					ref var combBase = ref MemoryMarshal.GetArrayDataReference(combRaw);

					var rowMaxVec = Vector128<byte>.Zero;
					for (; xComb < simdWidth; xComb += 16)
					{
						var mp = Vector128.Max(
							Vector128.Max(
								Vector128.Max(Vector128.LoadUnsafe(ref p0Base, (nuint)xComb), Vector128.LoadUnsafe(ref p1Base, (nuint)xComb)),
								Vector128.Max(Vector128.LoadUnsafe(ref p2Base, (nuint)xComb), Vector128.LoadUnsafe(ref p3Base, (nuint)xComb))),
							Vector128.LoadUnsafe(ref p4Base, (nuint)xComb));

						var mt = Vector128.Max(
							Vector128.Max(
								Vector128.Max(Vector128.LoadUnsafe(ref t0Base, (nuint)xComb), Vector128.LoadUnsafe(ref t1Base, (nuint)xComb)),
								Vector128.Max(Vector128.LoadUnsafe(ref t2Base, (nuint)xComb), Vector128.LoadUnsafe(ref t3Base, (nuint)xComb))),
							Vector128.LoadUnsafe(ref t4Base, (nuint)xComb));

						var c = Vector128.Min(mp, mt);
						c.StoreUnsafe(ref combBase, (nuint)xComb);
						rowMaxVec = Vector128.Max(rowMaxVec, c);
					}

					if (rowMaxVec != Vector128<byte>.Zero)
					{
						for (var lane = 0; lane < 16; lane++)
						{
							var v = rowMaxVec.GetElement(lane);
							if (v > maxCombInRow)
								maxCombInRow = v;
						}
					}
				}

				for (var x = xComb; x < width; x++)
				{
					int mp = p0[x];
					if (p1[x] > mp)
						mp = p1[x];
					if (p2[x] > mp)
						mp = p2[x];
					if (p3[x] > mp)
						mp = p3[x];
					if (p4[x] > mp)
						mp = p4[x];

					int mt = t0[x];
					if (t1[x] > mt)
						mt = t1[x];
					if (t2[x] > mt)
						mt = t2[x];
					if (t3[x] > mt)
						mt = t3[x];
					if (t4[x] > mt)
						mt = t4[x];

					var c = mp < mt ? mp : mt;
					combRaw[x] = (byte)c;
					if (c > maxCombInRow)
						maxCombInRow = c;
				}

				var alphaRow = alphaRows[y & 1];
				var rowHadComb = false;
				var dstOff = y * yDstStride;

				if (maxCombInRow * 4 <= combMinThreshold)
				{
					ySrc.AsSpan(r2 * ySrcStride, width).CopyTo(yDst.AsSpan(dstOff, width));
					Array.Clear(alphaRow, 0, width);
				}
				else
				{
					if (hasPrev)
					{
						var m0 = motionRows[s0];
						var m1 = motionRows[s1];
						var m2 = motionRows[s2];
						var m3 = motionRows[s3];
						var m4 = motionRows[s4];

						var xMot = 0;
						if (simdWidth > 0)
						{
							ref var m0Base = ref MemoryMarshal.GetArrayDataReference(m0);
							ref var m1Base = ref MemoryMarshal.GetArrayDataReference(m1);
							ref var m2Base = ref MemoryMarshal.GetArrayDataReference(m2);
							ref var m3Base = ref MemoryMarshal.GetArrayDataReference(m3);
							ref var m4Base = ref MemoryMarshal.GetArrayDataReference(m4);
							ref var motBase = ref MemoryMarshal.GetArrayDataReference(motionRaw);

							for (; xMot < simdWidth; xMot += 16)
							{
								var mm = Vector128.Max(
									Vector128.Max(
										Vector128.Max(Vector128.LoadUnsafe(ref m0Base, (nuint)xMot), Vector128.LoadUnsafe(ref m1Base, (nuint)xMot)),
										Vector128.Max(Vector128.LoadUnsafe(ref m2Base, (nuint)xMot), Vector128.LoadUnsafe(ref m3Base, (nuint)xMot))),
									Vector128.LoadUnsafe(ref m4Base, (nuint)xMot));
								mm.StoreUnsafe(ref motBase, (nuint)xMot);
							}
						}

						for (var x = xMot; x < width; x++)
						{
							int mm = m0[x];
							if (m1[x] > mm)
								mm = m1[x];
							if (m2[x] > mm)
								mm = m2[x];
							if (m3[x] > mm)
								mm = m3[x];
							if (m4[x] > mm)
								mm = m4[x];
							motionRaw[x] = (byte)mm;
						}
					}

					var yOff0 = r0 * ySrcStride;
					var yOff1 = r1 * ySrcStride;
					var yOff2 = r2 * ySrcStride;
					var yOff3 = r3 * ySrcStride;
					var yOff4 = r4 * ySrcStride;

					for (var x = 0; x < width; x++)
					{
						var xL = x > 0 ? x - 1 : 0;
						var xR = x + 1 < width ? x + 1 : width - 1;
						var comb4 = combRaw[xL] + (combRaw[x] << 1) + combRaw[xR];

						var alpha = 0;
						if (comb4 > combMinThreshold)
						{
							if (hasPrev)
							{
								var mot4 = motionRaw[xL] + (motionRaw[x] << 1) + motionRaw[xR];
								if (mot4 > MotLo4)
								{
									var wComb = comb4 >= CombHi4 ? 256 : (comb4 - CombLo4) * 256 / CombSpan4;
									var wMot = mot4 >= MotHi4 ? 256 : (mot4 - MotLo4) * 256 / MotSpan4;
									alpha = (wComb * wMot + 128) >> 8;
								}
							}
							else
							{
								alpha = comb4 >= NoPrevCombHi4 ? 256 : (comb4 - NoPrevCombLo4) * 256 / NoPrevCombSpan4;
							}
						}

						if (alpha == 0)
						{
							alphaRow[x] = 0;
							yDst[dstOff + x] = ySrc[yOff2 + x];
						}
						else
						{
							rowHadComb = true;
							alphaRow[x] = (byte)(alpha > 255 ? 255 : alpha);
							var cur = ySrc[yOff2 + x];
							var filt = (ySrc[yOff0 + x] + (ySrc[yOff1 + x] << 2) + 6 * cur + (ySrc[yOff3 + x] << 2) + ySrc[yOff4 + x] + 8) >> 4;
							yDst[dstOff + x] = (byte)((cur * (256 - alpha) + filt * alpha + 128) >> 8);
						}
					}
				}

				if ((y & 1) == 0)
				{
					evenRowHadComb = rowHadComb;
					if (y == height - 1)
						FilterDeinterlacedChromaRow(
							uSrc, vSrc, uvSrcStride, uDst, vDst, uvDstStride,
							chromaW, chromaH, y >> 1, alphaRows[0], null, width, evenRowHadComb);
				}
				else
				{
					FilterDeinterlacedChromaRow(
						uSrc, vSrc, uvSrcStride, uDst, vDst, uvDstStride,
						chromaW, chromaH, y >> 1, alphaRows[0], alphaRows[1], width, evenRowHadComb || rowHadComb);
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static void ComputeDeinterlaceRowMetrics(
			byte[] ySrc, int ySrcStride,
			byte[] prevY, int prevYStride,
			int width, int height, int row,
			byte[] peakDst, byte[] troughDst, byte[] motionDst)
		{
			var rUp = row > 0 ? row - 1 : 0;
			var rDn = row + 1 < height ? row + 1 : height - 1;
			ref var curRow = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ySrc), row * ySrcStride);
			ref var upRow = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ySrc), rUp * ySrcStride);
			ref var dnRow = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ySrc), rDn * ySrcStride);
			ref var peakBase = ref MemoryMarshal.GetArrayDataReference(peakDst);
			ref var troughBase = ref MemoryMarshal.GetArrayDataReference(troughDst);

			var simdWidth = width & ~15;
			var x = 0;

			if (prevY != null)
			{
				ref var prevRow = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(prevY), row * prevYStride);
				ref var motBase = ref MemoryMarshal.GetArrayDataReference(motionDst);

				for (; x < simdWidth; x += 16)
				{
					var cur = Vector128.LoadUnsafe(ref curRow, (nuint)x);
					var up = Vector128.LoadUnsafe(ref upRow, (nuint)x);
					var dn = Vector128.LoadUnsafe(ref dnRow, (nuint)x);
					var prev = Vector128.LoadUnsafe(ref prevRow, (nuint)x);

					var minUp = Vector128.Min(cur, up);
					var minDn = Vector128.Min(cur, dn);
					Vector128.Min(cur - minUp, cur - minDn).StoreUnsafe(ref peakBase, (nuint)x);
					Vector128.Min(up - minUp, dn - minDn).StoreUnsafe(ref troughBase, (nuint)x);
					(Vector128.Max(cur, prev) - Vector128.Min(cur, prev)).StoreUnsafe(ref motBase, (nuint)x);
				}

				for (; x < width; x++)
				{
					int cur = Unsafe.Add(ref curRow, x);
					var dUp = cur - Unsafe.Add(ref upRow, x);
					var dDn = cur - Unsafe.Add(ref dnRow, x);

					if (dUp > 0 && dDn > 0)
					{
						Unsafe.Add(ref peakBase, x) = (byte)(dUp < dDn ? dUp : dDn);
						Unsafe.Add(ref troughBase, x) = 0;
					}
					else if (dUp < 0 && dDn < 0)
					{
						var negUp = -dUp;
						var negDn = -dDn;
						Unsafe.Add(ref peakBase, x) = 0;
						Unsafe.Add(ref troughBase, x) = (byte)(negUp < negDn ? negUp : negDn);
					}
					else
					{
						Unsafe.Add(ref peakBase, x) = 0;
						Unsafe.Add(ref troughBase, x) = 0;
					}

					var diff = cur - Unsafe.Add(ref prevRow, x);
					Unsafe.Add(ref motBase, x) = (byte)(diff < 0 ? -diff : diff);
				}
			}
			else
			{
				for (; x < simdWidth; x += 16)
				{
					var cur = Vector128.LoadUnsafe(ref curRow, (nuint)x);
					var up = Vector128.LoadUnsafe(ref upRow, (nuint)x);
					var dn = Vector128.LoadUnsafe(ref dnRow, (nuint)x);

					var minUp = Vector128.Min(cur, up);
					var minDn = Vector128.Min(cur, dn);
					Vector128.Min(cur - minUp, cur - minDn).StoreUnsafe(ref peakBase, (nuint)x);
					Vector128.Min(up - minUp, dn - minDn).StoreUnsafe(ref troughBase, (nuint)x);
				}

				for (; x < width; x++)
				{
					int cur = Unsafe.Add(ref curRow, x);
					var dUp = cur - Unsafe.Add(ref upRow, x);
					var dDn = cur - Unsafe.Add(ref dnRow, x);

					if (dUp > 0 && dDn > 0)
					{
						Unsafe.Add(ref peakBase, x) = (byte)(dUp < dDn ? dUp : dDn);
						Unsafe.Add(ref troughBase, x) = 0;
					}
					else if (dUp < 0 && dDn < 0)
					{
						var negUp = -dUp;
						var negDn = -dDn;
						Unsafe.Add(ref peakBase, x) = 0;
						Unsafe.Add(ref troughBase, x) = (byte)(negUp < negDn ? negUp : negDn);
					}
					else
					{
						Unsafe.Add(ref peakBase, x) = 0;
						Unsafe.Add(ref troughBase, x) = 0;
					}
				}
			}
		}

		static void FilterDeinterlacedChromaRow(
			byte[] uSrc, byte[] vSrc, int uvSrcStride,
			byte[] uDst, byte[] vDst, int uvDstStride,
			int chromaW, int chromaH, int cy,
			byte[] alphaEven, byte[] alphaOdd, int lumaWidth,
			bool anyComb)
		{
			var srcCur = cy * uvSrcStride;
			var dstCur = cy * uvDstStride;

			if (!anyComb)
			{
				uSrc.AsSpan(srcCur, chromaW).CopyTo(uDst.AsSpan(dstCur, chromaW));
				vSrc.AsSpan(srcCur, chromaW).CopyTo(vDst.AsSpan(dstCur, chromaW));
				return;
			}

			var srcUp = (cy > 0 ? cy - 1 : 0) * uvSrcStride;
			var srcDn = (cy + 1 < chromaH ? cy + 1 : chromaH - 1) * uvSrcStride;

			for (var cx = 0; cx < chromaW; cx++)
			{
				var lx0 = cx << 1;
				var lx1 = lx0 + 1 < lumaWidth ? lx0 + 1 : lx0;

				int a = alphaEven[lx0];
				if (alphaEven[lx1] > a)
					a = alphaEven[lx1];
				if (alphaOdd != null)
				{
					if (alphaOdd[lx0] > a)
						a = alphaOdd[lx0];
					if (alphaOdd[lx1] > a)
						a = alphaOdd[lx1];
				}

				if (a == 0)
				{
					uDst[dstCur + cx] = uSrc[srcCur + cx];
					vDst[dstCur + cx] = vSrc[srcCur + cx];
				}
				else
				{
					var a256 = a == 255 ? 256 : a;
					var uCur = uSrc[srcCur + cx];
					var uFilt = (uSrc[srcUp + cx] + (uCur << 1) + uSrc[srcDn + cx] + 2) >> 2;
					uDst[dstCur + cx] = (byte)((uCur * (256 - a256) + uFilt * a256 + 128) >> 8);

					var vCur = vSrc[srcCur + cx];
					var vFilt = (vSrc[srcUp + cx] + (vCur << 1) + vSrc[srcDn + cx] + 2) >> 2;
					vDst[dstCur + cx] = (byte)((vCur * (256 - a256) + vFilt * a256 + 128) >> 8);
				}
			}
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
			if (width <= 0 || height <= 0)
				return;

			var bgraStrideBytes = bgraStridePixels * 4;
			if (aPlane == null)
			{
				if (fullRange)
					ConvertYuv420ToBgraOpaqueFullRange(yPlane, yStride, uPlane, vPlane, uvStride, bgra, bgraStrideBytes, width, height);
				else
					ConvertYuv420ToBgraOpaqueStudio(yPlane, yStride, uPlane, vPlane, uvStride, bgra, bgraStrideBytes, width, height);
			}
			else
			{
				if (fullRange)
					ConvertYuv420ToBgraAlphaFullRange(yPlane, yStride, uPlane, vPlane, uvStride, aPlane, aStride, bgra, bgraStrideBytes, width, height);
				else
					ConvertYuv420ToBgraAlphaStudio(yPlane, yStride, uPlane, vPlane, uvStride, aPlane, aStride, bgra, bgraStrideBytes, width, height);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static void Store4PixelsOpaque(ref byte dst, Vector128<int> bVec, Vector128<int> gVec, Vector128<int> rVec)
		{
			var zero = Vector128<int>.Zero;
			var max255 = Vector128.Create(255);
			var b = Vector128.Min(Vector128.Max(bVec, zero), max255);
			var g = Vector128.Min(Vector128.Max(gVec, zero), max255);
			var r = Vector128.Min(Vector128.Max(rVec, zero), max255);
			var packed = b | (g << 8) | (r << 16) | Vector128.Create(unchecked((int)0xFF000000));
			Vector128.StoreUnsafe(packed.AsByte(), ref dst);
		}

		static void ConvertYuv420ToBgraOpaqueStudio(
			byte[] yPlane, int yStride,
			byte[] uPlane, byte[] vPlane, int uvStride,
			byte[] bgra, int bgraStrideBytes,
			int width, int height)
		{
			ref var yBase = ref MemoryMarshal.GetArrayDataReference(yPlane);
			ref var uBase = ref MemoryMarshal.GetArrayDataReference(uPlane);
			ref var vBase = ref MemoryMarshal.GetArrayDataReference(vPlane);
			ref var dstBase = ref MemoryMarshal.GetArrayDataReference(bgra);

			var c16 = Vector128.Create(16);
			var c128 = Vector128.Create(128);
			var c298 = Vector128.Create(298);
			var c409 = Vector128.Create(409);
			var c100 = Vector128.Create(100);
			var c208 = Vector128.Create(208);
			var c516 = Vector128.Create(516);

			var simdWidth = width & ~3;
			var pairHeight = height & ~1;

			// Process 2 rows x 4 pixels per SIMD step so chroma terms are computed once per 2x2 luma block.
			for (var y = 0; y < pairHeight; y += 2)
			{
				ref var yRow0 = ref Unsafe.Add(ref yBase, y * yStride);
				ref var yRow1 = ref Unsafe.Add(ref yRow0, yStride);
				ref var uRow = ref Unsafe.Add(ref uBase, (y >> 1) * uvStride);
				ref var vRow = ref Unsafe.Add(ref vBase, (y >> 1) * uvStride);
				ref var dstRow0 = ref Unsafe.Add(ref dstBase, y * bgraStrideBytes);
				ref var dstRow1 = ref Unsafe.Add(ref dstRow0, bgraStrideBytes);

				var x = 0;
				for (; x < simdWidth; x += 4)
				{
					var uvIdx = x >> 1;
					var d0 = Unsafe.Add(ref uRow, uvIdx) - 128;
					var d1 = Unsafe.Add(ref uRow, uvIdx + 1) - 128;
					var e0 = Unsafe.Add(ref vRow, uvIdx) - 128;
					var e1 = Unsafe.Add(ref vRow, uvIdx + 1) - 128;

					var dVec = Vector128.Create(d0, d0, d1, d1);
					var eVec = Vector128.Create(e0, e0, e1, e1);
					var rDelta = c409 * eVec;
					var gDelta = -(c100 * dVec + c208 * eVec);
					var bDelta = c516 * dVec;

					var y0 = Vector128.Create(
						Unsafe.Add(ref yRow0, x),
						Unsafe.Add(ref yRow0, x + 1),
						Unsafe.Add(ref yRow0, x + 2),
						Unsafe.Add(ref yRow0, x + 3));
					var c0 = c298 * (y0 - c16) + c128;
					Store4PixelsOpaque(ref Unsafe.Add(ref dstRow0, x * 4), (c0 + bDelta) >> 8, (c0 + gDelta) >> 8, (c0 + rDelta) >> 8);

					var y1 = Vector128.Create(
						Unsafe.Add(ref yRow1, x),
						Unsafe.Add(ref yRow1, x + 1),
						Unsafe.Add(ref yRow1, x + 2),
						Unsafe.Add(ref yRow1, x + 3));
					var c1 = c298 * (y1 - c16) + c128;
					Store4PixelsOpaque(ref Unsafe.Add(ref dstRow1, x * 4), (c1 + bDelta) >> 8, (c1 + gDelta) >> 8, (c1 + rDelta) >> 8);
				}

				for (; x < width; x++)
				{
					var uvIdx = x >> 1;
					var d = Unsafe.Add(ref uRow, uvIdx) - 128;
					var e = Unsafe.Add(ref vRow, uvIdx) - 128;
					var rDelta = 409 * e;
					var gDelta = -100 * d - 208 * e;
					var bDelta = 516 * d;

					var c0 = 298 * (Unsafe.Add(ref yRow0, x) - 16) + 128;
					var off = x * 4;
					Unsafe.Add(ref dstRow0, off) = ClampByte((c0 + bDelta) >> 8);
					Unsafe.Add(ref dstRow0, off + 1) = ClampByte((c0 + gDelta) >> 8);
					Unsafe.Add(ref dstRow0, off + 2) = ClampByte((c0 + rDelta) >> 8);
					Unsafe.Add(ref dstRow0, off + 3) = 255;

					var c1 = 298 * (Unsafe.Add(ref yRow1, x) - 16) + 128;
					Unsafe.Add(ref dstRow1, off) = ClampByte((c1 + bDelta) >> 8);
					Unsafe.Add(ref dstRow1, off + 1) = ClampByte((c1 + gDelta) >> 8);
					Unsafe.Add(ref dstRow1, off + 2) = ClampByte((c1 + rDelta) >> 8);
					Unsafe.Add(ref dstRow1, off + 3) = 255;
				}
			}

			if (pairHeight < height)
			{
				var y = pairHeight;
				ref var yRow = ref Unsafe.Add(ref yBase, y * yStride);
				ref var uRow = ref Unsafe.Add(ref uBase, (y >> 1) * uvStride);
				ref var vRow = ref Unsafe.Add(ref vBase, (y >> 1) * uvStride);
				ref var dstRow = ref Unsafe.Add(ref dstBase, y * bgraStrideBytes);

				for (var x = 0; x < width; x++)
				{
					var c = 298 * (Unsafe.Add(ref yRow, x) - 16) + 128;
					var uvIdx = x >> 1;
					var d = Unsafe.Add(ref uRow, uvIdx) - 128;
					var e = Unsafe.Add(ref vRow, uvIdx) - 128;
					var off = x * 4;
					Unsafe.Add(ref dstRow, off) = ClampByte((c + 516 * d) >> 8);
					Unsafe.Add(ref dstRow, off + 1) = ClampByte((c - 100 * d - 208 * e) >> 8);
					Unsafe.Add(ref dstRow, off + 2) = ClampByte((c + 409 * e) >> 8);
					Unsafe.Add(ref dstRow, off + 3) = 255;
				}
			}
		}

		static void ConvertYuv420ToBgraOpaqueFullRange(
			byte[] yPlane, int yStride,
			byte[] uPlane, byte[] vPlane, int uvStride,
			byte[] bgra, int bgraStrideBytes,
			int width, int height)
		{
			ref var yBase = ref MemoryMarshal.GetArrayDataReference(yPlane);
			ref var uBase = ref MemoryMarshal.GetArrayDataReference(uPlane);
			ref var vBase = ref MemoryMarshal.GetArrayDataReference(vPlane);
			ref var dstBase = ref MemoryMarshal.GetArrayDataReference(bgra);

			var c128 = Vector128.Create(128);
			var c359 = Vector128.Create(359);
			var c88 = Vector128.Create(88);
			var c183 = Vector128.Create(183);
			var c454 = Vector128.Create(454);

			var simdWidth = width & ~3;
			var pairHeight = height & ~1;

			for (var y = 0; y < pairHeight; y += 2)
			{
				ref var yRow0 = ref Unsafe.Add(ref yBase, y * yStride);
				ref var yRow1 = ref Unsafe.Add(ref yRow0, yStride);
				ref var uRow = ref Unsafe.Add(ref uBase, (y >> 1) * uvStride);
				ref var vRow = ref Unsafe.Add(ref vBase, (y >> 1) * uvStride);
				ref var dstRow0 = ref Unsafe.Add(ref dstBase, y * bgraStrideBytes);
				ref var dstRow1 = ref Unsafe.Add(ref dstRow0, bgraStrideBytes);

				var x = 0;
				for (; x < simdWidth; x += 4)
				{
					var uvIdx = x >> 1;
					var d0 = Unsafe.Add(ref uRow, uvIdx) - 128;
					var d1 = Unsafe.Add(ref uRow, uvIdx + 1) - 128;
					var e0 = Unsafe.Add(ref vRow, uvIdx) - 128;
					var e1 = Unsafe.Add(ref vRow, uvIdx + 1) - 128;

					var dVec = Vector128.Create(d0, d0, d1, d1);
					var eVec = Vector128.Create(e0, e0, e1, e1);
					var rOff = (c359 * eVec + c128) >> 8;
					var gOff = (c88 * dVec + c183 * eVec - c128) >> 8;
					var bOff = (c454 * dVec + c128) >> 8;

					var y0 = Vector128.Create(
						Unsafe.Add(ref yRow0, x),
						Unsafe.Add(ref yRow0, x + 1),
						Unsafe.Add(ref yRow0, x + 2),
						Unsafe.Add(ref yRow0, x + 3));
					Store4PixelsOpaque(ref Unsafe.Add(ref dstRow0, x * 4), y0 + bOff, y0 - gOff, y0 + rOff);

					var y1 = Vector128.Create(
						Unsafe.Add(ref yRow1, x),
						Unsafe.Add(ref yRow1, x + 1),
						Unsafe.Add(ref yRow1, x + 2),
						Unsafe.Add(ref yRow1, x + 3));
					Store4PixelsOpaque(ref Unsafe.Add(ref dstRow1, x * 4), y1 + bOff, y1 - gOff, y1 + rOff);
				}

				for (; x < width; x++)
				{
					var uvIdx = x >> 1;
					var d = Unsafe.Add(ref uRow, uvIdx) - 128;
					var e = Unsafe.Add(ref vRow, uvIdx) - 128;
					var rOff = (359 * e + 128) >> 8;
					var gOff = (88 * d + 183 * e - 128) >> 8;
					var bOff = (454 * d + 128) >> 8;
					var off = x * 4;

					var l0 = Unsafe.Add(ref yRow0, x);
					Unsafe.Add(ref dstRow0, off) = ClampByte(l0 + bOff);
					Unsafe.Add(ref dstRow0, off + 1) = ClampByte(l0 - gOff);
					Unsafe.Add(ref dstRow0, off + 2) = ClampByte(l0 + rOff);
					Unsafe.Add(ref dstRow0, off + 3) = 255;

					var l1 = Unsafe.Add(ref yRow1, x);
					Unsafe.Add(ref dstRow1, off) = ClampByte(l1 + bOff);
					Unsafe.Add(ref dstRow1, off + 1) = ClampByte(l1 - gOff);
					Unsafe.Add(ref dstRow1, off + 2) = ClampByte(l1 + rOff);
					Unsafe.Add(ref dstRow1, off + 3) = 255;
				}
			}

			if (pairHeight < height)
			{
				var y = pairHeight;
				ref var yRow = ref Unsafe.Add(ref yBase, y * yStride);
				ref var uRow = ref Unsafe.Add(ref uBase, (y >> 1) * uvStride);
				ref var vRow = ref Unsafe.Add(ref vBase, (y >> 1) * uvStride);
				ref var dstRow = ref Unsafe.Add(ref dstBase, y * bgraStrideBytes);

				for (var x = 0; x < width; x++)
				{
					var luma = Unsafe.Add(ref yRow, x);
					var uvIdx = x >> 1;
					var d = Unsafe.Add(ref uRow, uvIdx) - 128;
					var e = Unsafe.Add(ref vRow, uvIdx) - 128;
					var off = x * 4;
					Unsafe.Add(ref dstRow, off) = ClampByte(luma + ((454 * d + 128) >> 8));
					Unsafe.Add(ref dstRow, off + 1) = ClampByte(luma - ((88 * d + 183 * e - 128) >> 8));
					Unsafe.Add(ref dstRow, off + 2) = ClampByte(luma + ((359 * e + 128) >> 8));
					Unsafe.Add(ref dstRow, off + 3) = 255;
				}
			}
		}

		static void ConvertYuv420ToBgraAlphaStudio(
			byte[] yPlane, int yStride,
			byte[] uPlane, byte[] vPlane, int uvStride,
			byte[] aPlane, int aStride,
			byte[] bgra, int bgraStrideBytes,
			int width, int height)
		{
			for (var y = 0; y < height; y++)
			{
				var yRow = y * yStride;
				var uvRow = (y >> 1) * uvStride;
				var aRow = y * aStride;
				var dst = y * bgraStrideBytes;

				for (var x = 0; x < width; x++)
				{
					var c = 298 * (yPlane[yRow + x] - 16) + 128;
					var uvIdx = uvRow + (x >> 1);
					var d = uPlane[uvIdx] - 128;
					var e = vPlane[uvIdx] - 128;

					bgra[dst] = ClampByte((c + 516 * d) >> 8);
					bgra[dst + 1] = ClampByte((c - 100 * d - 208 * e) >> 8);
					bgra[dst + 2] = ClampByte((c + 409 * e) >> 8);
					bgra[dst + 3] = aPlane[aRow + x];
					dst += 4;
				}
			}
		}

		static void ConvertYuv420ToBgraAlphaFullRange(
			byte[] yPlane, int yStride,
			byte[] uPlane, byte[] vPlane, int uvStride,
			byte[] aPlane, int aStride,
			byte[] bgra, int bgraStrideBytes,
			int width, int height)
		{
			for (var y = 0; y < height; y++)
			{
				var yRow = y * yStride;
				var uvRow = (y >> 1) * uvStride;
				var aRow = y * aStride;
				var dst = y * bgraStrideBytes;

				for (var x = 0; x < width; x++)
				{
					var luma = yPlane[yRow + x];
					var uvIdx = uvRow + (x >> 1);
					var d = uPlane[uvIdx] - 128;
					var e = vPlane[uvIdx] - 128;

					bgra[dst] = ClampByte(luma + ((454 * d + 128) >> 8));
					bgra[dst + 1] = ClampByte(luma - ((88 * d + 183 * e - 128) >> 8));
					bgra[dst + 2] = ClampByte(luma + ((359 * e + 128) >> 8));
					bgra[dst + 3] = aPlane[aRow + x];
					dst += 4;
				}
			}
		}
	}
}

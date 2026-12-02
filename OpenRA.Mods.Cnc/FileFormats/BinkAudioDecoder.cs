#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * Portions adapted from FFmpeg's Bink Audio decoder and transform library (LGPL v2.1+):
 *   Copyright (c) 2007-2011 Peter Ross <pross@xvid.org>
 *   Copyright (c) 2009 Daniel Verkamp <daniel@drv.nu>
 *
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OpenRA.Mods.Cnc.FileFormats
{
	/// <summary>
	/// Decodes Bink Audio streams (both RDFT and DCT variants, mono and stereo, BIKb through BIKk)
	/// into 16-bit signed little-endian interleaved PCM.
	/// </summary>
	sealed class BinkAudioDecoder
	{
		const int MaxChannels = 2;

		readonly bool useDct;
		readonly bool versionB;
		readonly int internalChannels;
		readonly int frameLen;
		readonly int overlapLen;
		readonly int numBands;
		readonly float root;
		readonly int[] bands = new int[26];
		readonly float[] quantTable = new float[96];
		readonly float[][] previous;
		readonly float[] coeffs;
		readonly float[][] channelOut;
		readonly float[] quantBuf = new float[25];
		readonly byte[] pcmBlockBuf;

		// Transform tables
		readonly InverseRdft rdft;
		readonly InverseDct3 dct;

		bool firstBlock = true;

		public int OutputChannels { get; }
		public int SampleRate { get; }

		public BinkAudioDecoder(int sampleRate, int channels, bool useDct, char revision)
		{
			if (sampleRate <= 0)
				throw new InvalidDataException($"Invalid Bink audio sample rate: {sampleRate}");
			if (channels < 1 || channels > MaxChannels)
				throw new InvalidDataException($"Unsupported Bink audio channel count: {channels}");

			SampleRate = sampleRate;
			OutputChannels = channels;
			this.useDct = useDct;
			versionB = revision == 'b';

			int frameLenBits;
			if (sampleRate < 22050)
				frameLenBits = 9;
			else if (sampleRate < 44100)
				frameLenBits = 10;
			else
				frameLenBits = 11;

			var effectiveSampleRate = sampleRate;
			if (!useDct)
			{
				// RDFT interleaves stereo samples inside a single transform block.
				effectiveSampleRate = sampleRate * channels;
				internalChannels = 1;
				if (!versionB && channels > 1)
					frameLenBits += BitOperations.Log2((uint)channels);
			}
			else
			{
				internalChannels = channels;
			}

			frameLen = 1 << frameLenBits;
			overlapLen = frameLen / 16;

			var sampleRateHalf = (effectiveSampleRate + 1L) / 2L;
			root = useDct
				? (float)(frameLen / (Math.Sqrt(frameLen) * 32768.0))
				: (float)(2.0 / (Math.Sqrt(frameLen) * 32768.0));

			for (var i = 0; i < 96; i++)
				quantTable[i] = MathF.Exp(i * 0.15289164787221953823f) * root;

			numBands = 1;
			for (; numBands < 25; numBands++)
				if (sampleRateHalf <= BinkData.CriticalFreqs[numBands - 1])
					break;

			bands[0] = 2;
			for (var i = 1; i < numBands; i++)
				bands[i] = (int)((BinkData.CriticalFreqs[i - 1] * (long)frameLen / sampleRateHalf) & ~1L);
			bands[numBands] = frameLen;

			previous = new float[internalChannels][];
			channelOut = new float[internalChannels][];
			for (var ch = 0; ch < internalChannels; ch++)
			{
				previous[ch] = new float[overlapLen];
				channelOut[ch] = new float[frameLen];
			}

			coeffs = new float[frameLen + 2];
			pcmBlockBuf = new byte[(frameLen - overlapLen) * internalChannels * 2];

			if (useDct)
				dct = new InverseDct3(frameLen, 1.0f / frameLen);
			else
				rdft = new InverseRdft(frameLen, 0.5f);
		}

		public void Reset()
		{
			firstBlock = true;
			for (var ch = 0; ch < internalChannels; ch++)
				Array.Clear(previous[ch], 0, previous[ch].Length);
		}

		public void DecodePacket(ReadOnlySpan<byte> packet, MemoryStream pcmOut)
		{
			if (packet.Length < 4)
				return;

			var br = new BinkBitReader(packet);

			// First 32 bits report expected uncompressed PCM bytes for this packet.
			br.SkipBits(32);

			while (br.BitsLeft > 0)
			{
				if (!DecodeBlock(ref br))
					break;

				br.Align32();
				WritePcmBlock(pcmOut);
			}
		}

		static float ReadCustomFloat(ref BinkBitReader br)
		{
			var power = br.ReadBits(5);
			var mantissa = br.ReadBits(23);
			var f = MathF.ScaleB(mantissa, power - 23);
			if (br.ReadBit() != 0)
				f = -f;
			return f;
		}

		bool DecodeBlock(ref BinkBitReader br)
		{
			if (useDct)
			{
				if (br.BitsLeft < 2)
					return false;
				br.SkipBits(2);
			}

			for (var ch = 0; ch < internalChannels; ch++)
			{
				if (versionB)
				{
					if (br.BitsLeft < 64)
						return false;
					coeffs[0] = BitConverter.Int32BitsToSingle(br.ReadBits(32)) * root;
					coeffs[1] = BitConverter.Int32BitsToSingle(br.ReadBits(32)) * root;
				}
				else
				{
					if (br.BitsLeft < 58)
						return false;
					coeffs[0] = ReadCustomFloat(ref br) * root;
					coeffs[1] = ReadCustomFloat(ref br) * root;
				}

				if (br.BitsLeft < numBands * 8)
					return false;

				for (var b = 0; b < numBands; b++)
				{
					var val = br.ReadBits(8);
					quantBuf[b] = quantTable[Math.Min(val, 95)];
				}

				var k = 0;
				var q = quantBuf[0];
				var i = 2;
				while (i < frameLen)
				{
					int j;
					if (versionB)
					{
						j = i + 16;
					}
					else
					{
						if (br.ReadBit() != 0)
						{
							var v = br.ReadBits(4);
							j = i + BinkData.AudioRleLengths[v] * 8;
						}
						else
						{
							j = i + 8;
						}
					}

					if (j > frameLen)
						j = frameLen;

					var width = br.ReadBits(4);
					if (width == 0)
					{
						Array.Clear(coeffs, i, j - i);
						i = j;
						while (k < numBands && bands[k] < i)
							q = quantBuf[k++];
					}
					else
					{
						while (i < j)
						{
							while (k < numBands && bands[k] <= i)
								q = quantBuf[k++];

							var coeff = br.ReadBits(width);
							if (coeff != 0)
								coeffs[i] = br.ReadBit() != 0 ? -q * coeff : q * coeff;
							else
								coeffs[i] = 0f;

							i++;
						}
					}
				}

				if (useDct)
				{
					coeffs[0] *= 2.0f;
					dct.Transform(coeffs, channelOut[ch]);
				}
				else
				{
					for (var idx = 2; idx < frameLen; idx += 2)
						coeffs[idx + 1] = -coeffs[idx + 1];

					coeffs[frameLen] = coeffs[1];
					coeffs[frameLen + 1] = 0f;
					coeffs[1] = 0f;
					rdft.Transform(coeffs, channelOut[ch]);
				}
			}

			var count = overlapLen * internalChannels;
			for (var ch = 0; ch < internalChannels; ch++)
			{
				var chOut = channelOut[ch];
				var prev = previous[ch];
				if (!firstBlock)
				{
					var j = ch;
					for (var i = 0; i < overlapLen; i++, j += internalChannels)
						chOut[i] = (prev[i] * (count - j) + chOut[i] * j) / count;
				}

				Array.Copy(chOut, frameLen - overlapLen, prev, 0, overlapLen);
			}

			firstBlock = false;
			return true;
		}

		void WritePcmBlock(MemoryStream pcmOut)
		{
			var samplesPerInternalCh = frameLen - overlapLen;
			ref var dstBase = ref MemoryMarshal.GetArrayDataReference(pcmBlockBuf);
			if (!useDct || internalChannels == 1)
			{
				// RDFT output (mono or already-interleaved stereo) or mono DCT.
				ref var srcBase = ref MemoryMarshal.GetArrayDataReference(channelOut[0]);
				var byteCount = samplesPerInternalCh * 2;
				for (var i = 0; i < samplesPerInternalCh; i++)
				{
					var s = FloatToInt16(Unsafe.Add(ref srcBase, i));
					Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstBase, i * 2), s);
				}

				pcmOut.Write(pcmBlockBuf, 0, byteCount);
			}
			else
			{
				// Planar stereo DCT -> interleaved 16-bit PCM.
				ref var leftBase = ref MemoryMarshal.GetArrayDataReference(channelOut[0]);
				ref var rightBase = ref MemoryMarshal.GetArrayDataReference(channelOut[1]);
				var byteCount = samplesPerInternalCh * 4;
				for (var i = 0; i < samplesPerInternalCh; i++)
				{
					var sl = FloatToInt16(Unsafe.Add(ref leftBase, i));
					var sr = FloatToInt16(Unsafe.Add(ref rightBase, i));
					var pos = i * 4;
					Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstBase, pos), sl);
					Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstBase, pos + 2), sr);
				}

				pcmOut.Write(pcmBlockBuf, 0, byteCount);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static short FloatToInt16(float sample)
		{
			if (!float.IsFinite(sample))
				return 0;

			var scaled = MathF.Round(sample * 32768.0f);
			if (scaled <= short.MinValue)
				return short.MinValue;
			if (scaled >= short.MaxValue)
				return short.MaxValue;
			return (short)scaled;
		}

		/// <summary>
		/// In-place radix-2 inverse complex FFT: y[n] = sum_{k=0}^{M-1} x[k] * exp(+2*pi*i*k*n/M).
		/// </summary>
		sealed class InverseComplexFft
		{
			readonly int length;
			readonly int[] bitRev;
			readonly float[] cosTab;
			readonly float[] sinTab;

			public InverseComplexFft(int length)
			{
				this.length = length;
				var bits = BitOperations.Log2((uint)length);
				bitRev = new int[length];
				for (var i = 0; i < length; i++)
				{
					var rev = 0;
					var v = i;
					for (var b = 0; b < bits; b++)
					{
						rev = (rev << 1) | (v & 1);
						v >>= 1;
					}

					bitRev[i] = rev;
				}

				cosTab = new float[length / 2];
				sinTab = new float[length / 2];
				var angleStep = 2.0 * Math.PI / length;
				for (var i = 0; i < length / 2; i++)
				{
					cosTab[i] = (float)Math.Cos(i * angleStep);
					sinTab[i] = (float)Math.Sin(i * angleStep);
				}
			}

			public void Transform(float[] srcReIm, float[] dstReIm)
			{
				ref var srcRef = ref MemoryMarshal.GetArrayDataReference(srcReIm);
				ref var dstRef = ref MemoryMarshal.GetArrayDataReference(dstReIm);
				ref var bitRevRef = ref MemoryMarshal.GetArrayDataReference(bitRev);
				ref var cosRef = ref MemoryMarshal.GetArrayDataReference(cosTab);
				ref var sinRef = ref MemoryMarshal.GetArrayDataReference(sinTab);

				for (var i = 0; i < length; i++)
				{
					var r = Unsafe.Add(ref bitRevRef, i) * 2;
					var d = i * 2;
					Unsafe.Add(ref dstRef, d) = Unsafe.Add(ref srcRef, r);
					Unsafe.Add(ref dstRef, d + 1) = Unsafe.Add(ref srcRef, r + 1);
				}

				for (var half = 1; half < length; half <<= 1)
				{
					var size = half << 1;
					var step = length / size;
					for (var start = 0; start < length; start += size)
					{
						var twIdx = 0;
						var idxEven = start * 2;
						var idxOdd = (start + half) * 2;
						for (var j = 0; j < half; j++)
						{
							var wr = Unsafe.Add(ref cosRef, twIdx);
							var wi = Unsafe.Add(ref sinRef, twIdx);
							twIdx += step;

							var ore = Unsafe.Add(ref dstRef, idxOdd);
							var oim = Unsafe.Add(ref dstRef, idxOdd + 1);
							var tre = ore * wr - oim * wi;
							var tim = ore * wi + oim * wr;

							var ere = Unsafe.Add(ref dstRef, idxEven);
							var eim = Unsafe.Add(ref dstRef, idxEven + 1);

							Unsafe.Add(ref dstRef, idxEven) = ere + tre;
							Unsafe.Add(ref dstRef, idxEven + 1) = eim + tim;
							Unsafe.Add(ref dstRef, idxOdd) = ere - tre;
							Unsafe.Add(ref dstRef, idxOdd + 1) = eim - tim;

							idxEven += 2;
							idxOdd += 2;
						}
					}
				}
			}
		}

		/// <summary>
		/// Complex-to-real inverse RDFT matching FFmpeg's ff_tx_rdft_c2r convention.
		/// </summary>
		sealed class InverseRdft
		{
			readonly int len2;
			readonly int len4;
			readonly float f0;
			readonly float f1;
			readonly float f2;
			readonly float f3;
			readonly float f4;
			readonly float f5;
			readonly float f6;
			readonly float f7;
			readonly float[] tcos;
			readonly float[] tsin;
			readonly InverseComplexFft fft;

			public InverseRdft(int len, float scale)
			{
				len2 = len >> 1;
				len4 = len >> 2;
				fft = new InverseComplexFft(len2);

				var m = 2.0 * scale;
				f0 = (float)(0.5 * m);
				f1 = (float)(0.5 * m);
				f2 = (float)m;
				f3 = (float)-m;
				f4 = (float)(0.5 * m);
				f5 = (float)(-0.5 * m);
				f6 = (float)(-0.5 * m);
				f7 = (float)(0.5 * m);

				tcos = new float[len4];
				tsin = new float[len4];
				var freq = 2.0 * Math.PI / len;
				for (var i = 0; i < len4; i++)
				{
					tcos[i] = (float)Math.Cos(i * freq);
					tsin[i] = (float)Math.Cos((len - i * 4) / 4.0 * freq);
				}
			}

			public void Transform(float[] src, float[] dst)
			{
				src[1] = src[len2 * 2];

				var dcRe = src[0];
				var dcIm = src[1];
				src[0] = (dcRe + dcIm) * f0;
				src[1] = (dcRe - dcIm) * f1;
				src[len4 * 2] *= f2;
				src[len4 * 2 + 1] *= f3;

				for (var i = 1; i < len4; i++)
				{
					var idxA = i * 2;
					var idxB = (len2 - i) * 2;

					var aRe = src[idxA];
					var aIm = src[idxA + 1];
					var bRe = src[idxB];
					var bIm = src[idxB + 1];

					var t0Re = f4 * (aRe + bRe);
					var t0Im = f5 * (aIm - bIm);
					var t1Re = f6 * (aIm + bIm);
					var t1Im = f7 * (aRe - bRe);

					var c = tcos[i];
					var s = tsin[i];
					var t2Re = t1Re * c - t1Im * s;
					var t2Im = t1Re * s + t1Im * c;

					src[idxA] = t0Re + t2Re;
					src[idxA + 1] = t2Im - t0Im;
					src[idxB] = t0Re - t2Re;
					src[idxB + 1] = t2Im + t0Im;
				}

				fft.Transform(src, dst);
			}
		}

		/// <summary>
		/// Inverse DCT-III matching FFmpeg's ff_tx_dctIII convention.
		/// </summary>
		sealed class InverseDct3
		{
			readonly int len;
			readonly int len2;
			readonly float[] expCos;
			readonly float[] expPost;
			readonly InverseRdft rdft;

			public InverseDct3(int len, float scale)
			{
				this.len = len;
				len2 = len >> 1;
				rdft = new InverseRdft(len, scale * 0.5f);

				expCos = new float[len];
				expPost = new float[len2];
				var freq = Math.PI / (len * 2.0);
				for (var i = 0; i < len; i++)
					expCos[i] = (float)Math.Cos(i * freq);

				for (var i = 0; i < len2; i++)
					expPost[i] = (float)(0.5 / Math.Sin((2 * i + 1) * freq));
			}

			public void Transform(float[] src, float[] dst)
			{
				src[len] = 2.0f * src[len - 1];
				src[len + 1] = 0f;

				for (var i = len - 2; i >= 2; i -= 2)
				{
					var val1 = src[i];
					var val2 = src[i - 1] - src[i + 1];
					var c1 = expCos[len - i];
					var c2 = expCos[i];

					src[i + 1] = c1 * val1 - c2 * val2;
					src[i] = c1 * val2 + c2 * val1;
				}

				rdft.Transform(src, dst);

				for (var i = 0; i < len2; i++)
				{
					var in1 = dst[i];
					var in2 = dst[len - i - 1];
					var tmp1 = in1 + in2;
					var tmp2 = (in1 - in2) * expPost[i];

					dst[i] = tmp1 + tmp2;
					dst[len - i - 1] = tmp1 - tmp2;
				}
			}
		}
	}
}

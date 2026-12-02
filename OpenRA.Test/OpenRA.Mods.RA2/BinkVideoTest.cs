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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Cnc.VideoLoaders;
using OpenRA.Mods.Common.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class BinkVideoTest
	{
		[OneTimeSetUp]
		public static void OneTimeSetUp()
		{
			Log.AddChannel("debug", null);
		}

		sealed class BitWriterLe
		{
			readonly List<byte> bytes = [];
			ulong bitBuf;
			int bitCount;

			public void WriteBits(uint value, int count)
			{
				if (count <= 0)
					return;

				var mask = count == 32 ? 0xFFFFFFFFUL : (1UL << count) - 1UL;
				bitBuf |= (value & mask) << bitCount;
				bitCount += count;
				while (bitCount >= 8)
				{
					bytes.Add((byte)(bitBuf & 0xFF));
					bitBuf >>= 8;
					bitCount -= 8;
				}
			}

			public void Align32()
			{
				var totalBits = bytes.Count * 8 + bitCount;
				var pad = (-totalBits) & 31;
				if (pad > 0)
					WriteBits(0, pad);
			}

			public byte[] ToArray()
			{
				if (bitCount > 0)
				{
					bytes.Add((byte)(bitBuf & 0xFF));
					bitBuf = 0;
					bitCount = 0;
				}

				return bytes.ToArray();
			}
		}

		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			Assert.Fail("Could not locate repository root containing mods/ra2/mod.yaml.");
			return null;
		}

		[TestCase(TestName = "BinkBitReader reads LSB-first bits, peeks, skips, and aligns to 32-bit boundaries")]
		public void BitReaderReadsLsbFirstAndAligns()
		{
			byte[] data = [0b1011_0101, 0b0110_1100, 0xAA, 0x55, 0x12, 0x34, 0x56, 0x78];
			var br = new BinkBitReader(data);

			Assert.That(br.BitsLeft, Is.EqualTo(64));
			Assert.That(br.ReadBit(), Is.EqualTo(1));
			Assert.That(br.ReadBits(3), Is.EqualTo(0b010));
			Assert.That(br.PeekBits(4), Is.EqualTo(0b1011));
			Assert.That(br.ReadBits(4), Is.EqualTo(0b1011));
			Assert.That(br.BitsRead, Is.EqualTo(8));
			Assert.That(br.ReadBits(8), Is.EqualTo(0b0110_1100));
			br.Align32();
			Assert.That(br.BitsRead, Is.EqualTo(32));
			Assert.That(br.ReadBitsUInt32(32), Is.EqualTo(0x78563412u));
			Assert.That(br.BitsLeft, Is.EqualTo(0));
		}

		[TestCase(TestName = "BinkLoader rejects non-Bink and Bink 2 streams and restores stream position")]
		public void LoaderRejectsInvalidStreamsAndRestoresPosition()
		{
			var loader = new BinkLoader();

			foreach (var payload in new[]
			{
				Encoding.ASCII.GetBytes("FORM\0\0\0\x20WVQAVQHD" + new string('\0', 48)),
				Encoding.ASCII.GetBytes("KB2i" + new string('\0', 60)),
				new byte[16],
			})
			{
				using var ms = new MemoryStream(payload);
				ms.Position = Math.Min(4, payload.Length);
				var posBefore = ms.Position;
				Assert.That(loader.TryParseVideo(ms, false, out var video), Is.False);
				Assert.That(video, Is.Null);
				Assert.That(ms.Position, Is.EqualTo(posBefore));
			}
		}

		static byte[] BuildSyntheticFillPlaneBiki(int width, int height, byte fillValue)
		{
			var bw = (width + 7) >> 3;
			var bh = (height + 7) >> 3;
			var alignedW = (width + 7) & ~7;

			var bwLen = System.Numerics.BitOperations.Log2((uint)((alignedW >> 3) + 511)) + 1;
			var subLen = System.Numerics.BitOperations.Log2((uint)((alignedW >> 4) + 511)) + 1;
			var colLen = System.Numerics.BitOperations.Log2((uint)(bw * 64 + 511)) + 1;
			var patLen = System.Numerics.BitOperations.Log2((uint)((bw << 3) + 511)) + 1;
			var runLen = System.Numerics.BitOperations.Log2((uint)(bw * 48 + 511)) + 1;

			var w = new BitWriterLe();

			// Bundle headers (9 bundles):
			// 0: BLOCK_TYPES tree (vlc_num=0 => identity 4-bit)
			w.WriteBits(0, 4);

			// 1: SUB_BLOCK_TYPES tree
			w.WriteBits(0, 4);

			// 2: COLORS: 16 col_high trees + 1 low tree (all vlc_num=0)
			for (var i = 0; i < 17; i++)
				w.WriteBits(0, 4);

			// 3: PATTERN tree
			w.WriteBits(0, 4);

			// 4: X_OFF tree
			w.WriteBits(0, 4);

			// 5: Y_OFF tree
			w.WriteBits(0, 4);

			// 6: INTRA_DC (no tree)
			// 7: INTER_DC (no tree)
			// 8: RUN tree
			w.WriteBits(0, 4);

			var totalBlocks = bw * bh;

			// Row 0 provides all blocks for BLOCK_TYPES and COLORS; remaining bundles report count=0 (done).
			// BLOCK_TYPES: count=totalBlocks, rleBit=1, value=6 (FILL_BLOCK)
			w.WriteBits((uint)totalBlocks, bwLen);
			w.WriteBits(1, 1);
			w.WriteBits(6, 4);

			// SUB_BLOCK_TYPES: count=0
			w.WriteBits(0, subLen);

			// COLORS: count=totalBlocks, rleBit=1, highNibble (4 bits), lowNibble (4 bits)
			w.WriteBits((uint)totalBlocks, colLen);
			w.WriteBits(1, 1);
			w.WriteBits((uint)(fillValue >> 4), 4);
			w.WriteBits((uint)(fillValue & 0xF), 4);

			// PATTERN, X_OFF, Y_OFF, INTRA_DC, INTER_DC, RUN: all count=0
			w.WriteBits(0, patLen);
			w.WriteBits(0, bwLen);
			w.WriteBits(0, bwLen);
			w.WriteBits(0, bwLen);
			w.WriteBits(0, bwLen);
			w.WriteBits(0, runLen);

			w.Align32();
			return w.ToArray();
		}

		static byte[] BuildSyntheticBikiVideo(int width, int height, byte[][] framePayloads, uint videoFlags = 0, uint fpsNum = 15, uint fpsDen = 1)
		{
			var frameCount = framePayloads.Length;
			var headerSize = 44 + (frameCount + 1) * 4;
			var offsets = new uint[frameCount + 1];
			var cursor = (uint)headerSize;
			uint maxFrame = 0;
			for (var i = 0; i < frameCount; i++)
			{
				offsets[i] = cursor;
				cursor += (uint)framePayloads[i].Length;
				if (framePayloads[i].Length > maxFrame)
					maxFrame = (uint)framePayloads[i].Length;
			}

			offsets[frameCount] = cursor;

			using var ms = new MemoryStream((int)cursor);
			using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(Encoding.ASCII.GetBytes("BIKi"));
				bw.Write(cursor - 8u);
				bw.Write((uint)frameCount);
				bw.Write(maxFrame);
				bw.Write(0u);
				bw.Write((uint)width);
				bw.Write((uint)height);
				bw.Write(fpsNum);
				bw.Write(fpsDen);
				bw.Write(videoFlags);
				bw.Write(0u); // audio tracks

				for (var i = 0; i < frameCount; i++)
					bw.Write(offsets[i] | (i == 0 ? 1u : 0u));
				bw.Write(offsets[frameCount]);

				for (var i = 0; i < frameCount; i++)
					bw.Write(framePayloads[i]);
			}

			return ms.ToArray();
		}

		[TestCase(TestName = "BinkVideo decodes synthetic BIKi frames, alpha planes, padding strides, and scaling flags")]
		public void SyntheticBikiVideoDecodesColorsAlphaAndPadding()
		{
			// Build a 16x16 2-frame BIKi video with alpha plane.
			// Frame 0: Y=235, V=128, U=128, A=200 => bright white (255, 255, 255, 200)
			// Frame 1: Y=81, V=240, U=90, A=255 => BT.601 studio red (approx R=255, G=0, B=0, A=255)
			static byte[] MakeFrame(byte yVal, byte vVal, byte uVal, byte aVal)
			{
				var a = BuildSyntheticFillPlaneBiki(16, 16, aVal);
				var y = BuildSyntheticFillPlaneBiki(16, 16, yVal);
				var v = BuildSyntheticFillPlaneBiki(8, 8, vVal);
				var u = BuildSyntheticFillPlaneBiki(8, 8, uVal);
				using var fms = new MemoryStream();
				using (var fbw = new BinaryWriter(fms, Encoding.ASCII, leaveOpen: true))
				{
					fbw.Write((uint)a.Length);
					fbw.Write(a);
					fbw.Write((uint)(y.Length + v.Length + u.Length));
					fbw.Write(y);
					fbw.Write(v);
					fbw.Write(u);
				}

				return fms.ToArray();
			}

			var bytes = BuildSyntheticBikiVideo(
				16,
				16,
				[MakeFrame(235, 128, 128, 200), MakeFrame(81, 240, 90, 255)],
				videoFlags: BinkVideo.FlagAlpha | 0x20000000u,
				fpsNum: 30000,
				fpsDen: 1001);

			var loader = new BinkLoader();
			using var ms = new MemoryStream(bytes);
			Assert.That(loader.TryParseVideo(ms, useFramePadding: true, out var video), Is.True);
			using var bink = video as BinkVideo;
			Assert.That(bink, Is.Not.Null);
			Assert.That(bink.Width, Is.EqualTo(16));
			Assert.That(bink.Height, Is.EqualTo(16));
			Assert.That(bink.TotalFrames, Is.EqualTo(2));
			Assert.That(bink.ExactFramerate, Is.EqualTo(30000.0 / 1001.0).Within(1e-6));
			Assert.That(bink.PixelAspectRatio, Is.EqualTo(2.0f));
			Assert.That(bink.PreferScanlines, Is.True);
			Assert.That(bink.HasAudio, Is.False);

			// Verify Frame 0 pixel (0,0) = BGRA (255, 255, 255, 200)
			Assert.That(bink.CurrentFrameData[0], Is.EqualTo(255));
			Assert.That(bink.CurrentFrameData[1], Is.EqualTo(255));
			Assert.That(bink.CurrentFrameData[2], Is.EqualTo(255));
			Assert.That(bink.CurrentFrameData[3], Is.EqualTo(200));

			// Advance to Frame 1: BT.601 studio red
			bink.AdvanceFrame();
			Assert.That(bink.CurrentFrameIndex, Is.EqualTo(1));
			Assert.That(bink.CurrentFrameData[0], Is.LessThan(20)); // B
			Assert.That(bink.CurrentFrameData[1], Is.LessThan(20)); // G
			Assert.That(bink.CurrentFrameData[2], Is.GreaterThan(240)); // R
			Assert.That(bink.CurrentFrameData[3], Is.EqualTo(255)); // A

			// Reset returns to Frame 0 identically
			bink.Reset();
			Assert.That(bink.CurrentFrameIndex, Is.EqualTo(0));
			Assert.That(bink.CurrentFrameData[0], Is.EqualTo(255));
			Assert.That(bink.CurrentFrameData[3], Is.EqualTo(200));
		}

		[TestCase(TestName = "BinkAudioDecoder decodes synthetic RDFT and DCT blocks with overlap-add")]
		public void AudioDecoderDecodesRdftAndDctBlocks()
		{
			static void WriteCustomFloat(BitWriterLe bw, int mantissa, int power, bool negative)
			{
				bw.WriteBits((uint)power, 5);
				bw.WriteBits((uint)mantissa, 23);
				bw.WriteBits(negative ? 1u : 0u, 1);
			}

			foreach (var useDct in new[] { false, true })
			{
				foreach (var channels in new[] { 1, 2 })
				{
					var decoder = new BinkAudioDecoder(22050, channels, useDct, 'i');
					var frameLen = !useDct && channels == 2 ? 2048 : 1024;
					var overlapLen = frameLen / 16;
					var internalChannels = useDct ? channels : 1;

					// Compute numBands for 22050 Hz
					var effRate = useDct ? 22050 : 22050 * channels;
					var halfRate = (effRate + 1) / 2;
					var numBands = 1;
					for (; numBands < 25; numBands++)
						if (halfRate <= BinkData.CriticalFreqs[numBands - 1])
							break;

					var bw = new BitWriterLe();
					bw.WriteBits((uint)((frameLen - overlapLen) * internalChannels * 2), 32); // reported size

					// Encode 2 consecutive blocks so overlap-add crossfade is exercised
					for (var blk = 0; blk < 2; blk++)
					{
						if (useDct)
							bw.WriteBits(0, 2);

						for (var ch = 0; ch < internalChannels; ch++)
						{
							// Non-zero DC coefficient so output waveform has measurable constant amplitude
							WriteCustomFloat(bw, 1 << 22, 16, false);
							WriteCustomFloat(bw, 0, 0, false);

							for (var b = 0; b < numBands; b++)
								bw.WriteBits(0, 8);

							// Zero out remaining coefficients [2 .. frameLen) in chunks of 64 * 8 = 512
							var i = 2;
							while (i < frameLen)
							{
								bw.WriteBits(1, 1); // RLE flag
								bw.WriteBits(15, 4); // AudioRleLengths[15] = 64 -> 512 coeffs
								bw.WriteBits(0, 4); // width = 0 (zeros)
								i += 512;
							}
						}

						bw.Align32();
					}

					using var pcm = new MemoryStream();
					decoder.DecodePacket(bw.ToArray(), pcm);

					var expectedBytes = 2 * (frameLen - overlapLen) * internalChannels * 2;
					Assert.That(pcm.Length, Is.EqualTo(expectedBytes), $"Unexpected PCM length for useDct={useDct}, ch={channels}");

					var bytes = pcm.ToArray();
					var nonZero = 0;
					for (var p = 0; p < bytes.Length; p += 2)
					{
						var sample = BitConverter.ToInt16(bytes, p);
						if (sample != 0)
							nonZero++;
					}

					Assert.That(nonZero, Is.GreaterThan(bytes.Length / 4), $"Expected non-silent PCM for useDct={useDct}, ch={channels}");
				}
			}
		}

		[TestCase(TestName = "VideoSubtitleTrack parses SRT timestamps, strips HTML tags, and resolves active cues")]
		public void SubtitleTrackParsesSrtAndQueriesTiming()
		{
			const string Srt = "\uFEFF1\r\n00:00:01,500 --> 00:00:04,250\r\n<i>Commander,</i> the Soviets are invading!\r\n\r\n" +
				"2\n00:00:05.000 --> 00:00:08.000 X1:100\n<b>Establish battlefield control.</b>\nStand by.\n";

			var track = VideoSubtitleTrack.ParseSrt(Srt);
			Assert.That(track.Cues, Has.Count.EqualTo(2));
			Assert.That(track.GetTextAt(0.5), Is.Null);
			Assert.That(track.GetTextAt(1.5), Is.EqualTo("Commander, the Soviets are invading!"));
			Assert.That(track.GetTextAt(4.25), Is.EqualTo("Commander, the Soviets are invading!"));
			Assert.That(track.GetTextAt(4.5), Is.Null);
			Assert.That(track.GetTextAt(6.0), Is.EqualTo("Establish battlefield control.\nStand by."));
			Assert.That(track.GetTextAt(9.0), Is.Null);

			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-srt-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Path.Combine(tempDir, "subtitles", "movmd03"));
			try
			{
				File.WriteAllText(Path.Combine(tempDir, "a00_f00e.srt"), Srt);
				File.WriteAllText(
					Path.Combine(tempDir, "subtitles", "movmd03", "a00_f00e.srt"),
					"1\n00:00:01,000 --> 00:00:05,000\nYuri has activated the Psychic Dominator.\n");

				var fs = new OpenRA.FileSystem.FileSystem("ra2", new Dictionary<string, Manifest>(), []);
				fs.Mount(tempDir);

				var baseTrack = VideoSubtitleTrack.TryLoadForVideo(fs, "movies01|a00_f00e.bik", allowUnprefixedFallback: true);
				Assert.That(baseTrack, Is.Not.Null);
				Assert.That(baseTrack.GetTextAt(2.0), Is.EqualTo("Commander, the Soviets are invading!"));

				var yrTrack = VideoSubtitleTrack.TryLoadForVideo(fs, "movmd03|a00_f00e.bik", allowUnprefixedFallback: false);
				Assert.That(yrTrack, Is.Not.Null);
				Assert.That(yrTrack.GetTextAt(2.0), Is.EqualTo("Yuri has activated the Psychic Dominator."));

				var missingYrTrack = VideoSubtitleTrack.TryLoadForVideo(fs, "langmd|a00_f00e.bik", allowUnprefixedFallback: false);
				Assert.That(missingYrTrack, Is.Null);
			}
			finally
			{
				Directory.Delete(tempDir, recursive: true);
			}
		}

		[TestCase(TestName = "RA2 mod.yaml registers Bink video format, .bik extension, and retail movie MIX archives")]
		public void ModYamlConfiguresBinkAndMovieArchives()
		{
			var repoRoot = FindRepoRoot();
			var modYaml = File.ReadAllText(Path.Combine(repoRoot, "mods", "ra2", "mod.yaml"));
			Assert.That(modYaml, Does.Contain("VideoFormats: Bink, Vqa"));
			Assert.That(modYaml, Does.Contain("VideoExtensions: .bik, .vqa"));
			Assert.That(modYaml, Does.Contain("~movies01.mix: movies01"));
			Assert.That(modYaml, Does.Contain("~movies02.mix: movies02"));
			Assert.That(modYaml, Does.Contain("~movmd03.mix: movmd03"));
		}

		[TestCase(TestName = "All retail RA2 and Yuri's Revenge Bink movies parse and decode cleanly when local retail archives exist")]
		public void RetailBinkArchivesDecodeVideoAndAudioCleanly()
		{
			var repoRoot = FindRepoRoot();
			var contentDir = Path.Combine(repoRoot, ".home", "Content", "ra2");
			if (!Directory.Exists(contentDir))
			{
				var envDir = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
				if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
					contentDir = envDir;
			}

			var mixNames = new[] { "movies01.mix", "movies02.mix", "movmd03.mix", "language.mix", "langmd.mix" };
			var existingArchives = mixNames
				.Select(name => (Name: name, Path: Path.Combine(contentDir, name)))
				.Where(entry => File.Exists(entry.Path))
				.ToList();

			if (existingArchives.Count == 0)
			{
				Assert.Ignore("Local retail MIX archives not present in .home/Content/ra2; skipping retail Bink verification.");
				return;
			}

			string[] globalNames;
			using (var dbStream = File.OpenRead(Path.Combine(repoRoot, "global mix database.dat")))
			using (var db = new XccGlobalDatabase(dbStream))
				globalNames = db.Entries.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

			var loader = new BinkLoader();
			var audioSpotChecks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"movies01.mix|westlogo.bik",
				"movies01.mix|a00_f00e.bik",
				"movies01.mix|a01_f00e.bik",
				"movies01.mix|a01_p01e.bik",
				"movies02.mix|s01_f00e.bik",
				"movies02.mix|s01_p01e.bik",
				"movmd03.mix|a00_f00e.bik",
				"movmd03.mix|a01_f00e.bik",
				"movmd03.mix|s01_f00e.bik",
				"langmd.mix|ea_wwlogo.bik",
			};

			var totalBiksVerified = 0;
			var totalAudioVerified = 0;

			foreach (var (archiveName, archivePath) in existingArchives)
			{
				using var fs = File.OpenRead(archivePath);
				using var mix = new MixLoader.MixFile(fs, archiveName, globalNames);
				var biks = mix.Contents
					.Where(c => c.EndsWith(".bik", StringComparison.OrdinalIgnoreCase))
					.OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
					.ToList();

				foreach (var bikName in biks)
				{
					var stream = mix.GetStream(bikName);
					Assert.That(stream, Is.Not.Null, $"Failed to open {archiveName}|{bikName}");
					Assert.That(loader.TryParseVideo(stream, useFramePadding: true, out var video), Is.True, $"BinkLoader rejected {archiveName}|{bikName}");

					using var bink = video as BinkVideo;
					Assert.That(bink, Is.Not.Null);
					Assert.That(bink.Width, Is.GreaterThan(0));
					Assert.That(bink.Height, Is.GreaterThan(0));
					Assert.That(bink.TotalFrames, Is.GreaterThan(0));
					Assert.That(bink.ExactFramerate, Is.GreaterThan(0));

					var frame0Copy = (byte[])bink.CurrentFrameData.Clone();

					// Decode first 25 frames (or all frames if shorter) to exercise intra, inter, motion, residue, and scaled blocks.
					var framesToDecode = Math.Min(bink.TotalFrames - 1, 25);
					var sawNonBlackPixel = false;
					var stride = Exts.NextPowerOf2(bink.Width) * 4;
					for (var f = 0; f <= framesToDecode; f++)
					{
						if (f > 0)
							bink.AdvanceFrame();

						if (!sawNonBlackPixel)
						{
							for (var y = 0; y < bink.Height && !sawNonBlackPixel; y += 8)
							{
								var row = y * stride;
								for (var x = 0; x < bink.Width; x += 8)
								{
									var p = row + x * 4;
									if (bink.CurrentFrameData[p] > 4 || bink.CurrentFrameData[p + 1] > 4 || bink.CurrentFrameData[p + 2] > 4)
									{
										sawNonBlackPixel = true;
										break;
									}
								}
							}
						}

						// Alpha channel must be opaque (255) for non-alpha retail Bink videos
						Assert.That(bink.CurrentFrameData[3], Is.EqualTo(255), $"Unexpected alpha in {archiveName}|{bikName} frame {f}");
					}

					// Reset must reproduce frame 0 identically
					bink.Reset();
					Assert.That(bink.CurrentFrameData, Is.EqualTo(frame0Copy), $"Reset() mismatch on {archiveName}|{bikName}");

					var key = $"{archiveName}|{bikName}";
					if (audioSpotChecks.Contains(key) && bink.HasAudio)
					{
						var pcm = bink.AudioData;
						Assert.That(pcm, Is.Not.Null);
						Assert.That(pcm.Length, Is.GreaterThan(4096), $"Audio too short in {key}");

						double sumSq = 0;
						var sampleCount = pcm.Length / 2;
						var clipped = 0;
						for (var s = 0; s < sampleCount; s++)
						{
							var sample = BitConverter.ToInt16(pcm, s * 2);
							sumSq += (double)sample * sample;
							if (sample == short.MaxValue || sample == short.MinValue)
								clipped++;
						}

						var rms = Math.Sqrt(sumSq / sampleCount);
						Assert.That(rms, Is.GreaterThan(50.0), $"Decoded audio appears silent in {key} (RMS={rms:F1})");
						Assert.That((double)clipped / sampleCount, Is.LessThan(0.15), $"Excessive audio clipping in {key}");
						totalAudioVerified++;
					}

					totalBiksVerified++;
				}
			}

			Assert.That(totalBiksVerified, Is.GreaterThanOrEqualTo(40));
			Assert.That(totalAudioVerified, Is.GreaterThanOrEqualTo(4));
			TestContext.Out.WriteLine(
				$"Verified {totalBiksVerified} retail Bink videos and {totalAudioVerified} full audio tracks across {existingArchives.Count} archives.");
		}
	}
}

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

using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Primitives;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class AudioBagLoaderTest
	{
		sealed class InMemoryPackage : IReadOnlyPackage
		{
			readonly Dictionary<string, byte[]> files;
			public string Name => "memory";
			public IEnumerable<string> Contents => files.Keys;

			public InMemoryPackage(Dictionary<string, byte[]> files)
			{
				this.files = files;
			}

			public Stream GetStream(string filename) => files.TryGetValue(filename, out var data) ? new MemoryStream(data, false) : null;
			public bool Contains(string filename) => files.ContainsKey(filename);
			public IReadOnlyPackage OpenPackage(string filename, FS context) => null;
			public void Dispose() { }
		}

		static byte[] BuildIdx((string Name, uint Offset, uint Length, uint SampleRate, uint Flags, uint ChunkSize)[] entries)
		{
			using var ms = new MemoryStream();
			using var bw = new BinaryWriter(ms, Encoding.ASCII, true);
			bw.Write(Encoding.ASCII.GetBytes("GABA"));
			bw.Write(2);
			bw.Write(entries.Length);
			foreach (var (name, offset, length, sampleRate, flags, chunkSize) in entries)
			{
				var nameBytes = new byte[16];
				Encoding.ASCII.GetBytes(name, 0, name.Length, nameBytes, 0);
				bw.Write(nameBytes);
				bw.Write(offset);
				bw.Write(length);
				bw.Write(sampleRate);
				bw.Write(flags);
				bw.Write(chunkSize);
			}

			return ms.ToArray();
		}

		[TestCase(TestName = "AudioBagLoader produces valid 44-byte PCM WAV headers for mono and stereo entries")]
		public void LoadsPcmEntriesWithoutSeekFailure()
		{
			var monoPayload = new byte[64];
			for (var i = 0; i < monoPayload.Length; i++)
				monoPayload[i] = (byte)(i + 1);

			var stereoPayload = new byte[128];
			for (var i = 0; i < stereoPayload.Length; i++)
				stereoPayload[i] = (byte)(255 - i);

			var bagData = new byte[monoPayload.Length + stereoPayload.Length];
			monoPayload.CopyTo(bagData, 0);
			stereoPayload.CopyTo(bagData, monoPayload.Length);

			var idxData = BuildIdx(
			[
				("umenucl1", 0u, (uint)monoPayload.Length, 22050u, 6u, 0u),
				("ustereo", (uint)monoPayload.Length, (uint)stereoPayload.Length, 22050u, 7u, 0u)
			]);

			var fs = new FS("test", new Dictionary<string, Manifest>(), [new AudioBagLoader()]);
			fs.Mount(new InMemoryPackage(new Dictionary<string, byte[]>
			{
				["audio.idx"] = idxData,
				["audio.bag"] = bagData
			}));

			// Wrap audio.bag inside a FileStream-backed SegmentStream at a non-zero offset
			// (mirroring retail language.mix -> audio.mix -> audio.bag)
			var outerArchive = new byte[512 + bagData.Length];
			bagData.CopyTo(outerArchive, 512);
			var tempMixPath = Path.Combine(Path.GetTempPath(), $"nura2-bagtest-{Path.GetRandomFileName()}.mix");
			File.WriteAllBytes(tempMixPath, outerArchive);
			try
			{
				using var bagStream = new SegmentStream(File.OpenRead(tempMixPath), 512, bagData.Length);
				IPackageLoader loader = new AudioBagLoader();
				Assert.That(loader.TryParsePackage(bagStream, "audio.bag", fs, out var pkg), Is.True);

				using (var s = pkg.GetStream("umenucl1.wav"))
				{
					Assert.That(s.Length, Is.EqualTo(44 + monoPayload.Length));
					Assert.That(WavReader.LoadSound(s, out var getPcm, out var ch, out var bits, out var rate, out _), Is.True);
					Assert.That(ch, Is.EqualTo(1));
					Assert.That(bits, Is.EqualTo(16));
					Assert.That(rate, Is.EqualTo(22050));
					using var pcm = getPcm();
					Assert.That(pcm.ReadAllBytes(), Is.EqualTo(monoPayload));
				}

				using (var s = pkg.GetStream("ustereo.wav"))
				{
					Assert.That(s.Length, Is.EqualTo(44 + stereoPayload.Length));
					Assert.That(WavReader.LoadSound(s, out var getPcm, out var ch, out var bits, out var rate, out _), Is.True);
					Assert.That(ch, Is.EqualTo(2));
					Assert.That(bits, Is.EqualTo(16));
					Assert.That(rate, Is.EqualTo(22050));
					using var pcm = getPcm();
					Assert.That(pcm.ReadAllBytes(), Is.EqualTo(stereoPayload));
				}
			}
			finally
			{
				if (File.Exists(tempMixPath))
					File.Delete(tempMixPath);
			}
		}

		[TestCase(TestName = "AudioBagLoader produces valid IMA ADPCM WAV headers")]
		public void LoadsImaAdpcmEntry()
		{
			var adpcmPayload = new byte[512];
			var idxData = BuildIdx(
			[
				("utab", 0u, (uint)adpcmPayload.Length, 22050u, 12u, 512u)
			]);

			var fs = new FS("test", new Dictionary<string, Manifest>(), [new AudioBagLoader()]);
			fs.Mount(new InMemoryPackage(new Dictionary<string, byte[]>
			{
				["audio.idx"] = idxData,
				["audio.bag"] = adpcmPayload
			}));

			using var bagStream = new MemoryStream(adpcmPayload, false);
			IPackageLoader loader = new AudioBagLoader();
			Assert.That(loader.TryParsePackage(bagStream, "audio.bag", fs, out var pkg), Is.True);

			using var s = pkg.GetStream("utab.wav");
			Assert.That(s.Length, Is.EqualTo(60 + adpcmPayload.Length));
			Assert.That(WavReader.LoadSound(s, out var getPcm, out var ch, out var bits, out var rate, out _), Is.True);
			Assert.That(ch, Is.EqualTo(1));
			Assert.That(bits, Is.EqualTo(16));
			Assert.That(rate, Is.EqualTo(22050));
			using var pcm = getPcm();
			var decoded = new byte[64];
			Assert.That(pcm.Read(decoded, 0, decoded.Length), Is.GreaterThan(0));
		}
	}
}

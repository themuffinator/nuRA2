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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Installer;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Mods.RA2.Projectiles;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2EngineAndFormatRegressionTest
	{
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

		[TestCase(TestName = "Voxel shader uses wrapped 3D light dot product, shadow depth is behind body, and RA2 VoxelCache uses 4096 sheet")]
		public void ModelFragUses3DLightDotProductAndVoxelCacheIs4096()
		{
			var repoRoot = FindRepoRoot();
			var frag = File.ReadAllText(Path.Combine(repoRoot, "glsl", "model.frag"));
			Assert.That(frag, Does.Contain("dot(normal.xyz, LightDirection.xyz) + 1.0"));
			Assert.That(frag, Does.Not.Contain("dot(normal, LightDirection)"));

			var modelRenderable = File.ReadAllText(Path.Combine(repoRoot, "OpenRA.Mods.Cnc", "Graphics", "ModelRenderable.cs"));
			Assert.That(
				modelRenderable,
				Does.Contain("var shadowOrigin = pxOrigin - groundZ * new Vector3(renderProxy.ShadowDirection, 1, 0) - new Vector3(0, 0, 0.5f);"),
				"Voxel shadows must be offset behind the model sprite in Z so translucent depth pass never darkens the vehicle body.");

			var worldYaml = MiniYaml.FromFile(Path.Combine(repoRoot, "mods", "ra2", "rules", "world.yaml"));
			var baseWorld = worldYaml.Single(n => n.Key == "^BaseWorld").Value.Nodes;
			var voxelCache = baseWorld.Single(n => n.Key == "VoxelCache").Value.ToDictionary();
			Assert.That(voxelCache["SheetSize"].Value, Is.EqualTo("4096"));
		}

		[TestCase(TestName = "ShpTSLoader decodes multi-row Format-2 sprites with exact row offsets")]
		public void ShpTSLoaderDecodesMultiRowFormat2Sprite()
		{
			// Build minimal 4x2 SHP(TS) with 1 Format-2 frame:
			// Header (8 bytes) + Frame header (24 bytes) = 32 bytes; frame data starts at offset 32.
			using var ms = new MemoryStream();
			using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write((ushort)0); // Zero
				bw.Write((ushort)4); // Width
				bw.Write((ushort)2); // Height
				bw.Write((ushort)1); // Frame count

				bw.Write((ushort)0); // X
				bw.Write((ushort)0); // Y
				bw.Write((ushort)4); // Frame width
				bw.Write((ushort)2); // Frame height
				bw.Write((byte)2); // Format 2: length-prefixed uncompressed scanlines
				bw.Write(new byte[11]); // Padding/color
				bw.Write(32u); // FileOffset

				// Row 0: rowLength=6 (2-byte header + 4 pixel bytes)
				bw.Write((ushort)6);
				bw.Write((byte)11);
				bw.Write((byte)22);
				bw.Write((byte)33);
				bw.Write((byte)44);

				// Row 1: rowLength=6
				bw.Write((ushort)6);
				bw.Write((byte)55);
				bw.Write((byte)66);
				bw.Write((byte)77);
				bw.Write((byte)88);
			}

			ms.Position = 0;
			var loader = new ShpTSLoader();
			var parsed = loader.TryParseSprite(ms, "synthetic.shp", out var frames, out _);
			Assert.That(parsed, Is.True);
			Assert.That(frames, Has.Length.EqualTo(1));
			Assert.That(frames[0].Data, Is.EqualTo((byte[])[11, 22, 33, 44, 55, 66, 77, 88]));
		}

		[TestCase(TestName = "WavReader decodes IMA ADPCM WAV containing a partial trailing block without throwing")]
		public void WavReaderDecodesImaAdpcmWithPartialTrailingBlock()
		{
			// Mono IMA ADPCM with blockAlign=16 and dataSize=24 (1 full 16-byte block + 1 partial 8-byte block).
			// Full 16-byte mono block: 4-byte header (1 sample) + 12 bytes (24 nibbles) = 25 samples = 50 PCM bytes.
			// Partial 8-byte mono block: 4-byte header (1 sample) + 4 bytes (8 nibbles) = 9 samples = 18 PCM bytes.
			const short BlockAlign = 16;
			const int DataSize = 24;
			using var ms = new MemoryStream();
			using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(Encoding.ASCII.GetBytes("RIFF"));
				bw.Write(4 + 28 + 12 + 8 + DataSize);
				bw.Write(Encoding.ASCII.GetBytes("WAVE"));

				// fmt chunk (20 bytes body for IMA ADPCM)
				bw.Write(Encoding.ASCII.GetBytes("fmt "));
				bw.Write(20);
				bw.Write((short)0x11); // ImaAdpcm
				bw.Write((short)1); // Mono
				bw.Write(22050); // SampleRate
				bw.Write(11100); // ByteRate
				bw.Write(BlockAlign);
				bw.Write((short)4); // BitsPerSample
				bw.Write((short)2); // ExtraSize
				bw.Write((short)25); // SamplesPerBlock

				// fact chunk
				bw.Write(Encoding.ASCII.GetBytes("fact"));
				bw.Write(4);
				bw.Write(34); // Total uncompressed samples (25 + 9)

				// data chunk (1 full block + 1 partial 8-byte block)
				bw.Write(Encoding.ASCII.GetBytes("data"));
				bw.Write(DataSize);
				bw.Write(new byte[DataSize]);
			}

			ms.Position = 0;
			var ok = WavReader.LoadSound(ms, out var factory, out var channels, out var sampleBits, out var sampleRate, out _);
			Assert.That(ok, Is.True);
			Assert.That(channels, Is.EqualTo(1));
			Assert.That(sampleBits, Is.EqualTo(16));
			Assert.That(sampleRate, Is.EqualTo(22050));

			using var pcm = factory();
			Assert.That(pcm.Length, Is.EqualTo(68), "IMA ADPCM PCM stream must expose exact decoded byte length to avoid LOH MemoryStream doubling.");
			using var decoded = new MemoryStream();
			pcm.CopyTo(decoded);
			Assert.That(decoded.Length, Is.EqualTo(68), "Decoded PCM must include both the full 25-sample block (50 B) and partial 9-sample block (18 B).");
		}

		[TestCase(TestName = "WavReader exposes exact decoded PCM Length for stereo IMA ADPCM and MS-ADPCM streams")]
		public void WavReaderExposesExactDecodedLengthForAdpcmStreams()
		{
			// Stereo IMA ADPCM without a fact chunk: 2 full 32-byte blocks.
			// Each 32-byte stereo block: 8-byte header (4 PCM bytes) + 24 bytes payload (3 * 8 bytes => 96 PCM bytes) = 100 PCM bytes/block.
			const short ImaBlockAlign = 32;
			const int ImaDataSize = 64;
			using (var ms = new MemoryStream())
			{
				using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
				{
					bw.Write(Encoding.ASCII.GetBytes("RIFF"));
					bw.Write(4 + 28 + 8 + ImaDataSize);
					bw.Write(Encoding.ASCII.GetBytes("WAVE"));
					bw.Write(Encoding.ASCII.GetBytes("fmt "));
					bw.Write(20);
					bw.Write((short)0x11);
					bw.Write((short)2);
					bw.Write(22050);
					bw.Write(22050);
					bw.Write(ImaBlockAlign);
					bw.Write((short)4);
					bw.Write((short)2);
					bw.Write((short)25);
					bw.Write(Encoding.ASCII.GetBytes("data"));
					bw.Write(ImaDataSize);
					bw.Write(new byte[ImaDataSize]);
				}

				ms.Position = 0;
				Assert.That(WavReader.LoadSound(ms, out var factory, out var ch, out var bits, out _, out _), Is.True);
				Assert.That(ch, Is.EqualTo(2));
				Assert.That(bits, Is.EqualTo(16));
				using var pcm = factory();
				using var decoded = new MemoryStream();
				pcm.CopyTo(decoded);
				Assert.That(pcm.Length, Is.EqualTo(decoded.Length));
				Assert.That(decoded.Length, Is.EqualTo(200));
			}

			// Mono MS-ADPCM: 2 full 16-byte blocks (header=7, blockData=9 => (1 + 9) * 4 = 40 PCM bytes/block).
			const short MsBlockAlign = 16;
			const int MsDataSize = 32;
			using (var ms = new MemoryStream())
			{
				using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
				{
					bw.Write(Encoding.ASCII.GetBytes("RIFF"));
					bw.Write(4 + 24 + 8 + MsDataSize);
					bw.Write(Encoding.ASCII.GetBytes("WAVE"));
					bw.Write(Encoding.ASCII.GetBytes("fmt "));
					bw.Write(16);
					bw.Write((short)0x02);
					bw.Write((short)1);
					bw.Write(22050);
					bw.Write(11025);
					bw.Write(MsBlockAlign);
					bw.Write((short)4);
					bw.Write(Encoding.ASCII.GetBytes("data"));
					bw.Write(MsDataSize);
					bw.Write(new byte[MsDataSize]);
				}

				ms.Position = 0;
				Assert.That(WavReader.LoadSound(ms, out var factory, out var ch, out var bits, out _, out _), Is.True);
				Assert.That(ch, Is.EqualTo(1));
				Assert.That(bits, Is.EqualTo(16));
				using var pcm = factory();
				using var decoded = new MemoryStream();
				pcm.CopyTo(decoded);
				Assert.That(pcm.Length, Is.EqualTo(decoded.Length));
				Assert.That(decoded.Length, Is.EqualTo(80));
			}
		}

		[TestCase(TestName = "IdxEntry parses a full 16-character filename without NUL terminator")]
		public void IdxEntryHandlesFull16CharFilenameWithoutNul()
		{
			using var ms = new MemoryStream();
			using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(Encoding.ASCII.GetBytes("0123456789ABCDEF"));
				bw.Write(1024u); // Offset
				bw.Write(2048u); // Length
				bw.Write(22050u); // SampleRate
				bw.Write(5u); // Flags
				bw.Write(512u); // ChunkSize
			}

			ms.Position = 0;
			var entry = new IdxEntry(ms);
			Assert.That(entry.Filename, Is.EqualTo("0123456789ABCDEF.wav"));
			Assert.That(entry.Offset, Is.EqualTo(1024u));
			Assert.That(entry.Length, Is.EqualTo(2048u));
			Assert.That(entry.SampleRate, Is.EqualTo(22050u));
			Assert.That(entry.Flags, Is.EqualTo(5u));
			Assert.That(entry.ChunkSize, Is.EqualTo(512u));
		}

		[TestCase(TestName = "ElectricBolt.NormalizeScaled handles large distances beyond 1.42 cells without int overflow")]
		public void ElectricBoltNormalizeScaledHandlesLargeDistancesWithoutOverflow()
		{
			Assert.That(ElectricBolt.NormalizeScaled(0, 0, 0, 1024), Is.EqualTo(WVec.Zero));

			var diag = ElectricBolt.NormalizeScaled(10240, 10240, 0, 1024);
			Assert.That(diag.X, Is.InRange(723, 725));
			Assert.That(diag.Y, Is.InRange(723, 725));
			Assert.That(diag.Z, Is.EqualTo(0));

			// Previously overflowed signed 32-bit int when multiplying direction.X * direction.X (> 46340)
			var up = ElectricBolt.NormalizeScaled(0, 0, 100000L * 100000L, 1024);
			Assert.That(up, Is.EqualTo(new WVec(0, 0, 1024)));
		}

		[TestCase(TestName = "ra2-content installers use unique ContentPackage keys and InstallerUtils validates empty-hash IDFiles")]
		public void Ra2ContentInstallerSourcesAndEmptyIdFileHash()
		{
			var repoRoot = FindRepoRoot();
			var installerDir = Path.Combine(repoRoot, "mods", "ra2-content", "installer");
			var yamlFiles = Directory.GetFiles(installerDir, "*.yaml");
			Assert.That(yamlFiles, Has.Length.GreaterThanOrEqualTo(4));

			foreach (var file in yamlFiles)
			{
				var rawText = File.ReadAllText(file);
				Assert.That(rawText, Does.Not.Contain("multi.mix"), $"{Path.GetFileName(file)} must not reference unused multi.mix");
				Assert.That(rawText, Does.Not.Contain("multimd.mix"), $"{Path.GetFileName(file)} must not reference unused multimd.mix");

				var rootNodes = MiniYaml.FromFile(file);
				foreach (var sourceNode in rootNodes)
				{
					var installNode = sourceNode.Value.Nodes.FirstOrDefault(n => n.Key == "Install");
					if (installNode == null)
						continue;

					var keys = installNode.Value.Nodes.Select(n => n.Key).ToList();
					Assert.That(keys, Is.Unique,
						$"Duplicate install action keys in {Path.GetFileName(file)} ({sourceNode.Key}): {string.Join(", ", keys)}");
				}
			}

			// Verify InstallerUtils.IsValidSourcePath behavior with empty-hash IDFiles entries
			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-installer-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempDir);
			try
			{
				var sourceYaml = MiniYaml.FromString("Test:\n\tIDFiles:\n\t\tra2.mix:\n", "test.yaml").First().Value;
				var source = new ModContent.ModSource(sourceYaml);

				// Missing file -> false
				Assert.That(InstallerUtils.IsValidSourcePath(tempDir, source), Is.False);

				// Empty 0-byte file -> false
				var mixPath = Path.Combine(tempDir, "ra2.mix");
				File.WriteAllBytes(mixPath, []);
				Assert.That(InstallerUtils.IsValidSourcePath(tempDir, source), Is.False);

				// Non-empty file -> true
				File.WriteAllBytes(mixPath, [0x01, 0x02, 0x03, 0x04]);
				Assert.That(InstallerUtils.IsValidSourcePath(tempDir, source), Is.True);
			}
			finally
			{
				if (Directory.Exists(tempDir))
					Directory.Delete(tempDir, true);
			}
		}

		[TestCase(TestName = "RA2 chrome.yaml regions and Map Editor icon spritesheet stay strictly within PNG dimensions")]
		public void Ra2ChromeAndEditorIconsWithinImageBounds()
		{
			var repoRoot = FindRepoRoot();
			var uibitsDir = Path.Combine(repoRoot, "mods", "ra2", "uibits");

			// Verify editor-icons.png exists, is 176x16, and each of the 11 16x16 icons has non-transparent pixels
			var editorPngPath = Path.Combine(uibitsDir, "editor-icons.png");
			Assert.That(File.Exists(editorPngPath), Is.True, "Missing mods/ra2/uibits/editor-icons.png");
			using (var fs = File.OpenRead(editorPngPath))
			{
				var png = new Png(fs);
				Assert.That(png.Width, Is.EqualTo(176));
				Assert.That(png.Height, Is.EqualTo(16));
				for (var icon = 0; icon < 11; icon++)
				{
					var nonZeroAlpha = 0;
					for (var y = 0; y < 16; y++)
						for (var x = icon * 16; x < (icon + 1) * 16; x++)
							if (png.Data[(y * png.Width + x) * 4 + 3] > 0)
								nonZeroAlpha++;

					Assert.That(nonZeroAlpha, Is.GreaterThan(0), $"Editor icon tile #{icon} in editor-icons.png is completely blank.");
				}
			}

			// Verify every chrome.yaml collection backed by a local uibits PNG lies within the PNG bounds
			var chromeNodes = MiniYaml.FromFile(Path.Combine(repoRoot, "mods", "ra2", "chrome.yaml")).ToList();
			Assert.That(chromeNodes.Any(n => n.Key == "editor"), Is.True, "chrome.yaml must define the 'editor' image collection.");

			var imageSizeCache = new Dictionary<string, (int Width, int Height)>(StringComparer.OrdinalIgnoreCase);
			var outOfBounds = new List<string>();
			foreach (var collection in chromeNodes)
			{
				var colDict = collection.Value.ToDictionary();
				if (!colDict.TryGetValue("Image", out var imageNode))
					continue;

				var imageName = imageNode.Value;
				var pngPath = Path.Combine(uibitsDir, imageName);
				if (!File.Exists(pngPath))
					continue;

				if (!imageSizeCache.TryGetValue(pngPath, out var dims))
				{
					using var fs = File.OpenRead(pngPath);
					using var br = new BinaryReader(fs);
					fs.Position = 16; // PNG IHDR width/height big-endian uint32s
					var wBytes = br.ReadBytes(4);
					var hBytes = br.ReadBytes(4);
					Array.Reverse(wBytes);
					Array.Reverse(hBytes);
					dims = (BitConverter.ToInt32(wBytes), BitConverter.ToInt32(hBytes));
					imageSizeCache[pngPath] = dims;
				}

				if (colDict.TryGetValue("Regions", out var regionsNode))
				{
					foreach (var region in regionsNode.Nodes)
					{
						var parts = region.Value.Value.Split(',', StringSplitOptions.TrimEntries);
						if (parts.Length < 4)
							continue;

						var x = int.Parse(parts[0], CultureInfo.InvariantCulture);
						var y = int.Parse(parts[1], CultureInfo.InvariantCulture);
						var w = int.Parse(parts[2], CultureInfo.InvariantCulture);
						var h = int.Parse(parts[3], CultureInfo.InvariantCulture);
						if (x < 0 || y < 0 || x + w > dims.Width || y + h > dims.Height)
							outOfBounds.Add($"{collection.Key}.{region.Key}: ({x},{y},{w},{h}) exceeds {imageName} ({dims.Width}x{dims.Height})");
					}
				}

				if (colDict.TryGetValue("PanelRegion", out var panelNode))
				{
					var parts = panelNode.Value.Split(',', StringSplitOptions.TrimEntries);
					if (parts.Length >= 8)
					{
						var x = int.Parse(parts[0], CultureInfo.InvariantCulture);
						var y = int.Parse(parts[1], CultureInfo.InvariantCulture);
						var totalW = int.Parse(parts[2], CultureInfo.InvariantCulture)
							+ int.Parse(parts[4], CultureInfo.InvariantCulture)
							+ int.Parse(parts[6], CultureInfo.InvariantCulture);
						var totalH = int.Parse(parts[3], CultureInfo.InvariantCulture)
							+ int.Parse(parts[5], CultureInfo.InvariantCulture)
							+ int.Parse(parts[7], CultureInfo.InvariantCulture);
						if (x < 0 || y < 0 || x + totalW > dims.Width || y + totalH > dims.Height)
							outOfBounds.Add($"{collection.Key}.PanelRegion: ({x},{y},{totalW},{totalH}) exceeds {imageName} ({dims.Width}x{dims.Height})");
					}
				}
			}

			Assert.That(outOfBounds, Is.Empty, $"Out-of-bounds chrome.yaml regions:\n{string.Join("\n", outOfBounds)}");
		}

		[TestCase(TestName = "RA2 mod.yaml and chrome layouts use Fluent keys and clean package lists")]
		public void Ra2ModYamlAndFluentBundlesConfigured()
		{
			var repoRoot = FindRepoRoot();
			var modYamlText = File.ReadAllText(Path.Combine(repoRoot, "mods", "ra2", "mod.yaml"));
			Assert.That(modYamlText, Does.Contain("Title: mod-title"));
			Assert.That(modYamlText, Does.Contain("WindowTitle: mod-windowtitle"));
			Assert.That(modYamlText, Does.Contain("ra2|languages/chrome/en.ftl"));
			Assert.That(modYamlText, Does.Contain("ra2|languages/rules/en.ftl"));
			Assert.That(modYamlText, Does.Not.Contain("~multi.mix"));
			Assert.That(modYamlText, Does.Not.Contain("~multimd.mix"));

			var ingamePlayer = File.ReadAllText(Path.Combine(repoRoot, "mods", "ra2", "chrome", "ingame-player.yaml"));
			Assert.That(ingamePlayer, Does.Not.Contain("{(Ctrl)}"));
			Assert.That(ingamePlayer, Does.Not.Contain("{(Alt)}"));
			Assert.That(ingamePlayer, Does.Not.Contain("{(Shift)}"));
		}
	}
}

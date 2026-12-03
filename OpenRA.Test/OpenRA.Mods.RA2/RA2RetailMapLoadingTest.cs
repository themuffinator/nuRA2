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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.FileFormats;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2RetailMapLoadingTest
	{
		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(AppContext.BaseDirectory);
			while (dir != null)
			{
				if (Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		static byte[] BuildSyntheticCsf((string Key, string Value, string Extra)[] items)
		{
			using var ms = new MemoryStream();
			using var writer = new BinaryWriter(ms, Encoding.Latin1, leaveOpen: true);

			writer.Write(0x43534620U); // " FSC"
			writer.Write(3U); // version
			writer.Write((uint)items.Length); // label count
			writer.Write((uint)items.Length); // string count
			writer.Write(0U); // unused
			writer.Write(0U); // language

			foreach (var (key, value, extra) in items)
			{
				writer.Write(0x4C424C20U); // " LBL"
				writer.Write(1U); // pair count
				var keyBytes = Encoding.Latin1.GetBytes(key);
				writer.Write(keyBytes.Length);
				writer.Write(keyBytes);

				writer.Write(extra != null ? 0x53545257U : 0x53545220U); // "WRTS" or " RTS"
				writer.Write(value.Length);
				var utf16 = Encoding.Unicode.GetBytes(value);
				for (var i = 0; i < utf16.Length; i++)
					utf16[i] = (byte)~utf16[i];
				writer.Write(utf16);

				if (extra != null)
				{
					var extraBytes = Encoding.Latin1.GetBytes(extra);
					writer.Write(extraBytes.Length);
					writer.Write(extraBytes);
				}
			}

			return ms.ToArray();
		}

		static byte[] BuildUnencryptedMix((string Name, byte[] Data)[] files)
		{
			var entries = files
				.Select(f => (Hash: PackageEntry.HashFilename(f.Name, PackageHashType.CRC32), f.Data))
				.OrderBy(e => e.Hash)
				.ToArray();

			var totalDataSize = entries.Sum(e => e.Data.Length);
			using var ms = new MemoryStream();
			using var writer = new BinaryWriter(ms, Encoding.Latin1, leaveOpen: true);

			// RA2/TS unencrypted mix header: 0x0000 flags, 0x0000 high flags
			writer.Write((ushort)0);
			writer.Write((ushort)0);
			writer.Write((ushort)entries.Length);
			writer.Write((uint)totalDataSize);

			var offset = 0U;
			foreach (var (hash, data) in entries)
			{
				writer.Write(hash);
				writer.Write(offset);
				writer.Write((uint)data.Length);
				offset += (uint)data.Length;
			}

			foreach (var (_, data) in entries)
				writer.Write(data);

			return ms.ToArray();
		}

		[Test]
		public void CsfFileParsesEncodedLabelsAndExtraStrings()
		{
			var bytes = BuildSyntheticCsf([
				("NAME:WEEK35", "Bay of Pigs (2-6)", null),
				("DESC:MP01DU", "South Pacific (2-4)", "EXTRA_VO_TAG")
			]);

			using var ms = new MemoryStream(bytes, writable: false);
			var csf = new CsfFile(ms);

			Assert.That(csf.TryGetValue("NAME:WEEK35", out var bay), Is.True);
			Assert.That(bay, Is.EqualTo("Bay of Pigs (2-6)"));
			Assert.That(csf.TryGetValue("name:week35", out var bayLower), Is.True);
			Assert.That(bayLower, Is.EqualTo("Bay of Pigs (2-6)"));
			Assert.That(csf.TryGetValue("DESC:MP01DU", out var sp), Is.True);
			Assert.That(sp, Is.EqualTo("South Pacific (2-4)"));
		}

		[Test]
		public void PktMapCatalogParsesMultiMapsAndCommentedFallback()
		{
			var csfBytes = BuildSyntheticCsf([
				("NAME:WEEK35", "Bay of Pigs (2-6)", null),
				("DESC:MP14T2", "El Dorado (2)", null),
				("DESC:C1M1", "Campaign 1 Map 1", null)
			]);
			using var csfStream = new MemoryStream(csfBytes, writable: false);
			var csf = new CsfFile(csfStream);

			const string PktText =
				";===[MultiMaps]\r\n" +
				"[XBayOPigs]\r\n" +
				"Description=NAME:WEEK35\r\n" +
				"MinPlayers=2\r\n" +
				"MaxPlayers=6\r\n" +
				"GameMode=standard, teamgame\r\n" +
				"\r\n" +
				"[XMP14MW]\r\n" +
				"Description=DESC:MP14T2\r\n" +
				"MinPlayers=2\r\n" +
				"MaxPlayers=2\r\n" +
				"GameMode=megawealth\r\n" +
				"\r\n" +
				"[C1A01MD]\r\n" +
				"Description=DESC:C1M1\r\n" +
				"MinPlayers=2\r\n" +
				"MaxPlayers=4\r\n" +
				"GameMode=cooperative\r\n";

			using var pktStream = new MemoryStream(Encoding.Latin1.GetBytes(PktText), writable: false);
			var entries = PktMapCatalog.Parse(pktStream, csf);

			Assert.That(entries.Count, Is.EqualTo(3));

			var bay = entries.Single(e => e.MapId.Equals("XBayOPigs", StringComparison.OrdinalIgnoreCase));
			Assert.That(bay.DisplayTitle, Is.EqualTo("Bay of Pigs"));
			Assert.That(PktMapCatalog.IsSkirmishPlayable(bay), Is.True);
			Assert.That(PktMapCatalog.GetCategories(bay), Is.EqualTo(new[] { "Official", "Conquest" }));

			var mw = entries.Single(e => e.MapId.Equals("XMP14MW", StringComparison.OrdinalIgnoreCase));
			Assert.That(mw.DisplayTitle, Is.EqualTo("El Dorado (Megawealth)"));
			Assert.That(PktMapCatalog.IsSkirmishPlayable(mw), Is.True);
			Assert.That(PktMapCatalog.GetCategories(mw), Is.EqualTo(new[] { "Official", "Megawealth" }));

			var coop = entries.Single(e => e.MapId.Equals("C1A01MD", StringComparison.OrdinalIgnoreCase));
			Assert.That(PktMapCatalog.IsSkirmishPlayable(coop), Is.False);
		}

		[Test]
		public void MixFileResolvesUnknownFilenamesByHashFallback()
		{
			var payload = Encoding.UTF8.GetBytes("test-retail-map-content");
			var mixBytes = BuildUnencryptedMix([("UnlistedRetailMap.map", payload)]);

			using var mixStream = new MemoryStream(mixBytes, writable: false);
			using var mix = new MixLoader.MixFile(mixStream, "test.mix", []);

			Assert.That(mix.Contains("UnlistedRetailMap.map"), Is.True);
			Assert.That(mix.Contains("unlistedretailmap.map"), Is.True);
			Assert.That(mix.Contains("DoesNotExist.map"), Is.False);

			using var opened = mix.GetStream("unlistedretailmap.map");
			Assert.That(opened, Is.Not.Null);
			using var reader = new StreamReader(opened, Encoding.UTF8);
			Assert.That(reader.ReadToEnd(), Is.EqualTo("test-retail-map-content"));
		}

		[Test]
		public void RetailArchivesLoadAllOfficialRA2AndYRSkirmishMapsIncludingBayOfPigs()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root.");

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "multi.mix")) || !File.Exists(Path.Combine(retailDir, "multimd.mix")))
				Assert.Ignore("Local retail .mix archives are not present; skipping retail archive integration check.");

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-retail-maps-test-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);

			ModData ra2ModData = null;
			ModData yrModData = null;
			try
			{
				Log.AddChannel("perf", null);
				Log.AddChannel("debug", null);
				Log.AddChannel("sound", null);
				Log.AddChannel("graphics", null);
				Log.AddChannel("client", null);

				Game.InitializeSettings(Arguments.Empty);
				_ = typeof(MobileInfo).Assembly;
				_ = typeof(RA2ExpansionSettings).Assembly;

				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);

				// Verify base RA2 retail skirmish maps from multi.mix
				ra2ModData = new ModData(mods["ra2"], mods);
				Game.ModData = ra2ModData;
				var ra2Sw = Stopwatch.StartNew();
				ra2ModData.MapCache.LoadMaps(ra2ModData);
				ra2Sw.Stop();

				var ra2Official = ra2ModData.MapCache
					.Where(m => m.Status == MapStatus.Available && m.Categories.Contains("Official"))
					.ToList();
				TestContext.Out.WriteLine($"Base RA2: loaded {ra2Official.Count} official retail maps in {ra2Sw.ElapsedMilliseconds} ms.");
				Assert.That(ra2Official.Count, Is.GreaterThanOrEqualTo(40), "Expected official RA2 skirmish maps from multi.mix.");
				Assert.That(ra2Official.Any(m => m.Title == "South Pacific"), Is.True, "Expected South Pacific in base RA2 retail maps.");
				Assert.That(ra2Official.Any(m => m.Title == "Heartland"), Is.True, "Expected Heartland in base RA2 retail maps.");

				// Verify every official base RA2 map has valid spawns and can open cleanly
				foreach (var preview in ra2Official)
				{
					Assert.That(preview.Author, Is.EqualTo("Westwood Studios"));
					Assert.That(preview.SpawnPoints.Length, Is.GreaterThanOrEqualTo(2), $"Map `{preview.Title}` missing spawn points.");
					Assert.That(preview.PlayerCount, Is.GreaterThanOrEqualTo(2), $"Map `{preview.Title}` invalid player count.");
				}

				// Verify Yuri's Revenge retail skirmish maps from multimd.mix
				yrModData = new ModData(mods["yr"], mods);
				Game.ModData = yrModData;
				var yrSw = Stopwatch.StartNew();
				yrModData.MapCache.LoadMaps(yrModData);
				yrSw.Stop();

				var yrOfficial = yrModData.MapCache
					.Where(m => m.Status == MapStatus.Available && m.Categories.Contains("Official"))
					.ToList();
				TestContext.Out.WriteLine($"Yuri's Revenge: loaded {yrOfficial.Count} official retail maps in {yrSw.ElapsedMilliseconds} ms.");
				Assert.That(yrOfficial.Count, Is.GreaterThanOrEqualTo(100), "Expected 100+ official YR skirmish maps from multimd.mix.");

				var bayOfPigs = yrOfficial.FirstOrDefault(m => m.Title == "Bay of Pigs");
				Assert.That(bayOfPigs, Is.Not.Null, "Expected Bay of Pigs to be loaded directly from multimd.mix.");
				Assert.That(bayOfPigs.PlayerCount, Is.EqualTo(6));
				Assert.That(bayOfPigs.TileSet, Is.EqualTo("URBAN"));
				Assert.That(bayOfPigs.Author, Is.EqualTo("Westwood Studios"));
				Assert.That(bayOfPigs.Categories, Does.Contain("Official"));
				Assert.That(bayOfPigs.Categories, Does.Contain("Conquest"));

				// Verify lazy minimap preview renders cleanly
				var previewPng = bayOfPigs.Preview;
				Assert.That(previewPng, Is.Not.Null, "Expected Bay of Pigs lazy preview PNG to decode.");
				Assert.That(previewPng.Width, Is.GreaterThan(0));
				Assert.That(previewPng.Height, Is.GreaterThan(0));

				// Verify ToMap() constructs a full playable Map with deterministic UID
				using var map1 = bayOfPigs.ToMap();
				using var map2 = bayOfPigs.ToMap();
				Assert.That(map1.Uid, Is.EqualTo(bayOfPigs.Uid));
				Assert.That(map2.Uid, Is.EqualTo(bayOfPigs.Uid));
				Assert.That(map1.Title, Is.EqualTo("Bay of Pigs"));
				Assert.That(map1.ActorDefinitions.Count(a => a.Value.Value == "mpspawn"), Is.EqualTo(6));
				Assert.That(map1.ActorDefinitions.Count(a => a.Value.Value == "caoild"), Is.GreaterThan(0), "Expected Oil Derricks on Bay of Pigs.");
				Assert.That(map1.InvalidCustomRules, Is.False);

				// Verify all official YR theaters are represented
				var theaters = yrOfficial.Select(m => m.TileSet).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
				TestContext.Out.WriteLine("Official YR theaters represented: " + string.Join(", ", theaters.Order()));
				Assert.That(theaters, Does.Contain("TEMPERATE"));
				Assert.That(theaters, Does.Contain("SNOW"));
				Assert.That(theaters, Does.Contain("URBAN"));
				Assert.That(theaters, Does.Contain("DESERT"));
				Assert.That(theaters, Does.Contain("URBANN"));

				// Verify every official RA2 and YR map renders its lazy preview PNG cleanly
				foreach (var preview in ra2Official)
				{
					var png = preview.Preview;
					Assert.That(png, Is.Not.Null, $"Base RA2 map `{preview.Title}` failed to render preview PNG.");
					Assert.That(png.Width, Is.GreaterThan(0));
					Assert.That(png.Height, Is.GreaterThan(0));
				}

				foreach (var preview in yrOfficial)
				{
					Assert.That(preview.Author, Is.EqualTo("Westwood Studios"));
					Assert.That(preview.SpawnPoints.Length, Is.GreaterThanOrEqualTo(2), $"YR map `{preview.Title}` missing spawn points.");
					var png = preview.Preview;
					Assert.That(png, Is.Not.Null, $"YR map `{preview.Title}` failed to render preview PNG.");
					Assert.That(png.Width, Is.GreaterThan(0));
					Assert.That(png.Height, Is.GreaterThan(0));
				}

				// Verify one representative map from each YR theater opens cleanly via ToMap()
				foreach (var theater in theaters)
				{
					var sample = yrOfficial.First(m => m.TileSet.Equals(theater, StringComparison.OrdinalIgnoreCase));
					using var opened = sample.ToMap();
					Assert.That(opened.InvalidCustomRules, Is.False,
						$"Map `{sample.Title}` ({theater}) had invalid custom rules: {opened.InvalidCustomRulesException}");
					Assert.That(opened.Uid, Is.EqualTo(sample.Uid));
				}
			}
			finally
			{
				yrModData?.Dispose();
				ra2ModData?.Dispose();
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, recursive: true);
				}
				catch
				{
					// Ignore transient file locks on temp cleanup.
				}
			}
		}
	}
}

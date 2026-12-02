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
using NUnit.Framework;
using OpenRA.Mods.RA2.FileSystem;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RetailInstallLocatorTest
	{
		// Minimal valid unencrypted RA2/TS MIX header: [0x0000][flags=0x0000][numFiles=1][dataSize=0] + 12-byte entry
		static readonly byte[] ValidRa2MixHeader =
		[
			0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00,
			0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00
		];

		// Minimal valid classic C&C MIX header: [numFiles=1][dataSize=0] + 12-byte entry
		static readonly byte[] ValidClassicMixHeader =
		[
			0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00,
			0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
		];

		string tempRoot;
		string savedNuRa2RetailDir;
		string savedRa2Path;

		[SetUp]
		public void SetUp()
		{
			savedNuRa2RetailDir = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			savedRa2Path = Environment.GetEnvironmentVariable("RA2_PATH");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", null);
			Environment.SetEnvironmentVariable("RA2_PATH", null);

			tempRoot = Path.Combine(Path.GetTempPath(), "nura2-locator-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempRoot);
		}

		[TearDown]
		public void TearDown()
		{
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", savedNuRa2RetailDir);
			Environment.SetEnvironmentVariable("RA2_PATH", savedRa2Path);

			if (Directory.Exists(tempRoot))
				Directory.Delete(tempRoot, true);
		}

		[TestCase(TestName = "Empty directory is rejected as retail install")]
		public void RejectsEmptyDirectory()
		{
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot), Is.Null);
		}

		[TestCase(TestName = "Directory with only ra2.mix is rejected without language archive")]
		public void RejectsMissingLanguageArchive()
		{
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), ValidRa2MixHeader);
			var diagnostics = new List<string>();
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot, "Test", diagnostics), Is.Null);
			Assert.That(diagnostics, Has.Count.EqualTo(1));
		}

		[TestCase(TestName = "Zeroed or corrupted ra2.mix archive is rejected with diagnostic")]
		public void RejectsZeroedCorruptMixFiles()
		{
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), new byte[128]);
			File.WriteAllBytes(Path.Combine(tempRoot, "langmd.mix"), ValidRa2MixHeader);

			var diagnostics = new List<string>();
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot, "Corrupt", diagnostics), Is.Null);
			Assert.That(diagnostics, Has.Count.EqualTo(1));
			Assert.That(diagnostics[0], Does.Contain("invalid or zeroed MIX header"));
		}

		[TestCase(TestName = "Base Red Alert 2 directory is recognized")]
		public void RecognizesBaseRa2Directory()
		{
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "language.mix"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "theme.mix"), ValidClassicMixHeader);

			var info = RetailInstallLocator.ProbeDirectory(tempRoot, "Test");
			Assert.That(info, Is.Not.Null);
			Assert.That(info.HasBaseGame, Is.True);
			Assert.That(info.HasYurisRevenge, Is.False);
			Assert.That(info.HasBaseMusic, Is.True);
			Assert.That(info.HasYurisRevengeMusic, Is.False);
			Assert.That(info.HasMovies, Is.False);
		}

		[TestCase(TestName = "Combined Red Alert 2 and Yuri's Revenge directory is recognized case-insensitively")]
		public void RecognizesCombinedRa2AndYurisRevengeDirectory()
		{
			File.WriteAllBytes(Path.Combine(tempRoot, "RA2.MIX"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "RA2MD.MIX"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "LANGMD.MIX"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "THEMEMD.MIX"), ValidClassicMixHeader);
			File.WriteAllBytes(Path.Combine(tempRoot, "MOVMD03.MIX"), ValidRa2MixHeader);

			var info = RetailInstallLocator.ProbeDirectory(tempRoot, "Combined");
			Assert.That(info, Is.Not.Null);
			Assert.That(info.HasBaseGame, Is.True);
			Assert.That(info.HasYurisRevenge, Is.True);
			Assert.That(info.HasBaseMusic, Is.False);
			Assert.That(info.HasYurisRevengeMusic, Is.True);
			Assert.That(info.HasMovies, Is.True);
		}

		[TestCase(TestName = "Configured extra search path takes precedence over support content dir")]
		public void ExtraSearchPathTakesPrecedence()
		{
			var extraDir = Path.Combine(tempRoot, "extra");
			var supportDir = Path.Combine(tempRoot, "support");
			Directory.CreateDirectory(extraDir);
			Directory.CreateDirectory(supportDir);

			File.WriteAllBytes(Path.Combine(extraDir, "ra2.mix"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(extraDir, "langmd.mix"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(supportDir, "ra2.mix"), ValidRa2MixHeader);
			File.WriteAllBytes(Path.Combine(supportDir, "language.mix"), ValidRa2MixHeader);

			var found = RetailInstallLocator.FindInstallation(supportDir, [extraDir]);
			Assert.That(found, Is.Not.Null);
			Assert.That(found.RootDirectory, Is.EqualTo(Path.GetFullPath(extraDir)));
		}

		[TestCase(TestName = "NURA2_RETAIL_DIR takes precedence over RA2_PATH and extra search paths")]
		public void EnvVarPrecedence()
		{
			var envPrimary = Path.Combine(tempRoot, "env-primary");
			var envSecondary = Path.Combine(tempRoot, "env-secondary");
			var extraDir = Path.Combine(tempRoot, "extra");
			Directory.CreateDirectory(envPrimary);
			Directory.CreateDirectory(envSecondary);
			Directory.CreateDirectory(extraDir);

			foreach (var dir in new[] { envPrimary, envSecondary, extraDir })
			{
				File.WriteAllBytes(Path.Combine(dir, "ra2.mix"), ValidRa2MixHeader);
				File.WriteAllBytes(Path.Combine(dir, "language.mix"), ValidRa2MixHeader);
			}

			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", envPrimary);
			Environment.SetEnvironmentVariable("RA2_PATH", envSecondary);

			var found = RetailInstallLocator.FindInstallation(tempRoot, [extraDir]);
			Assert.That(found, Is.Not.Null);
			Assert.That(found.RootDirectory, Is.EqualTo(Path.GetFullPath(envPrimary)));
			Assert.That(found.SourceName, Does.Contain("NURA2_RETAIL_DIR"));
		}

		[TestCase(TestName = "Encrypted Blowfish MIX header requires 84+ bytes with non-zero key block")]
		public void EncryptedMixHeaderValidation()
		{
			// Flags = 0x0002 (encrypted), 92 bytes with non-zero key block bytes -> valid
			var validEncrypted = new byte[92];
			validEncrypted[2] = 0x02;
			validEncrypted[10] = 0xAB;
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), validEncrypted);
			File.WriteAllBytes(Path.Combine(tempRoot, "language.mix"), ValidRa2MixHeader);
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot, "Encrypted"), Is.Not.Null);

			// Truncated encrypted header (< 84 bytes) -> invalid
			var truncatedEncrypted = new byte[32];
			truncatedEncrypted[2] = 0x02;
			truncatedEncrypted[10] = 0xAB;
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), truncatedEncrypted);
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot, "Truncated"), Is.Null);

			// All-zero keyblock -> invalid
			var zeroKeyEncrypted = new byte[92];
			zeroKeyEncrypted[2] = 0x02;
			File.WriteAllBytes(Path.Combine(tempRoot, "ra2.mix"), zeroKeyEncrypted);
			Assert.That(RetailInstallLocator.ProbeDirectory(tempRoot, "ZeroKey"), Is.Null);
		}
	}
}

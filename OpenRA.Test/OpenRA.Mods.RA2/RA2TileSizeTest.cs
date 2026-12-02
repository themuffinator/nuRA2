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
using NUnit.Framework;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2TileSizeTest
	{
		static string FindModDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				var candidate = Path.Combine(dir.FullName, "mods", "ra2");
				if (File.Exists(Path.Combine(candidate, "mod.yaml")))
					return candidate;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase("tilesets/temperat.yaml", "TEMPERATE", TestName = "Temperate tileset uses RA2 60x30 isometric TileSize")]
		[TestCase("tilesets/snow.yaml", "SNOW", TestName = "Snow tileset uses RA2 60x30 isometric TileSize")]
		[TestCase("tilesets/urban.yaml", "URBAN", TestName = "Urban tileset uses RA2 60x30 isometric TileSize")]
		public void TilesetsConfigureRA2TileSize(string relativePath, string expectedId)
		{
			var ra2Dir = FindModDirectory();
			Assert.That(ra2Dir, Is.Not.Null, "Could not locate mods/ra2 directory from test runner.");

			var fs = new FileSystem.FileSystem("ra2", new Dictionary<string, Manifest>(), []);
			fs.Mount(ra2Dir);

			var terrain = new DefaultTerrain(fs, relativePath);
			Assert.That(terrain.Id, Is.EqualTo(expectedId));
			Assert.That(terrain.TileSize, Is.EqualTo(new Size(60, 30)));
			Assert.That(terrain.EnableDepth, Is.True);
		}
	}
}

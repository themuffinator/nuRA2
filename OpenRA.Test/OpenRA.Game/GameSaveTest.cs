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
using OpenRA.Network;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class GameSaveTest
	{
		[TestCase(TestName = "GameSave loads saves whose TraitData exceeds Connection.MaxOrderLength (128 KB)")]
		public void LoadsLargeTraitDataBeyondMaxOrderLength()
		{
			var tempFile = Path.Combine(Path.GetTempPath(), $"nura2-gamesave-test-{System.Guid.NewGuid():N}.orasav");
			try
			{
				var largePayload = new string('x', Connection.MaxOrderLength + 32768);
				var traitYamlNodes = new List<MiniYamlNode>
				{
					new("0", new MiniYaml(largePayload))
				};
				var traitYaml = traitYamlNodes.WriteToString();
				Assert.That(Encoding.UTF8.GetByteCount(traitYaml), Is.GreaterThan(Connection.MaxOrderLength));

				using (var fs = File.Create(tempFile))
				{
					var metadataOffset = (int)fs.Length;
					fs.Write(GameSave.MetadataMarker);
					fs.Write(10); // LastOrdersFrame
					fs.Write(10); // LastSyncFrame
					fs.Write(new byte[Order.SyncHashOrderLength], 0, Order.SyncHashOrderLength);

					var globalYaml = new List<MiniYamlNode> { new Session.Global().Serialize() }.WriteToString();
					fs.WriteLengthPrefixedString(Encoding.UTF8, globalYaml);
					fs.WriteLengthPrefixedString(Encoding.UTF8, string.Empty); // slots
					fs.WriteLengthPrefixedString(Encoding.UTF8, string.Empty); // slotClients
					fs.WriteLengthPrefixedString(Encoding.UTF8, string.Empty); // mapGenerationArgs

					var traitDataOffset = (int)fs.Length;
					fs.Write(GameSave.TraitDataMarker);
					fs.WriteLengthPrefixedString(Encoding.UTF8, traitYaml);

					fs.Write(metadataOffset);
					fs.Write(traitDataOffset);
					fs.Write(GameSave.EOFMarker);
				}

				var loaded = new GameSave(tempFile);
				Assert.That(loaded.TraitData.ContainsKey(0), Is.True);
				Assert.That(loaded.TraitData[0].Value, Is.EqualTo(largePayload));
			}
			finally
			{
				if (File.Exists(tempFile))
					File.Delete(tempFile);
			}
		}
	}
}

#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public class XccLocalDatabase
	{
		public readonly string[] Entries;
		public XccLocalDatabase(Stream s)
		{
			if (s.Length < 52)
				throw new InvalidDataException("Truncated XCC local database header.");

			// Skip unnecessary header data
			s.Seek(48, SeekOrigin.Begin);
			var count = s.ReadInt32();
			var remaining = s.Length - s.Position;
			if (count < 0 || count > remaining)
				throw new InvalidDataException($"Invalid XCC local database entry count {count}.");

			Entries = new string[count];
			if (count == 0)
				return;

			var remainingBytes = (int)remaining;
			var rented = ArrayPool<byte>.Shared.Rent(remainingBytes);
			try
			{
				s.ReadBytes(rented.AsSpan(0, remainingBytes));
				var data = rented.AsSpan(0, remainingBytes);
				var offset = 0;
				for (var i = 0; i < count; i++)
				{
					var nul = data[offset..].IndexOf((byte)0);
					if (nul < 0)
						throw new InvalidDataException("Truncated XCC local database entry.");

					Entries[i] = Encoding.Latin1.GetString(data.Slice(offset, nul));
					offset += nul + 1;
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(rented);
			}
		}

		public XccLocalDatabase(IEnumerable<string> filenames)
		{
			Entries = filenames.ToArray();
		}

		public byte[] Data()
		{
			var data = new MemoryStream();
			using (var writer = new BinaryWriter(data))
			{
				writer.Write(Encoding.ASCII.GetBytes("XCC by Olaf van der Spek"));
				writer.Write([0x1A, 0x04, 0x17, 0x27, 0x10, 0x19, 0x80, 0x00]);

				writer.Write(Entries.Sum(e => e.Length) + Entries.Length + 52); // Size
				writer.Write(0); // Type
				writer.Write(0); // Version
				writer.Write(0); // Game/Format (0 == TD)
				writer.Write(Entries.Length); // Entries
				foreach (var e in Entries)
				{
					writer.Write(Encoding.ASCII.GetBytes(e));
					writer.Write((byte)0);
				}
			}

			return data.ToArray();
		}
	}
}

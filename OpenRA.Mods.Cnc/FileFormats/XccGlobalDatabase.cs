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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public sealed class XccGlobalDatabase : IDisposable
	{
		public readonly string[] Entries;
		readonly Stream s;

		public XccGlobalDatabase(Stream stream)
		{
			s = stream;

			var remainingLong = s.Length - s.Position;
			if (remainingLong < 0 || remainingLong > int.MaxValue)
				throw new InvalidDataException($"Invalid XCC global database length {remainingLong}.");

			var remaining = (int)remainingLong;
			var entries = new List<string>();
			if (remaining > 0)
			{
				var rented = ArrayPool<byte>.Shared.Rent(remaining);
				try
				{
					s.ReadBytes(rented.AsSpan(0, remaining));
					var data = rented.AsSpan(0, remaining);
					var offset = 0;
					while (offset < remaining)
					{
						if (remaining - offset < 4)
							throw new InvalidDataException("Truncated XCC global database group count.");

						var count = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
						offset += 4;

						// Each entry requires at least 2 bytes (filename NUL + comment NUL).
						if (count < 0 || (long)count * 2 > remaining - offset)
							throw new InvalidDataException($"Invalid XCC global database entry count {count}.");

						if (entries.Capacity < entries.Count + count)
							entries.Capacity = entries.Count + count;

						for (var i = 0; i < count; i++)
						{
							var nameEnd = data[offset..].IndexOf((byte)0);
							if (nameEnd < 0)
								throw new InvalidDataException("Truncated XCC global database filename.");

							entries.Add(Encoding.Latin1.GetString(data.Slice(offset, nameEnd)));
							offset += nameEnd + 1;

							var commentEnd = data[offset..].IndexOf((byte)0);
							if (commentEnd < 0)
								throw new InvalidDataException("Truncated XCC global database comment.");

							offset += commentEnd + 1;
						}
					}
				}
				finally
				{
					ArrayPool<byte>.Shared.Return(rented);
				}
			}

			Entries = entries.ToArray();
		}

		public void Dispose()
		{
			s.Dispose();
		}
	}
}

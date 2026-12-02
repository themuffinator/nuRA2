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
using System.IO;

namespace OpenRA.Mods.Common.FileFormats
{
	// Run length encoded sequences of zeros (aka Format2)
	public static class RLEZerosCompression
	{
		public static void DecodeInto(byte[] src, byte[] dest, int destIndex)
		{
			DecodeInto(src.AsSpan(), dest.AsSpan(), destIndex);
		}

		public static void DecodeInto(ReadOnlySpan<byte> src, Span<byte> dest, int destIndex)
		{
			if (destIndex < 0 || destIndex > dest.Length)
				throw new InvalidDataException($"RLE destination offset {destIndex} is out of bounds for length {dest.Length}.");

			var i = 0;
			while (i < src.Length)
			{
				var cmd = src[i++];
				if (cmd == 0)
				{
					if (i >= src.Length)
						throw new InvalidDataException("Truncated RLE-zeros stream.");

					var count = src[i++];
					if (destIndex + count > dest.Length)
						throw new InvalidDataException($"RLE-zeros run ({destIndex} + {count}) exceeds destination length {dest.Length}.");

					dest.Slice(destIndex, count).Clear();
					destIndex += count;
				}
				else
				{
					if (destIndex >= dest.Length)
						throw new InvalidDataException($"RLE-zeros output exceeds destination length {dest.Length}.");

					dest[destIndex++] = cmd;
				}
			}
		}
	}
}

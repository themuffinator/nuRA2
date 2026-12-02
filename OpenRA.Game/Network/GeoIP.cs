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
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

namespace OpenRA.Network
{
	public static class GeoIP
	{
		sealed class IP2LocationReader
		{
			public readonly DateTime Date;
			readonly byte[] data;
			readonly uint columnCount;
			readonly uint v4Count;
			readonly uint v4Offset;
			readonly uint v6Count;
			readonly uint v6Offset;

			public IP2LocationReader(Stream source)
			{
				// Copy stream data into an immutable byte buffer so concurrent lookups are thread-safe and allocation-free
				using var ms = new MemoryStream();
				source.CopyTo(ms);
				data = ms.ToArray();

				if (data.Length < 21)
					throw new InvalidDataException("IP2Location database header is truncated.");

				if (data[0] != 1)
					throw new InvalidDataException("Only IP2Location type 1 databases are supported.");

				columnCount = data[1];
				var year = data[2];
				var month = data[3];
				var day = data[4];
				Date = new DateTime(2000 + year, month, day);

				v4Count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(5, 4));
				v4Offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(9, 4));
				v6Count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(13, 4));
				v6Offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(17, 4));
			}

			bool TryReadIPv4(long index, out uint address)
			{
				var pos = v4Offset + index * 4L * columnCount - 1;
				if (pos < 0 || pos + 4 > data.Length)
				{
					address = 0;
					return false;
				}

				address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)pos, 4));
				return true;
			}

			bool TryReadIPv6(long index, out UInt128 address)
			{
				var pos = v6Offset + index * (4L * columnCount + 12) - 1;
				if (pos < 0 || pos + 16 > data.Length)
				{
					address = UInt128.Zero;
					return false;
				}

				address = BinaryPrimitives.ReadUInt128LittleEndian(data.AsSpan((int)pos, 16));
				return true;
			}

			string CountryForIndex(long index, bool isIPv6)
			{
				// Read file offset for country entry
				var start = isIPv6 ? v6Offset : v4Offset;
				var offset = isIPv6 ? 12L : 0L;
				var entryPos = start + index * (4L * columnCount + offset) + offset + 3;
				if (entryPos < 0 || entryPos + 4 > data.Length)
					return null;

				var countryOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)entryPos, 4));

				// Read length-prefixed country name
				var nameLenPos = (long)countryOffset + 3;
				if (nameLenPos < 0 || nameLenPos >= data.Length)
					return null;

				var length = data[nameLenPos];
				if (nameLenPos + 1 + length > data.Length)
					return null;

				// "-" is used to represent an unknown country in the database
				var country = Encoding.ASCII.GetString(data, (int)nameLenPos + 1, length);
				return country != "-" ? country : null;
			}

			public string LookupCountry(IPAddress ip)
			{
				if (ip == null)
					return null;

				if (ip.AddressFamily == AddressFamily.InterNetwork)
				{
					Span<byte> addrBytes = stackalloc byte[4];
					if (!ip.TryWriteBytes(addrBytes, out _))
						return null;

					var ipNumber = BinaryPrimitives.ReadUInt32BigEndian(addrBytes);
					long low = 0;
					long high = v4Count;
					while (low <= high)
					{
						var mid = (low + high) >> 1;
						if (!TryReadIPv4(mid, out var min) || !TryReadIPv4(mid + 1, out var max))
							return null;

						if (min <= ipNumber && ipNumber < max)
							return CountryForIndex(mid, false);

						if (ipNumber < min)
							high = mid - 1;
						else
							low = mid + 1;
					}

					return null;
				}

				if (ip.AddressFamily == AddressFamily.InterNetworkV6)
				{
					Span<byte> addrBytes = stackalloc byte[16];
					if (!ip.TryWriteBytes(addrBytes, out _))
						return null;

					var ipNumber = BinaryPrimitives.ReadUInt128BigEndian(addrBytes);
					long low = 0;
					long high = v6Count;
					while (low <= high)
					{
						var mid = (low + high) >> 1;
						if (!TryReadIPv6(mid, out var min) || !TryReadIPv6(mid + 1, out var max))
							return null;

						if (min <= ipNumber && ipNumber < max)
							return CountryForIndex(mid, true);

						if (ipNumber < min)
							high = mid - 1;
						else
							low = mid + 1;
					}
				}

				return null;
			}
		}

		static IP2LocationReader database;

		public static void Initialize(string databasePath = "IP2LOCATION-LITE-DB1.IPV6.BIN.ZIP")
		{
			if (!File.Exists(databasePath))
				return;

			try
			{
				using (var z = new ZipFile(databasePath))
				{
					var entry = z.FindEntry("IP2LOCATION-LITE-DB1.IPV6.BIN", false);
					if (entry < 0)
						return;

					using var entryStream = z.GetInputStream(entry);
					database = new IP2LocationReader(entryStream);
				}
			}
			catch (Exception e)
			{
				Log.Write("geoip", "DatabaseReader failed:");
				Log.Write("geoip", e);
			}
		}

		public static string LookupCountry(IPAddress ip)
		{
			if (database != null)
			{
				try
				{
					return database.LookupCountry(ip);
				}
				catch (Exception e)
				{
					Log.Write("geoip", "LookupCountry failed:");
					Log.Write("geoip", e);
				}
			}

			return null;
		}
	}
}

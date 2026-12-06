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
using System.Text;

namespace OpenRA.Mods.RA2.FileFormats
{
	/// <summary>
	/// Reader for Westwood Compiled String Format (.csf) string tables used by Red Alert 2 and Yuri's Revenge
	/// (e.g., ra2.csf and ra2md.csf).
	/// </summary>
	public sealed class CsfFile
	{
		const uint FileMagic = 0x43534620; // " FSC" (little-endian)
		const uint LabelMagic = 0x4C424C20; // " LBL" (little-endian)
		const uint StringMagic = 0x53545220; // " RTS" (little-endian)
		const uint ExtraStringMagic = 0x53545257; // "WRTS" (little-endian)

		readonly Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);

		public IReadOnlyDictionary<string, string> Entries => entries;

		public CsfFile() { }

		public CsfFile(Stream stream)
		{
			Load(stream, overwriteExisting: true);
		}

		/// <summary>
		/// Parses a .csf stream and merges its labels into this table.
		/// </summary>
		public void Load(Stream stream, bool overwriteExisting = true)
		{
			ArgumentNullException.ThrowIfNull(stream);

			using var reader = new BinaryReader(stream, Encoding.Latin1, leaveOpen: true);
			if (stream.Length - stream.Position < 24)
				throw new InvalidDataException("Truncated CSF header.");

			var magic = reader.ReadUInt32();
			if (magic != FileMagic)
				throw new InvalidDataException($"Invalid CSF magic 0x{magic:X8}.");

			var version = reader.ReadUInt32();
			if (version < 2 || version > 3)
				throw new InvalidDataException($"Unsupported CSF version {version}.");

			var labelCount = reader.ReadUInt32();
			_ = reader.ReadUInt32(); // string count
			_ = reader.ReadUInt32(); // unused
			_ = reader.ReadUInt32(); // language id

			for (var i = 0U; i < labelCount; i++)
			{
				if (stream.Length - stream.Position < 12)
					break;

				var labelMagic = reader.ReadUInt32();
				if (labelMagic != LabelMagic)
					throw new InvalidDataException($"Invalid CSF label magic 0x{labelMagic:X8} at index {i}.");

				var pairCount = reader.ReadUInt32();
				var labelLength = reader.ReadInt32();
				if (labelLength < 0 || labelLength > stream.Length - stream.Position)
					throw new InvalidDataException($"Invalid CSF label length {labelLength}.");

				var labelBytes = reader.ReadBytes(labelLength);
				var label = Encoding.Latin1.GetString(labelBytes);

				string primaryValue = null;
				for (var j = 0U; j < pairCount; j++)
				{
					if (stream.Length - stream.Position < 8)
						throw new InvalidDataException($"Truncated CSF value header for label `{label}`.");

					var valueMagic = reader.ReadUInt32();
					if (valueMagic != StringMagic && valueMagic != ExtraStringMagic)
						throw new InvalidDataException($"Invalid CSF value magic 0x{valueMagic:X8} for label `{label}`.");

					var charCount = reader.ReadInt32();
					var byteCountLong = (long)charCount * 2;
					if (charCount < 0 || byteCountLong > stream.Length - stream.Position)
						throw new InvalidDataException($"Invalid CSF string length {charCount} for label `{label}`.");

					var rawBytes = reader.ReadBytes((int)byteCountLong);
					for (var b = 0; b < rawBytes.Length; b++)
						rawBytes[b] = (byte)~rawBytes[b];

					var decoded = Encoding.Unicode.GetString(rawBytes);
					if (valueMagic == ExtraStringMagic)
					{
						if (stream.Length - stream.Position < 4)
							throw new InvalidDataException($"Truncated CSF extra string length for label `{label}`.");

						var extraLength = reader.ReadInt32();
						if (extraLength < 0 || extraLength > stream.Length - stream.Position)
							throw new InvalidDataException($"Invalid CSF extra string length {extraLength} for label `{label}`.");

						if (extraLength > 0)
							stream.Seek(extraLength, SeekOrigin.Current);
					}

					if (j == 0)
						primaryValue = decoded;
				}

				if (primaryValue != null)
				{
					if (overwriteExisting)
						entries[label] = primaryValue;
					else
						entries.TryAdd(label, primaryValue);
				}
			}
		}

		public bool TryGetValue(string key, out string value)
		{
			if (string.IsNullOrEmpty(key))
			{
				value = null;
				return false;
			}

			return entries.TryGetValue(key, out value);
		}
	}
}

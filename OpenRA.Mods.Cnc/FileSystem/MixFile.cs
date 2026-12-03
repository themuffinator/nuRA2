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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Primitives;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Mods.Cnc.FileSystem
{
	public class MixLoader : IPackageLoader
	{
		internal sealed class GlobalFilenameLookup
		{
			public static readonly GlobalFilenameLookup Empty = new([]);

			readonly Dictionary<uint, object> classicLookup;
			readonly Dictionary<uint, object> crcLookup;
			readonly HashSet<string> allNames;

			public GlobalFilenameLookup(string[] globalFilenames)
			{
				allNames = new HashSet<string>(globalFilenames.Length, StringComparer.OrdinalIgnoreCase);
				classicLookup = new Dictionary<uint, object>(globalFilenames.Length);
				crcLookup = new Dictionary<uint, object>(globalFilenames.Length);

				foreach (var filename in globalFilenames)
				{
					if (!allNames.Add(filename))
						continue;

					AddHash(classicLookup, PackageEntry.HashFilename(filename, PackageHashType.Classic), filename);
					AddHash(crcLookup, PackageEntry.HashFilename(filename, PackageHashType.CRC32), filename);
				}
			}

			static void AddHash(Dictionary<uint, object> map, uint hash, string filename)
			{
				if (!map.TryGetValue(hash, out var existing))
					map[hash] = filename;
				else if (existing is string first)
					map[hash] = new List<string> { first, filename };
				else
					((List<string>)existing).Add(filename);
			}

			public bool ContainsName(string filename) => allNames.Contains(filename);

			public void ResolveMatches(Dictionary<uint, PackageEntry> entries, Dictionary<string, PackageEntry> classicIndex, Dictionary<string, PackageEntry> crcIndex)
			{
				foreach (var kv in entries)
				{
					if (classicLookup.TryGetValue(kv.Key, out var classicMatch))
						AddMatches(classicIndex, classicMatch, kv.Value);

					if (crcLookup.TryGetValue(kv.Key, out var crcMatch))
						AddMatches(crcIndex, crcMatch, kv.Value);
				}
			}

			static void AddMatches(Dictionary<string, PackageEntry> target, object match, PackageEntry entry)
			{
				if (match is string name)
					target.TryAdd(name, entry);
				else
				{
					var list = (List<string>)match;
					for (var i = 0; i < list.Count; i++)
						target.TryAdd(list[i], entry);
				}
			}
		}

		public sealed class MixFile : IReadOnlyPackage
		{
			static readonly uint LocalDbHashClassic = PackageEntry.HashFilename("local mix database.dat", PackageHashType.Classic);
			static readonly uint LocalDbHashCRC = PackageEntry.HashFilename("local mix database.dat", PackageHashType.CRC32);

			public string Name { get; }
			public IEnumerable<string> Contents => index.Keys;

			readonly Dictionary<string, PackageEntry> index;
			readonly Dictionary<uint, PackageEntry> entriesByHash;
			readonly PackageHashType primaryHashType;
			readonly long dataStart;
			readonly Stream s;
			readonly SharedFileHandle sharedFileHandle;

			public MixFile(Stream s, string filename, string[] globalFilenames)
				: this(s, filename, globalFilenames.Length == 0 ? GlobalFilenameLookup.Empty : new GlobalFilenameLookup(globalFilenames))
			{ }

			internal MixFile(Stream s, string filename, GlobalFilenameLookup globalLookup)
			{
				Name = filename;
				this.s = s;
				if (s.GetType() == typeof(FileStream))
					sharedFileHandle = new SharedFileHandle(((FileStream)s).Name);

				try
				{
					if (s.Length < 4)
						throw new InvalidDataException($"Mix archive `{filename}` is truncated ({s.Length} bytes).");

					// Detect format type
					var isCncMix = s.ReadUInt16() != 0;

					// The C&C mix format doesn't contain any flags or encryption
					var isEncrypted = false;
					if (!isCncMix)
						isEncrypted = (s.ReadUInt16() & 0x2) != 0;

					List<PackageEntry> entries;
					if (isEncrypted)
					{
						using (var decryptedHeader = DecryptHeader(s, 4, out dataStart))
							entries = ParseHeader(decryptedHeader, 0, out _);
					}
					else
						entries = ParseHeader(s, isCncMix ? 0 : 4, out dataStart);

					entriesByHash = entries.ToDictionaryWithConflictLog(x => x.Hash,
						$"{filename} ({(isCncMix ? "C&C" : "RA/TS/RA2")} format, Encrypted: {isEncrypted}, DataStart: {dataStart})",
						null, x => $"(offs={x.Offset}, len={x.Length})");

					index = ParseIndex(entriesByHash, globalLookup, isCncMix, out primaryHashType);
				}
				catch (Exception)
				{
					Dispose();
					throw;
				}
			}

			Dictionary<string, PackageEntry> ParseIndex(
				Dictionary<uint, PackageEntry> entries,
				GlobalFilenameLookup globalLookup,
				bool isCncMix,
				out PackageHashType hashType)
			{
				var classicIndex = new Dictionary<string, PackageEntry>(entries.Count);
				var crcIndex = new Dictionary<string, PackageEntry>(entries.Count);

				globalLookup.ResolveMatches(entries, classicIndex, crcIndex);

				// Try and find a local mix database
				if (entries.TryGetValue(LocalDbHashClassic, out var dbEntry) || entries.TryGetValue(LocalDbHashCRC, out dbEntry))
				{
					using (var content = GetContent(dbEntry))
					{
						var db = new XccLocalDatabase(content);
						var seenLocal = new HashSet<string>(db.Entries.Length, StringComparer.OrdinalIgnoreCase);
						foreach (var filename in db.Entries)
						{
							if (globalLookup.ContainsName(filename) || !seenLocal.Add(filename))
								continue;

							var classicHash = PackageEntry.HashFilename(filename, PackageHashType.Classic);
							var crcHash = PackageEntry.HashFilename(filename, PackageHashType.CRC32);

							if (entries.TryGetValue(classicHash, out var e))
								classicIndex.TryAdd(filename, e);

							if (entries.TryGetValue(crcHash, out e))
								crcIndex.TryAdd(filename, e);
						}
					}
				}

				Dictionary<string, PackageEntry> bestIndex;
				if (crcIndex.Count > classicIndex.Count)
				{
					bestIndex = crcIndex;
					hashType = PackageHashType.CRC32;
				}
				else if (classicIndex.Count > crcIndex.Count)
				{
					bestIndex = classicIndex;
					hashType = PackageHashType.Classic;
				}
				else
				{
					bestIndex = isCncMix ? classicIndex : crcIndex;
					hashType = isCncMix ? PackageHashType.Classic : PackageHashType.CRC32;
				}

				var unknown = entries.Count - bestIndex.Count;
				if (unknown > 0)
					Log.Write("debug", $"{Name}: failed to resolve filenames for {unknown} unknown hashes");

				bestIndex.TrimExcess();
				return bestIndex;
			}

			static List<PackageEntry> ParseHeader(Stream s, long offset, out long headerEnd)
			{
				s.Seek(offset, SeekOrigin.Begin);
				var numFiles = s.ReadUInt16();
				s.ReadUInt32(); // dataSize

				var items = new List<PackageEntry>(numFiles);
				var tableBytes = numFiles * PackageEntry.Size;
				if (tableBytes > 0)
				{
					var buffer = s.ReadBytes(tableBytes);
					var span = buffer.AsSpan();
					for (var i = 0; i < numFiles; i++)
					{
						var entryOffset = i * PackageEntry.Size;
						var hash = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(entryOffset, 4));
						var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(entryOffset + 4, 4));
						var length = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(entryOffset + 8, 4));
						items.Add(new PackageEntry(hash, dataOffset, length));
					}
				}

				headerEnd = offset + 6 + tableBytes;
				return items;
			}

			static MemoryStream DecryptHeader(Stream s, long offset, out long headerEnd)
			{
				s.Seek(offset, SeekOrigin.Begin);

				// Decrypt blowfish key
				var keyblock = s.ReadBytes(80);
				var blowfishKey = new BlowfishKeyProvider().DecryptKey(keyblock);
				var fish = new Blowfish(blowfishKey);

				// Decrypt first block to work out the header length
				ushort numFiles;
				using (var ms = Decrypt(ReadBlocks(s, offset + 80, 1), fish))
					numFiles = ms.ReadUInt16();

				// Decrypt the full header - round bytes up to a full block
				var blockCount = (13 + numFiles * PackageEntry.Size) / 8;
				headerEnd = offset + 80 + blockCount * 8;

				return Decrypt(ReadBlocks(s, offset + 80, blockCount), fish);
			}

			static MemoryStream Decrypt(uint[] h, Blowfish fish)
			{
				var decrypted = fish.Decrypt(h);

				var ms = new MemoryStream(decrypted.Length * 4);
				using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
				{
					foreach (var t in decrypted)
						writer.Write(t);
					writer.Flush();
				}

				ms.Seek(0, SeekOrigin.Begin);
				return ms;
			}

			static uint[] ReadBlocks(Stream s, long offset, int count)
			{
				ArgumentOutOfRangeException.ThrowIfNegative(offset);
				ArgumentOutOfRangeException.ThrowIfNegative(count);

				if (offset + count * 8L > s.Length)
					throw new ArgumentException($"Bytes to read {count * 8L} and offset {offset} greater than stream length {s.Length}.");

				s.Seek(offset, SeekOrigin.Begin);

				// A block is a single encryption unit (represented as two 32-bit integers)
				var ret = new uint[2 * count];
				if (count > 0)
				{
					var raw = s.ReadBytes(count * 8);
					var span = raw.AsSpan();
					for (var i = 0; i < ret.Length; i++)
						ret[i] = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 4, 4));
				}

				return ret;
			}

			public Stream GetContent(PackageEntry entry)
			{
				if (entry.Length > int.MaxValue || dataStart + entry.Offset + entry.Length > s.Length)
					throw new InvalidDataException($"Mix entry in `{Name}` (offset={entry.Offset}, length={entry.Length}) exceeds stream length {s.Length}.");

				if (sharedFileHandle != null)
					return new SharedFileSegmentStream(sharedFileHandle, dataStart + entry.Offset, (int)entry.Length);

				return SegmentStream.CreateWithoutOwningStream(s, dataStart + entry.Offset, (int)entry.Length);
			}

			bool TryGetEntry(string filename, out PackageEntry entry)
			{
				if (index.TryGetValue(filename, out entry))
					return true;

				if (string.IsNullOrEmpty(filename))
					return false;

				var primaryHash = PackageEntry.HashFilename(filename, primaryHashType);
				if (entriesByHash.TryGetValue(primaryHash, out entry))
					return true;

				var fallbackHashType = primaryHashType == PackageHashType.CRC32
					? PackageHashType.Classic
					: PackageHashType.CRC32;
				return entriesByHash.TryGetValue(PackageEntry.HashFilename(filename, fallbackHashType), out entry);
			}

			public Stream GetStream(string filename)
			{
				if (!TryGetEntry(filename, out var e))
					return null;

				return GetContent(e);
			}

			public IReadOnlyDictionary<string, PackageEntry> Index
			{
				get
				{
					var absoluteIndex = index.ToDictionary(e => e.Key, e => new PackageEntry(e.Value.Hash, (uint)(e.Value.Offset + dataStart), e.Value.Length));
					return new ReadOnlyDictionary<string, PackageEntry>(absoluteIndex);
				}
			}

			public bool Contains(string filename)
			{
				return TryGetEntry(filename, out _);
			}

			public IReadOnlyPackage OpenPackage(string filename, FS context)
			{
				var childStream = GetStream(filename);
				if (childStream == null)
					return null;

				if (context.TryParsePackage(childStream, filename, out var package))
					return package;

				childStream.Dispose();
				return null;
			}

			public void Dispose()
			{
				sharedFileHandle?.Dispose();
				s.Dispose();
			}
		}

		readonly Lock globalLookupLock = new();
		volatile GlobalFilenameLookup globalLookup;

		bool IPackageLoader.TryParsePackage(Stream s, string filename, FS context, out IReadOnlyPackage package)
		{
			if (!filename.EndsWith(".mix", StringComparison.InvariantCultureIgnoreCase))
			{
				package = null;
				return false;
			}

			// Load and pre-hash the global mix database once
			var lookup = globalLookup;
			if (lookup == null)
			{
				lock (globalLookupLock)
				{
					lookup = globalLookup;
					if (lookup == null && context.TryOpen("global mix database.dat", out var mixDatabase))
					{
						using (var db = new XccGlobalDatabase(mixDatabase))
							lookup = globalLookup = new GlobalFilenameLookup(db.Entries);
					}
				}
			}

			package = new MixFile(s, filename, lookup ?? GlobalFilenameLookup.Empty);
			return true;
		}
	}
}

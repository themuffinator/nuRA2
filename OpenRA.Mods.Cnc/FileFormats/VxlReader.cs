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
using System.Collections.Generic;
using System.IO;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public enum NormalType : byte { TiberianSun = 2, RedAlert2 = 4 }
	public readonly record struct VxlElement(byte Color, byte Normal);

	public class VxlLimb
	{
		public string Name;
		public float Scale;
		public float[] Bounds;
		public byte[] Size;
		public NormalType Type;

		public uint VoxelCount;
		public Dictionary<byte, VxlElement>[,] VoxelMap;
	}

	public class VxlReader
	{
		public readonly uint LimbCount;
		public VxlLimb[] Limbs;

		readonly uint bodySize;

		static void ReadVoxelData(Stream s, VxlLimb l)
		{
			var baseSize = l.Size[0] * l.Size[1];
			var colStart = new int[baseSize];
			for (var i = 0; i < baseSize; i++)
				colStart[i] = s.ReadInt32();
			s.Seek(4L * baseSize, SeekOrigin.Current);
			var dataStart = s.Position;

			// Read voxel columns in a single pass, using int z to prevent byte-wrap infinite loops.
			l.VoxelCount = 0;
			l.VoxelMap = new Dictionary<byte, VxlElement>[l.Size[0], l.Size[1]];
			for (var i = 0; i < baseSize; i++)
			{
				// Empty column
				if (colStart[i] == -1)
					continue;

				var colOffset = dataStart + colStart[i];
				if (colStart[i] < 0 || colOffset > s.Length)
					throw new InvalidDataException($"Invalid vxl column offset {colStart[i]} for limb `{l.Name}`.");

				s.Seek(colOffset, SeekOrigin.Begin);

				var x = (byte)(i % l.Size[0]);
				var y = (byte)(i / l.Size[0]);
				var z = 0;
				var voxelMap = new Dictionary<byte, VxlElement>();
				l.VoxelMap[x, y] = voxelMap;
				do
				{
					var skip = s.ReadUInt8();
					var count = s.ReadUInt8();
					if (skip == 0 && count == 0)
						throw new InvalidDataException($"Malformed vxl span with zero skip and zero count in limb `{l.Name}`.");

					z += skip;
					if (z + count > l.Size[2])
						throw new InvalidDataException($"Vxl span ({z}..{z + count}) exceeds limb height {l.Size[2]} in limb `{l.Name}`.");

					voxelMap.EnsureCapacity(voxelMap.Count + count);
					for (var j = 0; j < count; j++)
					{
						var v = new VxlElement(s.ReadUInt8(), s.ReadUInt8());
						voxelMap[(byte)z] = v;
						z++;
					}

					l.VoxelCount += count;

					// Skip duplicate count
					s.ReadUInt8();
				}
				while (z < l.Size[2]);
			}
		}

		public VxlReader(Stream s)
		{
			if (s.Length < 802)
				throw new InvalidDataException("Invalid vxl header: stream is too short.");

			if (!s.ReadASCII(16).StartsWith("Voxel Animation", StringComparison.Ordinal))
				throw new InvalidDataException("Invalid vxl header");

			s.ReadUInt32();
			LimbCount = s.ReadUInt32();
			s.ReadUInt32();
			bodySize = s.ReadUInt32();

			var limbHeadersBytes = 28L * LimbCount;
			var limbFootersOffset = 802L + limbHeadersBytes + bodySize;
			var requiredLength = limbFootersOffset + 92L * LimbCount;
			if (requiredLength > s.Length)
				throw new InvalidDataException($"Invalid vxl header: required length {requiredLength} exceeds stream length {s.Length}.");

			s.Seek(770, SeekOrigin.Current);

			// Read Limb headers
			Limbs = new VxlLimb[LimbCount];
			for (var i = 0; i < LimbCount; i++)
			{
				Limbs[i] = new VxlLimb
				{
					Name = s.ReadASCII(16)
				};

				s.Seek(12, SeekOrigin.Current);
			}

			// Skip to the Limb footers
			s.Seek(limbFootersOffset, SeekOrigin.Begin);

			var limbDataOffset = new uint[LimbCount];
			for (var i = 0; i < LimbCount; i++)
			{
				limbDataOffset[i] = s.ReadUInt32();
				s.Seek(8, SeekOrigin.Current);
				Limbs[i].Scale = s.ReadSingle();
				s.Seek(48, SeekOrigin.Current);

				Limbs[i].Bounds = new float[6];
				for (var j = 0; j < 6; j++)
					Limbs[i].Bounds[j] = s.ReadSingle();
				Limbs[i].Size = s.ReadBytes(3);
				Limbs[i].Type = (NormalType)s.ReadUInt8();
			}

			for (var i = 0; i < LimbCount; i++)
			{
				var limbStart = 802L + limbHeadersBytes + limbDataOffset[i];
				var limbTableBytes = 8L * Limbs[i].Size[0] * Limbs[i].Size[1];
				if (limbStart + limbTableBytes > s.Length)
					throw new InvalidDataException($"Invalid vxl limb data offset {limbDataOffset[i]} for limb `{Limbs[i].Name}`.");

				s.Seek(limbStart, SeekOrigin.Begin);
				ReadVoxelData(s, Limbs[i]);
			}
		}

		public static VxlReader Load(string filename)
		{
			using (var s = File.OpenRead(filename))
				return new VxlReader(s);
		}
	}
}

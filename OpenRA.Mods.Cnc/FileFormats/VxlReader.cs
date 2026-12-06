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

namespace OpenRA.Mods.Cnc.FileFormats
{
	public enum NormalType : byte { TiberianSun = 2, RedAlert2 = 4 }
	public readonly record struct VxlElement(byte Color, byte Normal);
	public readonly record struct VxlVoxel(byte X, byte Y, byte Z, byte Color, byte Normal);

	public class VxlLimb
	{
		public string Name;
		public float Scale;
		public float[] Bounds;
		public byte[] Size;
		public NormalType Type;

		public uint VoxelCount;
		public VxlVoxel[] Voxels;
	}

	public class VxlReader
	{
		public readonly uint LimbCount;
		public VxlLimb[] Limbs;

		readonly uint bodySize;

		static void ReadVoxelData(ReadOnlySpan<byte> body, int limbOffset, VxlLimb l)
		{
			var sx = l.Size[0];
			var sy = l.Size[1];
			var sz = l.Size[2];
			var baseSize = sx * sy;
			var tableBytes = 8L * baseSize;
			if (limbOffset < 0 || limbOffset + tableBytes > body.Length)
				throw new InvalidDataException($"Invalid vxl limb data offset {limbOffset} for limb `{l.Name}`.");

			var dataStart = limbOffset + 8 * baseSize;
			var voxels = new List<VxlVoxel>(Math.Min(baseSize * 2, 4096));

			// Read voxel columns in a single pass from the buffered body span, using int z to prevent byte-wrap infinite loops.
			for (var i = 0; i < baseSize; i++)
			{
				var colStart = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(limbOffset + i * 4, 4));
				if (colStart == -1)
					continue;

				var pos = dataStart + (long)colStart;
				if (colStart < 0 || pos >= body.Length)
					throw new InvalidDataException($"Invalid vxl column offset {colStart} for limb `{l.Name}`.");

				var offset = (int)pos;
				var x = (byte)(i % sx);
				var y = (byte)(i / sx);
				var z = 0;
				do
				{
					if (offset + 2 > body.Length)
						throw new InvalidDataException($"Truncated vxl span header in limb `{l.Name}`.");

					var skip = body[offset++];
					var count = body[offset++];
					if (skip == 0 && count == 0)
						throw new InvalidDataException($"Malformed vxl span with zero skip and zero count in limb `{l.Name}`.");

					z += skip;
					if (z + count > sz)
						throw new InvalidDataException($"Vxl span ({z}..{z + count}) exceeds limb height {sz} in limb `{l.Name}`.");

					if (offset + count * 2 + 1 > body.Length)
						throw new InvalidDataException($"Truncated vxl span payload in limb `{l.Name}`.");

					for (var j = 0; j < count; j++)
					{
						var color = body[offset++];
						var normal = body[offset++];
						voxels.Add(new VxlVoxel(x, y, (byte)z, color, normal));
						z++;
					}

					// Skip duplicate count
					offset++;
				}
				while (z < sz);
			}

			l.Voxels = voxels.ToArray();
			l.VoxelCount = (uint)l.Voxels.Length;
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
			var bodyStart = 802L + limbHeadersBytes;
			var limbFootersOffset = bodyStart + bodySize;
			var requiredLength = limbFootersOffset + 92L * LimbCount;
			if (requiredLength > s.Length || bodySize > int.MaxValue)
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

			if (LimbCount == 0)
				return;

			var bodyLength = (int)bodySize;
			var rentedBody = ArrayPool<byte>.Shared.Rent(bodyLength);
			try
			{
				s.Seek(bodyStart, SeekOrigin.Begin);
				s.ReadBytes(rentedBody.AsSpan(0, bodyLength));
				var bodySpan = rentedBody.AsSpan(0, bodyLength);

				for (var i = 0; i < LimbCount; i++)
				{
					if (limbDataOffset[i] > bodySize)
						throw new InvalidDataException($"Invalid vxl limb data offset {limbDataOffset[i]} for limb `{Limbs[i].Name}`.");

					ReadVoxelData(bodySpan, (int)limbDataOffset[i], Limbs[i]);
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(rentedBody);
			}
		}

		public static VxlReader Load(string filename)
		{
			using (var s = File.OpenRead(filename))
				return new VxlReader(s);
		}
	}
}

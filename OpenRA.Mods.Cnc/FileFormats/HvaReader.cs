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
using System.Numerics;

namespace OpenRA.Mods.Cnc.FileFormats
{
	public class HvaReader
	{
		static readonly byte[] MatrixTransposeIds = [0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14];

		public readonly uint FrameCount;
		public readonly uint LimbCount;
		public readonly float[] Transforms;

		public HvaReader(Stream s, string fileName)
		{
			if (s.Length < 24)
				throw new InvalidDataException($"Invalid HVA file `{fileName}`: stream is too short.");

			s.Seek(16, SeekOrigin.Begin);
			FrameCount = s.ReadUInt32();
			LimbCount = s.ReadUInt32();

			var matrixCount = (long)FrameCount * LimbCount;
			var requiredLength = 24L + 16L * LimbCount + 48L * matrixCount;
			if (matrixCount < 0 || requiredLength > s.Length || matrixCount > int.MaxValue / 16)
				throw new InvalidDataException($"Invalid HVA file `{fileName}`: header requires {requiredLength} bytes, stream length is {s.Length}.");

			// Skip limb names
			s.Seek(16L * LimbCount, SeekOrigin.Current);
			Transforms = new float[16 * matrixCount];

			for (var j = 0; j < FrameCount; j++)
				for (var i = 0; i < LimbCount; i++)
				{
					// Convert to column-major matrices and add the final matrix row
					var c = (int)(16 * (LimbCount * j + i));
					Transforms[c + 3] = 0;
					Transforms[c + 7] = 0;
					Transforms[c + 11] = 0;
					Transforms[c + 15] = 1;

					for (var k = 0; k < 12; k++)
						Transforms[c + MatrixTransposeIds[k]] = s.ReadSingle();

					var matrix = Util.FromFloatArray(Transforms.AsSpan(c, 16));
					if (!Matrix4x4.Invert(matrix, out var inv) || !float.IsFinite(inv.M11))
						throw new InvalidDataException(
							$"The transformation matrix for HVA file `{fileName}` section {i} frame {j} is invalid because it is not invertible!");
				}
		}

		public static HvaReader Load(string filename)
		{
			using (var s = File.OpenRead(filename))
				return new HvaReader(s, Path.GetFileName(filename));
		}
	}
}

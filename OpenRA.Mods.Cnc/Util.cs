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
using System.Numerics;

namespace OpenRA.Mods.Cnc
{
	public static class Util
	{
		// TD and RA used a nonlinear mapping between artwork frames and unit facings for units with 32 facings.
		// This table defines the exclusive maximum facing for the i'th sprite frame.
		// i.e. sprite frame 1 is used for facings 20-55, sprite frame 2 for 56-87, and so on.
		// Sprite frame 0 is used for facings smaller than 20 or larger than 999.
		static readonly int[] SpriteRanges =
		[
			20, 56, 88, 132, 156, 184, 212, 240,
			268, 296, 324, 352, 384, 416, 452, 488,
			532, 568, 604, 644, 668, 696, 724, 752,
			780, 808, 836, 864, 896, 928, 964, 1000
		];

		// The actual facing associated with each sprite frame.
		static readonly WAngle[] SpriteFacings =
		[
			WAngle.Zero, new(40), new(74), new(112), new(146), new(172), new(200), new(228),
			new(256), new(284), new(312), new(340), new(370), new(402), new(436), new(472),
			new(512), new(552), new(588), new(626), new(658), new(684), new(712), new(740),
			new(768), new(796), new(824), new(852), new(882), new(914), new(948), new(984)
		];

		/// <summary>
		/// Calculate the frame index (between 0..numFrames) that
		/// should be used for the given facing value, accounting
		/// for the non-linear facing mapping for sprites with 32 directions.
		/// </summary>
		public static int ClassicIndexFacing(WAngle facing, int numFrames)
		{
			if (numFrames == 32)
			{
				var angle = facing.Angle;
				for (var i = 0; i < SpriteRanges.Length; i++)
					if (angle < SpriteRanges[i])
						return i;

				return 0;
			}

			return Common.Util.IndexFacing(facing, numFrames);
		}

		/// <summary>
		/// Rounds the given facing value to the nearest quantized step,
		/// accounting for the non-linear facing mapping for sprites with 32 directions.
		/// </summary>
		public static WAngle ClassicQuantizeFacing(WAngle facing, int steps)
		{
			if (steps == 32)
				return SpriteFacings[ClassicIndexFacing(facing, steps)];

			return Common.Util.QuantizeFacing(facing, steps);
		}

		public static float[] IdentityMatrix()
		{
			return
			[
				1, 0, 0, 0,
				0, 1, 0, 0,
				0, 0, 1, 0,
				0, 0, 0, 1,
			];
		}

		public static float[] ScaleMatrix(float sx, float sy, float sz)
		{
			return
			[
				sx, 0, 0, 0,
				0, sy, 0, 0,
				0, 0, sz, 0,
				0, 0, 0, 1,
			];
		}

		public static float[] TranslationMatrix(float x, float y, float z)
		{
			return
			[
				1, 0, 0, 0,
				0, 1, 0, 0,
				0, 0, 1, 0,
				x, y, z, 1,
			];
		}

		public static float[] MatrixMultiply(float[] lhs, float[] rhs)
		{
			var mtx = new float[16];
			for (var i = 0; i < 4; i++)
				for (var j = 0; j < 4; j++)
				{
					mtx[4 * i + j] = 0;
					for (var k = 0; k < 4; k++)
						mtx[4 * i + j] += lhs[4 * k + j] * rhs[4 * i + k];
				}

			return mtx;
		}

		public static float[] MatrixVectorMultiply(float[] mtx, float[] vec)
		{
			var ret = new float[4];
			for (var j = 0; j < 4; j++)
			{
				ret[j] = 0;
				for (var k = 0; k < 4; k++)
					ret[j] += mtx[4 * k + j] * vec[k];
			}

			return ret;
		}

		public static float[] MatrixInverse(float[] m)
		{
			var mtx = new float[16];

			mtx[0] = m[5] * m[10] * m[15] -
				m[5] * m[11] * m[14] -
				m[9] * m[6] * m[15] +
				m[9] * m[7] * m[14] +
				m[13] * m[6] * m[11] -
				m[13] * m[7] * m[10];

			mtx[4] = -m[4] * m[10] * m[15] +
				m[4] * m[11] * m[14] +
				m[8] * m[6] * m[15] -
				m[8] * m[7] * m[14] -
				m[12] * m[6] * m[11] +
				m[12] * m[7] * m[10];

			mtx[8] = m[4] * m[9] * m[15] -
				m[4] * m[11] * m[13] -
				m[8] * m[5] * m[15] +
				m[8] * m[7] * m[13] +
				m[12] * m[5] * m[11] -
				m[12] * m[7] * m[9];

			mtx[12] = -m[4] * m[9] * m[14] +
				m[4] * m[10] * m[13] +
				m[8] * m[5] * m[14] -
				m[8] * m[6] * m[13] -
				m[12] * m[5] * m[10] +
				m[12] * m[6] * m[9];

			mtx[1] = -m[1] * m[10] * m[15] +
				m[1] * m[11] * m[14] +
				m[9] * m[2] * m[15] -
				m[9] * m[3] * m[14] -
				m[13] * m[2] * m[11] +
				m[13] * m[3] * m[10];

			mtx[5] = m[0] * m[10] * m[15] -
				m[0] * m[11] * m[14] -
				m[8] * m[2] * m[15] +
				m[8] * m[3] * m[14] +
				m[12] * m[2] * m[11] -
				m[12] * m[3] * m[10];

			mtx[9] = -m[0] * m[9] * m[15] +
				m[0] * m[11] * m[13] +
				m[8] * m[1] * m[15] -
				m[8] * m[3] * m[13] -
				m[12] * m[1] * m[11] +
				m[12] * m[3] * m[9];

			mtx[13] = m[0] * m[9] * m[14] -
				m[0] * m[10] * m[13] -
				m[8] * m[1] * m[14] +
				m[8] * m[2] * m[13] +
				m[12] * m[1] * m[10] -
				m[12] * m[2] * m[9];

			mtx[2] = m[1] * m[6] * m[15] -
				m[1] * m[7] * m[14] -
				m[5] * m[2] * m[15] +
				m[5] * m[3] * m[14] +
				m[13] * m[2] * m[7] -
				m[13] * m[3] * m[6];

			mtx[6] = -m[0] * m[6] * m[15] +
				m[0] * m[7] * m[14] +
				m[4] * m[2] * m[15] -
				m[4] * m[3] * m[14] -
				m[12] * m[2] * m[7] +
				m[12] * m[3] * m[6];

			mtx[10] = m[0] * m[5] * m[15] -
				m[0] * m[7] * m[13] -
				m[4] * m[1] * m[15] +
				m[4] * m[3] * m[13] +
				m[12] * m[1] * m[7] -
				m[12] * m[3] * m[5];

			mtx[14] = -m[0] * m[5] * m[14] +
				m[0] * m[6] * m[13] +
				m[4] * m[1] * m[14] -
				m[4] * m[2] * m[13] -
				m[12] * m[1] * m[6] +
				m[12] * m[2] * m[5];

			mtx[3] = -m[1] * m[6] * m[11] +
				m[1] * m[7] * m[10] +
				m[5] * m[2] * m[11] -
				m[5] * m[3] * m[10] -
				m[9] * m[2] * m[7] +
				m[9] * m[3] * m[6];

			mtx[7] = m[0] * m[6] * m[11] -
				m[0] * m[7] * m[10] -
				m[4] * m[2] * m[11] +
				m[4] * m[3] * m[10] +
				m[8] * m[2] * m[7] -
				m[8] * m[3] * m[6];

			mtx[11] = -m[0] * m[5] * m[11] +
				m[0] * m[7] * m[9] +
				m[4] * m[1] * m[11] -
				m[4] * m[3] * m[9] -
				m[8] * m[1] * m[7] +
				m[8] * m[3] * m[5];

			mtx[15] = m[0] * m[5] * m[10] -
				m[0] * m[6] * m[9] -
				m[4] * m[1] * m[10] +
				m[4] * m[2] * m[9] +
				m[8] * m[1] * m[6] -
				m[8] * m[2] * m[5];

			var det = m[0] * mtx[0] + m[1] * mtx[4] + m[2] * mtx[8] + m[3] * mtx[12];
			if (det == 0 || !float.IsFinite(det))
				return null;

			var invDet = 1f / det;
			for (var i = 0; i < 16; i++)
				mtx[i] *= invDet;

			return mtx;
		}

		public static float[] MakeFloatMatrix(Int32Matrix4x4 imtx)
		{
			var multiplier = imtx.M44 != 0 ? 1f / imtx.M44 : 1f;
			return
			[
				imtx.M11 * multiplier,
				imtx.M12 * multiplier,
				imtx.M13 * multiplier,
				imtx.M14 * multiplier,

				imtx.M21 * multiplier,
				imtx.M22 * multiplier,
				imtx.M23 * multiplier,
				imtx.M24 * multiplier,

				imtx.M31 * multiplier,
				imtx.M32 * multiplier,
				imtx.M33 * multiplier,
				imtx.M34 * multiplier,

				imtx.M41 * multiplier,
				imtx.M42 * multiplier,
				imtx.M43 * multiplier,
				imtx.M44 * multiplier,
			];
		}

		internal static Matrix4x4 MakeMatrix4x4(in Int32Matrix4x4 imtx)
		{
			var multiplier = imtx.M44 != 0 ? 1f / imtx.M44 : 1f;
			return new Matrix4x4(
				imtx.M11 * multiplier, imtx.M12 * multiplier, imtx.M13 * multiplier, imtx.M14 * multiplier,
				imtx.M21 * multiplier, imtx.M22 * multiplier, imtx.M23 * multiplier, imtx.M24 * multiplier,
				imtx.M31 * multiplier, imtx.M32 * multiplier, imtx.M33 * multiplier, imtx.M34 * multiplier,
				imtx.M41 * multiplier, imtx.M42 * multiplier, imtx.M43 * multiplier, imtx.M44 * multiplier);
		}

		internal static Matrix4x4 FromFloatArray(ReadOnlySpan<float> m)
		{
			return new Matrix4x4(
				m[0], m[1], m[2], m[3],
				m[4], m[5], m[6], m[7],
				m[8], m[9], m[10], m[11],
				m[12], m[13], m[14], m[15]);
		}

		internal static float[] ToFloatArray(in Matrix4x4 m)
		{
			return
			[
				m.M11, m.M12, m.M13, m.M14,
				m.M21, m.M22, m.M23, m.M24,
				m.M31, m.M32, m.M33, m.M34,
				m.M41, m.M42, m.M43, m.M44,
			];
		}

		internal static void TransformAABB(in Matrix4x4 mtx, ReadOnlySpan<float> bounds, out Vector3 min, out Vector3 max)
		{
			var bx0 = bounds[0];
			var by0 = bounds[1];
			var bz0 = bounds[2];
			var bx1 = bounds[3];
			var by1 = bounds[4];
			var bz1 = bounds[5];

			// Fast exact 6-term affine AABB transform when the matrix has no projective component.
			if (mtx.M14 == 0f && mtx.M24 == 0f && mtx.M34 == 0f && mtx.M44 == 1f)
			{
				var xa = bx0 * mtx.M11;
				var xb = bx1 * mtx.M11;
				var ya = by0 * mtx.M21;
				var yb = by1 * mtx.M21;
				var za = bz0 * mtx.M31;
				var zb = bz1 * mtx.M31;
				var minX = mtx.M41 + MathF.Min(xa, xb) + MathF.Min(ya, yb) + MathF.Min(za, zb);
				var maxX = mtx.M41 + MathF.Max(xa, xb) + MathF.Max(ya, yb) + MathF.Max(za, zb);

				xa = bx0 * mtx.M12;
				xb = bx1 * mtx.M12;
				ya = by0 * mtx.M22;
				yb = by1 * mtx.M22;
				za = bz0 * mtx.M32;
				zb = bz1 * mtx.M32;
				var minY = mtx.M42 + MathF.Min(xa, xb) + MathF.Min(ya, yb) + MathF.Min(za, zb);
				var maxY = mtx.M42 + MathF.Max(xa, xb) + MathF.Max(ya, yb) + MathF.Max(za, zb);

				xa = bx0 * mtx.M13;
				xb = bx1 * mtx.M13;
				ya = by0 * mtx.M23;
				yb = by1 * mtx.M23;
				za = bz0 * mtx.M33;
				zb = bz1 * mtx.M33;
				var minZ = mtx.M43 + MathF.Min(xa, xb) + MathF.Min(ya, yb) + MathF.Min(za, zb);
				var maxZ = mtx.M43 + MathF.Max(xa, xb) + MathF.Max(ya, yb) + MathF.Max(za, zb);

				min = new Vector3(minX, minY, minZ);
				max = new Vector3(maxX, maxY, maxZ);
				return;
			}

			min = new Vector3(float.MaxValue);
			max = new Vector3(float.MinValue);
			for (var i = 0; i < 8; i++)
			{
				var vx = (i & 4) == 0 ? bx0 : bx1;
				var vy = (i & 2) == 0 ? by0 : by1;
				var vz = (i & 1) == 0 ? bz0 : bz1;
				var tvec = Vector4.Transform(new Vector4(vx, vy, vz, 1f), mtx);
				var invW = tvec.W != 0f ? 1f / tvec.W : 1f;
				var pt = new Vector3(tvec.X * invW, tvec.Y * invW, tvec.Z * invW);
				min = Vector3.Min(min, pt);
				max = Vector3.Max(max, pt);
			}
		}

		public static float[] MatrixAABBMultiply(float[] mtx, float[] bounds)
		{
			TransformAABB(FromFloatArray(mtx), bounds, out var min, out var max);
			return [min.X, min.Y, min.Z, max.X, max.Y, max.Z];
		}
	}
}

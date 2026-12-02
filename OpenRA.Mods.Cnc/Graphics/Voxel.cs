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
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.Graphics
{
	struct Limb
	{
		public float Scale;
		public float[] Bounds;
		public byte[] Size;
		public NormalType NormalType;
		public ModelRenderData RenderData;
	}

	public class Voxel : IModel
	{
		readonly Limb[] limbData;
		readonly Matrix4x4[] cachedTransforms;
		readonly Matrix4x4[] cachedInverseTransforms;
		readonly bool[] cachedInverseValid;
		readonly float[][] cachedBounds;
		readonly uint frames;
		readonly uint limbs;

		uint IModel.Frames => frames;
		uint IModel.Sections => limbs;
		public float[] Size { get; }
		public Rectangle AggregateBounds { get; }

		public Voxel(VoxelLoader loader, VxlReader vxl, HvaReader hva, (string Vxl, string Hva) files)
		{
			if (vxl.LimbCount != hva.LimbCount)
				throw new InvalidOperationException($"{files.Vxl}.vxl and {files.Hva}.hva limb counts don't match.");

			frames = hva.FrameCount;
			limbs = hva.LimbCount;

			limbData = new Limb[vxl.LimbCount];
			Size = [0f, 0f, 0f];
			for (var i = 0; i < vxl.LimbCount; i++)
			{
				var vl = vxl.Limbs[i];
				var l = default(Limb);
				l.Scale = vl.Scale;
				l.Bounds = (float[])vl.Bounds.Clone();
				l.Size = (byte[])vl.Size.Clone();
				l.NormalType = vl.Type;
				l.RenderData = loader.GenerateRenderData(vxl.Limbs[i]);
				limbData[i] = l;

				Size[0] = Math.Max(Size[0], l.Scale * l.Size[0]);
				Size[1] = Math.Max(Size[1], l.Scale * l.Size[1]);
				Size[2] = Math.Max(Size[2], l.Scale * l.Size[2]);
			}

			var totalTransforms = checked((int)(frames * limbs));
			cachedTransforms = new Matrix4x4[totalTransforms];
			cachedInverseTransforms = new Matrix4x4[totalTransforms];
			cachedInverseValid = new bool[totalTransforms];
			cachedBounds = new float[frames][];

			var transforms = hva.Transforms;
			var limbBoxes = new float[limbs][];
			for (uint j = 0; j < limbs; j++)
			{
				var l = limbData[j];
				limbBoxes[j] =
				[
					0f, 0f, 0f,
					Math.Max(l.Size[0], l.Bounds[3] - l.Bounds[0]),
					Math.Max(l.Size[1], l.Bounds[4] - l.Bounds[1]),
					Math.Max(l.Size[2], l.Bounds[5] - l.Bounds[2])
				];
			}

			var rSquared = 0f;
			for (uint f = 0; f < frames; f++)
			{
				var frameMin = new Vector3(float.MaxValue);
				var frameMax = new Vector3(float.MinValue);

				for (uint j = 0; j < limbs; j++)
				{
					var idx = (int)(limbs * f + j);
					var l = limbData[j];
					var t = Util.FromFloatArray(transforms.AsSpan(16 * idx, 16));

					// Fix limb position, guarding against degenerate zero-size limbs
					t.M41 *= l.Size[0] != 0 ? l.Scale * (l.Bounds[3] - l.Bounds[0]) / l.Size[0] : 0f;
					t.M42 *= l.Size[1] != 0 ? l.Scale * (l.Bounds[4] - l.Bounds[1]) / l.Size[1] : 0f;
					t.M43 *= l.Size[2] != 0 ? l.Scale * (l.Bounds[5] - l.Bounds[2]) / l.Size[2] : 0f;

					// Center, flip and scale:
					// Column-major: Scale * (t * Translation) == Row-major: Translation * t * Scale
					var trans = Matrix4x4.CreateTranslation(l.Bounds[0], l.Bounds[1], l.Bounds[2]);
					var scaleMtx = Matrix4x4.CreateScale(l.Scale, -l.Scale, l.Scale);
					t = trans * t * scaleMtx;

					cachedTransforms[idx] = t;
					if (Matrix4x4.Invert(t, out var inv) && float.IsFinite(inv.M11))
					{
						cachedInverseTransforms[idx] = inv;
						cachedInverseValid[idx] = true;
					}

					Util.TransformAABB(t, limbBoxes[j], out var bbMin, out var bbMax);
					frameMin = Vector3.Min(frameMin, bbMin);
					frameMax = Vector3.Max(frameMax, bbMax);
				}

				if (limbs == 0)
				{
					frameMin = Vector3.Zero;
					frameMax = Vector3.Zero;
				}

				var fb = new[] { frameMin.X, frameMin.Y, frameMin.Z, frameMax.X, frameMax.Y, frameMax.Z };
				cachedBounds[f] = fb;

				// Calculate the smallest sphere that covers the model limbs
				var maxAbsX = Math.Max(Math.Abs(frameMin.X), Math.Abs(frameMax.X));
				var maxAbsY = Math.Max(Math.Abs(frameMin.Y), Math.Abs(frameMax.Y));
				var maxAbsZ = Math.Max(Math.Abs(frameMin.Z), Math.Abs(frameMax.Z));
				rSquared = Math.Max(rSquared, maxAbsX * maxAbsX + maxAbsY * maxAbsY + maxAbsZ * maxAbsZ);
			}

			var radius = float.IsFinite(rSquared) && rSquared > 0f ? Math.Sqrt(rSquared) : 0d;
			var r = (int)Math.Min(radius, int.MaxValue / 2 - 1) + 1;
			AggregateBounds = Rectangle.FromLTRB(-r, -r, r, r);
		}

		internal Matrix4x4 GetTransformationMatrix(uint limb, uint frame)
		{
			if (frame >= frames)
				throw new ArgumentOutOfRangeException(nameof(frame), $"Only {frames} frames exist.");
			if (limb >= limbs)
				throw new ArgumentOutOfRangeException(nameof(limb), $"Only {limbs} limbs exist.");

			return cachedTransforms[limbs * frame + limb];
		}

		internal bool TryGetInverseTransformationMatrix(uint limb, uint frame, out Matrix4x4 inverse)
		{
			if (frame >= frames)
				throw new ArgumentOutOfRangeException(nameof(frame), $"Only {frames} frames exist.");
			if (limb >= limbs)
				throw new ArgumentOutOfRangeException(nameof(limb), $"Only {limbs} limbs exist.");

			var idx = limbs * frame + limb;
			inverse = cachedInverseTransforms[idx];
			return cachedInverseValid[idx];
		}

		public float[] TransformationMatrix(uint limb, uint frame)
		{
			return Util.ToFloatArray(GetTransformationMatrix(limb, frame));
		}

		public ModelRenderData RenderData(uint limb)
		{
			return limbData[limb].RenderData;
		}

		public NormalType LimbNormalType(uint limb)
		{
			return limbData[limb].NormalType;
		}

		public float[] Bounds(uint frame)
		{
			if (frame >= frames)
				throw new ArgumentOutOfRangeException(nameof(frame), $"Only {frames} frames exist.");

			return cachedBounds[frame];
		}
	}
}

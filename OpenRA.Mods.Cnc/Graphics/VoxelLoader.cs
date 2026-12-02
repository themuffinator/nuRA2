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
using System.Numerics;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.Graphics
{
	public sealed class VoxelLoader : IDisposable
	{
		static readonly float[] ChannelSelect = [0.75f, 0.25f, -0.25f, -0.75f];

		readonly List<ModelVertex[]> vertices = [];
		readonly Cache<(string, string), Voxel> voxels;
		readonly IReadOnlyFileSystem fileSystem;
		readonly int sheetSize;
		IVertexBuffer<ModelVertex> vertexBuffer;
		int totalVertexCount;
		int cachedVertexCount;
		byte[] scratchColors = [];
		byte[] scratchNormals = [];
		bool[] scratchOccupied = [];
		byte[] scratchGridColor = [];
		byte[] scratchGridNormal = [];
		bool[] scratchXPlanes = [];
		bool[] scratchYPlanes = [];
		bool[] scratchZPlanes = [];

		readonly List<SheetBuilder> sheetBuilders = [];
		SheetBuilder sheetBuilder;

		SheetBuilder CreateSheetBuilder()
		{
			var allocated = false;
			Sheet Allocate()
			{
				if (allocated)
					throw new SheetOverflowException("");
				allocated = true;
				return SheetBuilder.AllocateSheet(SheetType.Indexed, sheetSize);
			}

			var builder = new SheetBuilder(SheetType.Indexed, Allocate);
			sheetBuilders.Add(builder);
			return builder;
		}

		public VoxelLoader(IReadOnlyFileSystem fileSystem, int sheetSize)
		{
			this.fileSystem = fileSystem;
			this.sheetSize = sheetSize;
			voxels = new Cache<(string, string), Voxel>(LoadFile);
			vertices = [];
			totalVertexCount = 0;
			cachedVertexCount = 0;

			sheetBuilder = CreateSheetBuilder();
		}

		void EnsureScratchCapacity(int length)
		{
			if (scratchColors.Length < length)
			{
				scratchColors = new byte[length];
				scratchNormals = new byte[length];
			}
		}

		void EmitSliceQuad(List<ModelVertex> dest, int su, int sv, in Vector3 p00, in Vector3 p10, in Vector3 p11, in Vector3 p01)
		{
			var size = new Size(su, sv);
			var s = sheetBuilder.Allocate(size);
			var t = sheetBuilder.Allocate(size);
			OpenRA.Graphics.Util.FastCopyIntoChannel(s, scratchColors, SpriteFrameType.Indexed8);
			OpenRA.Graphics.Util.FastCopyIntoChannel(t, scratchNormals, SpriteFrameType.Indexed8);

			// s and t are guaranteed to use the same sheet because
			// of the custom voxel sheet allocation implementation
			s.Sheet.CommitBufferedData(s.Bounds);
			t.Sheet.CommitBufferedData(t.Bounds);

			var channelP = ChannelSelect[(int)s.Channel];
			var channelC = ChannelSelect[(int)t.Channel];
			dest.Add(new ModelVertex(p00, s.Left, s.Top, t.Left, t.Top, channelP, channelC));
			dest.Add(new ModelVertex(p10, s.Right, s.Top, t.Right, t.Top, channelP, channelC));
			dest.Add(new ModelVertex(p11, s.Right, s.Bottom, t.Right, t.Bottom, channelP, channelC));
			dest.Add(new ModelVertex(p11, s.Right, s.Bottom, t.Right, t.Bottom, channelP, channelC));
			dest.Add(new ModelVertex(p01, s.Left, s.Bottom, t.Left, t.Bottom, channelP, channelC));
			dest.Add(new ModelVertex(p00, s.Left, s.Top, t.Left, t.Top, channelP, channelC));
		}

		ModelVertex[] GenerateSlicePlanes(VxlLimb l)
		{
			int sx = l.Size[0];
			int sy = l.Size[1];
			int sz = l.Size[2];
			if (sx == 0 || sy == 0 || sz == 0)
				return [];

			// Flatten sparse column dictionaries into a dense reusable grid once to avoid repeated dictionary lookups and allocations.
			var strideY = sz;
			var strideX = sy * sz;
			var gridSize = sx * strideX;
			if (scratchOccupied.Length < gridSize)
			{
				scratchOccupied = new bool[gridSize];
				scratchGridColor = new byte[gridSize];
				scratchGridNormal = new byte[gridSize];
			}
			else
				Array.Clear(scratchOccupied, 0, gridSize);

			var occupied = scratchOccupied;
			var gridColor = scratchGridColor;
			var gridNormal = scratchGridNormal;

			for (var x = 0; x < sx; x++)
			{
				for (var y = 0; y < sy; y++)
				{
					var col = l.VoxelMap[x, y];
					if (col == null)
						continue;

					var baseIdx = x * strideX + y * strideY;
					foreach (var kv in col)
					{
						if (kv.Key >= sz)
							continue;

						var idx = baseIdx + kv.Key;
						occupied[idx] = true;
						gridColor[idx] = kv.Value.Color;
						gridNormal[idx] = kv.Value.Normal;
					}
				}
			}

			// Cull slices without any visible faces
			if (scratchXPlanes.Length <= sx)
				scratchXPlanes = new bool[sx + 1];
			else
				Array.Clear(scratchXPlanes, 0, sx + 1);

			if (scratchYPlanes.Length <= sy)
				scratchYPlanes = new bool[sy + 1];
			else
				Array.Clear(scratchYPlanes, 0, sy + 1);

			if (scratchZPlanes.Length <= sz)
				scratchZPlanes = new bool[sz + 1];
			else
				Array.Clear(scratchZPlanes, 0, sz + 1);

			var xPlanes = scratchXPlanes;
			var yPlanes = scratchYPlanes;
			var zPlanes = scratchZPlanes;
			for (var x = 0; x < sx; x++)
			{
				var xBase = x * strideX;
				for (var y = 0; y < sy; y++)
				{
					var xyBase = xBase + y * strideY;
					for (var z = 0; z < sz; z++)
					{
						var idx = xyBase + z;
						if (!occupied[idx])
							continue;

						if (!xPlanes[x] && (x == 0 || !occupied[idx - strideX]))
							xPlanes[x] = true;
						if (!xPlanes[x + 1] && (x + 1 == sx || !occupied[idx + strideX]))
							xPlanes[x + 1] = true;

						if (!yPlanes[y] && (y == 0 || !occupied[idx - strideY]))
							yPlanes[y] = true;
						if (!yPlanes[y + 1] && (y + 1 == sy || !occupied[idx + strideY]))
							yPlanes[y + 1] = true;

						if (!zPlanes[z] && (z == 0 || !occupied[idx - 1]))
							zPlanes[z] = true;
						if (!zPlanes[z + 1] && (z + 1 == sz || !occupied[idx + 1]))
							zPlanes[z + 1] = true;
					}
				}
			}

			var result = new List<ModelVertex>();

			EnsureScratchCapacity(sy * sz);
			for (var x = 0; x <= sx; x++)
			{
				if (!xPlanes[x])
					continue;

				var c = 0;
				var hasHi = x < sx;
				var hasLo = x > 0;
				var hiBase = x * strideX;
				var loBase = (x - 1) * strideX;
				for (var z = 0; z < sz; z++)
				{
					for (var y = 0; y < sy; y++)
					{
						var yz = y * strideY + z;
						if (hasHi && occupied[hiBase + yz])
						{
							scratchColors[c] = gridColor[hiBase + yz];
							scratchNormals[c] = gridNormal[hiBase + yz];
						}
						else if (hasLo && occupied[loBase + yz])
						{
							scratchColors[c] = gridColor[loBase + yz];
							scratchNormals[c] = gridNormal[loBase + yz];
						}
						else
						{
							scratchColors[c] = 0;
							scratchNormals[c] = 0;
						}

						c++;
					}
				}

				EmitSliceQuad(result, sy, sz, new Vector3(x, 0, 0), new Vector3(x, sy, 0), new Vector3(x, sy, sz), new Vector3(x, 0, sz));
			}

			EnsureScratchCapacity(sx * sz);
			for (var y = 0; y <= sy; y++)
			{
				if (!yPlanes[y])
					continue;

				var c = 0;
				var hasHi = y < sy;
				var hasLo = y > 0;
				var hiY = y * strideY;
				var loY = (y - 1) * strideY;
				for (var z = 0; z < sz; z++)
				{
					for (var x = 0; x < sx; x++)
					{
						var xz = x * strideX + z;
						if (hasHi && occupied[xz + hiY])
						{
							scratchColors[c] = gridColor[xz + hiY];
							scratchNormals[c] = gridNormal[xz + hiY];
						}
						else if (hasLo && occupied[xz + loY])
						{
							scratchColors[c] = gridColor[xz + loY];
							scratchNormals[c] = gridNormal[xz + loY];
						}
						else
						{
							scratchColors[c] = 0;
							scratchNormals[c] = 0;
						}

						c++;
					}
				}

				EmitSliceQuad(result, sx, sz, new Vector3(0, y, 0), new Vector3(sx, y, 0), new Vector3(sx, y, sz), new Vector3(0, y, sz));
			}

			EnsureScratchCapacity(sx * sy);
			for (var z = 0; z <= sz; z++)
			{
				if (!zPlanes[z])
					continue;

				var c = 0;
				var hasHi = z < sz;
				var hasLo = z > 0;
				for (var y = 0; y < sy; y++)
				{
					var yOff = y * strideY;
					for (var x = 0; x < sx; x++)
					{
						var xy = x * strideX + yOff;
						if (hasHi && occupied[xy + z])
						{
							scratchColors[c] = gridColor[xy + z];
							scratchNormals[c] = gridNormal[xy + z];
						}
						else if (hasLo && occupied[xy + z - 1])
						{
							scratchColors[c] = gridColor[xy + z - 1];
							scratchNormals[c] = gridNormal[xy + z - 1];
						}
						else
						{
							scratchColors[c] = 0;
							scratchNormals[c] = 0;
						}

						c++;
					}
				}

				EmitSliceQuad(result, sx, sy, new Vector3(0, 0, z), new Vector3(sx, 0, z), new Vector3(sx, sy, z), new Vector3(0, sy, z));
			}

			return result.ToArray();
		}

		public ModelRenderData GenerateRenderData(VxlLimb l)
		{
			ModelVertex[] v;
			try
			{
				v = GenerateSlicePlanes(l);
			}
			catch (SheetOverflowException)
			{
				// Sheet overflow - allocate a new sheet and try once more
				Log.Write("debug", "Voxel sheet overflow! Generating new sheet");
				sheetBuilder.Current?.ReleaseBuffer();
				sheetBuilder = CreateSheetBuilder();
				v = GenerateSlicePlanes(l);
			}

			vertices.Add(v);

			var start = totalVertexCount;
			var count = v.Length;
			totalVertexCount += count;
			return new ModelRenderData(start, count, sheetBuilder.Current);
		}

		public void RefreshBuffer()
		{
			vertexBuffer?.Dispose();
			var merged = new ModelVertex[totalVertexCount];
			var offset = 0;
			for (var i = 0; i < vertices.Count; i++)
			{
				var chunk = vertices[i];
				if (chunk.Length == 0)
					continue;

				Array.Copy(chunk, 0, merged, offset, chunk.Length);
				offset += chunk.Length;
			}

			vertexBuffer = Game.Renderer.CreateVertexBuffer(merged, false);
			cachedVertexCount = totalVertexCount;
		}

		public IVertexBuffer<ModelVertex> VertexBuffer
		{
			get
			{
				if (cachedVertexCount != totalVertexCount)
					RefreshBuffer();
				return vertexBuffer;
			}
		}

		Voxel LoadFile((string Vxl, string Hva) files)
		{
			VxlReader vxl;
			HvaReader hva;
			using (var s = fileSystem.Open(files.Vxl + ".vxl"))
				vxl = new VxlReader(s);

			using (var s = fileSystem.Open(files.Hva + ".hva"))
				hva = new HvaReader(s, files.Hva + ".hva");
			return new Voxel(this, vxl, hva, files);
		}

		public Voxel Load(string vxl, string hva)
		{
			return voxels[(vxl, hva)];
		}

		public void Finish()
		{
			sheetBuilder.Current?.ReleaseBuffer();
		}

		public void Dispose()
		{
			vertexBuffer?.Dispose();
			foreach (var builder in sheetBuilders)
				builder.Dispose();
			sheetBuilders.Clear();
		}
	}
}

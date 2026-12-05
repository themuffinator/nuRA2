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
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace OpenRA.Graphics
{
	public sealed class TerrainSpriteLayer : IDisposable
	{
		// PERF: we can reuse the IndexBuffer as all layers have the same size.
		static readonly Lock IndexBuffersLock = new();
		static readonly ConditionalWeakTable<World, IndexBufferRc> IndexBuffers = [];
		readonly IndexBufferRc indexBufferWrapper;

		public readonly BlendMode BlendMode;

		readonly Sheet[] sheets;
		readonly Sprite emptySprite;

		readonly IVertexBuffer<Vertex> vertexBuffer;
		readonly Vertex[] vertices;
		readonly bool[] ignoreTint;
		readonly HashSet<int> dirtyRows = [];
		readonly int indexRowStride;
		readonly int vertexRowStride;
		readonly bool restrictToBounds;

		readonly WorldRenderer worldRenderer;
		readonly World world;
		readonly Map map;

		readonly PaletteReference[] palettes;

		public TerrainSpriteLayer(World world, WorldRenderer wr, Sprite emptySprite, BlendMode blendMode, bool restrictToBounds, bool enableTint = true)
		{
			this.world = world;
			worldRenderer = wr;
			this.restrictToBounds = restrictToBounds;
			this.emptySprite = emptySprite;
			sheets = new Sheet[SpriteRenderer.SheetCount];
			BlendMode = blendMode;
			map = world.Map;

			vertexRowStride = 4 * map.MapSize.Width;
			vertices = new Vertex[vertexRowStride * map.MapSize.Height];
			vertexBuffer = Game.Renderer.Context.CreateEmptyVertexBuffer<Vertex>(vertices.Length);

			indexRowStride = 6 * map.MapSize.Width;
			lock (IndexBuffersLock)
			{
				indexBufferWrapper = IndexBuffers.GetValue(world, world => new IndexBufferRc(world));
				indexBufferWrapper.AddRef();
			}

			palettes = new PaletteReference[map.MapSize.Width * map.MapSize.Height];
			wr.PaletteInvalidated += UpdatePaletteIndices;

			if (enableTint && wr.TerrainLighting != null)
			{
				ignoreTint = new bool[map.MapSize.Width * map.MapSize.Height];
				wr.TerrainLighting.CellChanged += UpdateTint;
			}
		}

		void UpdatePaletteIndices()
		{
			for (var i = 0; i < vertices.Length; i++)
			{
				var v = vertices[i];
				var p = palettes[i / 4]?.TextureIndex ?? 0;
				var c = (uint)((p & 0xFFFF) << 16) | (v.C & 0xFFFF);
				vertices[i] = new Vertex(v.X, v.Y, v.Z, v.S, v.T, v.U, v.V, c, v.R, v.G, v.B, v.A);
			}

			for (var row = 0; row < map.MapSize.Height; row++)
				dirtyRows.Add(row);
		}

		public void Clear(CPos cell)
		{
			Update(cell, null, null, 1f, 1f, true);
		}

		public void Update(CPos cell, ISpriteSequence sequence, PaletteReference palette, int frame)
		{
			Update(cell, sequence.GetSprite(frame), palette, sequence.Scale, sequence.GetAlpha(frame), sequence.IgnoreWorldTint);
		}

		public void Update(CPos cell, Sprite sprite, PaletteReference palette, float scale = 1f, float alpha = 1f, bool ignoreTint = false)
		{
			var xyz = Vector3.Zero;
			if (sprite != null)
			{
				var cellOrigin = map.CenterOfCell(cell) - new WVec(0, 0, map.Grid.Ramps[map.Ramp[cell]].CenterHeightOffset);
				xyz = worldRenderer.Screen3DPosition(cellOrigin) + scale * (sprite.Offset - 0.5f * sprite.Size);
			}

			Update(cell.ToMPos(map.Grid.Type), sprite, palette, xyz, scale, alpha, ignoreTint);
		}

		void UpdateTint(MPos uv)
		{
			var cellIndex = uv.V * map.MapSize.Width + uv.U;
			var offset = 4 * cellIndex;
			if (ignoreTint[cellIndex])
			{
				for (var i = 0; i < 4; i++)
				{
					var v = vertices[offset + i];
					vertices[offset + i] = new Vertex(v.X, v.Y, v.Z, v.S, v.T, v.U, v.V, v.C, v.A * Vector3.One, v.A);
				}

				dirtyRows.Add(uv.V);
				return;
			}

			// Allow the terrain tint to vary linearly across the cell to smooth out the staircase effect
			// This is done by sampling the lighting the corners of the sprite, even though those pixels are
			// transparent for isometric tiles
			var tl = worldRenderer.TerrainLighting;
			var pos = map.CenterOfCell(uv.ToCPos(map));
			var step = map.Grid.TileScale / 2;
			var w0 = tl.TintAt(pos + new WVec(-step, -step, 0));
			var w1 = tl.TintAt(pos + new WVec(step, -step, 0));
			var w2 = tl.TintAt(pos + new WVec(step, step, 0));
			var w3 = tl.TintAt(pos + new WVec(-step, step, 0));

			// Apply tint directly to the underlying vertices
			// This saves us from having to re-query the sprite information, which has not changed
			var v0 = vertices[offset];
			vertices[offset] = new Vertex(v0.X, v0.Y, v0.Z, v0.S, v0.T, v0.U, v0.V, v0.C, v0.A * w0, v0.A);
			var v1 = vertices[offset + 1];
			vertices[offset + 1] = new Vertex(v1.X, v1.Y, v1.Z, v1.S, v1.T, v1.U, v1.V, v1.C, v1.A * w1, v1.A);
			var v2 = vertices[offset + 2];
			vertices[offset + 2] = new Vertex(v2.X, v2.Y, v2.Z, v2.S, v2.T, v2.U, v2.V, v2.C, v2.A * w2, v2.A);
			var v3 = vertices[offset + 3];
			vertices[offset + 3] = new Vertex(v3.X, v3.Y, v3.Z, v3.S, v3.T, v3.U, v3.V, v3.C, v3.A * w3, v3.A);

			dirtyRows.Add(uv.V);
		}

		int GetOrAddSheetIndex(Sheet sheet)
		{
			if (sheet == null)
				return 0;

			for (var i = 0; i < sheets.Length; i++)
			{
				if (sheets[i] == sheet)
					return i;

				if (sheets[i] == null)
				{
					sheets[i] = sheet;
					return i;
				}
			}

			throw new InvalidDataException("Sheet overflow");
		}

		public void Update(MPos uv, Sprite sprite, PaletteReference palette, in Vector3 pos, float scale, float alpha, bool ignoreTint)
		{
			int2 samplers;
			if (sprite != null)
			{
				if (sprite.BlendMode != BlendMode)
					throw new InvalidDataException("Attempted to add sprite with a different blend mode");

				samplers = new int2(GetOrAddSheetIndex(sprite.Sheet), GetOrAddSheetIndex((sprite as SpriteWithSecondaryData)?.SecondarySheet));

				// PERF: Remove useless palette assignments for RGBA sprites
				// HACK: This is working around the limitation that palettes are defined on traits rather than on sequences,
				// and can be removed once this has been fixed
				if (sprite.Channel == TextureChannel.RGBA && !(palette?.HasColorShift ?? false))
					palette = null;
			}
			else
			{
				sprite = emptySprite;
				samplers = int2.Zero;
			}

			// The vertex buffer does not have geometry for cells outside the map
			if (!map.Tiles.Contains(uv))
				return;

			var cellIndex = uv.V * map.MapSize.Width + uv.U;
			var offset = 4 * cellIndex;
			Util.FastCreateQuad(vertices, pos, sprite, samplers, palette?.TextureIndex ?? 0, offset, scale * sprite.Size, alpha * Vector3.One, alpha);
			palettes[cellIndex] = palette;

			if (this.ignoreTint != null)
			{
				this.ignoreTint[cellIndex] = ignoreTint;
				if (!ignoreTint)
				{
					UpdateTint(uv);
					return;
				}
			}

			dirtyRows.Add(uv.V);
		}

		public void Draw(Viewport viewport, int extraTopRows = 0)
		{
			var cells = restrictToBounds ? viewport.VisibleCellsInsideBounds : viewport.AllVisibleCells;

			// Only draw the rows that are visible.
			var firstRow = (cells.CandidateMapCoords.TopLeft.V - extraTopRows).Clamp(0, map.MapSize.Height);
			var lastRow = (cells.CandidateMapCoords.BottomRight.V + 1).Clamp(firstRow, map.MapSize.Height);
			if (firstRow >= lastRow)
				return;

			Game.Renderer.Flush();

			// Flush any visible changes to the GPU, coalescing contiguous dirty rows into a single upload.
			if (dirtyRows.Count > 0)
			{
				var row = firstRow;
				while (row < lastRow)
				{
					if (!dirtyRows.Remove(row))
					{
						row++;
						continue;
					}

					var runStart = row++;
					while (row < lastRow && dirtyRows.Remove(row))
						row++;

					var rowOffset = vertexRowStride * runStart;
					vertexBuffer.SetData(vertices, rowOffset, rowOffset, vertexRowStride * (row - runStart));
				}
			}

			Game.Renderer.WorldSpriteRenderer.DrawVertexBuffer(
				vertexBuffer, indexBufferWrapper.Buffer, indexRowStride * firstRow,
				indexRowStride * (lastRow - firstRow), sheets, BlendMode);

			Game.Renderer.Flush();
		}

		public void Dispose()
		{
			worldRenderer.PaletteInvalidated -= UpdatePaletteIndices;
			if (ignoreTint != null && worldRenderer.TerrainLighting != null)
				worldRenderer.TerrainLighting.CellChanged -= UpdateTint;

			vertexBuffer.Dispose();

			lock (IndexBuffersLock)
			{
				if (indexBufferWrapper.Release())
					IndexBuffers.Remove(world);
			}
		}

		sealed class IndexBufferRc
		{
			public IIndexBuffer Buffer;
			int count;

			public IndexBufferRc(World world)
			{
				Buffer = Game.Renderer.Context.CreateIndexBuffer(
					Util.CreateQuadIndices(world.Map.MapSize.Width * world.Map.MapSize.Height));
			}

			public void AddRef() { count++; }

			public bool Release()
			{
				count--;
				if (count == 0)
				{
					Buffer.Dispose();
					return true;
				}

				return false;
			}
		}
	}
}

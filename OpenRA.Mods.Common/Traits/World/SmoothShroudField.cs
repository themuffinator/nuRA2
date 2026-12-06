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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public readonly record struct SmoothShroudGridLayout(
		MapGridType GridType,
		int OriginX,
		int OriginY,
		int GridWidth,
		int GridHeight,
		int TextureWidth,
		int TextureHeight)
	{
		public const int DefaultPadding = 3;

		public static SmoothShroudGridLayout Create(MapGridType gridType, Size mapSize, int padding = DefaultPadding)
		{
			var width = Math.Max(1, mapSize.Width);
			var height = Math.Max(1, mapSize.Height);

			int minX, maxX, minY, maxY;
			if (gridType == MapGridType.RectangularIsometric)
			{
				var lastV = height - 1;
				minX = 0;
				maxX = (lastV + (lastV & 1)) / 2 + width - 1;
				minY = -(width - 1);
				maxY = (lastV - (lastV & 1)) / 2;
			}
			else
			{
				minX = 0;
				maxX = width - 1;
				minY = 0;
				maxY = height - 1;
			}

			var originX = minX - padding;
			var originY = minY - padding;
			var gridWidth = maxX - minX + 1 + 2 * padding;
			var gridHeight = maxY - minY + 1 + 2 * padding;
			var texWidth = Exts.NextPowerOf2(gridWidth);
			var texHeight = Exts.NextPowerOf2(gridHeight);

			return new SmoothShroudGridLayout(gridType, originX, originY, gridWidth, gridHeight, texWidth, texHeight);
		}

		public bool TryGetTexel(MPos uv, out int tx, out int ty)
		{
			var cell = uv.ToCPos(GridType);
			tx = cell.X - OriginX;
			ty = cell.Y - OriginY;
			return (uint)tx < (uint)TextureWidth && (uint)ty < (uint)TextureHeight;
		}

		public PPos TexelToPPos(int tx, int ty)
		{
			var x = tx + OriginX;
			var y = ty + OriginY;
			if (GridType == MapGridType.RectangularIsometric)
				return new PPos((x - y) >> 1, x + y);

			return new PPos(x, y);
		}

		public Vector2 WorldPxToTexel(Vector2 worldPx, Size tileSize)
		{
			Vector2 cellPos;
			if (GridType == MapGridType.RectangularIsometric)
			{
				var a = worldPx.X / (tileSize.Width * 0.5f) - 1f;
				var b = worldPx.Y / (tileSize.Height * 0.5f) - 1f;
				cellPos = new Vector2(0.5f * (b + a), 0.5f * (b - a));
			}
			else
			{
				cellPos = new Vector2(worldPx.X / tileSize.Width - 0.5f, worldPx.Y / tileSize.Height - 0.5f);
			}

			return new Vector2(cellPos.X - OriginX, cellPos.Y - OriginY);
		}
	}

	public sealed class SmoothShroudField
	{
		// Fast presentation-only fade rates (units per second in [0, 1]).
		public const float RevealRatePerSecond = 10f;
		public const float CoverRatePerSecond = 6.5f;

		// Radius around a border cell within which out-of-bounds texels are mirrored
		// to cover the 6x6 Gaussian kernel support in glsl/shroud.frag plus sprites
		// extending past the left, right, and bottom playable map edges.
		const int BorderClampRadius = 6;

		// Extended upward radius for the top border so tall buildings and airborne units
		// extending above the top playable edge stay seamlessly synchronized with shroud changes.
		const int TopBorderClampRadius = 12;

		public readonly SmoothShroudGridLayout Layout;

		readonly float[] currentShroud;
		readonly float[] currentFog;
		readonly byte[] targetShroud;
		readonly byte[] targetFog;
		readonly bool[] isAnimating;
		readonly List<int> animatingPixels = [];

		public byte[] TextureBytes { get; }
		public bool HasActiveTransitions => animatingPixels.Count > 0;

		public SmoothShroudField(SmoothShroudGridLayout layout)
		{
			Layout = layout;
			var pixelCount = layout.TextureWidth * layout.TextureHeight;
			TextureBytes = new byte[4 * pixelCount];
			currentShroud = new float[pixelCount];
			currentFog = new float[pixelCount];
			targetShroud = new byte[pixelCount];
			targetFog = new byte[pixelCount];
			isAnimating = new bool[pixelCount];
		}

		static (byte Shroud, byte Fog) ToTargetBytes(Shroud.CellVisibility visibility)
		{
			var shroud = (visibility & Shroud.CellVisibility.Explored) == 0 ? (byte)255 : (byte)0;
			var fog = (visibility & Shroud.CellVisibility.Visible) == 0 ? (byte)255 : (byte)0;
			return (shroud, fog);
		}

		public void SnapAll(
			Shroud.CellVisibility outOfBoundsVisibility,
			IEnumerable<MPos> cells,
			Func<PPos, Shroud.CellVisibility> cellVisibility)
		{
			animatingPixels.Clear();
			Array.Clear(isAnimating);

			var (outShroud, outFog) = ToTargetBytes(outOfBoundsVisibility);
			var outShroudF = outShroud / 255f;
			var outFogF = outFog / 255f;
			var pixelCount = Layout.TextureWidth * Layout.TextureHeight;

			for (var i = 0; i < pixelCount; i++)
			{
				currentShroud[i] = outShroudF;
				currentFog[i] = outFogF;
				targetShroud[i] = outShroud;
				targetFog[i] = outFog;

				var byteOffset = 4 * i;
				TextureBytes[byteOffset] = 0;
				TextureBytes[byteOffset + 1] = outFog;
				TextureBytes[byteOffset + 2] = outShroud;
				TextureBytes[byteOffset + 3] = 255;
			}

			foreach (var uv in cells)
			{
				if (!Layout.TryGetTexel(uv, out var tx, out var ty))
					continue;

				var idx = ty * Layout.TextureWidth + tx;
				var (shroudByte, fogByte) = ToTargetBytes(cellVisibility((PPos)uv));
				currentShroud[idx] = shroudByte / 255f;
				currentFog[idx] = fogByte / 255f;
				targetShroud[idx] = shroudByte;
				targetFog[idx] = fogByte;

				var byteOffset = 4 * idx;
				TextureBytes[byteOffset + 1] = fogByte;
				TextureBytes[byteOffset + 2] = shroudByte;
			}
		}

		static Rectangle ToClampRect(Rectangle mapBounds)
		{
			return new Rectangle(mapBounds.X, mapBounds.Y, Math.Max(0, mapBounds.Width - 1), Math.Max(0, mapBounds.Height - 1));
		}

		public void SnapAllClamped(
			Rectangle mapBounds,
			Func<PPos, Shroud.CellVisibility> cellVisibility)
		{
			animatingPixels.Clear();
			Array.Clear(isAnimating);

			var clampRect = ToClampRect(mapBounds);
			var texWidth = Layout.TextureWidth;
			var texHeight = Layout.TextureHeight;

			for (var ty = 0; ty < texHeight; ty++)
			{
				var rowBase = ty * texWidth;
				for (var tx = 0; tx < texWidth; tx++)
				{
					var idx = rowBase + tx;
					var puv = Layout.TexelToPPos(tx, ty);
					var clamped = mapBounds.Contains(puv.U, puv.V) ? puv : puv.Clamp(clampRect);
					var (shroudByte, fogByte) = ToTargetBytes(cellVisibility(clamped));

					currentShroud[idx] = shroudByte / 255f;
					currentFog[idx] = fogByte / 255f;
					targetShroud[idx] = shroudByte;
					targetFog[idx] = fogByte;

					var byteOffset = 4 * idx;
					TextureBytes[byteOffset] = 0;
					TextureBytes[byteOffset + 1] = fogByte;
					TextureBytes[byteOffset + 2] = shroudByte;
					TextureBytes[byteOffset + 3] = 255;
				}
			}
		}

		public void SetCellTarget(MPos uv, Shroud.CellVisibility visibility)
		{
			if (!Layout.TryGetTexel(uv, out var tx, out var ty))
				return;

			var (shroudByte, fogByte) = ToTargetBytes(visibility);
			SetTexelTarget(tx, ty, shroudByte, fogByte);
		}

		public void SetCellTargetClamped(MPos uv, Rectangle mapBounds, Shroud.CellVisibility visibility)
		{
			if (!Layout.TryGetTexel(uv, out var tx, out var ty))
				return;

			var (shroudByte, fogByte) = ToTargetBytes(visibility);
			SetTexelTarget(tx, ty, shroudByte, fogByte);

			if (uv.U != mapBounds.Left && uv.U != mapBounds.Right - 1 &&
				uv.V != mapBounds.Top && uv.V != mapBounds.Bottom - 1)
				return;

			var clampRect = ToClampRect(mapBounds);
			var targetPuv = (PPos)uv;
			var upRadius = uv.V == mapBounds.Top ? TopBorderClampRadius : BorderClampRadius;
			var minTx = Math.Max(0, tx - upRadius);
			var maxTx = Math.Min(Layout.TextureWidth - 1, tx + BorderClampRadius);
			var minTy = Math.Max(0, ty - upRadius);
			var maxTy = Math.Min(Layout.TextureHeight - 1, ty + BorderClampRadius);

			for (var nty = minTy; nty <= maxTy; nty++)
			{
				for (var ntx = minTx; ntx <= maxTx; ntx++)
				{
					var npuv = Layout.TexelToPPos(ntx, nty);
					if (!mapBounds.Contains(npuv.U, npuv.V) && npuv.Clamp(clampRect) == targetPuv)
						SetTexelTarget(ntx, nty, shroudByte, fogByte);
				}
			}
		}

		void SetTexelTarget(int tx, int ty, byte shroudByte, byte fogByte)
		{
			var idx = ty * Layout.TextureWidth + tx;
			targetShroud[idx] = shroudByte;
			targetFog[idx] = fogByte;

			if (!isAnimating[idx])
			{
				var byteOffset = 4 * idx;
				if (TextureBytes[byteOffset + 2] != shroudByte || TextureBytes[byteOffset + 1] != fogByte ||
					currentShroud[idx] != shroudByte / 255f || currentFog[idx] != fogByte / 255f)
				{
					isAnimating[idx] = true;
					animatingPixels.Add(idx);
				}
			}
		}

		static float AdvanceValue(float current, float target, float revealStep, float coverStep)
		{
			if (current == target)
				return target;

			if (target < current)
				return Math.Max(target, current - revealStep);

			return Math.Min(target, current + coverStep);
		}

		public bool AdvanceTransitions(float deltaSeconds, out Rectangle dirtyRect)
		{
			dirtyRect = Rectangle.Empty;
			if (animatingPixels.Count == 0)
				return false;

			var dt = Math.Clamp(deltaSeconds, 0f, 0.1f);
			var revealStep = dt * RevealRatePerSecond;
			var coverStep = dt * CoverRatePerSecond;

			var minX = int.MaxValue;
			var minY = int.MaxValue;
			var maxX = int.MinValue;
			var maxY = int.MinValue;
			var texWidth = Layout.TextureWidth;

			for (var i = animatingPixels.Count - 1; i >= 0; i--)
			{
				var idx = animatingPixels[i];
				var targetShroudF = targetShroud[idx] / 255f;
				var targetFogF = targetFog[idx] / 255f;

				var nextShroud = AdvanceValue(currentShroud[idx], targetShroudF, revealStep, coverStep);
				var nextFog = AdvanceValue(currentFog[idx], targetFogF, revealStep, coverStep);
				currentShroud[idx] = nextShroud;
				currentFog[idx] = nextFog;

				var shroudByte = (byte)Math.Clamp((int)MathF.Round(nextShroud * 255f), 0, 255);
				var fogByte = (byte)Math.Clamp((int)MathF.Round(nextFog * 255f), 0, 255);

				var byteOffset = 4 * idx;
				if (TextureBytes[byteOffset + 2] != shroudByte || TextureBytes[byteOffset + 1] != fogByte)
				{
					TextureBytes[byteOffset + 1] = fogByte;
					TextureBytes[byteOffset + 2] = shroudByte;

					var tx = idx % texWidth;
					var ty = idx / texWidth;
					if (tx < minX) minX = tx;
					if (ty < minY) minY = ty;
					if (tx > maxX) maxX = tx;
					if (ty > maxY) maxY = ty;
				}

				if (nextShroud == targetShroudF && nextFog == targetFogF)
				{
					isAnimating[idx] = false;
					var last = animatingPixels.Count - 1;
					animatingPixels[i] = animatingPixels[last];
					animatingPixels.RemoveAt(last);
				}
			}

			if (maxX < minX)
				return false;

			dirtyRect = Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
			return true;
		}
	}
}

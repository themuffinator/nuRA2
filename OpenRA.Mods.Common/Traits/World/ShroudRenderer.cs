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
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	public class ShroudRendererInfo : TraitInfo
	{
		public readonly string Sequence = "shroud";
		[SequenceReference(nameof(Sequence))]
		public readonly ImmutableArray<string> ShroudVariants = ["shroud"];

		[SequenceReference(nameof(Sequence))]
		public readonly ImmutableArray<string> FogVariants = ["fog"];

		[PaletteReference]
		public readonly string ShroudPalette = "shroud";

		[PaletteReference]
		public readonly string FogPalette = "fog";

		[Desc("Bitfield of shroud directions for each frame. Lower four bits are",
			"corners clockwise from TL; upper four are edges clockwise from top")]
		public readonly ImmutableArray<int> Index = [12, 9, 8, 3, 1, 6, 4, 2, 13, 11, 7, 14];

		[Desc("Use the upper four bits when calculating frame")]
		public readonly bool UseExtendedIndex = false;

		[SequenceReference(nameof(Sequence))]
		[Desc("Override for source art that doesn't define a fully shrouded tile")]
		public readonly string OverrideFullShroud = null;

		public readonly int OverrideShroudIndex = 15;

		[SequenceReference(nameof(Sequence))]
		[Desc("Override for source art that doesn't define a fully fogged tile")]
		public readonly string OverrideFullFog = null;

		public readonly int OverrideFogIndex = 15;

		public readonly BlendMode ShroudBlend = BlendMode.Alpha;

		[Desc("Color and opacity used for unexplored shroud when Smooth Fog & Shroud is enabled.")]
		public readonly Color SmoothShroudColor = Color.FromArgb(255, 0, 0, 0);

		[Desc("Color and opacity used for fog of war when Smooth Fog & Shroud is enabled.")]
		public readonly Color SmoothFogColor = Color.FromArgb(128, 0, 0, 0);

		public override object Create(ActorInitializer init) { return new ShroudRenderer(init.World, this); }
	}

	public sealed class ShroudRenderer : IRenderShroud, IWorldLoaded, INotifyActorDisposing
	{
		[Flags]
		enum Edges : byte
		{
			None = 0,
			TopLeft = 0x01,
			TopRight = 0x02,
			BottomRight = 0x04,
			BottomLeft = 0x08,
			AllCorners = TopLeft | TopRight | BottomRight | BottomLeft,
			TopSide = 0x10,
			RightSide = 0x20,
			BottomSide = 0x40,
			LeftSide = 0x80,
			AllSides = TopSide | RightSide | BottomSide | LeftSide,
			Top = TopSide | TopLeft | TopRight,
			Right = RightSide | TopRight | BottomRight,
			Bottom = BottomSide | BottomRight | BottomLeft,
			Left = LeftSide | TopLeft | BottomLeft,
			All = Top | Right | Bottom | Left
		}

		// Index into neighbors array.
		enum Neighbor
		{
			Top = 0,
			Right,
			Bottom,
			Left,
			TopLeft,
			TopRight,
			BottomRight,
			BottomLeft
		}

		readonly struct TileInfo(in Vector3 screenPosition, byte variant)
		{
			public readonly Vector3 ScreenPosition = screenPosition;
			public readonly byte Variant = variant;
		}

		static readonly Vector4 DefaultSmoothParams = new(0.22f, 0.78f, 0.18f, 0.82f);

		readonly ShroudRendererInfo info;
		readonly World world;
		readonly Map map;
		readonly (Edges, Edges) notVisibleEdgesPair;
		readonly byte variantStride;
		readonly byte[] edgesToSpriteIndexOffset;

		// PERF: Allocate once.
		readonly Shroud.CellVisibility[] neighbors = new Shroud.CellVisibility[8];

		readonly CellLayer<TileInfo> tileInfos;
		readonly CellLayer<bool> cellsDirty;
		readonly List<PPos> dirtyCells = [];
		readonly CellLayer<bool> smoothCellsDirty;
		readonly List<PPos> smoothDirtyCells = [];
		bool fullRefreshRequired;
		bool smoothFullRefreshRequired;
		bool lastUseSmooth;
		readonly (Sprite Sprite, float Scale, float Alpha)[] fogSprites, shroudSprites;

		WorldRenderer worldRenderer;
		Shroud shroud;
		Func<PPos, Shroud.CellVisibility> cellVisibility;
		TerrainSpriteLayer shroudLayer, fogLayer;
		PaletteReference shroudPaletteReference, fogPaletteReference;
		BlendMode shroudBlend, fogBlend;
		SmoothShroudField smoothField;
		ITexture smoothTexture;
		long lastSmoothTimestamp;
		bool disposed;

		public ShroudRenderer(World world, ShroudRendererInfo info)
		{
			if (info.ShroudVariants.Length != info.FogVariants.Length)
				throw new ArgumentException("ShroudRenderer must define the same number of shroud and fog variants!", nameof(info));

			if ((info.OverrideFullFog == null) ^ (info.OverrideFullShroud == null))
				throw new ArgumentException("ShroudRenderer cannot define overrides for only one of shroud or fog!", nameof(info));

			if (info.ShroudVariants.Length > byte.MaxValue)
				throw new ArgumentException("ShroudRenderer cannot define this many shroud and fog variants.", nameof(info));

			if (info.Index.Length >= byte.MaxValue)
				throw new ArgumentException("ShroudRenderer cannot define this many indexes for shroud directions.", nameof(info));

			this.info = info;
			this.world = world;
			map = world.Map;

			tileInfos = new CellLayer<TileInfo>(map);

			cellsDirty = new CellLayer<bool>(map);
			smoothCellsDirty = new CellLayer<bool>(map);
			fullRefreshRequired = true;
			smoothFullRefreshRequired = true;

			// Load sprite variants
			var variantCount = info.ShroudVariants.Length;
			variantStride = (byte)(info.Index.Length + (info.OverrideFullShroud != null ? 1 : 0));
			shroudSprites = new (Sprite, float, float)[variantCount * variantStride];
			fogSprites = new (Sprite, float, float)[variantCount * variantStride];

			var sequences = map.Sequences;
			for (var j = 0; j < variantCount; j++)
			{
				var shroudSequence = sequences.GetSequence(info.Sequence, info.ShroudVariants[j]);
				var fogSequence = sequences.GetSequence(info.Sequence, info.FogVariants[j]);
				for (var i = 0; i < info.Index.Length; i++)
				{
					shroudSprites[j * variantStride + i] = (shroudSequence.GetSprite(i), shroudSequence.Scale, shroudSequence.GetAlpha(i));
					fogSprites[j * variantStride + i] = (fogSequence.GetSprite(i), fogSequence.Scale, fogSequence.GetAlpha(i));
				}

				if (info.OverrideFullShroud != null)
				{
					var i = (j + 1) * variantStride - 1;
					shroudSequence = sequences.GetSequence(info.Sequence, info.OverrideFullShroud);
					fogSequence = sequences.GetSequence(info.Sequence, info.OverrideFullFog);
					shroudSprites[i] = (shroudSequence.GetSprite(0), shroudSequence.Scale, shroudSequence.GetAlpha(0));
					fogSprites[i] = (fogSequence.GetSprite(0), fogSequence.Scale, fogSequence.GetAlpha(0));
				}
			}

			int spriteCount;
			if (info.UseExtendedIndex)
			{
				notVisibleEdgesPair = (Edges.AllSides, Edges.AllSides);
				spriteCount = (int)Edges.All;
			}
			else
			{
				notVisibleEdgesPair = (Edges.AllCorners, Edges.AllCorners);
				spriteCount = (int)Edges.AllCorners;
			}

			// Mapping of shrouded directions -> sprite index
			edgesToSpriteIndexOffset = new byte[spriteCount + 1];
			for (var i = 0; i < info.Index.Length; i++)
				edgesToSpriteIndexOffset[info.Index[i]] = (byte)i;

			if (info.OverrideFullShroud != null)
				edgesToSpriteIndexOffset[info.OverrideShroudIndex] = (byte)(variantStride - 1);

			world.RenderPlayerChanged += WorldOnRenderPlayerChanged;
		}

		bool ShouldUseSmoothShroud()
		{
			return world.Type != WorldType.Editor && (Game.Settings?.Graphics?.SmoothShroud ?? true);
		}

		void EnsureClassicLayers()
		{
			if (shroudLayer != null)
				return;

			var emptySprite = new Sprite(shroudSprites[0].Sprite.Sheet, Rectangle.Empty, TextureChannel.Alpha);
			shroudLayer = new TerrainSpriteLayer(world, worldRenderer, emptySprite, shroudBlend, false, enableTint: false);
			fogLayer = new TerrainSpriteLayer(world, worldRenderer, emptySprite, fogBlend, false, enableTint: false);
		}

		void EnsureSmoothResources()
		{
			if (smoothField != null)
				return;

			var layout = SmoothShroudGridLayout.Create(map.Grid.Type, map.MapSize);
			smoothField = new SmoothShroudField(layout);
			smoothTexture = Game.Renderer.CreateTexture();
			smoothTexture.ScaleFilter = TextureScaleFilter.Linear;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			worldRenderer = wr;

			// Initialize tile cache
			// This includes the region outside the visible area to cover any sprites peeking outside the map
			var variantCount = info.ShroudVariants.Length;
			foreach (var uv in w.Map.AllCells.MapCoords)
			{
				var pos = w.Map.CenterOfCell(uv.ToCPos(map));
				var screen = wr.Screen3DPosition(pos - new WVec(0, 0, pos.Z));
				var variant = variantCount > 1 ? (byte)Game.CosmeticRandom.Next(variantCount) : (byte)0;
				tileInfos[uv] = new TileInfo(screen, variant);
			}

			// All tiles are visible in the editor
			if (w.Type == WorldType.Editor)
				cellVisibility = puv => map.Contains(puv) ? Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored : Shroud.CellVisibility.Explored;
			else
				cellVisibility = puv => map.Contains(puv) ? Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored : Shroud.CellVisibility.Hidden;

			shroudBlend = shroudSprites[0].Sprite.BlendMode;
			if (shroudSprites.Any(s => s.Sprite.BlendMode != shroudBlend))
				throw new InvalidDataException("Shroud sprites must all use the same blend mode.");

			fogBlend = fogSprites[0].Sprite.BlendMode;
			if (fogSprites.Any(s => s.Sprite.BlendMode != fogBlend))
				throw new InvalidDataException("Fog sprites must all use the same blend mode.");

			shroudPaletteReference = wr.Palette(info.ShroudPalette);
			fogPaletteReference = wr.Palette(info.FogPalette);
			lastUseSmooth = ShouldUseSmoothShroud();

			WorldOnRenderPlayerChanged(world.RenderPlayer);
		}

		Shroud.CellVisibility SampleVisibility(PPos puv)
		{
			if (world.Type == WorldType.Editor || map.Contains(puv))
				return cellVisibility(puv);

			return cellVisibility(map.Clamp(puv));
		}

		Shroud.CellVisibility[] GetNeighborsVisbility(PPos puv)
		{
			var cell = ((MPos)puv).ToCPos(map);
			neighbors[(int)Neighbor.Top] = SampleVisibility((PPos)(cell + new CVec(0, -1)).ToMPos(map));
			neighbors[(int)Neighbor.Right] = SampleVisibility((PPos)(cell + new CVec(1, 0)).ToMPos(map));
			neighbors[(int)Neighbor.Bottom] = SampleVisibility((PPos)(cell + new CVec(0, 1)).ToMPos(map));
			neighbors[(int)Neighbor.Left] = SampleVisibility((PPos)(cell + new CVec(-1, 0)).ToMPos(map));

			neighbors[(int)Neighbor.TopLeft] = SampleVisibility((PPos)(cell + new CVec(-1, -1)).ToMPos(map));
			neighbors[(int)Neighbor.TopRight] = SampleVisibility((PPos)(cell + new CVec(1, -1)).ToMPos(map));
			neighbors[(int)Neighbor.BottomRight] = SampleVisibility((PPos)(cell + new CVec(1, 1)).ToMPos(map));
			neighbors[(int)Neighbor.BottomLeft] = SampleVisibility((PPos)(cell + new CVec(-1, 1)).ToMPos(map));

			return neighbors;
		}

		Edges GetEdges(Shroud.CellVisibility[] neighbors, Shroud.CellVisibility visibleMask)
		{
			// If a side is shrouded then we also count the corners.
			var edges = Edges.None;
			if ((neighbors[(int)Neighbor.Top] & visibleMask) == 0) edges |= Edges.Top;
			if ((neighbors[(int)Neighbor.Right] & visibleMask) == 0) edges |= Edges.Right;
			if ((neighbors[(int)Neighbor.Bottom] & visibleMask) == 0) edges |= Edges.Bottom;
			if ((neighbors[(int)Neighbor.Left] & visibleMask) == 0) edges |= Edges.Left;

			var ucorner = edges & Edges.AllCorners;
			if ((neighbors[(int)Neighbor.TopLeft] & visibleMask) == 0) edges |= Edges.TopLeft;
			if ((neighbors[(int)Neighbor.TopRight] & visibleMask) == 0) edges |= Edges.TopRight;
			if ((neighbors[(int)Neighbor.BottomRight] & visibleMask) == 0) edges |= Edges.BottomRight;
			if ((neighbors[(int)Neighbor.BottomLeft] & visibleMask) == 0) edges |= Edges.BottomLeft;

			// RA provides a set of frames for tiles with shrouded
			// corners but unshrouded edges. We want to detect this
			// situation without breaking the edge -> corner enabling
			// in other combinations. The XOR turns off the corner
			// bits that are enabled twice, which gives the sprite offset
			// we want here.
			return info.UseExtendedIndex ? edges ^ ucorner : edges & Edges.AllCorners;
		}

		(Edges EdgesShroud, Edges EdgesFog) GetEdges(PPos puv)
		{
			var cv = SampleVisibility(puv);

			// If a cell is covered by shroud, then all neighbors are covered by shroud and fog.
			if ((cv & Shroud.CellVisibility.Explored) == 0)
				return notVisibleEdgesPair;

			var ncv = GetNeighborsVisbility(puv);

			// If a cell is covered by fog, then all neighbors are as well.
			var edgesFog = (cv & Shroud.CellVisibility.Visible) != 0 ? GetEdges(ncv, Shroud.CellVisibility.Visible) : notVisibleEdgesPair.Item2;

			var edgesShroud = GetEdges(ncv, Shroud.CellVisibility.Explored);
			return (edgesShroud, edgesFog);
		}

		void WorldOnRenderPlayerChanged(Player player)
		{
			var newShroud = player?.Shroud;

			if (shroud != newShroud)
			{
				if (shroud != null)
					shroud.OnShroudChanged -= UpdateShroudCell;

				if (newShroud != null)
				{
					cellVisibility = newShroud.GetVisibility;
					newShroud.OnShroudChanged += UpdateShroudCell;
				}
				else
				{
					// Visible under shroud: Explored. Visible under fog: Visible.
					cellVisibility = puv => map.Contains(puv) ? Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored : Shroud.CellVisibility.Hidden;
				}

				shroud = newShroud;
			}

			// Dirty the full projected space so the cells outside
			// the map bounds can be initialized as fully shrouded.
			cellsDirty.Clear(true);
			dirtyCells.Clear();
			fullRefreshRequired = true;

			smoothCellsDirty.Clear(false);
			smoothDirtyCells.Clear();
			smoothFullRefreshRequired = true;
			lastSmoothTimestamp = 0;

			if (!lastUseSmooth && worldRenderer != null)
			{
				EnsureClassicLayers();
				var tl = new PPos(0, 0);
				var br = new PPos(map.MapSize.Width - 1, map.MapSize.Height - 1);
				UpdateShroudFull(new ProjectedCellRegion(map, tl, br));
			}
		}

		void UpdateCell(PPos puv)
		{
			var uv = (MPos)puv;
			if (!cellsDirty[uv] || !tileInfos.Contains(uv))
				return;

			cellsDirty[uv] = false;

			var tileInfo = tileInfos[uv];
			var (edgesShroud, edgesFog) = GetEdges(puv);
			var shroudSprite = GetSprite(shroudSprites, edgesShroud, tileInfo.Variant);
			var shroudPos = tileInfo.ScreenPosition;
			if (shroudSprite.Sprite != null)
				shroudPos += shroudSprite.Sprite.Offset - 0.5f * shroudSprite.Sprite.Size;

			var fogSprite = GetSprite(fogSprites, edgesFog, tileInfo.Variant);
			var fogPos = tileInfo.ScreenPosition;
			if (fogSprite.Sprite != null)
				fogPos += fogSprite.Sprite.Offset - 0.5f * fogSprite.Sprite.Size;

			shroudLayer.Update(uv, shroudSprite.Sprite, shroudPaletteReference, shroudPos, shroudSprite.Scale, shroudSprite.Alpha, true);
			fogLayer.Update(uv, fogSprite.Sprite, fogPaletteReference, fogPos, fogSprite.Scale, fogSprite.Alpha, true);
		}

		void UpdateShroudFull(IEnumerable<PPos> region)
		{
			if (!fullRefreshRequired)
				return;

			foreach (var puv in region)
				UpdateCell(puv);

			dirtyCells.Clear();
			fullRefreshRequired = false;
		}

		void UpdateDirtyCells()
		{
			EnsureClassicLayers();
			if (fullRefreshRequired)
			{
				var tl = new PPos(0, 0);
				var br = new PPos(map.MapSize.Width - 1, map.MapSize.Height - 1);
				UpdateShroudFull(new ProjectedCellRegion(map, tl, br));
				return;
			}

			if (dirtyCells.Count == 0)
				return;

			for (var i = 0; i < dirtyCells.Count; i++)
				UpdateCell(dirtyCells[i]);

			dirtyCells.Clear();
		}

		void UpdateSmoothVisibility()
		{
			EnsureSmoothResources();

			var now = Stopwatch.GetTimestamp();
			if (smoothFullRefreshRequired)
			{
				if (world.Type == WorldType.Editor)
					smoothField.SnapAll(Shroud.CellVisibility.Explored, map.AllCells.MapCoords, cellVisibility);
				else
					smoothField.SnapAllClamped(map.Bounds, cellVisibility);

				smoothTexture.SetData(smoothField.TextureBytes, smoothField.Layout.TextureWidth, smoothField.Layout.TextureHeight);
				smoothCellsDirty.Clear(false);
				smoothDirtyCells.Clear();
				smoothFullRefreshRequired = false;
				lastSmoothTimestamp = now;
				return;
			}

			if (smoothDirtyCells.Count > 0)
			{
				for (var i = 0; i < smoothDirtyCells.Count; i++)
				{
					var puv = smoothDirtyCells[i];
					var uv = (MPos)puv;
					if (smoothCellsDirty.Contains(uv))
						smoothCellsDirty[uv] = false;

					if (world.Type == WorldType.Editor)
						smoothField.SetCellTarget(uv, cellVisibility(puv));
					else
						smoothField.SetCellTargetClamped(uv, map.Bounds, cellVisibility(puv));
				}

				smoothDirtyCells.Clear();
			}

			var dt = lastSmoothTimestamp != 0
				? (float)(now - lastSmoothTimestamp) / Stopwatch.Frequency
				: 0f;
			lastSmoothTimestamp = now;

			if (smoothField.AdvanceTransitions(dt, out var dirtyRect))
			{
				smoothTexture.SetSubData(
					smoothField.TextureBytes,
					dirtyRect.X,
					dirtyRect.Y,
					dirtyRect.Width,
					dirtyRect.Height);
			}
		}

		void RenderSmoothShroud(WorldRenderer wr)
		{
			UpdateSmoothVisibility();

			var renderer = Game.Renderer;
			var fbSize = renderer.WorldFrameBufferSize;
			var downscale = renderer.WorldDownscaleFactor;
			var worldExtent = new Vector2(downscale * fbSize.Width, downscale * fbSize.Height);
			var cellOrigin = new Vector2(smoothField.Layout.OriginX, smoothField.Layout.OriginY);

			var shroudColor = new Vector4(
				info.SmoothShroudColor.R / 255f,
				info.SmoothShroudColor.G / 255f,
				info.SmoothShroudColor.B / 255f,
				info.SmoothShroudColor.A / 255f);

			var fogActive = shroud != null && shroud.FogEnabled;
			var fogColor = new Vector4(
				info.SmoothFogColor.R / 255f,
				info.SmoothFogColor.G / 255f,
				info.SmoothFogColor.B / 255f,
				fogActive ? info.SmoothFogColor.A / 255f : 0f);

			renderer.SmoothShroudRenderer.Draw(
				smoothTexture,
				wr.Viewport.TopLeft,
				worldExtent,
				cellOrigin,
				wr.TileSize,
				map.Grid.Type == MapGridType.RectangularIsometric,
				shroudColor,
				fogColor,
				DefaultSmoothParams);
		}

		void IRenderShroud.RenderShroud(WorldRenderer wr)
		{
			var useSmooth = ShouldUseSmoothShroud();
			if (useSmooth != lastUseSmooth)
			{
				lastUseSmooth = useSmooth;
				if (useSmooth)
				{
					smoothFullRefreshRequired = true;
					smoothCellsDirty.Clear(false);
					smoothDirtyCells.Clear();
					lastSmoothTimestamp = 0;
				}
				else
				{
					cellsDirty.Clear(true);
					dirtyCells.Clear();
					fullRefreshRequired = true;
				}
			}

			if (useSmooth)
			{
				RenderSmoothShroud(wr);
				return;
			}

			UpdateDirtyCells();
			fogLayer.Draw(wr.Viewport);
			shroudLayer.Draw(wr.Viewport);

			if (world.Type != WorldType.Editor)
				RenderClassicOutOfBoundsShroud(wr);
		}

		void RenderClassicOutOfBoundsShroud(WorldRenderer wr)
		{
			var tileSize = map.Rules.TerrainInfo.TileSize;
			var isIso = map.Grid.Type == MapGridType.RectangularIsometric;
			var rowHeight = isIso ? tileSize.Height / 2 : tileSize.Height;

			var viewLeft = wr.Viewport.TopLeft.X;
			var viewTop = wr.Viewport.TopLeft.Y;
			var viewRight = viewLeft + wr.Viewport.ViewportSize.Width + 1;
			var viewBottom = viewTop + wr.Viewport.ViewportSize.Height + 1;

			var minU = (int)MathF.Floor((float)viewLeft / tileSize.Width) - 2;
			var maxU = (int)MathF.Ceiling((float)viewRight / tileSize.Width) + 2;
			var minV = (int)MathF.Floor((float)viewTop / rowHeight) - 2;
			var maxV = (int)MathF.Ceiling((float)viewBottom / rowHeight) + 2;

			if (minU >= 0 && minV >= 0 && maxU < map.MapSize.Width && maxV < map.MapSize.Height)
				return;

			var variantCount = info.ShroudVariants.Length;
			var spriteRenderer = Game.Renderer.WorldSpriteRenderer;

			for (var v = minV; v <= maxV; v++)
			{
				for (var u = minU; u <= maxU; u++)
				{
					if (u >= 0 && v >= 0 && u < map.MapSize.Width && v < map.MapSize.Height)
						continue;

					var vis = SampleVisibility(new PPos(u, v));
					var isShrouded = !vis.HasFlag(Shroud.CellVisibility.Explored);
					var isFogged = !isShrouded && !vis.HasFlag(Shroud.CellVisibility.Visible);
					if (!isShrouded && !isFogged)
						continue;

					var variant = variantCount > 1 ? (int)((uint)(u * 374761393 ^ v * 668265263) % (uint)variantCount) : 0;
					var entry = isShrouded
						? GetSprite(shroudSprites, notVisibleEdgesPair.Item1, variant)
						: GetSprite(fogSprites, notVisibleEdgesPair.Item2, variant);
					if (entry.Sprite == null)
						continue;

					var cellOrigin = isIso
						? new WPos(724 * (2 * u + 1 + (v & 1)), 724 * (v + 1), 0)
						: new WPos(1024 * u + 512, 1024 * v + 512, 0);
					var location = wr.Screen3DPosition(cellOrigin) - 0.5f * entry.Scale * entry.Sprite.Size;
					var palette = isShrouded ? shroudPaletteReference : fogPaletteReference;
					spriteRenderer.DrawSprite(entry.Sprite, palette, location, entry.Scale, Vector3.One, entry.Alpha);
				}
			}
		}

		void MarkDirty(PPos puv)
		{
			var uv = (MPos)puv;
			if (!cellsDirty.Contains(uv) || cellsDirty[uv])
				return;

			cellsDirty[uv] = true;
			dirtyCells.Add(puv);
		}

		void MarkSmoothDirty(PPos puv)
		{
			var uv = (MPos)puv;
			if (!smoothCellsDirty.Contains(uv) || smoothCellsDirty[uv])
				return;

			smoothCellsDirty[uv] = true;
			smoothDirtyCells.Add(puv);
		}

		void UpdateShroudCell(PPos puv)
		{
			if (lastUseSmooth)
			{
				if (!smoothFullRefreshRequired)
					MarkSmoothDirty(puv);

				return;
			}

			MarkDirty(puv);
			var cell = ((MPos)puv).ToCPos(map);
			for (var i = 0; i < CVec.Directions.Length; i++)
			{
				var neighborPuv = (PPos)(cell + CVec.Directions[i]).ToMPos(map);
				if (tileInfos.Contains((MPos)neighborPuv))
					MarkDirty(neighborPuv);
			}

			if (world.Type != WorldType.Editor)
			{
				if (puv.V == map.Bounds.Top)
				{
					for (var v = 0; v < map.Bounds.Top; v++)
						for (var du = -1; du <= 1; du++)
							MarkDirtyIfValid(new PPos(puv.U + du, v));
				}

				if (puv.V == map.Bounds.Bottom - 1)
				{
					for (var v = map.Bounds.Bottom; v < map.MapSize.Height; v++)
						for (var du = -1; du <= 1; du++)
							MarkDirtyIfValid(new PPos(puv.U + du, v));
				}

				if (puv.U == map.Bounds.Left)
				{
					for (var u = 0; u < map.Bounds.Left; u++)
						for (var dv = -2; dv <= 2; dv++)
							MarkDirtyIfValid(new PPos(u, puv.V + dv));
				}

				if (puv.U == map.Bounds.Right - 1)
				{
					for (var u = map.Bounds.Right; u < map.MapSize.Width; u++)
						for (var dv = -2; dv <= 2; dv++)
							MarkDirtyIfValid(new PPos(u, puv.V + dv));
				}
			}
		}

		void MarkDirtyIfValid(PPos puv)
		{
			if (tileInfos.Contains((MPos)puv))
				MarkDirty(puv);
		}

		(Sprite Sprite, float Scale, float Alpha) GetSprite((Sprite, float, float)[] sprites, Edges edges, int variant)
		{
			if (edges == Edges.None)
				return (null, 1f, 1f);

			return sprites[variant * variantStride + edgesToSpriteIndexOffset[(byte)edges]];
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed)
				return;

			world.RenderPlayerChanged -= WorldOnRenderPlayerChanged;
			if (shroud != null)
				shroud.OnShroudChanged -= UpdateShroudCell;

			shroudLayer?.Dispose();
			fogLayer?.Dispose();
			smoothTexture?.Dispose();
			smoothTexture = null;
			disposed = true;
		}
	}
}

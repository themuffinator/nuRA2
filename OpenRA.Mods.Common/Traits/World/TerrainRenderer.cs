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
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	public class TerrainRendererInfo : TraitInfo, ITiledTerrainRendererInfo
	{
		bool ITiledTerrainRendererInfo.ValidateTileSprites(ITemplatedTerrainInfo terrainInfo, Action<string> onError)
		{
			var missingImages = new HashSet<string>();
			var failed = false;
			void OnMissingImage(uint id, string f)
			{
				onError($"\tTemplate `{id}` references sprite `{f}` that does not exist.");
				missingImages.Add(f);
				failed = true;
			}

			var tileCache = new DefaultTileCache((DefaultTerrain)terrainInfo, OnMissingImage);
			foreach (var t in terrainInfo.Templates)
			{
				var templateInfo = (DefaultTerrainTemplateInfo)t.Value;
				for (var v = 0; v < templateInfo.Images.Length; v++)
				{
					if (!missingImages.Contains(templateInfo.Images[v]))
					{
						for (var i = 0; i < t.Value.TilesCount; i++)
						{
							if (t.Value[i] == null || tileCache.HasTileSprite(new TerrainTile(t.Key, (byte)i), v))
								continue;

							onError($"\tTemplate `{t.Key}` references frame {i} that does not exist in sprite `{templateInfo.Images[v]}`.");
							failed = true;
						}
					}
				}
			}

			return failed;
		}

		public override object Create(ActorInitializer init) { return new TerrainRenderer(init.World); }
	}

	public sealed class TerrainRenderer : IRenderTerrain, IRenderOutOfBoundsTerrain, IWorldLoaded, INotifyActorDisposing, ITiledTerrainRenderer
	{
		readonly struct BorderExtrapolationSample(TerrainTile baseTile, int templateWidth, int templateHeight, PaletteReference palette, byte height)
		{
			public readonly TerrainTile BaseTile = baseTile;
			public readonly int TemplateWidth = templateWidth;
			public readonly int TemplateHeight = templateHeight;
			public readonly PaletteReference Palette = palette;
			public readonly byte Height = height;
		}

		enum ExteriorEdge { Left, Right, Top, Bottom }

		const float OutOfBoundsEdgeLineWidth = 2f;
		const float OutOfBoundsGradientWidth = 44f;
		const float OutOfBoundsEdgeBlendAlpha = 0.68f;
		const float OutOfBoundsTipBlendAlpha = 0.24f;
		const float OutOfBoundsMaxBlendAlpha = 0.74f;

		static readonly HashSet<string> NonExtrapolatableTerrainTypes = new(StringComparer.OrdinalIgnoreCase)
		{
			"Cliff", "Road", "DirtRoad", "Bridge", "Rail", "Impassable", "Ore", "Gems", "Rock", "Wall", "Tree"
		};

		static readonly string[] NonExtrapolatableCategoryKeywords =
		[
			"Individual", "Idividual", "Transition", "Shore", "Cliff", "Ramp", "Road",
			"Bridge", "Slope", "Waterfall", "Tunnel", "Rubble", "Cave", "Fixup", "Blank", "Height", "Crop"
		];

		static readonly Color BorderLineColor = Color.FromArgb(190, 2, 4, 8);
		static readonly Color NearOutOfBoundsTint = Color.FromArgb(140, 4, 6, 12);
		static readonly Color FarOutOfBoundsTint = Color.FromArgb(172, 3, 5, 10);

		readonly Map map;
		TerrainSpriteLayer spriteLayer;
		readonly DefaultTerrain terrainInfo;
		readonly DefaultTileCache tileCache;
		readonly Dictionary<ushort, bool> cleanExtrapolationTemplateCache = [];
		readonly Dictionary<MPos, BorderExtrapolationSample> borderSampleCache = [];
		WorldRenderer worldRenderer;
		PaletteReference defaultPalette;
		IRenderOverlay[] renderOverlays;
		bool waterTemplateSearched;
		TerrainTile? fallbackWaterTile;
		int fallbackWaterWidth = 1;
		int fallbackWaterHeight = 1;
		bool disposed;

		public TerrainRenderer(World world)
		{
			map = world.Map;
			terrainInfo = map.Rules.TerrainInfo as DefaultTerrain;
			if (terrainInfo == null)
				throw new InvalidDataException($"{nameof(TerrainRenderer)} can only be used with the {nameof(DefaultTerrain)} parser");

			HashSet<ushort> usedTemplates = null;
			if (world.Type != WorldType.Editor)
			{
				usedTemplates = [];
				foreach (var uv in map.AllCells.MapCoords)
					usedTemplates.Add(map.Tiles[uv].Type);
			}

			tileCache = new DefaultTileCache(terrainInfo, preloadTemplates: usedTemplates);
		}

		void IWorldLoaded.WorldLoaded(World world, WorldRenderer wr)
		{
			worldRenderer = wr;
			defaultPalette = wr.Palette(terrainInfo.Palette);
			renderOverlays = world.WorldActor.TraitsImplementing<IRenderOverlay>().ToArray();
			spriteLayer = new TerrainSpriteLayer(world, wr, tileCache.MissingTile, BlendMode.Alpha, world.Type != WorldType.Editor);
			foreach (var cell in map.AllCells)
				UpdateCell(cell);

			map.Tiles.CellEntryChanged += UpdateCell;
			map.Height.CellEntryChanged += UpdateCell;
		}

		public void UpdateCell(CPos cell)
		{
			var tile = map.Tiles[cell];
			var paletteReference = ResolveTemplatePalette(tile.Type);
			var sprite = tileCache.TileSprite(tile);
			spriteLayer.Update(cell, sprite, paletteReference);
			borderSampleCache.Clear();
		}

		PaletteReference ResolveTemplatePalette(ushort templateId)
		{
			string templatePalette = null;
			if (terrainInfo.Templates.TryGetValue(templateId, out var template))
				templatePalette = ((DefaultTerrainTemplateInfo)template).Palette;

			return templatePalette == null || templatePalette == terrainInfo.Palette
				? defaultPalette
				: worldRenderer.Palette(templatePalette);
		}

		void IRenderTerrain.RenderTerrain(WorldRenderer wr, Viewport viewport)
		{
			spriteLayer.Draw(wr.Viewport, extraTopRows: map.Grid.Type == MapGridType.RectangularIsometric ? 1 : 0);

			for (var i = 0; i < renderOverlays.Length; i++)
				renderOverlays[i].Render(wr);
		}

		void IRenderOutOfBoundsTerrain.RenderOutOfBoundsTerrain(WorldRenderer wr, Viewport viewport, Rectangle playableScissorBounds)
		{
			var vw = viewport.ViewportSize.Width + 1;
			var vh = viewport.ViewportSize.Height + 1;
			if (vw <= 0 || vh <= 0)
				return;

			var hasRight = playableScissorBounds.Right < vw;
			var hasLeft = playableScissorBounds.Left > 0;
			var hasTop = playableScissorBounds.Top > 0;
			var hasBottom = playableScissorBounds.Bottom < vh;
			if (!hasRight && !hasLeft && !hasTop && !hasBottom)
				return;

			var clampedLeft = Math.Clamp(playableScissorBounds.Left, 0, vw);
			var clampedRight = Math.Clamp(playableScissorBounds.Right, 0, vw);

			if (hasRight)
			{
				var rect = Rectangle.FromLTRB(Math.Max(0, playableScissorBounds.Right), 0, vw, vh);
				RenderExteriorStrip(wr, viewport, rect, ExteriorEdge.Right);
			}

			if (hasLeft)
			{
				var rect = Rectangle.FromLTRB(0, 0, Math.Min(vw, playableScissorBounds.Left), vh);
				RenderExteriorStrip(wr, viewport, rect, ExteriorEdge.Left);
			}

			if (hasTop && clampedLeft < clampedRight)
			{
				var rect = Rectangle.FromLTRB(clampedLeft, 0, clampedRight, Math.Min(vh, playableScissorBounds.Top));
				RenderExteriorStrip(wr, viewport, rect, ExteriorEdge.Top);
			}

			if (hasBottom && clampedLeft < clampedRight)
			{
				var rect = Rectangle.FromLTRB(clampedLeft, Math.Max(0, playableScissorBounds.Bottom), clampedRight, vh);
				RenderExteriorStrip(wr, viewport, rect, ExteriorEdge.Bottom);
			}
		}

		void RenderExteriorStrip(WorldRenderer wr, Viewport viewport, Rectangle stripRect, ExteriorEdge edge)
		{
			if (stripRect.Width <= 0 || stripRect.Height <= 0)
				return;

			var tileSize = map.Rules.TerrainInfo.TileSize;
			var isIso = map.Grid.Type == MapGridType.RectangularIsometric;
			var rowHeight = isIso ? tileSize.Height / 2 : tileSize.Height;

			var stripWorldLeft = viewport.TopLeft.X + stripRect.Left;
			var stripWorldTop = viewport.TopLeft.Y + stripRect.Top;
			var stripWorldRight = viewport.TopLeft.X + stripRect.Right;
			var stripWorldBottom = viewport.TopLeft.Y + stripRect.Bottom;

			var minU = (int)MathF.Floor((float)stripWorldLeft / tileSize.Width) - 2;
			var maxU = (int)MathF.Ceiling((float)stripWorldRight / tileSize.Width) + 2;
			var minV = (int)MathF.Floor((float)stripWorldTop / rowHeight) - 2;
			var maxV = (int)MathF.Ceiling((float)stripWorldBottom / rowHeight) + map.Grid.MaximumTerrainHeight + 2;

			var useDepth = map.Grid.EnableDepthBuffer;
			Game.Renderer.EnableScissor(stripRect);

			var spriteRenderer = Game.Renderer.WorldSpriteRenderer;
			var lighting = wr.TerrainLighting;

			// Pass 1: Constant-elevation flat base coat (depth buffer off) guarantees 100% crack-free
			// coverage behind any elevation steps, ramps, or cliffs along the map boundary.
			if (isIso)
			{
				var midU = (minU + maxU) / 2;
				var midV = (minV + maxV) / 2;
				var baseHeight = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(midU, midV)).Height;
				var baseMinV = minV + baseHeight;
				var baseMaxV = (int)MathF.Ceiling((float)stripWorldBottom / rowHeight) + baseHeight + 2;

				for (var v = baseMinV; v <= baseMaxV; v++)
				{
					for (var u = minU; u <= maxU; u++)
					{
						var anchorUv = ResolveExtrapolationAnchor(u, v);
						var sample = GetBorderExtrapolationSample(anchorUv);
						var tile = SelectExtrapolatedTile(sample, u, v, true);
						var sprite = tileCache.TileSpriteDeterministic(tile, SpatialHash(u, v));
						if (sprite == null)
							continue;

						var cellOrigin = ComputeExtrapolatedCellOrigin(u, v, baseHeight, true);
						var location = wr.Screen3DPosition(cellOrigin) - 0.5f * sprite.Size;
						var tint = lighting != null ? lighting.TintAt(map.CenterOfCell(anchorUv.ToCPos(map.Grid.Type))) : Vector3.One;
						spriteRenderer.DrawSprite(sprite, sample.Palette, location, 1f, tint, 1f);
					}
				}

				Game.Renderer.Flush();
			}

			// Pass 2: Authored cordon continuation and elevation-matched extrapolated terrain.
			if (useDepth)
				Game.Renderer.EnableDepthBuffer();

			for (var v = minV; v <= maxV; v++)
			{
				for (var u = minU; u <= maxU; u++)
				{
					if (ShouldDrawNativeMapTile(u, v))
					{
						var uv = new MPos(u, v);
						var cell = uv.ToCPos(map.Grid.Type);
						var tile = map.Tiles[uv];
						var sprite = tileCache.TileSpriteDeterministic(tile, SpatialHash(u, v));
						if (sprite == null)
							continue;

						var palette = ResolveTemplatePalette(tile.Type);
						var cellOrigin = map.CenterOfCell(cell) - new WVec(0, 0, map.Grid.Ramps[map.Ramp[uv]].CenterHeightOffset);
						var location = wr.Screen3DPosition(cellOrigin) - 0.5f * sprite.Size;
						var tint = lighting != null ? lighting.TintAt(map.CenterOfCell(cell)) : Vector3.One;
						spriteRenderer.DrawSprite(sprite, palette, location, 1f, tint, 1f);
					}
					else
					{
						var anchorUv = ResolveExtrapolationAnchor(u, v);
						var sample = GetBorderExtrapolationSample(anchorUv);
						var tile = SelectExtrapolatedTile(sample, u, v, isIso);
						var sprite = tileCache.TileSpriteDeterministic(tile, SpatialHash(u, v));
						if (sprite == null)
							continue;

						var tint = lighting != null ? lighting.TintAt(map.CenterOfCell(anchorUv.ToCPos(map.Grid.Type))) : Vector3.One;
						var cellOrigin = ComputeExtrapolatedCellOrigin(u, v, sample.Height, isIso);
						var location = wr.Screen3DPosition(cellOrigin) - 0.5f * sprite.Size;
						spriteRenderer.DrawSprite(sprite, sample.Palette, location, 1f, tint, 1f);
					}
				}
			}

			Game.Renderer.Flush();
			if (useDepth)
			{
				Game.Renderer.DisableDepthBuffer();
				Game.Renderer.ClearDepthBuffer();
			}

			// Pass 3: Smooth per-vertex alpha feathering between neighboring out-of-bounds terrain types.
			DrawOutOfBoundsTerrainBlending(wr, spriteRenderer, lighting, minU, maxU, minV, maxV, isIso);
			Game.Renderer.Flush();

			DrawOutOfBoundsDarkening(viewport.GetMapBounds(), stripWorldLeft, stripWorldTop, stripWorldRight, stripWorldBottom, edge);
			Game.Renderer.Flush();
			Game.Renderer.DisableScissor();
		}

		void DrawOutOfBoundsTerrainBlending(
			WorldRenderer wr, SpriteRenderer spriteRenderer, ITerrainLighting lighting,
			int minU, int maxU, int minV, int maxV, bool isIso)
		{
			Span<ushort> candidateTypes = stackalloc ushort[8];

			for (var v = minV; v <= maxV; v++)
			{
				for (var u = minU; u <= maxU; u++)
				{
					// Never modify playable tiles inside map.Bounds, and leave hand-authored non-uniform
					// cordon pieces (shores, cliffs, roads) untouched.
					if (u >= map.Bounds.Left && u < map.Bounds.Right && v >= map.Bounds.Top && v < map.Bounds.Bottom)
						continue;

					if (ShouldDrawNativeMapTile(u, v) && !IsCleanExtrapolationTemplate(map.Tiles[new MPos(u, v)].Type, out _, out _))
						continue;

					var anchorUv = ResolveExtrapolationAnchor(u, v);
					var selfSample = GetBorderExtrapolationSample(anchorUv);
					var selfType = selfSample.BaseTile.Type;

					BorderExtrapolationSample nw;
					BorderExtrapolationSample ne;
					BorderExtrapolationSample se;
					BorderExtrapolationSample sw;
					BorderExtrapolationSample n;
					BorderExtrapolationSample s;
					BorderExtrapolationSample w;
					BorderExtrapolationSample e;

					if (isIso)
					{
						var parity = v & 1;
						nw = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1 + parity, v - 1));
						ne = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + parity, v - 1));
						se = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + parity, v + 1));
						sw = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1 + parity, v + 1));
						n = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u, v - 2));
						s = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u, v + 2));
						w = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1, v));
						e = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + 1, v));
					}
					else
					{
						nw = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1, v - 1));
						ne = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + 1, v - 1));
						se = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + 1, v + 1));
						sw = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1, v + 1));
						n = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u, v - 1));
						s = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u, v + 1));
						w = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u - 1, v));
						e = GetBorderExtrapolationSample(ResolveExtrapolationAnchor(u + 1, v));
					}

					var candidateCount = 0;
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, nw);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, ne);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, se);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, sw);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, n);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, s);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, w);
					TryAddBlendCandidate(candidateTypes, ref candidateCount, selfSample, e);

					if (candidateCount == 0)
						continue;

					var cellOrigin = ComputeExtrapolatedCellOrigin(u, v, selfSample.Height, isIso);
					var tint = lighting != null ? lighting.TintAt(map.CenterOfCell(anchorUv.ToCPos(map.Grid.Type))) : Vector3.One;
					var hash = SpatialHash(u, v);

					for (var i = 0; i < candidateCount; i++)
					{
						var candType = candidateTypes[i];
						if (candType == selfType)
							continue;

						float aTL;
						float aTR;
						float aBR;
						float aBL;

						if (isIso)
						{
							aTL = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(nw.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(n.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f) +
								(w.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aTR = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(ne.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(n.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f) +
								(e.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aBR = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(se.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(s.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f) +
								(e.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aBL = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(sw.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(s.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f) +
								(w.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
						}
						else
						{
							aTL = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(n.BaseTile.Type == candType || w.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(nw.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aTR = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(n.BaseTile.Type == candType || e.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(ne.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aBR = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(s.BaseTile.Type == candType || e.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(se.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
							aBL = MathF.Min(OutOfBoundsMaxBlendAlpha,
								(s.BaseTile.Type == candType || w.BaseTile.Type == candType ? OutOfBoundsEdgeBlendAlpha : 0f) +
								(sw.BaseTile.Type == candType ? OutOfBoundsTipBlendAlpha : 0f));
						}

						if (aTL <= 0f && aTR <= 0f && aBR <= 0f && aBL <= 0f)
							continue;

						var candSample = FindMatchingSample(candType, nw, ne, se, sw, n, s, w, e);
						var candTile = SelectExtrapolatedTile(candSample, u, v, isIso);
						var candSprite = tileCache.TileSpriteDeterministic(candTile, hash);
						if (candSprite == null)
							continue;

						var location = wr.Screen3DPosition(cellOrigin) - 0.5f * candSprite.Size;
						spriteRenderer.DrawSprite(candSprite, candSample.Palette, location, 1f, tint, new Vector4(aTL, aTR, aBR, aBL));
					}
				}
			}
		}

		static void TryAddBlendCandidate(Span<ushort> types, ref int count, in BorderExtrapolationSample selfSample, in BorderExtrapolationSample neighbor)
		{
			var candType = neighbor.BaseTile.Type;
			if (candType == selfSample.BaseTile.Type || Math.Abs(neighbor.Height - selfSample.Height) > 1)
				return;

			for (var i = 0; i < count; i++)
			{
				if (types[i] == candType)
					return;
			}

			types[count++] = candType;
		}

		static BorderExtrapolationSample FindMatchingSample(
			ushort type,
			in BorderExtrapolationSample nw, in BorderExtrapolationSample ne,
			in BorderExtrapolationSample se, in BorderExtrapolationSample sw,
			in BorderExtrapolationSample n, in BorderExtrapolationSample s,
			in BorderExtrapolationSample w, in BorderExtrapolationSample e)
		{
			if (nw.BaseTile.Type == type)
				return nw;
			if (ne.BaseTile.Type == type)
				return ne;
			if (se.BaseTile.Type == type)
				return se;
			if (sw.BaseTile.Type == type)
				return sw;
			if (n.BaseTile.Type == type)
				return n;
			if (s.BaseTile.Type == type)
				return s;
			if (w.BaseTile.Type == type)
				return w;
			return e;
		}

		static void DrawOutOfBoundsDarkening(
			Rectangle mapBounds, int worldLeft, int worldTop, int worldRight, int worldBottom, ExteriorEdge edge)
		{
			var wcr = Game.Renderer.WorldRgbaColorRenderer;
			var l = worldLeft - 1f;
			var t = worldTop - 1f;
			var r = worldRight + 1f;
			var b = worldBottom + 1f;

			// Use the vertical midpoint of the visible strip for Z so vertices stay centered inside
			// the [-1, 1] NDC depth range when per-pixel depth margin is active.
			var z = (worldTop + worldBottom) * 0.5f;

			switch (edge)
			{
				case ExteriorEdge.Right:
				{
					var border = (float)mapBounds.Right;
					var lineEnd = border + OutOfBoundsEdgeLineWidth;
					var gradEnd = lineEnd + OutOfBoundsGradientWidth;

					wcr.FillRect(
						new Vector3(border, t, z), new Vector3(lineEnd, t, z),
						new Vector3(lineEnd, b, z), new Vector3(border, b, z),
						BorderLineColor, NearOutOfBoundsTint, NearOutOfBoundsTint, BorderLineColor);
					wcr.FillRect(
						new Vector3(lineEnd, t, z), new Vector3(gradEnd, t, z),
						new Vector3(gradEnd, b, z), new Vector3(lineEnd, b, z),
						NearOutOfBoundsTint, FarOutOfBoundsTint, FarOutOfBoundsTint, NearOutOfBoundsTint);
					if (r > gradEnd)
					{
						wcr.FillRect(
							new Vector3(gradEnd, t, z), new Vector3(r, t, z),
							new Vector3(r, b, z), new Vector3(gradEnd, b, z),
							FarOutOfBoundsTint);
					}

					break;
				}

				case ExteriorEdge.Left:
				{
					var border = (float)mapBounds.Left;
					var lineStart = border - OutOfBoundsEdgeLineWidth;
					var gradStart = lineStart - OutOfBoundsGradientWidth;

					wcr.FillRect(
						new Vector3(lineStart, t, z), new Vector3(border, t, z),
						new Vector3(border, b, z), new Vector3(lineStart, b, z),
						NearOutOfBoundsTint, BorderLineColor, BorderLineColor, NearOutOfBoundsTint);
					wcr.FillRect(
						new Vector3(gradStart, t, z), new Vector3(lineStart, t, z),
						new Vector3(lineStart, b, z), new Vector3(gradStart, b, z),
						FarOutOfBoundsTint, NearOutOfBoundsTint, NearOutOfBoundsTint, FarOutOfBoundsTint);
					if (l < gradStart)
					{
						wcr.FillRect(
							new Vector3(l, t, z), new Vector3(gradStart, t, z),
							new Vector3(gradStart, b, z), new Vector3(l, b, z),
							FarOutOfBoundsTint);
					}

					break;
				}

				case ExteriorEdge.Top:
				{
					var border = (float)mapBounds.Top;
					var lineStart = border - OutOfBoundsEdgeLineWidth;
					var gradStart = lineStart - OutOfBoundsGradientWidth;

					wcr.FillRect(
						new Vector3(l, lineStart, z), new Vector3(r, lineStart, z),
						new Vector3(r, border, z), new Vector3(l, border, z),
						NearOutOfBoundsTint, NearOutOfBoundsTint, BorderLineColor, BorderLineColor);
					wcr.FillRect(
						new Vector3(l, gradStart, z), new Vector3(r, gradStart, z),
						new Vector3(r, lineStart, z), new Vector3(l, lineStart, z),
						FarOutOfBoundsTint, FarOutOfBoundsTint, NearOutOfBoundsTint, NearOutOfBoundsTint);
					if (t < gradStart)
					{
						wcr.FillRect(
							new Vector3(l, t, z), new Vector3(r, t, z),
							new Vector3(r, gradStart, z), new Vector3(l, gradStart, z),
							FarOutOfBoundsTint);
					}

					break;
				}

				case ExteriorEdge.Bottom:
				{
					var border = (float)mapBounds.Bottom;
					var lineEnd = border + OutOfBoundsEdgeLineWidth;
					var gradEnd = lineEnd + OutOfBoundsGradientWidth;

					wcr.FillRect(
						new Vector3(l, border, z), new Vector3(r, border, z),
						new Vector3(r, lineEnd, z), new Vector3(l, lineEnd, z),
						BorderLineColor, BorderLineColor, NearOutOfBoundsTint, NearOutOfBoundsTint);
					wcr.FillRect(
						new Vector3(l, lineEnd, z), new Vector3(r, lineEnd, z),
						new Vector3(r, gradEnd, z), new Vector3(l, gradEnd, z),
						NearOutOfBoundsTint, NearOutOfBoundsTint, FarOutOfBoundsTint, FarOutOfBoundsTint);
					if (b > gradEnd)
					{
						wcr.FillRect(
							new Vector3(l, gradEnd, z), new Vector3(r, gradEnd, z),
							new Vector3(r, b, z), new Vector3(l, b, z),
							FarOutOfBoundsTint);
					}

					break;
				}
			}
		}

		bool ShouldDrawNativeMapTile(int u, int v)
		{
			if (u < 0 || v < 0 || u >= map.MapSize.Width || v >= map.MapSize.Height)
				return false;

			if (u >= map.Bounds.Left && u < map.Bounds.Right && v >= map.Bounds.Top && v < map.Bounds.Bottom)
				return true;

			// Skip the synthetic 1-cell outer map rim (which RA2 map imports pad with height-0 default grass)
			if (u == 0 || u == map.MapSize.Width - 1 || v == 0 || v == map.MapSize.Height - 1)
				return false;

			var uv = new MPos(u, v);
			var tile = map.Tiles[uv];
			var height = map.Height[uv];
			if (tile.Equals(map.Rules.TerrainInfo.DefaultTerrainTile) && height == 0)
			{
				var edgeUv = new MPos(
					Math.Clamp(u, map.Bounds.Left, map.Bounds.Right - 1),
					Math.Clamp(v, map.Bounds.Top, map.Bounds.Bottom - 1));
				if (map.Height[edgeUv] > 0 || IsWaterCell(edgeUv))
					return false;
			}

			return true;
		}

		MPos ResolveExtrapolationAnchor(int u, int v)
		{
			var clampedU = Math.Clamp(u, map.Bounds.Left, map.Bounds.Right - 1);
			var clampedV = Math.Clamp(v, map.Bounds.Top, map.Bounds.Bottom - 1);

			// Walk outward from the playable border through any genuine authored cordon cells
			if (u >= map.Bounds.Right)
			{
				var bestU = clampedU;
				for (var testU = map.Bounds.Right; testU < map.MapSize.Width - 1; testU++)
				{
					if (!ShouldDrawNativeMapTile(testU, clampedV))
						break;
					bestU = testU;
				}

				clampedU = bestU;
			}
			else if (u < map.Bounds.Left)
			{
				var bestU = clampedU;
				for (var testU = map.Bounds.Left - 1; testU >= 1; testU--)
				{
					if (!ShouldDrawNativeMapTile(testU, clampedV))
						break;
					bestU = testU;
				}

				clampedU = bestU;
			}

			if (v >= map.Bounds.Bottom)
			{
				var bestV = clampedV;
				for (var testV = map.Bounds.Bottom; testV < map.MapSize.Height - 1; testV++)
				{
					if (!ShouldDrawNativeMapTile(clampedU, testV))
						break;
					bestV = testV;
				}

				clampedV = bestV;
			}
			else if (v < map.Bounds.Top)
			{
				var bestV = clampedV;
				for (var testV = map.Bounds.Top - 1; testV >= 1; testV--)
				{
					if (!ShouldDrawNativeMapTile(clampedU, testV))
						break;
					bestV = testV;
				}

				clampedV = bestV;
			}

			return new MPos(clampedU, clampedV);
		}

		BorderExtrapolationSample GetBorderExtrapolationSample(MPos anchorUv)
		{
			if (borderSampleCache.TryGetValue(anchorUv, out var cached))
				return cached;

			var height = map.Height[anchorUv];
			var tile = map.Tiles[anchorUv];
			if (IsCleanExtrapolationTemplate(tile.Type, out var width, out var heightSize))
			{
				var sample = new BorderExtrapolationSample(tile, width, heightSize, ResolveTemplatePalette(tile.Type), height);
				borderSampleCache[anchorUv] = sample;
				return sample;
			}

			if (IsWaterCell(anchorUv) && TryGetFallbackWaterTile(out var waterTile, out var waterW, out var waterH))
			{
				var sample = new BorderExtrapolationSample(waterTile, waterW, waterH, ResolveTemplatePalette(waterTile.Type), height);
				borderSampleCache[anchorUv] = sample;
				return sample;
			}

			// Search a small neighborhood around the anchor for the nearest clean flat ground tile
			for (var radius = 1; radius <= 3; radius++)
			{
				for (var dv = -radius; dv <= radius; dv++)
				{
					for (var du = -radius; du <= radius; du++)
					{
						if (Math.Abs(du) != radius && Math.Abs(dv) != radius)
							continue;

						var candidateUv = new MPos(anchorUv.U + du, anchorUv.V + dv);
						if (!map.Tiles.Contains(candidateUv) || map.Height[candidateUv] != height)
							continue;

						var candidateTile = map.Tiles[candidateUv];
						if (IsCleanExtrapolationTemplate(candidateTile.Type, out width, out heightSize))
						{
							var sample = new BorderExtrapolationSample(candidateTile, width, heightSize, ResolveTemplatePalette(candidateTile.Type), height);
							borderSampleCache[anchorUv] = sample;
							return sample;
						}
					}
				}
			}

			var defaultTile = map.Rules.TerrainInfo.DefaultTerrainTile;
			var defaultSample = new BorderExtrapolationSample(defaultTile, 1, 1, ResolveTemplatePalette(defaultTile.Type), height);
			borderSampleCache[anchorUv] = defaultSample;
			return defaultSample;
		}

		bool IsCleanExtrapolationTemplate(ushort templateId, out int width, out int height)
		{
			width = 1;
			height = 1;

			if (!terrainInfo.Templates.TryGetValue(templateId, out var rawTemplate) || rawTemplate is not DefaultTerrainTemplateInfo template)
				return false;

			width = template.Size.X;
			height = template.Size.Y;

			if (cleanExtrapolationTemplateCache.TryGetValue(templateId, out var cached))
				return cached;

			var isClean = EvaluateCleanExtrapolationTemplate(template);
			cleanExtrapolationTemplateCache[templateId] = isClean;
			return isClean;
		}

		bool EvaluateCleanExtrapolationTemplate(DefaultTerrainTemplateInfo template)
		{
			if (template.TilesCount <= 0 || template.Size.X <= 0 || template.Size.Y <= 0)
				return false;

			if (template.Categories != null)
			{
				for (var c = 0; c < template.Categories.Length; c++)
				{
					var category = template.Categories[c];
					if (string.IsNullOrEmpty(category))
						continue;

					for (var k = 0; k < NonExtrapolatableCategoryKeywords.Length; k++)
					{
						if (category.Contains(NonExtrapolatableCategoryKeywords[k], StringComparison.OrdinalIgnoreCase))
							return false;
					}
				}
			}

			byte? uniformTerrainType = null;
			for (var i = 0; i < template.TilesCount; i++)
			{
				var tileInfo = template[i];
				if (tileInfo == null || tileInfo.RampType != 0 || tileInfo.Height != 0)
					return false;

				if (!uniformTerrainType.HasValue)
					uniformTerrainType = tileInfo.TerrainType;
				else if (uniformTerrainType.Value != tileInfo.TerrainType)
					return false;
			}

			if (!uniformTerrainType.HasValue || uniformTerrainType.Value >= terrainInfo.TerrainInfo.Length)
				return false;

			var typeName = terrainInfo.TerrainInfo[uniformTerrainType.Value].Type;
			if (NonExtrapolatableTerrainTypes.Contains(typeName))
				return false;

			return tileCache.HasTileSprite(new TerrainTile(template.Id, 0), 0);
		}

		bool IsWaterCell(MPos uv)
		{
			var terrainIndex = map.GetTerrainIndex(uv);
			return terrainIndex < terrainInfo.TerrainInfo.Length
				&& string.Equals(terrainInfo.TerrainInfo[terrainIndex].Type, "Water", StringComparison.OrdinalIgnoreCase);
		}

		bool TryGetFallbackWaterTile(out TerrainTile tile, out int width, out int height)
		{
			if (!waterTemplateSearched)
			{
				waterTemplateSearched = true;
				foreach (var kv in terrainInfo.Templates)
				{
					if (kv.Value is not DefaultTerrainTemplateInfo template || template.TilesCount <= 0)
						continue;

					var first = template[0];
					if (first == null || first.TerrainType >= terrainInfo.TerrainInfo.Length)
						continue;

					if (!string.Equals(terrainInfo.TerrainInfo[first.TerrainType].Type, "Water", StringComparison.OrdinalIgnoreCase))
						continue;

					if (IsCleanExtrapolationTemplate(template.Id, out var w, out var h))
					{
						fallbackWaterTile = new TerrainTile(template.Id, 0);
						fallbackWaterWidth = w;
						fallbackWaterHeight = h;
						break;
					}
				}
			}

			if (fallbackWaterTile.HasValue)
			{
				tile = fallbackWaterTile.Value;
				width = fallbackWaterWidth;
				height = fallbackWaterHeight;
				return true;
			}

			tile = default;
			width = 1;
			height = 1;
			return false;
		}

		static TerrainTile SelectExtrapolatedTile(in BorderExtrapolationSample sample, int u, int v, bool isIso)
		{
			if (sample.TemplateWidth <= 1 && sample.TemplateHeight <= 1)
				return sample.BaseTile;

			int cx;
			int cy;
			if (isIso)
			{
				var parity = v & 1;
				cx = (v + 2 * u + parity) >> 1;
				cy = (v - 2 * u - parity) >> 1;
			}
			else
			{
				cx = u;
				cy = v;
			}

			var tx = (cx % sample.TemplateWidth + sample.TemplateWidth) % sample.TemplateWidth;
			var ty = (cy % sample.TemplateHeight + sample.TemplateHeight) % sample.TemplateHeight;
			return new TerrainTile(sample.BaseTile.Type, (byte)(ty * sample.TemplateWidth + tx));
		}

		static WPos ComputeExtrapolatedCellOrigin(int u, int v, byte height, bool isIso)
		{
			if (isIso)
			{
				var parity = v & 1;
				return new WPos(724 * (2 * u + 1 + parity), 724 * (v + 1), 724 * height);
			}

			return new WPos(1024 * u + 512, 1024 * v + 512, 0);
		}

		static int SpatialHash(int u, int v)
		{
			unchecked
			{
				var h = u * 374761393 ^ v * 668265263;
				h = (h ^ (h >> 13)) * 1274126177;
				return h ^ (h >> 16);
			}
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed)
				return;

			map.Tiles.CellEntryChanged -= UpdateCell;
			map.Height.CellEntryChanged -= UpdateCell;

			spriteLayer?.Dispose();

			tileCache.Dispose();
			disposed = true;
		}

		Sprite ITiledTerrainRenderer.MissingTile => tileCache.MissingTile;

		Sprite ITiledTerrainRenderer.TileSprite(TerrainTile r, int? variant)
		{
			return tileCache.TileSprite(r, variant);
		}

		Rectangle ITiledTerrainRenderer.TemplateBounds(TerrainTemplateInfo template)
		{
			Rectangle? templateRect = null;
			var tileSize = map.Rules.TerrainInfo.TileSize;

			var i = 0;
			for (var y = 0; y < template.Size.Y; y++)
			{
				for (var x = 0; x < template.Size.X; x++)
				{
					var tile = new TerrainTile(template.Id, (byte)i++);
					if (!terrainInfo.TryGetTileInfo(tile, out var tileInfo))
						continue;

					var sprite = tileCache.TileSprite(tile);
					var u = map.Grid.Type == MapGridType.Rectangular ? x : (x - y) / 2f;
					var v = map.Grid.Type == MapGridType.Rectangular ? y : (x + y) / 2f;

					var tl = new Vector3(u * tileSize.Width, (v - 0.5f * tileInfo.Height) * tileSize.Height, 0) - 0.5f * sprite.Size;
					var rect = new Rectangle((int)(tl.X + sprite.Offset.X), (int)(tl.Y + sprite.Offset.Y), (int)sprite.Size.X, (int)sprite.Size.Y);
					templateRect = templateRect.HasValue ? Rectangle.Union(templateRect.Value, rect) : rect;
				}
			}

			return templateRect ?? Rectangle.Empty;
		}

		IEnumerable<IRenderable> ITiledTerrainRenderer.RenderUIPreview(WorldRenderer wr, TerrainTemplateInfo t, int2 origin, float scale)
		{
			if (t is not DefaultTerrainTemplateInfo template)
				yield break;

			var ts = map.Rules.TerrainInfo.TileSize;
			var gridType = map.Grid.Type;

			var i = 0;
			for (var y = 0; y < template.Size.Y; y++)
			{
				for (var x = 0; x < template.Size.X; x++)
				{
					var tile = new TerrainTile(template.Id, (byte)i++);
					if (!terrainInfo.TryGetTileInfo(tile, out var tileInfo))
						continue;

					var sprite = tileCache.TileSprite(tile, 0);
					var u = gridType == MapGridType.Rectangular ? x : (x - y) / 2f;
					var v = gridType == MapGridType.Rectangular ? y : (x + y) / 2f;
					var offset = scale * (new Vector2(u * ts.Width, (v - 0.5f * tileInfo.Height) * ts.Height) - 0.5f * sprite.Size.AsVector2());
					var palette = template.Palette ?? terrainInfo.Palette;

					yield return new UISpriteRenderable(sprite, WPos.Zero, origin.ToVector2() + offset, 0, wr.Palette(palette), scale);
				}
			}
		}

		IEnumerable<IRenderable> ITiledTerrainRenderer.RenderPreview(WorldRenderer wr, TerrainTemplateInfo t, WPos origin)
		{
			if (t is not DefaultTerrainTemplateInfo template)
				yield break;

			var i = 0;
			for (var y = 0; y < template.Size.Y; y++)
			{
				for (var x = 0; x < template.Size.X; x++)
				{
					var tile = new TerrainTile(template.Id, (byte)i++);
					if (!terrainInfo.TryGetTileInfo(tile, out var tileInfo))
						continue;

					var sprite = tileCache.TileSprite(tile, 0);
					var offset = map.Offset(new CVec(x, y), tileInfo.Height);
					var palette = wr.Palette(template.Palette ?? terrainInfo.Palette);

					yield return new SpriteRenderable(sprite, origin, offset, 0, palette, 1f, 1f, Vector3.One, TintModifiers.None, false);
				}
			}
		}

		IEnumerable<IRenderable> ITiledTerrainRenderer.RenderPreview(WorldRenderer wr, TerrainTile tile, WPos origin)
		{
			if (!terrainInfo.Templates.TryGetValue(tile.Type, out var template) || !template.Contains(tile.Index))
				yield break;

			var sprite = tileCache.TileSprite(tile, 0);
			var palette = wr.Palette(((DefaultTerrainTemplateInfo)template)?.Palette ?? terrainInfo.Palette);

			yield return new SpriteRenderable(sprite, origin, WVec.Zero, 0, palette, 1f, 1f, Vector3.One, TintModifiers.None, false);
		}
	}
}

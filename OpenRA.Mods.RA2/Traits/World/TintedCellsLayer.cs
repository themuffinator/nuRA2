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
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public enum FadeoutType
	{
		Linear,
		Logarithmic
	}

	[Desc("Has to be attached to world actor.")]
	public class TintedCellsLayerInfo : TraitInfo
	{
		[Desc("Color of cells")]
		public readonly Color Color = Color.FromArgb(0, 255, 0);

		[Desc("Maximum radiation allowable in a cell. The cell can actually have more radiation but it will only damage as if it had the maximum level.")]
		public readonly int MaxLevel = 500;

		[Desc("Delay in ticks between level decrements. The level updates this often, although the whole lifetime will be as defined by half-life.")]
		public readonly int UpdateDelay = 15;

		[Desc("The alpha value for displaying level for cells with level == 1")]
		public readonly int Darkest = 4;

		[Desc("The alpha value for displaying level for cells with level == MaxLevel")]
		public readonly int Brightest = 64;

		[Desc("Delay of half life, in ticks")]
		public readonly int FadeoutDelay = 150;

		[Desc("Z offset of the visualization.")]
		public readonly int ZOffset = 512;

		[Desc("Name of the layer.")]
		public readonly string Name = "radioactivity";

		[Desc("How shall level decay, can be Linear or Logarithmic.")]
		public readonly FadeoutType FadeoutType = FadeoutType.Logarithmic;

		public override object Create(ActorInitializer init) { return new TintedCellsLayer(init.Self, this); }
	}

	public class TintedCellsLayer : INotifyActorDisposing, ITick, ITickRender, IRenderOverlay, ISync
	{
		readonly World world;
		public readonly TintedCellsLayerInfo Info;

		// Tiles without considering fog of war.
		readonly Dictionary<CPos, TintedCell> tiles = [];

		// What's visible to the player.
		readonly Dictionary<CPos, TintedCell> renderedTiles = [];

		// Dirty, as in cache dirty bits.
		readonly HashSet<CPos> dirty = [];
		readonly List<CPos> removeBuffer = [];
		Player lastRenderPlayer;
		int lastRenderSyncTick = -1;

		// Half-life decay constants computed once at init.
		public readonly int FalloutScale;
		public readonly int LinearDecayStep;
		public readonly int TintLevel;

		public bool HasActiveCells => tiles.Count > 0;

		[VerifySync]
		public int TotalLevel { get; private set; }

		public TintedCellsLayer(Actor self, TintedCellsLayerInfo info)
		{
			world = self?.World;
			Info = info;

			switch (info.FadeoutType)
			{
				case FadeoutType.Linear:
					FalloutScale = info.UpdateDelay * 500 / Math.Max(1, info.FadeoutDelay);
					LinearDecayStep = Math.Max(1, info.MaxLevel * info.UpdateDelay / Math.Max(1, info.FadeoutDelay * 2));
					break;
				case FadeoutType.Logarithmic:
					// (693 is 1000*ln(2) so we must divide by 1000 later on.)
					FalloutScale = info.UpdateDelay * 693 / Math.Max(1, info.FadeoutDelay);
					LinearDecayStep = 1;
					break;
			}

			TintLevel = 255 * (info.Brightest - info.Darkest) / Math.Max(1, info.MaxLevel - 1);
		}

		void ITick.Tick(Actor self)
		{
			if (tiles.Count == 0)
				return;

			removeBuffer.Clear();

			// Apply decay to each active cell.
			foreach (var kv in tiles)
			{
				var prevLevel = kv.Value.Level;
				if (!Decay(kv.Value, Info.UpdateDelay))
					continue;

				TotalLevel += kv.Value.Level - prevLevel;

				if (kv.Value.Level <= 0)
				{
					removeBuffer.Add(kv.Key);

					// Avoid unbounded dirty growth when headless / unrendered
					if (renderedTiles.Count == 0)
					{
						dirty.Remove(kv.Key);
						continue;
					}
				}

				dirty.Add(kv.Key);
			}

			for (var i = 0; i < removeBuffer.Count; i++)
				tiles.Remove(removeBuffer[i]);

			removeBuffer.Clear();
		}

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var playerChanged = lastRenderPlayer != self.World.RenderPlayer;
			if (playerChanged)
			{
				lastRenderPlayer = self.World.RenderPlayer;

				// Clear previously rendered fog-cached cells so another player's radiation does not leak across RenderPlayer changes.
				renderedTiles.Clear();
				dirty.Clear();
				foreach (var c in tiles.Keys)
					dirty.Add(c);
			}

			if (dirty.Count == 0)
				return;

			// Fog only changes on simulation ticks; avoid re-scanning fogged dirty cells on every high-FPS render frame.
			if (!playerChanged && lastRenderSyncTick == self.World.WorldTick)
				return;

			lastRenderSyncTick = self.World.WorldTick;

			removeBuffer.Clear();
			foreach (var c in dirty)
			{
				if (self.World.FogObscures(c))
					continue;

				// Synchronize observations with true value in place to avoid churning World effects.
				if (tiles.TryGetValue(c, out var tile))
				{
					if (renderedTiles.TryGetValue(c, out var renderedTile))
					{
						renderedTile.Ticks = tile.Ticks;
						renderedTile.SetLevel(tile.Level);
					}
					else
					{
						renderedTiles[c] = new TintedCell(tile);
					}
				}
				else
				{
					renderedTiles.Remove(c);
				}

				removeBuffer.Add(c);
			}

			for (var i = 0; i < removeBuffer.Count; i++)
				dirty.Remove(removeBuffer[i]);

			removeBuffer.Clear();
		}

		void IRenderOverlay.Render(WorldRenderer wr)
		{
			if (renderedTiles.Count == 0)
				return;

			var tileSize = wr.World.Map.Rules.TerrainInfo.TileSize;
			var topLeft = wr.Viewport.TopLeft;
			var bottomRight = wr.Viewport.BottomRight;
			var minX = topLeft.X - tileSize.Width;
			var minY = topLeft.Y - tileSize.Height;
			var maxX = bottomRight.X + tileSize.Width;
			var maxY = bottomRight.Y + tileSize.Height;

			foreach (var tile in renderedTiles.Values)
			{
				var px = wr.ScreenPxPosition(tile.CenteredLocation);
				if (px.X < minX || px.X > maxX || px.Y < minY || px.Y > maxY)
					continue;

				tile.Render(wr);
			}
		}

		public int GetLevel(CPos cell)
		{
			if (!tiles.TryGetValue(cell, out var tile))
				return 0;

			// The damage is constrained by MaxLevel
			var level = tile.Level;
			return level > Info.MaxLevel ? Info.MaxLevel : level;
		}

		public void IncreaseLevel(CPos cell, int level, int maxLevel)
		{
			if (level <= 0 || maxLevel <= 0 || !world.Map.Contains(cell))
				return;

			// Initialize on fresh impact.
			if (!tiles.TryGetValue(cell, out var existing))
			{
				existing = new TintedCell(this, cell, world.Map.CenterOfCell(cell));
				tiles[cell] = existing;
			}

			var newLevel = (int)Math.Min((long)existing.Level + level, maxLevel);

			// The given weapon can't saturate the cell anymore.
			if (existing.Level >= newLevel)
				return;

			existing.Ticks = Info.UpdateDelay;
			TotalLevel += newLevel - existing.Level;
			existing.SetLevel(newLevel);

			dirty.Add(cell);
			lastRenderSyncTick = -1;
		}

		/// <summary>Returns true when it decays.</summary>
		public bool Decay(TintedCell tintedCell, int updateDelay)
		{
			tintedCell.Ticks--;
			if (tintedCell.Ticks > 0)
				return false;

			tintedCell.Ticks = updateDelay;

			var decreaseLevel = Info.FadeoutType == FadeoutType.Linear
				? LinearDecayStep
				: (int)Math.Max(1L, (long)FalloutScale * tintedCell.Level / 1000);

			tintedCell.SetLevel(Math.Max(0, tintedCell.Level - decreaseLevel));
			return true;
		}

		bool disposed = false;
		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed)
				return;

			renderedTiles.Clear();
			tiles.Clear();
			dirty.Clear();
			TotalLevel = 0;
			disposed = true;
		}
	}
}

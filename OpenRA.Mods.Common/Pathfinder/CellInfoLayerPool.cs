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
using System.Threading;

namespace OpenRA.Mods.Common.Pathfinder
{
	sealed class CellInfoLayerPool
	{
		const int MaxPoolSize = 12;
		readonly Lock poolLock = new();
		readonly Stack<StampedLayer> pool = new(MaxPoolSize);
		readonly Map map;

		public readonly struct StampedCellInfo
		{
			public readonly uint Generation;
			public readonly CellInfo Info;

			public StampedCellInfo(uint generation, CellInfo info)
			{
				Generation = generation;
				Info = info;
			}
		}

		public sealed class StampedLayer
		{
			public readonly CellLayer<StampedCellInfo> Data;
			public uint Generation;

			public StampedLayer(Map map)
			{
				Data = new CellLayer<StampedCellInfo>(map);
				Generation = 0;
			}
		}

		public CellInfoLayerPool(Map map)
		{
			this.map = map;
		}

		public PooledCellInfoLayer Get()
		{
			return new PooledCellInfoLayer(this);
		}

		StampedLayer GetLayer()
		{
			StampedLayer layer = null;
			lock (poolLock)
				if (pool.Count > 0)
					layer = pool.Pop();

			layer ??= new StampedLayer(map);

			// Increment generation to logically reset all cells in O(1) without zeroing the whole layer.
			// Only clear if the 32-bit generation counter wraps around back to 0.
			layer.Generation++;
			if (layer.Generation == 0)
			{
				layer.Data.Clear();
				layer.Generation = 1;
			}

			return layer;
		}

		void ReturnLayer(StampedLayer layer)
		{
			lock (poolLock)
				if (pool.Count < MaxPoolSize)
					pool.Push(layer);
		}

		public sealed class PooledCellInfoLayer : IDisposable
		{
			CellInfoLayerPool layerPool;
			List<StampedLayer> layers = [];

			public PooledCellInfoLayer(CellInfoLayerPool layerPool)
			{
				this.layerPool = layerPool;
			}

			public StampedLayer GetLayer()
			{
				var layer = layerPool.GetLayer();
				layers.Add(layer);
				return layer;
			}

			public void Dispose()
			{
				if (layerPool != null)
					foreach (var layer in layers)
						layerPool.ReturnLayer(layer);

				layers = null;
				layerPool = null;
			}
		}
	}
}

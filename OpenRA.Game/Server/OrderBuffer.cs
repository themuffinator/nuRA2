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
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace OpenRA.Server
{
	public class OrderBuffer
	{
		const int NumberOfFrames = 20;
		const int Interval = 1000;

		// Limit the TickScale to maximum of 10%
		const float MaxTickScale = 1.1f;

		const int EmptyValue = -1;

		readonly Lock syncObject = new();
		Stopwatch gameTimer;
		long nextUpdate = 0;

		readonly Dictionary<int, long> timestamps = [];
		readonly Dictionary<int, Queue<long>> deltas = [];

		int timestep;
		int ticksPerInterval;
		int baselinePlayer;
		List<int> players = [];

		public void AddOrderTimestamp(int playerIndex)
		{
			lock (syncObject)
			{
				if (gameTimer == null || !timestamps.ContainsKey(playerIndex))
					return;

				timestamps[playerIndex] = gameTimer.ElapsedMilliseconds;

				foreach (var t in timestamps.Values)
					if (t == EmptyValue)
						return;

				if (!timestamps.TryGetValue(baselinePlayer, out var baseline))
					return;

				foreach (var (p, q) in timestamps)
				{
					var dt = baseline - q;

					var playerDeltas = deltas[p];
					playerDeltas.Enqueue(dt);

					if (playerDeltas.Count > NumberOfFrames)
						playerDeltas.Dequeue();

					timestamps[p] = EmptyValue;
				}
			}
		}

		public void Start(GameSpeed gameSpeed, IEnumerable<int> players)
		{
			lock (syncObject)
			{
				timestep = Math.Max(1, gameSpeed.Timestep);
				ticksPerInterval = Math.Max(1, Interval / timestep);

				this.players = players.ToList();
				timestamps.Clear();
				deltas.Clear();

				if (this.players.Count > 0)
				{
					baselinePlayer = this.players[0];

					foreach (var player in this.players)
					{
						timestamps[player] = EmptyValue;
						deltas[player] = new Queue<long>(NumberOfFrames + 1);
					}
				}

				gameTimer = Stopwatch.StartNew();
				nextUpdate = gameTimer.ElapsedMilliseconds + Interval;
			}
		}

		public IEnumerable<(int PlayerIndex, float TickScale)> GetTickScales()
		{
			List<(int PlayerIndex, long Delta)> medians;
			int localTimestep;
			int localTicksPerInterval;

			lock (syncObject)
			{
				if (gameTimer == null)
					yield break;

				var now = gameTimer.ElapsedMilliseconds;
				if (now < nextUpdate)
					yield break;

				nextUpdate = now + Interval;

				if (deltas.Count == 0)
					yield break;

				foreach (var q in deltas.Values)
					if (q.Count != NumberOfFrames)
						yield break;

				medians = new List<(int PlayerIndex, long Delta)>(deltas.Count);
				var scratch = new long[NumberOfFrames];
				foreach (var d in deltas)
				{
					d.Value.CopyTo(scratch, 0);
					medians.Add((d.Key, Median(scratch)));
				}

				localTimestep = timestep;
				localTicksPerInterval = ticksPerInterval;
			}

			// We need to check if we have a connection slower than our baseline and then use that as our offset.
			var minValue = medians.MinBy(p => p.Delta).Delta;
			var offset = minValue < 0 ? Math.Abs(minValue) : 0;

			foreach (var (playerIndex, delta) in medians)
			{
				var deltaPerTick = (delta + offset) / (float)localTicksPerInterval;

				var tickScale = (localTimestep + deltaPerTick) / localTimestep;

				var adjustedTickScale = tickScale.Clamp(1f, MaxTickScale);

				yield return (playerIndex, adjustedTickScale);
			}
		}

		static long Median(long[] a)
		{
			Array.Sort(a);
			var n = a.Length;

			if (n % 2 != 0)
				return a[n / 2];

			return (a[(n - 1) / 2] + a[n / 2]) / 2;
		}

		public void RemovePlayer(int player)
		{
			lock (syncObject)
			{
				players.Remove(player);
				if (player == baselinePlayer && players.Count > 0)
					baselinePlayer = players[0];

				timestamps.Remove(player);
				deltas.Remove(player);
			}
		}
	}
}

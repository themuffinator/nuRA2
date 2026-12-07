#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	/// <summary>
	/// Implemented by world or player traits (such as campaign runtimes or Lua scripting helpers)
	/// to flash specific sidebar production cameos in <see cref="Widgets.ProductionPaletteWidget"/>.
	/// </summary>
	public interface IProductionIconFlashProvider
	{
		bool IsProductionIconFlashing(string actorType);
	}

	[TraitLocation(SystemActors.Player)]
	[Desc("Tracks scripted sidebar cameo flash timers for this player (used by Lua scripting and campaign actions).")]
	public sealed class ProductionIconFlashManagerInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new ProductionIconFlashManager(); }
	}

	public sealed class ProductionIconFlashManager : IProductionIconFlashProvider, ITick, ISync
	{
		readonly Dictionary<string, int> flashingTicks = new(StringComparer.OrdinalIgnoreCase);

		[VerifySync]
		public int ActiveFlashCount => flashingTicks.Count;

		public void Flash(string actorType, int ticks)
		{
			if (string.IsNullOrWhiteSpace(actorType) || ticks <= 0)
				return;

			var key = actorType.Trim().ToLowerInvariant();
			var duration = Math.Clamp(ticks, 1, 750);
			if (!flashingTicks.TryGetValue(key, out var current) || duration > current)
				flashingTicks[key] = duration;
		}

		public bool IsProductionIconFlashing(string actorType)
		{
			return !string.IsNullOrEmpty(actorType)
				&& flashingTicks.TryGetValue(actorType, out var remaining)
				&& remaining > 0;
		}

		void ITick.Tick(Actor self)
		{
			if (flashingTicks.Count == 0)
				return;

			List<string> expired = null;
			foreach (var kv in flashingTicks.ToList())
			{
				var next = kv.Value - 1;
				if (next <= 0)
				{
					expired ??= [];
					expired.Add(kv.Key);
				}
				else
				{
					flashingTicks[kv.Key] = next;
				}
			}

			if (expired != null)
			{
				foreach (var key in expired)
					flashingTicks.Remove(key);
			}
		}
	}
}

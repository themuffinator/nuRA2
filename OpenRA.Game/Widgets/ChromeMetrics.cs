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
using System.Linq;

namespace OpenRA.Widgets
{
	public static class ChromeMetrics
	{
		static ModData initializedModData;
		static Dictionary<string, string> data = [];
		static readonly Dictionary<(string Key, Type Type), object> ParsedCache = [];

		internal static bool IsInitializedFor(ModData modData) => initializedModData == modData;

		public static void Initialize(ModData modData)
		{
			var stringPool = new HashSet<string>(); // Reuse common strings in YAML
			var metrics = MiniYaml.Merge(modData.Manifest.ChromeMetrics.Select(y =>
			{
				using var stream = modData.DefaultFileSystem.Open(y);
				return MiniYaml.FromStream(stream, y, stringPool: stringPool).ToList();
			}));
			data = [];
			ParsedCache.Clear();
			foreach (var m in metrics)
				foreach (var n in m.Value.Nodes)
					data[n.Key] = n.Value.Value;

			initializedModData = modData;
		}

		public static T Get<T>(string key)
		{
			var cacheKey = (key, typeof(T));
			if (ParsedCache.TryGetValue(cacheKey, out var cached))
				return (T)cached;

			var parsed = FieldLoader.GetValue<T>(key, data[key]);
			ParsedCache[cacheKey] = parsed;
			return parsed;
		}

		public static bool TryGet<T>(string key, out T result)
		{
			var cacheKey = (key, typeof(T));
			if (ParsedCache.TryGetValue(cacheKey, out var cached))
			{
				result = (T)cached;
				return true;
			}

			if (!data.TryGetValue(key, out var s))
			{
				result = default;
				return false;
			}

			result = FieldLoader.GetValue<T>(key, s);
			ParsedCache[cacheKey] = result;
			return true;
		}
	}
}

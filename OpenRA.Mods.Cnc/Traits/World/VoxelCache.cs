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
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Loads voxel models.")]
	public sealed class VoxelCacheInfo : TraitInfo, IModelCacheInfo
	{
		public readonly int SheetSize = 2048;
		public override object Create(ActorInitializer init) { return new VoxelCache(this, init.Self); }
	}

	public sealed class VoxelCache : IModelCache, INotifyActorDisposing, IDisposable
	{
		readonly VoxelLoader loader;
		readonly Dictionary<string, Dictionary<string, (string Vxl, string Hva)>> sequenceSpecs = [];
		readonly Dictionary<string, Dictionary<string, IModel>> loadedModels = [];

		public VoxelCache(VoxelCacheInfo info, Actor self)
		{
			var map = self.World.Map;
			loader = new VoxelLoader(map, info.SheetSize);
			foreach (var kv in map.Rules.ModelSequences)
				RegisterModelSpec(kv.Key, kv.Value.Value);
		}

		void RegisterModelSpec(string model, MiniYaml definition)
		{
			var specs = new Dictionary<string, (string Vxl, string Hva)>(definition.Nodes.Length);
			foreach (var node in definition.Nodes)
			{
				var vxl = model;
				var hva = model;
				if (node.Value.Value != null)
				{
					var fields = node.Value.Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
					if (fields.Length >= 1)
						vxl = hva = fields[0].Trim();

					if (fields.Length >= 2)
						hva = fields[1].Trim();
				}

				specs[node.Key] = (vxl, hva);
			}

			sequenceSpecs[model] = specs;
		}

		public void CacheModel(string model, MiniYaml definition)
		{
			RegisterModelSpec(model, definition);
			var loaded = new Dictionary<string, IModel>(sequenceSpecs[model].Count);
			foreach (var (seq, (vxl, hva)) in sequenceSpecs[model])
				loaded[seq] = loader.Load(vxl, hva);

			loadedModels[model] = loaded;
		}

		public IModel GetModel(string model)
		{
			return loader.Load(model, model);
		}

		public IModel GetModelSequence(string model, string sequence)
		{
			if (loadedModels.TryGetValue(model, out var loadedSeqs) && loadedSeqs.TryGetValue(sequence, out var cached))
				return cached;

			if (!sequenceSpecs.TryGetValue(model, out var specs))
				throw new InvalidOperationException($"Model `{model}` does not have any sequences defined.");

			if (!specs.TryGetValue(sequence, out var spec))
				throw new InvalidOperationException($"Model `{model}` does not have a sequence `{sequence}`");

			var loaded = loader.Load(spec.Vxl, spec.Hva);
			if (loadedSeqs == null)
			{
				loadedSeqs = new Dictionary<string, IModel>(specs.Count);
				loadedModels[model] = loadedSeqs;
			}

			loadedSeqs[sequence] = loaded;
			return loaded;
		}

		public bool HasModelSequence(string model, string sequence)
		{
			if (!sequenceSpecs.TryGetValue(model, out var sequences))
				throw new InvalidOperationException(
					$"Model `{model}` does not have any sequences defined.");

			return sequences.ContainsKey(sequence);
		}

		public IVertexBuffer<ModelVertex> VertexBuffer => loader.VertexBuffer;

		public void Dispose()
		{
			loader.Dispose();
		}

		void INotifyActorDisposing.Disposing(Actor a)
		{
			Dispose();
		}
	}
}

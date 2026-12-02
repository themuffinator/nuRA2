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

using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Spawns survivors when an actor is destroyed or sold.")]
	public class SpawnSurvivorsInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("The actors spawned.")]
		public readonly string[] Actors = [];

		[Desc("DeathType(s) that trigger spawning. Leave empty to always spawn.")]
		public readonly BitSet<DamageType> DeathTypes = default;

		public override object Create(ActorInitializer actor) { return new SpawnSurvivors(this); }
	}

	public class SpawnSurvivors : ConditionalTrait<SpawnSurvivorsInfo>, INotifyKilled, INotifySold
	{
		public SpawnSurvivors(SpawnSurvivorsInfo info)
			: base(info) { }

		void INotifyKilled.Killed(Actor self, AttackInfo attack)
		{
			if (IsTraitDisabled)
				return;

			if (!Info.DeathTypes.IsEmpty && !attack.Damage.DamageTypes.Overlaps(Info.DeathTypes))
				return;

			Spawn(self);
		}

		void INotifySold.Selling(Actor self) { }

		void INotifySold.Sold(Actor self)
		{
			if (IsTraitDisabled)
				return;

			Spawn(self);
		}

		void Spawn(Actor self)
		{
			var buildingInfo = self.Info.TraitInfoOrDefault<BuildingInfo>();
			var candidateCells = buildingInfo != null
				? buildingInfo.Tiles(self.Location).ToList()
				: [self.World.Map.CellContaining(self.CenterPosition)];
			var adjacentCells = Util.AdjacentCells(self.World, Target.FromActor(self)).ToList();

			self.World.AddFrameEndTask(w =>
			{
				foreach (var actorType in Info.Actors)
				{
					var typeName = actorType.ToLowerInvariant();
					if (!w.Map.Rules.Actors.TryGetValue(typeName, out var actorInfo))
						continue;

					var mobileInfo = actorInfo.TraitInfoOrDefault<MobileInfo>();
					var locomotor = mobileInfo != null
						? w.WorldActor.TraitsImplementing<Locomotor>().FirstOrDefault(l => l.Info.Name == mobileInfo.Locomotor)
						: null;

					var validCells = locomotor != null
						? candidateCells.Where(c => w.Map.Contains(c) && locomotor.MovementCostForCell(c) != short.MaxValue).ToList()
						: candidateCells.Where(w.Map.Contains).ToList();

					if (validCells.Count == 0 && locomotor != null)
						validCells = adjacentCells.Where(c => w.Map.Contains(c) && locomotor.MovementCostForCell(c) != short.MaxValue).ToList();

					if (validCells.Count == 0)
						continue;

					var td = new TypeDictionary
					{
						new OwnerInit(self.Owner),
						new LocationInit(validCells.Random(w.SharedRandom))
					};

					var unit = w.CreateActor(true, typeName, td);
					if (unit.TraitOrDefault<Mobile>() != null)
						unit.QueueActivity(false, new Nudge(unit));
				}
			});
		}
	}
}

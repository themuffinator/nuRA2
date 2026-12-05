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
	public class SpawnSurvivorsInfo : ConditionalTraitInfo, IRulesetLoaded
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("The actors spawned.")]
		public readonly string[] Actors = [];

		[Desc("DeathType(s) that trigger spawning. Leave empty to always spawn.")]
		public readonly BitSet<DamageType> DeathTypes = default;

		[Desc("Whether selling this actor also spawns survivors. Disabled by default so SpawnActorsOnSell handles selling without double-spawning.")]
		public readonly bool SpawnOnSell = false;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			foreach (var actorType in Actors)
			{
				var typeName = actorType.ToLowerInvariant();
				if (!rules.Actors.ContainsKey(typeName))
					throw new YamlException($"Actors Ruleset does not contain an entry '{typeName}'");
			}
		}

		public override object Create(ActorInitializer actor) { return new SpawnSurvivors(this); }
	}

	public class SpawnSurvivors : ConditionalTrait<SpawnSurvivorsInfo>, INotifyKilled, INotifySold
	{
		bool spawned;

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
			if (IsTraitDisabled || !Info.SpawnOnSell)
				return;

			Spawn(self);
		}

		static bool IsCellPassableForSurvivor(World w, Actor self, CPos cell, Locomotor locomotor)
		{
			if (!w.Map.Contains(cell))
				return false;

			if (locomotor == null)
				return true;

			if (locomotor.MovementCostForCell(cell) == short.MaxValue)
				return false;

			foreach (var blocker in w.ActorMap.GetActorsAt(cell))
			{
				if (blocker == self || blocker.IsDead || blocker.Disposed)
					continue;

				if (blocker.Info.HasTraitInfo<BuildingInfo>())
					return false;
			}

			return true;
		}

		void Spawn(Actor self)
		{
			if (spawned || Info.Actors.Length == 0 || self.Owner.WinState == WinState.Lost)
				return;

			spawned = true;
			var owner = self.Owner;
			var buildingInfo = self.Info.TraitInfoOrDefault<BuildingInfo>();
			var candidateCells = buildingInfo != null
				? buildingInfo.Tiles(self.Location).ToList()
				: [self.World.Map.CellContaining(self.CenterPosition)];
			var adjacentCells = Util.AdjacentCells(self.World, Target.FromActor(self)).ToList();

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || owner.WinState == WinState.Lost)
					return;

				var locomotors = w.WorldActor.TraitsImplementing<Locomotor>().ToArray();

				foreach (var actorType in Info.Actors)
				{
					var typeName = actorType.ToLowerInvariant();
					if (!w.Map.Rules.Actors.TryGetValue(typeName, out var actorInfo))
						continue;

					var mobileInfo = actorInfo.TraitInfoOrDefault<MobileInfo>();
					Locomotor locomotor = null;
					if (mobileInfo != null)
					{
						for (var i = 0; i < locomotors.Length; i++)
						{
							if (locomotors[i].Info.Name == mobileInfo.Locomotor)
							{
								locomotor = locomotors[i];
								break;
							}
						}
					}

					var validCells = candidateCells.Where(c => IsCellPassableForSurvivor(w, self, c, locomotor)).ToList();

					if (validCells.Count == 0 && locomotor != null)
						validCells = adjacentCells.Where(c => IsCellPassableForSurvivor(w, self, c, locomotor)).ToList();

					if (validCells.Count == 0)
						continue;

					var td = new TypeDictionary
					{
						new OwnerInit(owner),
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

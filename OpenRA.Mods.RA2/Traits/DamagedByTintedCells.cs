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
using System.Collections.Frozen;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor receives damage when in `TintedCell` area.")]
	sealed class DamagedByTintedCellsInfo : ConditionalTraitInfo, Requires<HealthInfo>, IRulesetLoaded
	{
		[Desc("Receive damage from the `TintedCellLayer` with this name.")]
		public readonly string LayerName = "radioactivity";

		[Desc("Damage received per level, per `DamageInterval`. (Damage = CellLevel / DamageLevel * Damage")]
		public readonly int Damage = 500;

		[Desc("How much `TintedCell.Level` it takes for it to inflict damage X times.")]
		public readonly int DamageLevel = 100;

		[Desc("Delay (in ticks) between receiving damage.")]
		public readonly int DamageInterval = 16;

		[Desc("Apply the damage using these damagetypes.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		[Desc("Target types that grant immunity to this tinted cell damage.")]
		public readonly BitSet<TargetableType> InvalidTargets = new("ImmuneToRadiation");

		[Desc("Damage percentage multipliers per armor type (e.g. Light: 20, Medium: 15, Heavy: 10).")]
		public readonly FrozenDictionary<string, int> Versus = FrozenDictionary<string, int>.Empty;

		[ActorReference]
		[Desc("Optional actor type to spawn at the victim's location if this tinted cell damage kills the actor (e.g. Virus gas chain reaction).")]
		public readonly string SpawnActorOnKill = null;

		[Desc("If true, SpawnActorOnKill is created owned by the Neutral player instead of the victim's owner.")]
		public readonly bool SpawnActorNeutral = true;

		public override object Create(ActorInitializer init) { return new DamagedByTintedCells(init.Self, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo info)
		{
			base.RulesetLoaded(rules, info);

			if (DamageLevel == 0)
				throw new YamlException("DamageLevel of DamagedByTintedCells of actor \"" + info.Name + "\" cannot be 0.");

			var layerCount = rules.Actors["world"].TraitInfos<TintedCellsLayerInfo>()
				.Count(l => l.Name == LayerName);

			if (layerCount == 0)
				throw new InvalidOperationException("There is no TintedCellsLayer named \""
					+ LayerName + "\" to match DamagedByTintedCells of actor \"" + info.Name + "\"");

			if (layerCount > 1)
				throw new InvalidOperationException("There are multiple TintedCellsLayers named \""
					+ LayerName + "\" to match DamagedByTintedCells of actor \"" + info.Name + "\"");
		}
	}

	sealed class DamagedByTintedCells : ConditionalTrait<DamagedByTintedCellsInfo>, ITick, ISync
	{
		readonly TintedCellsLayer tintedCellLayer;
		Armor[] armors;

		[VerifySync]
		int damageTicks;

		public DamagedByTintedCells(Actor self, DamagedByTintedCellsInfo info)
			: base(info)
		{
			tintedCellLayer = self.World.WorldActor.TraitsImplementing<TintedCellsLayer>()
				.First(l => l.Info.Name == info.LayerName);
		}

		protected override void Created(Actor self)
		{
			if (Info.Versus.Count > 0)
				armors = self.TraitsImplementing<Armor>().ToArray();

			base.Created(self);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			if (damageTicks > 0 && --damageTicks > 0)
				return;

			// Prevents harming cargo and skips all work when no radiation cells are active.
			if (!tintedCellLayer.HasActiveCells || !self.IsInWorld)
				return;

			var level = tintedCellLayer.GetLevel(self.Location);
			if (level <= 0)
				return;

			if (!Info.InvalidTargets.IsEmpty && self.GetEnabledTargetTypes().Overlaps(Info.InvalidTargets))
			{
				damageTicks = Info.DamageInterval;
				return;
			}

			var damage = (int)((long)level * Info.Damage / Info.DamageLevel);
			if (armors != null)
			{
				var scaled = (long)damage;
				for (var i = 0; i < armors.Length; i++)
				{
					var armor = armors[i];
					if (armor.IsTraitDisabled)
						continue;

					if (Info.Versus.TryGetValue(armor.Info.Type, out var mod))
						scaled = scaled * mod / 100;
				}

				damage = (int)scaled;
			}

			if (damage <= 0)
			{
				damageTicks = Info.DamageInterval;
				return;
			}

			var wasAlive = !self.IsDead;
			var spawnCell = self.Location;
			self.InflictDamage(self.World.WorldActor, new Damage(damage, Info.DamageTypes));

			if (wasAlive && self.IsDead && !string.IsNullOrEmpty(Info.SpawnActorOnKill))
			{
				var actorType = Info.SpawnActorOnKill.ToLowerInvariant();
				var owner = Info.SpawnActorNeutral
					? self.World.Players.FirstOrDefault(p => p.NonCombatant && p.InternalName == "Neutral") ?? self.World.WorldActor.Owner
					: self.Owner;
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing || !w.Map.Rules.Actors.ContainsKey(actorType))
						return;

					w.CreateActor(actorType,
					[
						new OwnerInit(owner),
						new LocationInit(spawnCell),
						new FacingInit(WAngle.Zero)
					]);
				});
			}

			damageTicks = Info.DamageInterval;
		}
	}
}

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

using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Drives eligible actors within Range into a berserk state (Chaos Drone psychedelic gas).")]
	public sealed class InflictBerserkWarhead : Warhead
	{
		[Desc("Effect radius around the impact position.")]
		public readonly WDist Range = WDist.FromCells(3);

		[Desc("Base duration of the berserk state in ticks before armor Versus scaling (retail ChaosAttack Damage = 600).")]
		public readonly int Duration = 600;

		[Desc("Whether friendly units (excluding the firer) are also affected (retail 0x70117A skips allied units).")]
		public readonly bool AffectsAllies = false;

		[Desc("Duration percentage modifiers keyed by Armor type (retail PsychGasCreate Verses: 100% infantry, 50% vehicles, 0% buildings).")]
		public readonly Dictionary<string, int> Versus = [];

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type == TargetType.Invalid)
				return;

			var world = firedBy.World;
			var probe = new Damage(1);
			foreach (var actor in world.FindActorsInCircle(target.CenterPosition, Range))
			{
				if (actor == firedBy || actor.IsDead || actor.Disposed || !actor.IsInWorld)
					continue;

				if (!AffectsAllies && firedBy.Owner.RelationshipWith(actor.Owner) == PlayerRelationship.Ally)
					continue;

				if (!IsValidAgainst(actor, firedBy))
					continue;

				var temporal = actor.TraitOrDefault<TemporalErasable>();
				if (temporal != null && temporal.IsFrozen)
					continue;

				var invulnerable = false;
				foreach (var mod in actor.TraitsImplementing<IDamageModifier>())
				{
					if (mod.GetDamageModifier(firedBy, probe) <= 0)
					{
						invulnerable = true;
						break;
					}
				}

				if (invulnerable)
					continue;

				var scaledDuration = Duration;
				if (Versus.Count > 0)
				{
					var armor = actor.TraitOrDefault<Armor>();
					if (armor != null && Versus.TryGetValue(armor.Info.Type, out var pct))
						scaledDuration = Duration * pct / 100;
				}

				if (scaledDuration <= 0)
					continue;

				var berserkable = actor.TraitOrDefault<Berserkable>();
				if (berserkable != null && !berserkable.IsTraitDisabled)
					berserkable.TriggerBerserk(actor, scaledDuration);
			}
		}
	}
}

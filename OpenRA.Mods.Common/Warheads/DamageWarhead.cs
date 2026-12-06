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

using System.Collections.Frozen;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Warheads
{
	public interface IDamageTargetRedirector
	{
		Actor RedirectDamageTarget(Actor self, Actor firedBy, BitSet<DamageType> damageTypes);
	}

	public abstract class DamageWarhead : Warhead
	{
		[Desc("How much (raw) damage to deal.")]
		public readonly int Damage = 0;

		[Desc("Types of damage that this warhead causes. Leave empty for no damage types.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		[Desc("Damage percentage versus each armor type.")]
		public readonly FrozenDictionary<string, int> Versus = FrozenDictionary<string, int>.Empty;

		public override bool IsValidAgainst(Actor victim, Actor firedBy)
		{
			// Cannot be damaged without a Health trait
			if (!victim.Info.HasTraitInfo<IHealthInfo>())
				return false;

			return base.IsValidAgainst(victim, firedBy);
		}

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;

			// Used by traits or warheads that damage a single actor, rather than a position
			if (target.Type == TargetType.Actor)
			{
				var victim = target.Actor;

				if (!IsValidAgainst(victim, firedBy))
					return;

				// PERF: Avoid using TraitsImplementing<HitShape> that needs to find the actor in the trait dictionary.
				HitShape closestActiveShape = null;
				var closestDistance = WDist.MaxValue;
				foreach (var t in victim.EnabledTargetablePositions)
				{
					if (t is HitShape h)
					{
						var dist = h.DistanceFromEdge(victim, victim.CenterPosition);
						if (closestActiveShape == null || dist < closestDistance)
						{
							closestDistance = dist;
							closestActiveShape = h;
						}
					}
				}

				// Cannot be damaged without an active HitShape
				if (closestActiveShape == null)
					return;

				InflictDamage(victim, firedBy, closestActiveShape, args);
			}
			else if (target.Type != TargetType.Invalid)
				DoImpact(target.CenterPosition, firedBy, args);
		}

		protected virtual int DamageVersus(Actor victim, HitShape shape, WarheadArgs args)
		{
			// If no Versus values are defined, DamageVersus would return 100 anyway, so we might as well do that early.
			if (Versus.Count == 0)
				return 100;

			var modifier = 100M;
			foreach (var a in victim.TraitsImplementing<Armor>())
			{
				if (a.IsTraitDisabled || a.Info.Type == null)
					continue;

				if (!shape.Info.ArmorTypes.IsEmpty && !shape.Info.ArmorTypes.Contains(a.Info.Type))
					continue;

				if (Versus.TryGetValue(a.Info.Type, out var versus))
					modifier = modifier * versus / 100M;
			}

			return (int)modifier;
		}

		protected virtual void InflictDamage(Actor victim, Actor firedBy, HitShape shape, WarheadArgs args)
		{
			foreach (var redirector in victim.TraitsImplementing<IDamageTargetRedirector>())
			{
				var redirected = redirector.RedirectDamageTarget(victim, firedBy, DamageTypes);
				if (redirected != null && redirected != victim)
				{
					victim = redirected;
					shape = redirected.TraitOrDefault<HitShape>() ?? shape;
					break;
				}
			}

			var damage = (decimal)Damage;
			var modifiers = args.DamageModifiers;
			if (modifiers != null)
				for (var i = 0; i < modifiers.Length; i++)
					damage = damage * modifiers[i] / 100M;

			damage = damage * DamageVersus(victim, shape, args) / 100M;
			victim.InflictDamage(firedBy, new Damage((int)damage, DamageTypes));
		}

		protected abstract void DoImpact(WPos pos, Actor firedBy, WarheadArgs args);
	}
}

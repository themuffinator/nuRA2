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
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Splits a Prism Tank impact into secondary dispersed laser beams (and optional elite third-tier beams) hitting nearby hostile targets.")]
	public class PrismDispersalWarhead : DamageWarhead
	{
		[Desc("Maximum number of nearby enemy targets hit by first-tier dispersed beams.")]
		public readonly int MaxTargets = 5;

		[Desc("Radius around the primary impact point to search for first-tier dispersed beam targets.")]
		public readonly WDist DispersalRange = WDist.FromCells(3);

		[Desc("Width of each first-tier dispersed beam.")]
		public readonly WDist BeamWidth = new(42);

		[Desc("Duration in ticks of each first-tier dispersed beam.")]
		public readonly int BeamDuration = 12;

		[Desc("Maximum number of second-tier beams split from each first-tier victim (retail Elite SuperSmallCometP ShrapnelCount = 3).")]
		public readonly int SecondaryMaxTargets = 0;

		[Desc("Radius around each first-tier victim to search for second-tier targets (retail CometFragment Range = 3).")]
		public readonly WDist SecondaryDispersalRange = WDist.FromCells(3);

		[Desc("Raw damage dealt by each second-tier beam (retail CometFragment Damage = 30).")]
		public readonly int SecondaryDamage = 30;

		[Desc("Width of each second-tier dispersed beam.")]
		public readonly WDist SecondaryBeamWidth = new(32);

		[Desc("Duration in ticks of each second-tier dispersed beam.")]
		public readonly int SecondaryBeamDuration = 10;

		[Desc("Use the firing player's color for dispersed beams.")]
		public readonly bool UsePlayerColor = true;

		[Desc("Fallback beam color when UsePlayerColor is false.")]
		public readonly Color BeamColor = Color.FromArgb(255, 255, 255, 255);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid)
				return;

			DoImpact(target.CenterPosition, args.SourceActor, args);
		}

		List<(Actor Actor, HitShape Shape, long DistSq)> FindCandidates(
			World world,
			WPos origin,
			WDist range,
			Actor firedBy,
			Actor excludeA,
			Actor excludeB)
		{
			var candidates = new List<(Actor Actor, HitShape Shape, long DistSq)>();
			foreach (var a in world.FindActorsInCircle(origin, range))
			{
				if (a == firedBy || a == excludeA || a == excludeB || a.IsDead || a.Disposed || !a.IsInWorld
					|| !a.Info.HasTraitInfo<IHealthInfo>() || !IsValidAgainst(a, firedBy))
					continue;

				HitShape shape = null;
				foreach (var tp in a.EnabledTargetablePositions)
				{
					if (tp is HitShape hs)
					{
						shape = hs;
						break;
					}
				}

				if (shape != null)
					candidates.Add((a, shape, (a.CenterPosition - origin).HorizontalLengthSquared));
			}

			candidates.Sort(static (x, y) =>
			{
				var cmp = x.DistSq.CompareTo(y.DistSq);
				return cmp != 0 ? cmp : x.Actor.ActorID.CompareTo(y.Actor.ActorID);
			});

			return candidates;
		}

		void InflictScaledDamage(Actor victim, Actor firedBy, HitShape shape, WarheadArgs args, int rawDamage)
		{
			var damage = (decimal)rawDamage;
			var modifiers = args.DamageModifiers;
			if (modifiers != null)
				for (var i = 0; i < modifiers.Length; i++)
					damage = damage * modifiers[i] / 100M;

			damage = damage * DamageVersus(victim, shape, args) / 100M;
			victim.InflictDamage(firedBy, new Damage((int)damage, DamageTypes));
		}

		protected override void DoImpact(WPos pos, Actor firedBy, WarheadArgs args)
		{
			if (firedBy == null || firedBy.Disposed || MaxTargets <= 0 || DispersalRange.Length <= 0)
				return;

			var world = firedBy.World;
			var primaryTargetActor = args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null;
			var tier1Candidates = FindCandidates(world, pos, DispersalRange, firedBy, primaryTargetActor, null);
			if (tier1Candidates.Count == 0)
				return;

			var tier1Count = tier1Candidates.Count < MaxTargets ? tier1Candidates.Count : MaxTargets;
			var color = UsePlayerColor ? firedBy.OwnerColor() : BeamColor;
			var tier1Beams = Game.Renderer != null ? new List<(WPos From, WPos To)>(tier1Count) : null;
			var tier2Beams = Game.Renderer != null && SecondaryMaxTargets > 0 ? new List<(WPos From, WPos To)>() : null;

			// Capture tier-1 positions before inflicting damage so secondary dispersal originates reliably
			// even if a tier-1 hit kills its victim on the same tick.
			var visualLift = new WVec(0, 0, 512);
			var tier1Hits = new (Actor Actor, HitShape Shape, WPos Position)[tier1Count];
			for (var i = 0; i < tier1Count; i++)
			{
				var c = tier1Candidates[i];
				tier1Hits[i] = (c.Actor, c.Shape, c.Actor.CenterPosition);
				tier1Beams?.Add((pos + visualLift, tier1Hits[i].Position + visualLift));
			}

			for (var i = 0; i < tier1Count; i++)
				InflictDamage(tier1Hits[i].Actor, firedBy, tier1Hits[i].Shape, args);

			if (SecondaryMaxTargets > 0 && SecondaryDispersalRange.Length > 0 && SecondaryDamage > 0)
			{
				for (var i = 0; i < tier1Count; i++)
				{
					var originActor = tier1Hits[i].Actor;
					var originPos = tier1Hits[i].Position;
					var tier2Candidates = FindCandidates(world, originPos, SecondaryDispersalRange, firedBy, primaryTargetActor, originActor);
					var tier2Count = tier2Candidates.Count < SecondaryMaxTargets ? tier2Candidates.Count : SecondaryMaxTargets;
					for (var j = 0; j < tier2Count; j++)
					{
						var victim = tier2Candidates[j];
						tier2Beams?.Add((originPos + visualLift, victim.Actor.CenterPosition + visualLift));
						InflictScaledDamage(victim.Actor, firedBy, victim.Shape, args, SecondaryDamage);
					}
				}
			}

			if (Game.Renderer != null)
			{
				world.AddFrameEndTask(w =>
				{
					if (w.Disposing)
						return;

					if (tier1Beams != null)
						foreach (var (from, to) in tier1Beams)
							w.Add(new PrismBeamEffect(from, to, color, BeamWidth, BeamDuration));

					if (tier2Beams != null)
						foreach (var (from, to) in tier2Beams)
							w.Add(new PrismBeamEffect(from, to, color, SecondaryBeamWidth, SecondaryBeamDuration));
				});
			}
		}
	}
}

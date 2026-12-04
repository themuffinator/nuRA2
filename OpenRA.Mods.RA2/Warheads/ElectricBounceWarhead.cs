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
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Arcs secondary Tesla lightning bolts from the primary impact to nearby hostile targets (retail Elite Tesla Tank Electricbounce / TeslaFragment).")]
	public class ElectricBounceWarhead : DamageWarhead
	{
		[Desc("Maximum number of nearby targets struck by secondary electric bolts (retail Electricbounce ShrapnelCount = 2).")]
		public readonly int MaxTargets = 2;

		[Desc("Search radius around the primary impact for bounce targets (retail TeslaFragment Range = 3).")]
		public readonly WDist BounceRange = WDist.FromCells(3);

		[Desc("Width of each bounce electric bolt.")]
		public readonly WDist BoltWidth = new(12);

		[Desc("Duration in ticks of each bounce electric bolt.")]
		public readonly int BoltDuration = 5;

		[Desc("Colors of the bounce electric bolts.")]
		public readonly Color[] Colors =
		[
			Color.FromArgb(80, 80, 255),
			Color.FromArgb(80, 80, 255),
			Color.FromArgb(255, 255, 255)
		];

		[Desc("Distortion amplitude of the bounce electric bolts.")]
		public readonly int Distortion = 128;

		[Desc("Maximum arc angle of the bounce electric bolts.")]
		public readonly WAngle Angle = WAngle.FromDegrees(90);

		[Desc("Maximum segment length of the bounce electric bolts.")]
		public readonly WDist SegmentLength = new(320);

		[Desc("ZOffset of the bounce electric bolts.")]
		public readonly int ZOffset = 2047;

		[Desc("Sounds played when secondary bounce bolts arc to nearby targets.")]
		public readonly string[] BounceSounds = [];

		[Desc("Optional explosion image spawned on each bounced victim.")]
		public readonly string ImpactImage = "explosion";

		[SequenceReference(nameof(ImpactImage), allowNullImage: true)]
		[Desc("Optional explosion sequence spawned on each bounced victim.")]
		public readonly string ImpactSequence = null;

		[PaletteReference]
		[Desc("Palette for the optional impact explosion sequence.")]
		public readonly string ImpactPalette = "effect";

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid)
				return;

			DoImpact(target.CenterPosition, args.SourceActor, args);
		}

		protected override void DoImpact(WPos pos, Actor firedBy, WarheadArgs args)
		{
			if (firedBy == null || firedBy.Disposed || MaxTargets <= 0 || BounceRange.Length <= 0)
				return;

			var world = firedBy.World;
			var primaryTargetActor = args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null;

			var candidates = new List<(Actor Actor, HitShape Shape, long DistSq)>();
			foreach (var a in world.FindActorsInCircle(pos, BounceRange))
			{
				if (a == firedBy || a == primaryTargetActor || a.IsDead || a.Disposed || !a.IsInWorld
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
					candidates.Add((a, shape, (a.CenterPosition - pos).HorizontalLengthSquared));
			}

			if (candidates.Count == 0)
				return;

			candidates.Sort(static (x, y) =>
			{
				var cmp = x.DistSq.CompareTo(y.DistSq);
				return cmp != 0 ? cmp : x.Actor.ActorID.CompareTo(y.Actor.ActorID);
			});

			var count = candidates.Count < MaxTargets ? candidates.Count : MaxTargets;

			if (BounceSounds.Length > 0)
				Game.Sound.Play(SoundType.World, BounceSounds.Random(Game.CosmeticRandom), pos);

			if (Game.Renderer != null)
			{
				var visualLift = new WVec(0, 0, 384);
				var visualOrigin = pos + visualLift;
				var victimPositions = new WPos[count];
				for (var i = 0; i < count; i++)
					victimPositions[i] = candidates[i].Actor.CenterPosition;

				var impactImage = ImpactImage;
				var impactSequence = ImpactSequence;
				var impactPalette = ImpactPalette;
				world.AddFrameEndTask(w =>
				{
					if (w.Disposing)
						return;

					var hasImpactSprite = !string.IsNullOrEmpty(impactImage) && !string.IsNullOrEmpty(impactSequence)
						&& w.Map.Sequences.HasImage(impactImage) && w.Map.Sequences.HasSequence(impactImage, impactSequence);

					for (var i = 0; i < victimPositions.Length; i++)
					{
						w.Add(new ElectricBoltEffect(visualOrigin, victimPositions[i] + visualLift, Colors, BoltWidth, BoltDuration, Distortion, Angle, SegmentLength, ZOffset));
						if (hasImpactSprite)
							w.Add(new SpriteEffect(victimPositions[i], w, impactImage, impactSequence, impactPalette));
					}
				});
			}

			for (var i = 0; i < count; i++)
				InflictDamage(candidates[i].Actor, firedBy, candidates[i].Shape, args);
		}
	}
}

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

using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Attaches the firing actor as a parasite onto a compatible Parasiteable host (Terror Drone or Giant Squid).")]
	public class AttachParasiteWarhead : Warhead
	{
		[FieldLoader.Require]
		[Desc("Parasite category identifier (e.g. TerrorDrone, GiantSquid).")]
		public readonly string ParasiteType = null;

		[Desc("Damage inflicted to the host each tick interval.")]
		public readonly int DamagePerTick = 50;

		[Desc("Ticks between internal damage pulses.")]
		public readonly int DamageInterval = 25;

		[Desc("Movement speed percentage applied to the host while parasitized (0 for full stop).")]
		public readonly int SpeedModifier = 50;

		[Desc("If true, completely paralyzes the host (cannot move or attack while latched).")]
		public readonly bool Paralyze = false;

		[Desc("If true, the parasite emerges safely even if the host is destroyed by external damage.")]
		public readonly bool SurviveExternalKill = false;

		[Desc("Damage types used for periodic parasite damage.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		[Desc("Sound played each time the parasite damages the host.")]
		public readonly string TickSound = null;

		[Desc("Sprite effect image spawned on each damage tick.")]
		public readonly string TickEffectImage = null;

		[SequenceReference(nameof(TickEffectImage), allowNullImage: true)]
		public readonly string TickEffectSequence = null;

		[PaletteReference]
		public readonly string TickEffectPalette = "effect";

		[Desc("Optional continuous sprite image rendered over the parasitized host (e.g. Giant Squid tentacles).")]
		public readonly string OverlayImage = null;

		[SequenceReference(nameof(OverlayImage), allowNullImage: true)]
		public readonly string OverlaySequence = null;

		[SequenceReference(nameof(OverlayImage), allowNullImage: true)]
		[Desc("Optional one-shot attach/grab sequence played before looping OverlaySequence (retail sqdg.shp stage 0/1).")]
		public readonly string OverlayGrabSequence = null;

		[SequenceReference(nameof(OverlayImage), allowNullImage: true)]
		[Desc("Optional final sinking/pull sequence played once the host reaches critical hull health (retail sqdg.shp stage 3).")]
		public readonly string OverlayPullSequence = null;

		[PaletteReference(nameof(OverlayIsPlayerPalette))]
		public readonly string OverlayPalette = "effect";

		[Desc("If true, OverlayPalette is a player palette BaseName tinted to the parasite owner's faction color (retail SQDG AltPalette=yes).")]
		public readonly bool OverlayIsPlayerPalette = false;

		[Desc("If true, visually rocks the grappled voxel ship while the parasite squeezes it (retail Giant Squid Rocker effect).")]
		public readonly bool RockHost = false;

		[Desc("Optional directional one-shot sprite animation played when the parasite latches onto the host (retail SQDG_N..NW).")]
		public readonly string LaunchAnimImage = null;

		[SequenceReference(nameof(LaunchAnimImage), allowNullImage: true)]
		public readonly string LaunchAnimSequence = null;

		[PaletteReference]
		public readonly string LaunchAnimPalette = "effect";

		[Desc("Fallback radius when impacting a position instead of a direct actor target.")]
		public readonly WDist Range = new(256);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.IsDead || firedBy.Disposed || !firedBy.IsInWorld || target.Type == TargetType.Invalid)
				return;

			var scaledDamage = Util.ApplyPercentageModifiers(DamagePerTick, args.DamageModifiers);

			if (target.Type == TargetType.Actor)
			{
				TryAttach(target.Actor, firedBy, scaledDamage);
				return;
			}

			foreach (var victim in firedBy.World.FindActorsInCircle(target.CenterPosition, Range))
				if (TryAttach(victim, firedBy, scaledDamage))
					return;
		}

		bool TryAttach(Actor victim, Actor firedBy, int scaledDamage)
		{
			if (victim == null || victim == firedBy || victim.IsDead || victim.Disposed || !victim.IsInWorld)
				return false;

			if (!IsValidAgainst(victim, firedBy))
				return false;

			var parasiteable = victim.TraitsImplementing<Parasiteable>()
				.FirstEnabledConditionalTraitOrDefault();

			if (parasiteable == null)
				return false;

			var attackDelta = victim.CenterPosition - firedBy.CenterPosition;
			var launchFacing = attackDelta.HorizontalLengthSquared != 0
				? attackDelta.Yaw
				: (firedBy.TraitOrDefault<IFacing>()?.Facing ?? WAngle.Zero);

			var attached = parasiteable.AttachParasite(
				firedBy,
				ParasiteType,
				scaledDamage,
				DamageInterval,
				SpeedModifier,
				Paralyze,
				SurviveExternalKill,
				DamageTypes,
				TickSound,
				TickEffectImage,
				TickEffectSequence,
				TickEffectPalette,
				OverlayImage,
				OverlaySequence,
				OverlayPalette,
				OverlayGrabSequence,
				OverlayPullSequence,
				OverlayIsPlayerPalette,
				RockHost);

			if (attached && Game.Renderer != null && !string.IsNullOrEmpty(LaunchAnimImage) && !string.IsNullOrEmpty(LaunchAnimSequence)
				&& victim.World.Map.Sequences.HasImage(LaunchAnimImage)
				&& victim.World.Map.Sequences.HasSequence(LaunchAnimImage, LaunchAnimSequence))
			{
				var pos = victim.CenterPosition;
				var img = LaunchAnimImage;
				var seq = LaunchAnimSequence;
				var pal = LaunchAnimPalette ?? "effect";
				victim.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(pos, launchFacing, w, img, seq, pal));
				});
			}

			return attached;
		}
	}
}

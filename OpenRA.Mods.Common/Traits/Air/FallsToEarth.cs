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

using System.Collections.Immutable;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Causes aircraft husks that are spawned in the air to crash to the ground.")]
	public class FallsToEarthInfo : TraitInfo, IRulesetLoaded, Requires<AircraftInfo>
	{
		[WeaponReference]
		[Desc("Explosion weapon that triggers when hitting ground.")]
		public readonly string Explosion = "UnitExplode";

		[WeaponReference]
		[Desc("Optional weapon triggered periodically in mid-air while crashing (e.g., hull fireballs).")]
		public readonly string CrashExplosion = null;

		[Desc("Ticks between periodic mid-air CrashExplosion triggers (0 disables).")]
		public readonly int CrashExplosionInterval = 0;

		[Desc("Maximum horizontal offset radius for periodic mid-air CrashExplosion triggers.")]
		public readonly WDist CrashExplosionRadius = WDist.Zero;

		[Desc("Vertical offset added to periodic mid-air CrashExplosion triggers.")]
		public readonly WDist CrashExplosionZOffset = WDist.Zero;

		[Desc("Limit the maximum spin (in angle units per tick) that can be achieved while crashing.",
			"0 disables spinning. Leave undefined for no limit.")]
		public readonly WAngle? MaximumSpinSpeed = null;

		[Desc("Target body pitch angle while crashing (negative pitches nose downward for voxels).")]
		public readonly WAngle TargetPitch = WAngle.Zero;

		[Desc("Pitch step per tick toward TargetPitch while crashing.")]
		public readonly WAngle PitchSpeed = WAngle.Zero;

		[Desc("Target body roll/bank angle while crashing.")]
		public readonly WAngle TargetRoll = WAngle.Zero;

		[Desc("Roll step per tick toward TargetRoll while crashing.")]
		public readonly WAngle RollSpeed = WAngle.Zero;

		[Desc("Deterministically randomize the roll tilt direction left or right.")]
		public readonly bool RandomizeRollDirection = false;

		[Desc("Does the aircraft (husk) move forward at aircraft speed?")]
		public readonly bool Moves = false;

		[Desc("Velocity (per tick) at which aircraft falls to ground.")]
		public readonly WDist Velocity = new(43);

		[Desc("One-shot crash sound(s) played once when the aircraft begins falling.")]
		public readonly ImmutableArray<string> CrashSounds = [];

		public WeaponInfo ExplosionWeapon { get; private set; }
		public WeaponInfo CrashExplosionWeapon { get; private set; }

		public override object Create(ActorInitializer init) { return new FallsToEarth(init, this); }
		public void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (!string.IsNullOrEmpty(Explosion))
			{
				var weaponToLower = Explosion.ToLowerInvariant();
				if (!rules.Weapons.TryGetValue(weaponToLower, out var weapon))
					throw new YamlException($"Weapons Ruleset does not contain an entry '{weaponToLower}'");

				ExplosionWeapon = weapon;
			}

			if (!string.IsNullOrEmpty(CrashExplosion))
			{
				var crashWeaponToLower = CrashExplosion.ToLowerInvariant();
				if (!rules.Weapons.TryGetValue(crashWeaponToLower, out var crashWeapon))
					throw new YamlException($"Weapons Ruleset does not contain an entry '{crashWeaponToLower}'");

				CrashExplosionWeapon = crashWeapon;
			}
		}
	}

	public class FallsToEarth : IEffectiveOwner, INotifyCreated
	{
		readonly FallsToEarthInfo info;
		readonly Player effectiveOwner;

		public FallsToEarth(ActorInitializer init, FallsToEarthInfo info)
		{
			this.info = info;
			effectiveOwner = init.GetValue<EffectiveOwnerInit, Player>(info, init.Self.Owner);
		}

		// We return init.Self.Owner if there's no effective owner
		bool IEffectiveOwner.Disguised => true;
		Player IEffectiveOwner.Owner => effectiveOwner;

		void INotifyCreated.Created(Actor self)
		{
			self.QueueActivity(false, new FallToEarth(self, info));
		}
	}
}

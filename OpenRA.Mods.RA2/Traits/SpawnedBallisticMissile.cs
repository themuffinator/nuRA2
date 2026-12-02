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

using System;
using System.Linq;
using OpenRA.Activities;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Drives an interceptable ballistic missile actor (V3 Rocket, Dreadnought Missile) from launch to target detonation, crediting parent XP.")]
	public class SpawnedBallisticMissileInfo : TraitInfo, Requires<AircraftInfo>
	{
		[Desc("Horizontal speed in WDist units per tick.")]
		public readonly int Speed = 256;

		[Desc("Peak cruise altitude above the higher of start/target terrain.")]
		public readonly int CruiseAltitude = 4608;

		[Desc("Ticks spent climbing before pitching toward the target.")]
		public readonly int ClimbTicks = 12;

		[Desc("Smoke trail sprite image.")]
		public readonly string TrailImage = "smokey2";

		[SequenceReference(nameof(TrailImage), allowNullImage: true)]
		public readonly string TrailSequence = "idle";

		[PaletteReference]
		public readonly string TrailPalette = "effect";

		[Desc("Ticks between smoke trail puffs.")]
		public readonly int TrailInterval = 2;

		public override object Create(ActorInitializer init) { return new SpawnedBallisticMissile(this); }
	}

	public class SpawnedBallisticMissile
	{
		public readonly SpawnedBallisticMissileInfo Info;
		public Actor Parent { get; private set; }
		public bool Detonated { get; private set; }

		public SpawnedBallisticMissile(SpawnedBallisticMissileInfo info)
		{
			Info = info;
		}

		public void Launch(Actor self, Actor parent, WPos startPos, WPos targetPos, WeaponInfo impactWeapon)
		{
			Launch(self, parent, startPos, targetPos, impactWeapon, null);
		}

		public void Launch(Actor self, Actor parent, WPos startPos, WPos targetPos, WeaponInfo impactWeapon, int[] launchModifiers)
		{
			Parent = parent;
			self.QueueActivity(false, new BallisticMissileFlight(self, this, parent, startPos, targetPos, impactWeapon, launchModifiers));
		}

		sealed class BallisticMissileFlight : Activity
		{
			readonly SpawnedBallisticMissile trait;
			readonly Aircraft aircraft;
			readonly TemporalErasable temporal;
			readonly Actor parent;
			readonly WPos startPos;
			readonly WPos targetPos;
			readonly WeaponInfo impactWeapon;
			readonly int[] launchModifiers;
			readonly int totalTicks;
			readonly int peakZ;
			readonly WAngle flightYaw;
			readonly int trailInterval;

			int elapsedTicks;
			int trailTicks;

			public BallisticMissileFlight(
				Actor self,
				SpawnedBallisticMissile trait,
				Actor parent,
				WPos startPos,
				WPos targetPos,
				WeaponInfo impactWeapon,
				int[] launchModifiers)
			{
				this.trait = trait;
				aircraft = self.Trait<Aircraft>();
				temporal = self.TraitOrDefault<TemporalErasable>();
				this.parent = parent;
				this.startPos = startPos;
				this.targetPos = targetPos;
				this.impactWeapon = impactWeapon;
				this.launchModifiers = launchModifiers;
				IsInterruptible = false;

				var horizontalDist = (targetPos - startPos).HorizontalLength;
				var speed = Math.Max(32, trait.Info.Speed);
				totalTicks = Math.Max(trait.Info.ClimbTicks + 6, horizontalDist / speed + trait.Info.ClimbTicks);
				peakZ = Math.Max(startPos.Z, targetPos.Z) + trait.Info.CruiseAltitude;
				flightYaw = (targetPos - startPos).HorizontalLengthSquared > 0
					? (targetPos - startPos).Yaw
					: WAngle.Zero;
				trailInterval = Math.Max(1, trait.Info.TrailInterval);
			}

			public override bool Tick(Actor self)
			{
				if (self.IsDead || self.Disposed)
					return true;

				if (temporal != null && temporal.IsFrozen)
					return false;

				elapsedTicks++;

				if (elapsedTicks >= totalTicks)
				{
					Detonate(self);
					return true;
				}

				// Smooth parabolic ballistic arc: climb, cruise over mid-flight, dive into target
				var num = elapsedTicks;
				var den = totalTicks;
				var x = startPos.X + (int)((long)(targetPos.X - startPos.X) * num / den);
				var y = startPos.Y + (int)((long)(targetPos.Y - startPos.Y) * num / den);

				// Parabolic height curve: 4 * t * (1 - t) scaled to peakZ above linear baseline
				var baseZ = startPos.Z + (int)((long)(targetPos.Z - startPos.Z) * num / den);
				var arcHeight = (int)(4L * num * (den - num) * trait.Info.CruiseAltitude / ((long)den * den));
				var z = Math.Min(peakZ, baseZ + Math.Max(256, arcHeight));

				var nextPos = new WPos(x, y, z);
				aircraft.Facing = flightYaw;
				aircraft.SetCenterPosition(self, nextPos);

				if (Game.Renderer != null && !string.IsNullOrEmpty(trait.Info.TrailImage) && !string.IsNullOrEmpty(trait.Info.TrailSequence)
					&& ++trailTicks >= trailInterval)
				{
					trailTicks = 0;
					var pos = nextPos;
					if (self.World.Map.Sequences.Images.Contains(trait.Info.TrailImage)
						&& self.World.Map.Sequences.HasSequence(trait.Info.TrailImage, trait.Info.TrailSequence))
						self.World.AddFrameEndTask(w =>
						{
							if (!w.Disposing)
								w.Add(new SpriteEffect(pos, w, trait.Info.TrailImage, trait.Info.TrailSequence, trait.Info.TrailPalette));
						});
				}

				return false;
			}

			void Detonate(Actor self)
			{
				if (trait.Detonated || self.World.Disposing)
					return;

				trait.Detonated = true;

				// Only credit parent when it still belongs to the same owner (prevents mind-controlled launchers flipping AffectsRelationships)
				var source = parent != null && !parent.Disposed && parent.Owner == self.Owner ? parent : self;
				var modifiers = launchModifiers ?? source.TraitsImplementing<IFirepowerModifier>()
					.Select(m => m.GetFirepowerModifier())
					.ToArray();

				var target = Target.FromPos(targetPos);
				var args = new WarheadArgs
				{
					Weapon = impactWeapon,
					Source = startPos,
					SourceActor = source,
					WeaponTarget = target,
					ImpactPosition = targetPos,
					DamageModifiers = modifiers
				};

				impactWeapon.Impact(target, args);

				self.World.AddFrameEndTask(w =>
				{
					if (!self.Disposed)
						self.Dispose();
				});
			}
		}
	}
}

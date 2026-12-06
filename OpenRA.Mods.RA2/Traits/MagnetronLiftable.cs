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
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public enum MagnetronLiftPhase
	{
		None = 0,
		Lifting = 1,
		Pulling = 2,
		Falling = 3
	}

	[Desc("Allows a ground vehicle or mechanical naval vessel to be telekinetically lifted, pulled through the air,",
		"and dropped as a kinetic bomb or drowned in water by a Yuri Magnetron (retail IsLocomotor + Jumpjet piggyback parity).")]
	public sealed class MagnetronLiftableInfo : ConditionalTraitInfo
	{
		[Desc("Whether this actor can be lifted by a Magnetron (false for Organic=yes units like Dolphins and Giant Squids).")]
		public readonly bool CanBeLifted = true;

		[GrantedConditionReference]
		[Desc("Condition granted while this actor is levitated or falling from a Magnetron beam.")]
		public readonly string LiftedCondition = "magnetron-lifted";

		[Desc("Cruise altitude above terrain/bridge surface in world units (retail default JumpjetHeight = 500 leptons).")]
		public readonly WDist LiftAltitude = new(2560);

		[Desc("Vertical climb speed per tick while rising (retail JumpjetClimb = 5.0 leptons/frame).")]
		public readonly int ClimbSpeed = 80;

		[Desc("Maximum horizontal pull speed per tick toward the Magnetron (retail JumpjetSpeed = 14).")]
		public readonly int PullSpeed = 140;

		[Desc("Horizontal pull acceleration per tick (retail JumpjetAccel = 2.0).")]
		public readonly int PullAcceleration = 14;

		[Desc("Hull turn speed while pulled through the air (retail JumpjetTurnRate).")]
		public readonly WAngle PullTurnSpeed = new(24);

		[Desc("Horizontal distance from the Magnetron at which arrival triggers automatic release (retail 20 leptons).")]
		public readonly WDist ArrivalDistance = new(128);

		[Desc("Initial downward fall velocity per tick upon release (retail JumpjetCrash = 5.0).")]
		public readonly int InitialFallSpeed = 80;

		[Desc("Downward gravity acceleration per tick while falling (retail +1.0 lepton/frame^2).")]
		public readonly int FallGravity = 16;

		[Desc("Percentage of current HP dealt as falling crash damage when slamming onto vehicles/buildings/impassable terrain",
			"(retail CurrentStrengthDamage=yes, FallingDamageMultiplier=1.0 -> 100%).")]
		public readonly int FallingDamageMultiplier = 100;

		[Desc("Splash radius of the kinetic crash impact (retail Crush warhead CellSpread = 0.5).")]
		public readonly WDist CrashSpread = new(512);

		[Desc("Damage types applied to ground objects crushed by a falling vehicle.")]
		public readonly BitSet<DamageType> CrashDamageTypes = new("ExplosionDeath");

		[Desc("Death types applied to the falling vehicle itself when crashing on impact.")]
		public readonly BitSet<DamageType> CrashDeathTypes = new("ExplosionDeath");

		[Desc("Death types applied when a dropped non-naval/non-amphibious vehicle drowns in water.")]
		public readonly BitSet<DamageType> WaterDrownDeathTypes = new("WaterDrown");

		[Desc("Death types applied to infantry squished underneath a falling vehicle.")]
		public readonly BitSet<DamageType> SquishDeathTypes = new("CrushDeath");

		[Desc("Sound played when infantry are squished by a falling vehicle.")]
		public readonly string SquishSound = "igencrua.wav";

		[Desc("Sound played when a dropped vehicle sinks into water.")]
		public readonly string WaterSinkSound = "gnavsina.wav";

		[Desc("Sprite image for the water splash effect when drowning.")]
		public readonly string WaterSplashImage = "explosion";

		[SequenceReference(nameof(WaterSplashImage), allowNullImage: true)]
		[Desc("Sprite sequence for the water splash effect when drowning.")]
		public readonly string WaterSplashSequence = "large_watersplash";

		[PaletteReference]
		[Desc("Palette for the water splash effect.")]
		public readonly string WaterSplashPalette = "effect";

		[Desc("Sprite image for the kinetic bomb impact explosion.")]
		public readonly string CrashExplosionImage = "explosion";

		[SequenceReference(nameof(CrashExplosionImage), allowNullImage: true)]
		[Desc("Sprite sequence for the kinetic bomb impact explosion.")]
		public readonly string CrashExplosionSequence = "medium_clsn";

		[PaletteReference]
		[Desc("Palette for the kinetic bomb impact explosion.")]
		public readonly string CrashExplosionPalette = "effect";

		public override object Create(ActorInitializer init) => new MagnetronLiftable(init.Self, this);
	}

	public sealed class MagnetronLiftable : ConditionalTrait<MagnetronLiftableInfo>,
		ITick, INotifyKilled, INotifyActorDisposing, ISync
	{
		static readonly Damage ProbeDamage = new(1);

		readonly Actor self;
		Mobile mobile;
		IHealth health;
		TemporalErasable temporal;
		Parasiteable parasiteable;
		Harvester harvester;
		MagnetronController ownMagnetronController;

		int liftedConditionToken = Actor.InvalidConditionToken;
		bool influenceRemoved;

		[VerifySync]
		public MagnetronLiftPhase Phase { get; private set; }

		[VerifySync]
		public Actor Controller { get; private set; }

		[VerifySync]
		public Actor Dropper { get; private set; }

		[VerifySync]
		int horizontalSpeed;

		[VerifySync]
		int fallVelocity;

		[VerifySync]
		int wobbleTick;

		[VerifySync]
		bool fallingStartedAboveBridge;

		public bool IsLiftedOrFalling => Phase != MagnetronLiftPhase.None;

		public MagnetronLiftable(Actor self, MagnetronLiftableInfo info)
			: base(info)
		{
			this.self = self;
		}

		protected override void Created(Actor self)
		{
			mobile = self.TraitOrDefault<Mobile>();
			health = self.TraitOrDefault<IHealth>();
			temporal = self.TraitOrDefault<TemporalErasable>();
			parasiteable = self.TraitOrDefault<Parasiteable>();
			harvester = self.TraitOrDefault<Harvester>();
			ownMagnetronController = self.TraitOrDefault<MagnetronController>();
			base.Created(self);
		}

		public bool CanBeLiftedBy(Actor self, Actor firer)
		{
			if (!Info.CanBeLifted || IsTraitDisabled)
				return false;

			if (self == null || self.IsDead || self.Disposed || !self.IsInWorld)
				return false;

			if (firer == null || firer.IsDead || firer.Disposed || !firer.IsInWorld || firer == self)
				return false;

			// Retail BulletClass::Detonate (0x4695BF): already lifted/falling units cannot be grabbed by another Magnetron.
			if (Phase != MagnetronLiftPhase.None)
				return false;

			// Retail BulletClass::Detonate (0x4694EB / 0x469516): a lifted Magnetron cannot lift another unit.
			var firerLift = firer.TraitOrDefault<MagnetronLiftable>();
			if (firerLift != null && firerLift.IsLiftedOrFalling)
				return false;

			// Retail TechnoClass::CanFire (0x6FBAB5): Chrono-frozen units cannot be lifted.
			if (temporal != null && temporal.IsFrozen)
				return false;

			// Retail BulletClass::Detonate (0x469581): Iron-Curtained / invulnerable units cannot be lifted.
			foreach (var mod in self.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(firer, ProbeDamage) <= 0)
					return false;

			// Retail TechnoClass::CanFire (0x6FBA45): Harvesters currently unloading at a refinery cannot be lifted.
			if (harvester != null && self.CurrentActivity != null
				&& self.CurrentActivity.ActivitiesImplementing<GenericDockSequence>().Any())
				return false;

			if (mobile == null || mobile.IsImmovable || mobile.IsTraitDisabled)
				return false;

			return true;
		}

		public bool BeginLift(Actor self, Actor controller)
		{
			if (!CanBeLiftedBy(self, controller))
				return false;

			// Retail TechnoClass::InflictLocomotor (0x70F675): lifting a Magnetron that is currently holding another unit
			// immediately forces that Magnetron to drop its target.
			if (ownMagnetronController != null && ownMagnetronController.IsHoldingTarget)
				ownMagnetronController.ReleaseTarget(self);

			// Retail YR v1.001: lifting a ship grappled by a Giant Squid causes the Squid to release cleanly.
			if (parasiteable != null && parasiteable.IsParasitized
				&& string.Equals(parasiteable.ParasiteType, "GiantSquid", StringComparison.OrdinalIgnoreCase))
				parasiteable.PurgeParasite(false, controller);

			self.CancelActivity();

			if (!influenceRemoved && mobile != null)
			{
				mobile.RemoveInfluence();
				influenceRemoved = true;
			}

			Controller = controller;
			Dropper = controller;
			Phase = MagnetronLiftPhase.Lifting;
			horizontalSpeed = 0;
			fallVelocity = 0;
			wobbleTick = 0;
			fallingStartedAboveBridge = false;

			if (liftedConditionToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.LiftedCondition))
				liftedConditionToken = self.GrantCondition(Info.LiftedCondition);

			return true;
		}

		public void BeginDrop(Actor self)
		{
			if (Phase == MagnetronLiftPhase.None || Phase == MagnetronLiftPhase.Falling)
				return;

			Controller = null;

			var surfaceZ = GetSurfaceAltitude(self.World, self.CenterPosition, out var onBridge);
			if (self.CenterPosition.Z <= surfaceZ)
			{
				// Released before leaving the ground: safely restore ground control immediately.
				ResolveLanding(self, ResolveLandingCell(self.World, self.CenterPosition, onBridge));
				return;
			}

			Phase = MagnetronLiftPhase.Falling;
			horizontalSpeed = 0;
			fallVelocity = Info.InitialFallSpeed;
			fallingStartedAboveBridge = onBridge && self.CenterPosition.Z >= surfaceZ;
		}

		void ITick.Tick(Actor self)
		{
			if (Phase == MagnetronLiftPhase.None)
				return;

			if (self.IsDead || self.Disposed || !self.IsInWorld || mobile == null)
			{
				CleanupState(self);
				return;
			}

			// Pause physics while Chrono-frozen mid-air (retail TemporalTargetingMe freezes locomotion).
			if (temporal != null && temporal.IsFrozen)
				return;

			// Keep lifted/falling actors locked out of normal movement/attack activities.
			if (self.CurrentActivity != null)
				self.CancelActivity();

			if (Phase == MagnetronLiftPhase.Lifting || Phase == MagnetronLiftPhase.Pulling)
			{
				TickHoldAndPull(self);
			}
			else if (Phase == MagnetronLiftPhase.Falling)
			{
				TickFalling(self);
			}
		}

		void TickHoldAndPull(Actor self)
		{
			if (Controller == null || Controller.IsDead || Controller.Disposed || !Controller.IsInWorld)
			{
				BeginDrop(self);
				return;
			}

			var controllerTrait = Controller.TraitOrDefault<MagnetronController>();
			if (controllerTrait == null || controllerTrait.HeldTarget != self)
			{
				BeginDrop(self);
				return;
			}

			var world = self.World;
			var pos = self.CenterPosition;
			var surfaceZ = GetSurfaceAltitude(world, pos, out _);
			var currentHeight = pos.Z - surfaceZ;
			var targetAltitude = Info.LiftAltitude.Length;

			// 1. Vertical climb toward cruise altitude + subtle deterministic hover bob once airborne.
			int nextZ;
			if (currentHeight < targetAltitude)
			{
				var stepZ = Math.Min(Info.ClimbSpeed, targetAltitude - currentHeight);
				nextZ = pos.Z + stepZ;
			}
			else
			{
				wobbleTick++;
				var bobOffset = new WAngle(wobbleTick * 16).Sin() * 48 / 1024;
				var desiredZ = surfaceZ + targetAltitude + bobOffset;
				var diffZ = desiredZ - pos.Z;
				nextZ = pos.Z + Math.Clamp(diffZ, -Info.ClimbSpeed, Info.ClimbSpeed);
			}

			// 2. Retail JumpjetLocomotionClass (0x54B8F5): horizontal pull begins once height >= LiftAltitude / 4.
			var nextX = pos.X;
			var nextY = pos.Y;
			var delta = Controller.CenterPosition - pos;
			var horizDist = delta.HorizontalLength;

			if (nextZ - surfaceZ >= targetAltitude / 4)
			{
				Phase = MagnetronLiftPhase.Pulling;

				// Retail JumpjetLocomotionClass (0x54BE93): arriving within ArrivalDistance releases and drops the target.
				if (horizDist <= Info.ArrivalDistance.Length)
				{
					mobile.SetCenterPosition(self, new WPos(Controller.CenterPosition.X, Controller.CenterPosition.Y, nextZ));
					mobile.SetTerrainRampOrientation(WRot.None);
					controllerTrait.ReleaseTarget(Controller, clearAttackOrder: true);
					return;
				}

				horizontalSpeed = Math.Min(Info.PullSpeed, horizontalSpeed + Info.PullAcceleration);
				var moveDist = Math.Min(horizontalSpeed, horizDist);
				if (horizDist > 0 && moveDist > 0)
				{
					nextX = pos.X + (int)((long)delta.X * moveDist / horizDist);
					nextY = pos.Y + (int)((long)delta.Y * moveDist / horizDist);

					var desiredFacing = delta.Yaw;
					mobile.Facing = Util.TickFacing(mobile.Facing, desiredFacing, Info.PullTurnSpeed);
				}
			}

			// Keep target inside playable map bounds.
			var nextPos = new WPos(nextX, nextY, nextZ);
			var nextCell = world.Map.CellContaining(nextPos);
			if (!world.Map.Contains(nextCell))
			{
				nextPos = new WPos(pos.X, pos.Y, nextZ);
			}

			mobile.SetCenterPosition(self, nextPos);
			mobile.SetTerrainRampOrientation(WRot.None);

			// Re-check arrival after stepping horizontally.
			var postDist = (Controller.CenterPosition - nextPos).HorizontalLength;
			if (Phase == MagnetronLiftPhase.Pulling && postDist <= Info.ArrivalDistance.Length)
				controllerTrait.ReleaseTarget(Controller, clearAttackOrder: true);
		}

		void TickFalling(Actor self)
		{
			var world = self.World;
			var pos = self.CenterPosition;
			var surfaceZ = GetSurfaceAltitude(world, pos, out var hasPassableBridge);

			// Retail JumpjetLocomotionClass (0x54C81F): downward fall accelerates by +1.0 lepton/frame^2.
			var nextZ = pos.Z - fallVelocity;
			fallVelocity += Info.FallGravity;

			if (nextZ <= surfaceZ)
			{
				var landPos = new WPos(pos.X, pos.Y, surfaceZ);
				mobile.SetCenterPosition(self, landPos);
				var landOnBridge = hasPassableBridge && (fallingStartedAboveBridge || pos.Z >= surfaceZ);
				var landingCell = ResolveLandingCell(world, landPos, landOnBridge);
				ResolveLanding(self, landingCell);
				return;
			}

			mobile.SetCenterPosition(self, new WPos(pos.X, pos.Y, nextZ));
			mobile.SetTerrainRampOrientation(WRot.None);
		}

		int GetSurfaceAltitude(World world, WPos pos, out bool hasPassableBridge)
		{
			hasPassableBridge = false;
			var cell = world.Map.CellContaining(pos);
			if (!world.Map.Contains(cell))
				return 0;

			var groundZ = world.Map.CenterOfCell(cell).Z;

			// Retail YR v1.001 high bridge parity: check elevated bridge deck layer above ground/water.
			var customLayers = world.GetCustomMovementLayers();
			var bridgeLayer = customLayers.Length > CustomMovementLayerType.ElevatedBridge
				? customLayers[CustomMovementLayerType.ElevatedBridge]
				: null;

			if (bridgeLayer != null)
			{
				var bridgeCell = new CPos(cell.X, cell.Y, CustomMovementLayerType.ElevatedBridge);
				if (bridgeLayer.EnabledForLocomotor(mobile.Locomotor.Info)
					&& mobile.CanEnterCell(bridgeCell, ignoreActor: self, check: BlockedByActor.None))
				{
					var bridgeZ = bridgeLayer.CenterOfCell(bridgeCell).Z;
					if (bridgeZ > groundZ)
					{
						hasPassableBridge = true;
						return bridgeZ;
					}
				}
			}

			return groundZ;
		}

		CPos ResolveLandingCell(World world, WPos pos, bool preferBridge)
		{
			var cell = world.Map.CellContaining(pos);
			if (preferBridge)
			{
				var bridgeCell = new CPos(cell.X, cell.Y, CustomMovementLayerType.ElevatedBridge);
				if (mobile != null && mobile.CanEnterCell(bridgeCell, ignoreActor: self, check: BlockedByActor.None))
					return bridgeCell;
			}

			return cell;
		}

		void ResolveLanding(Actor self, CPos landingCell)
		{
			var world = self.World;
			var killer = ResolveKiller(self);
			var landingPos = landingCell.Layer == 0
				? world.Map.CenterOfCell(landingCell)
				: (world.GetCustomMovementLayers()[landingCell.Layer]?.CenterOfCell(landingCell) ?? world.Map.CenterOfCell(landingCell));

			var willCrash = false;

			// 1. Retail JumpjetLocomotionClass (0x54C9BE..0x54CAF6): inspect actors occupying the landing cell.
			var occupants = world.ActorMap.GetActorsAt(landingCell).ToArray();
			for (var i = 0; i < occupants.Length; i++)
			{
				var occ = occupants[i];
				if (occ == self || occ.IsDead || occ.Disposed || !occ.IsInWorld)
					continue;

				var targetTypes = occ.GetEnabledTargetTypes();

				// Skip airborne aircraft flying overhead.
				if (targetTypes.Contains("Air") && world.Map.DistanceAboveTerrain(occ.CenterPosition).Length > 512)
					continue;

				// Infantry on the landing cell are squished (credited to the Magnetron) without crashing the falling vehicle.
				if (targetTypes.Contains("Infantry"))
				{
					SquishInfantry(occ, killer);
					continue;
				}

				// Landing on another vehicle, ship, building, or wall triggers a kinetic bomb crash.
				if (targetTypes.Contains("Vehicle") || targetTypes.Contains("Water")
					|| targetTypes.Contains("Structure") || targetTypes.Contains("Wall")
					|| occ.Info.HasTraitInfo<BuildingInfo>())
				{
					willCrash = true;
				}
			}

			// 2. Check terrain passability for this unit's locomotor (0x54CAF6..0x54CC8F).
			var terrainPassable = world.Map.Contains(landingCell)
				&& mobile.CanEnterCell(landingCell, ignoreActor: self, check: BlockedByActor.None);

			if (!terrainPassable)
			{
				var isWater = landingCell.Layer == 0
					&& world.Map.Contains(landingCell)
					&& world.Map.GetTerrainInfo(landingCell).Type == "Water";

				// Retail 0x54CBC1: non-naval/non-amphibious vehicles dropped into impassable water sink/drown without exploding.
				if (isWater && !willCrash)
				{
					CleanupState(self);
					SpawnWaterSinkEffect(world, self, landingPos);
					self.Kill(killer, Info.WaterDrownDeathTypes);
					return;
				}

				// Impassable land/cliff/rock/wall or naval ship dropped onto land -> kinetic bomb crash!
				willCrash = true;
			}

			// 3. Retail UnitClass::Event 0x117C (0x745039..0x7451BE): Kinetic bomb crash!
			if (willCrash)
			{
				var baseHp = health != null ? health.HP : 0;
				var fallingDamage = Math.Max(1, baseHp * Info.FallingDamageMultiplier / 100);

				CleanupState(self);
				ApplyFallingCrushDamage(world, self, killer, landingCell, landingPos, fallingDamage);
				SpawnCrashExplosionEffect(world, landingPos);
				self.Kill(killer, Info.CrashDeathTypes);
				return;
			}

			// 4. Safe landing on empty passable ground / bridge / passable water: ZERO damage!
			var prevFrom = mobile.FromCell;
			var prevTo = mobile.ToCell;
			CleanupState(self);
			mobile.SetPosition(self, landingCell);
			if (prevFrom == landingCell && prevTo == landingCell)
				mobile.AddInfluence();
		}

		Actor ResolveKiller(Actor self)
		{
			if (Dropper != null && !Dropper.Disposed)
				return Dropper;

			return self;
		}

		void SquishInfantry(Actor infantry, Actor killer)
		{
			if (infantry.IsDead || infantry.Disposed)
				return;

			// Respect Iron Curtain / invulnerability on infantry (e.g. Force Shield? Infantry aren't FS-eligible, check anyway).
			foreach (var mod in infantry.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(killer, ProbeDamage) <= 0)
					return;

			if (!string.IsNullOrEmpty(Info.SquishSound))
				Game.Sound.Play(SoundType.World, Info.SquishSound, infantry.CenterPosition);

			infantry.Kill(killer, Info.SquishDeathTypes);
		}

		void ApplyFallingCrushDamage(World world, Actor self, Actor killer, CPos landingCell, WPos landingPos, int damage)
		{
			var hitActors = new HashSet<Actor>();

			foreach (var a in world.ActorMap.GetActorsAt(landingCell))
				hitActors.Add(a);

			foreach (var a in world.FindActorsInCircle(landingPos, Info.CrashSpread))
				hitActors.Add(a);

			foreach (var victim in hitActors)
			{
				if (victim == self || victim.IsDead || victim.Disposed || !victim.IsInWorld)
					continue;

				if (victim.GetEnabledTargetTypes().Contains("Air")
					&& world.Map.DistanceAboveTerrain(victim.CenterPosition).Length > 512)
					continue;

				victim.InflictDamage(killer, new Damage(damage, Info.CrashDamageTypes));
			}
		}

		void SpawnWaterSinkEffect(World world, Actor victim, WPos destPos)
		{
			if (Game.Renderer == null)
				return;

			var renderVoxels = victim.TraitOrDefault<RenderVoxels>();
			if (renderVoxels != null)
			{
				var facing = victim.TraitOrDefault<IFacing>();
				var bodyOrientation = victim.TraitOrDefault<BodyOrientation>();
				var yaw = facing?.Facing ?? victim.Orientation.Yaw;
				var rvInfo = renderVoxels.Info;
				var image = renderVoxels.Image ?? victim.Info.Name;
				var paletteName = rvInfo.Palette ?? rvInfo.PlayerPalette + victim.Owner.InternalName;
				var normalsPalette = rvInfo.NormalsPalette ?? "normals";
				var shadowPalette = rvInfo.ShadowPalette ?? "shadow";
				var scale = rvInfo.Scale;
				var cameraPitch = bodyOrientation?.CameraPitch ?? new WAngle(85);
				var rollSign = (victim.ActorID & 1) == 0 ? 1 : -1;
				var pitchSign = (victim.ActorID & 2) == 0 ? 1 : -1;

				world.AddFrameEndTask(w => w.Add(new SinkingShipEffect(
					w,
					destPos,
					yaw,
					image,
					"idle",
					paletteName,
					normalsPalette,
					shadowPalette,
					scale,
					cameraPitch,
					rvInfo.LightPitch,
					rvInfo.LightYaw,
					rvInfo.LightAmbientColor,
					rvInfo.LightDiffuseColor,
					42,
					-112 * pitchSign,
					96 * rollSign,
					480,
					Info.WaterSinkSound,
					Info.WaterSplashImage,
					Info.WaterSplashSequence,
					Info.WaterSplashPalette,
					12)));
				return;
			}

			if (!string.IsNullOrEmpty(Info.WaterSinkSound))
				Game.Sound.Play(SoundType.World, Info.WaterSinkSound, destPos);

			if (!string.IsNullOrEmpty(Info.WaterSplashImage) && !string.IsNullOrEmpty(Info.WaterSplashSequence)
				&& world.Map.Sequences.Images.Contains(Info.WaterSplashImage)
				&& world.Map.Sequences.HasSequence(Info.WaterSplashImage, Info.WaterSplashSequence))
				world.AddFrameEndTask(w => w.Add(new SpriteEffect(destPos, w, Info.WaterSplashImage, Info.WaterSplashSequence, Info.WaterSplashPalette)));
		}

		void SpawnCrashExplosionEffect(World world, WPos pos)
		{
			if (Game.Renderer == null)
				return;

			if (!string.IsNullOrEmpty(Info.CrashExplosionImage) && !string.IsNullOrEmpty(Info.CrashExplosionSequence)
				&& world.Map.Sequences.Images.Contains(Info.CrashExplosionImage)
				&& world.Map.Sequences.HasSequence(Info.CrashExplosionImage, Info.CrashExplosionSequence))
				world.AddFrameEndTask(w => w.Add(new SpriteEffect(pos, w, Info.CrashExplosionImage, Info.CrashExplosionSequence, Info.CrashExplosionPalette)));
		}

		void CleanupState(Actor self)
		{
			var prevController = Controller;
			Controller = null;
			Dropper = null;
			Phase = MagnetronLiftPhase.None;
			horizontalSpeed = 0;
			fallVelocity = 0;
			wobbleTick = 0;
			fallingStartedAboveBridge = false;
			influenceRemoved = false;

			if (liftedConditionToken != Actor.InvalidConditionToken)
				liftedConditionToken = self.RevokeCondition(liftedConditionToken);

			if (prevController != null && !prevController.Disposed)
			{
				var ct = prevController.TraitOrDefault<MagnetronController>();
				if (ct != null && ct.HeldTarget == self)
					ct.OnHeldTargetLost(prevController);
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (Phase != MagnetronLiftPhase.None)
				CleanupState(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (Phase != MagnetronLiftPhase.None)
				CleanupState(self);
		}
	}
}

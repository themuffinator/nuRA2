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
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	[Desc("RA2 Chronosphere support power: permanently teleports armored units in a 3x3 area,",
		"applies retail ChronoDelay phase-in lock, telefrags occupying non-invulnerable units,",
		"kills organic infantry/sea creatures, and sinks/destroys units shifted onto lethal terrain.")]
	public class RA2ChronoshiftPowerInfo : SupportPowerInfo
	{
		[FieldLoader.Require]
		public readonly CVec Dimensions = new(3, 3);

		[FieldLoader.Require]
		public readonly string Footprint = "xxx xxx xxx";

		[Desc("Ticks until return-to-origin (ignored when Chronoshiftable.ReturnToOrigin is false).")]
		public readonly int Duration = 0;

		[Desc("Post-Chronoshift phase-in lock duration in ticks (retail rules.ini ChronoDelay = 60).")]
		public readonly int ChronoDelay = 60;

		[Desc("ExternalCondition name granted to Chronoshifted units for ChronoDelay ticks.")]
		public readonly string ChronoDelayCondition = "chronodisable";

		[Desc("Kill cargo inside chronoshifted transports on safe terrain? Retail RA2 protects passengers inside transports.")]
		public readonly bool KillCargo = false;

		[Desc("Destroy units shifted onto incompatible terrain (e.g. ground tanks into water, ships onto land).")]
		public readonly bool KillOnInvalidTerrain = true;

		[Desc("Damage types inflicted when a ground vehicle sinks after being Chronoshifted into water (suppresses dry-land explosions).")]
		public readonly BitSet<DamageType> WaterDrownDamageTypes = new("WaterDrown");

		[PaletteReference]
		public readonly string TargetOverlayPalette = TileSet.TerrainPaletteInternalName;

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage), prefix: true)]
		public readonly string ValidFootprintSequence = "target-valid";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string InvalidFootprintSequence = "target-invalid";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string SourceFootprintSequence = "target-select";

		[CursorReference]
		public readonly string SelectionCursor = "chronosphere";

		[CursorReference]
		public readonly string TargetCursor = "chronowave";

		[CursorReference]
		public readonly string TargetBlockedCursor = "move-blocked";

		[Desc("Sprite image for chronosphere warp and dome effects.")]
		public readonly string EffectImage = "chrono";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string WarpInSequence = "warpin";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string WarpOutSequence = "warpout";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("3x3 chronosphere bubble dome fallback animation.")]
		public readonly string ChronoBubbleSequence = "chronobubble";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Retail ChronoBlast (CHRONOFD) dome animation spawned at the source 3x3 center.")]
		public readonly string ChronoBlastSourceSequence = "chronoblast";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Retail ChronoBlastDest (CHRONOTG) dome animation spawned at the destination 3x3 center.")]
		public readonly string ChronoBlastDestSequence = "chronoblast-dest";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Retail ChronoPlacement (CHRONOAR) opening frames (0..10) played when source area is locked.")]
		public readonly string ChronoPlacementOpenSequence = "chronoplace-open";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Retail ChronoPlacement (CHRONOAR) looping portal animation rendered on the selected source area while picking destination.")]
		public readonly string ChronoPlacementSequence = "chronoplace";

		[PaletteReference]
		public readonly string EffectPalette = "effect75";

		[Desc("Sprite image used for water splash when a ground vehicle is Chronoshifted into water.")]
		public readonly string WaterSplashImage = "explosion";

		[SequenceReference(nameof(WaterSplashImage), allowNullImage: true)]
		public readonly string WaterSplashSequence = "large_watersplash";

		[PaletteReference]
		public readonly string WaterSplashPalette = "effect";

		[Desc("Sound played when a ground vehicle sinks after being Chronoshifted into water.")]
		public readonly string WaterSinkSound = "gnavsina.wav";

		[Desc("Sound played when locking the Chronosphere source 3x3 selection (retail ChronosphereSelect attack).")]
		public readonly string ChronoSelectSound = "schrlo1.wav";

		[Desc("Ambient loop sounds played while choosing Chronosphere destination (retail ChronosphereSelect loop).")]
		public readonly string[] ChronoSelectLoopSounds = ["schrlo2a.wav", "schrlo2b.wav", "schrlo2c.wav"];

		[Desc("Sound played when cancelling Chronosphere destination selection (retail ChronosphereSelect decay).")]
		public readonly string ChronoSelectCancelSound = "schrlo3.wav";

		[Desc("Global sound played when the Chronosphere teleports units (retail ChronosphereMove = schrmov.wav).")]
		public readonly string ChronoMoveSound = "schrmov.wav";

		public override object Create(ActorInitializer init) { return new RA2ChronoshiftPower(init.Self, this); }
	}

	public class RA2ChronoshiftPower : SupportPower
	{
		readonly RA2ChronoshiftPowerInfo info;
		readonly char[] footprint;
		readonly CVec dimensions;

		public RA2ChronoshiftPower(Actor self, RA2ChronoshiftPowerInfo info)
			: base(self, info)
		{
			this.info = info;
			footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
			dimensions = info.Dimensions;
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new SelectChronoshiftSource(Self.World, order, manager, this);
		}

		static bool IsActorInvulnerable(Actor target, Actor attacker, BitSet<DamageType> damageTypes)
		{
			var probe = new Damage(1, damageTypes);
			foreach (var mod in target.TraitsImplementing<IDamageModifier>())
			{
				if (mod.GetDamageModifier(attacker, probe) <= 0)
					return true;
			}

			return false;
		}

		static void KillCargoPassengers(Actor transport, Actor killer)
		{
			var cargo = transport.TraitOrDefault<Cargo>();
			if (cargo == null)
				return;

			while (!cargo.IsEmpty())
			{
				var passenger = cargo.Unload(transport);
				if (!passenger.Disposed && !passenger.IsDead)
					passenger.Kill(killer);
			}
		}

		static bool IsWaterCell(Map map, CPos cell)
		{
			return map.Contains(cell) && map.GetTerrainInfo(cell).Type == "Water";
		}

		static bool IsNavalActor(Actor actor)
		{
			return actor.TraitOrDefault<Mobile>()?.Locomotor.Info.Name == "naval";
		}

		void SpawnSinkingOrWaterSplashEffect(World w, Actor victim, WPos destPos)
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
				var lightPitch = rvInfo.LightPitch;
				var lightYaw = rvInfo.LightYaw;
				var lightAmbient = rvInfo.LightAmbientColor;
				var lightDiffuse = rvInfo.LightDiffuseColor;
				var rollSign = (victim.ActorID & 1) == 0 ? 1 : -1;
				var pitchSign = (victim.ActorID & 2) == 0 ? 1 : -1;

				w.Add(new SinkingShipEffect(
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
					lightPitch,
					lightYaw,
					lightAmbient,
					lightDiffuse,
					42,
					-112 * pitchSign,
					96 * rollSign,
					480,
					info.WaterSinkSound,
					info.WaterSplashImage,
					info.WaterSplashSequence,
					info.WaterSplashPalette,
					12));
				return;
			}

			if (!string.IsNullOrEmpty(info.WaterSinkSound))
				Game.Sound.Play(SoundType.World, info.WaterSinkSound, destPos);

			if (!string.IsNullOrEmpty(info.WaterSplashImage) && !string.IsNullOrEmpty(info.WaterSplashSequence)
				&& w.Map.Sequences.Images.Contains(info.WaterSplashImage)
				&& w.Map.Sequences.HasSequence(info.WaterSplashImage, info.WaterSplashSequence))
				w.Add(new SpriteEffect(destPos, w, info.WaterSplashImage, info.WaterSplashSequence, info.WaterSplashPalette));
		}

		void ScheduleLethalChronoshift(Actor self, Actor target, Chronoshiftable cs, CPos targetCell, bool drownInWater)
		{
			var sourcePos = target.CenterPosition;
			var destPos = self.World.Map.CenterOfCell(targetCell);

			TemporalErasable.ReleaseBeamsFromAttacker(target);

			var parasiteable = target.TraitOrDefault<Parasiteable>();
			if (parasiteable != null && parasiteable.IsParasitized)
				parasiteable.PurgeParasite(killParasite: true, purgedBy: self);

			if (!string.IsNullOrEmpty(cs.Info.ChronoshiftSound))
			{
				Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, sourcePos);
				Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, destPos);
			}

			var victim = target;
			var damageTypes = drownInWater ? info.WaterDrownDamageTypes : cs.Info.DamageTypes;
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				if (Game.Renderer != null && !string.IsNullOrEmpty(info.EffectImage)
					&& w.Map.Sequences.Images.Contains(info.EffectImage))
				{
					if (!string.IsNullOrEmpty(info.WarpInSequence) && w.Map.Sequences.HasSequence(info.EffectImage, info.WarpInSequence))
						w.Add(new SpriteEffect(sourcePos, w, info.EffectImage, info.WarpInSequence, info.EffectPalette));

					if (!string.IsNullOrEmpty(info.WarpOutSequence) && w.Map.Sequences.HasSequence(info.EffectImage, info.WarpOutSequence))
						w.Add(new SpriteEffect(destPos, w, info.EffectImage, info.WarpOutSequence, info.EffectPalette));
				}

				if (victim.Disposed || victim.IsDead)
					return;

				KillCargoPassengers(victim, self);

				if (drownInWater)
				{
					SpawnSinkingOrWaterSplashEffect(w, victim, destPos);
				}
				else if (victim.OccupiesSpace is IPositionable vPos)
				{
					// Move visual center to destination so beached ships explode on land rather than at sea.
					vPos.SetCenterPosition(victim, destPos);
				}

				victim.Kill(self, damageTypes);
			});
		}

		CPos? FindNearbyFreeCell(World world, Actor target, IPositionable pos, CPos desiredCell, HashSet<Actor> batchSet, int maxRadius)
		{
			foreach (var tile in world.Map.FindTilesInAnnulus(desiredCell, 1, maxRadius))
			{
				if (!world.Map.Contains(tile) || !Self.Owner.Shroud.IsExplored(tile))
					continue;

				if (!pos.CanEnterCell(tile, check: BlockedByActor.None))
					continue;

				var occupied = false;
				foreach (var occ in world.ActorMap.GetActorsAt(tile))
				{
					if (occ != target && !occ.IsDead && !occ.Disposed && !batchSet.Contains(occ))
					{
						occupied = true;
						break;
					}
				}

				if (!occupied)
					return tile;
			}

			return null;
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type == TargetType.Invalid)
				return;

			base.Activate(self, order, manager);
			PlayLaunchSounds();

			if (!string.IsNullOrEmpty(info.ChronoMoveSound))
				Game.Sound.Play(SoundType.UI, info.ChronoMoveSound);

			var destinationOrigin = self.World.Map.CellContaining(order.Target.CenterPosition);
			var targetDelta = destinationOrigin - order.ExtraLocation;

			if (Game.Renderer != null && !string.IsNullOrEmpty(info.EffectImage))
			{
				var sourceCenter = self.World.Map.CenterOfCell(order.ExtraLocation);
				var destCenter = self.World.Map.CenterOfCell(destinationOrigin);
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing || !w.Map.Sequences.Images.Contains(info.EffectImage))
						return;

					var sourceSeq = !string.IsNullOrEmpty(info.ChronoBlastSourceSequence) && w.Map.Sequences.HasSequence(info.EffectImage, info.ChronoBlastSourceSequence)
						? info.ChronoBlastSourceSequence
						: info.ChronoBubbleSequence;
					var destSeq = !string.IsNullOrEmpty(info.ChronoBlastDestSequence) && w.Map.Sequences.HasSequence(info.EffectImage, info.ChronoBlastDestSequence)
						? info.ChronoBlastDestSequence
						: info.ChronoBubbleSequence;

					if (!string.IsNullOrEmpty(sourceSeq) && w.Map.Sequences.HasSequence(info.EffectImage, sourceSeq))
						w.Add(new SpriteEffect(sourceCenter, w, info.EffectImage, sourceSeq, info.EffectPalette));

					if (!string.IsNullOrEmpty(destSeq) && w.Map.Sequences.HasSequence(info.EffectImage, destSeq))
						w.Add(new SpriteEffect(destCenter, w, info.EffectImage, destSeq, info.EffectPalette));
				});
			}

			// Order batch topologically opposite targetDelta so frontmost units vacate overlapping destination cells first,
			// with ActorID tie-breaking for deterministic lockstep order.
			var batch = UnitsInRange(order.ExtraLocation)
				.Where(t => !t.IsDead && !t.Disposed)
				.OrderByDescending(t => (long)t.Location.X * targetDelta.X + (long)t.Location.Y * targetDelta.Y)
				.ThenBy(t => t.ActorID)
				.ToList();
			var batchSet = batch.ToHashSet();
			var orderedShifts = new List<(Actor Target, Chronoshiftable Chronoshiftable, CPos TargetCell, List<Actor> TelefragVictims)>();

			foreach (var target in batch)
			{
				var cs = target.TraitsImplementing<Chronoshiftable>()
					.FirstEnabledConditionalTraitOrDefault();

				if (cs == null || target.IsDead || target.Disposed)
					continue;

				var temporal = target.TraitOrDefault<TemporalErasable>();
				if (temporal != null && temporal.IsFrozen)
					continue;

				var targetCell = target.Location + targetDelta;
				if (!self.World.Map.Contains(targetCell) || !self.Owner.Shroud.IsExplored(targetCell))
					continue;

				// Infantry / organic actors with ExplodeInstead die immediately at the source on chronoshift.
				if (cs.Info.ExplodeInstead)
				{
					var srcPos = target.CenterPosition;
					if (!string.IsNullOrEmpty(cs.Info.ChronoshiftSound))
						Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, srcPos);

					cs.Teleport(target, targetCell, info.Duration, info.KillCargo, self);
					continue;
				}

				if (target.OccupiesSpace is not IPositionable pos)
					continue;

				var terrainPassable = pos.CanEnterCell(targetCell, check: BlockedByActor.None);
				if (!terrainPassable)
				{
					if (info.KillOnInvalidTerrain)
					{
						var isGroundVehicleIntoWater = IsWaterCell(self.World.Map, targetCell)
							&& !IsNavalActor(target)
							&& !target.GetEnabledTargetTypes().Contains("Infantry");

						// Retail RA2/YR: vehicles shifted onto Water sink (even if Iron Curtained); ships shifted onto Land are destroyed.
						ScheduleLethalChronoshift(self, target, cs, targetCell, drownInWater: isGroundVehicleIntoWater);
					}

					continue;
				}

				// Terrain is passable for this unit's locomotor. Resolve destination occupancy per retail TeleportLocomotionClass:
				// - Non-invulnerable mobile units on the destination cell are telefragged (killed on arrival).
				// - Invulnerable (Iron Curtained / Force Shielded) occupants destroy a non-invulnerable arriving unit.
				// - Immovable buildings/walls/trees nudge to a nearby free passable cell (or destroy if none available).
				var resolvedCell = targetCell;
				List<Actor> telefragVictims = null;
				var blockedByImmovable = false;
				var blockedByInvulnerable = false;

				foreach (var occupant in self.World.ActorMap.GetActorsAt(targetCell))
				{
					if (occupant == target || occupant.IsDead || occupant.Disposed || batchSet.Contains(occupant))
						continue;

					var occupantTemporal = occupant.TraitOrDefault<TemporalErasable>();
					var occupantInvulnerable = (occupantTemporal != null && occupantTemporal.IsFrozen)
						|| IsActorInvulnerable(occupant, self, cs.Info.DamageTypes);

					if (occupantInvulnerable)
					{
						blockedByInvulnerable = true;
						break;
					}

					if (occupant.TraitOrDefault<Mobile>() != null)
					{
						telefragVictims ??= [];
						telefragVictims.Add(occupant);
					}
					else
					{
						blockedByImmovable = true;
					}
				}

				if (blockedByInvulnerable)
				{
					if (!IsActorInvulnerable(target, self, cs.Info.DamageTypes))
					{
						if (info.KillOnInvalidTerrain)
							ScheduleLethalChronoshift(self, target, cs, targetCell, drownInWater: false);

						continue;
					}

					var nearby = FindNearbyFreeCell(self.World, target, pos, targetCell, batchSet, 2);
					if (nearby == null)
						continue;

					resolvedCell = nearby.Value;
					telefragVictims = null;
				}
				else if (blockedByImmovable)
				{
					var nearby = FindNearbyFreeCell(self.World, target, pos, targetCell, batchSet, 2);
					if (nearby == null)
					{
						if (info.KillOnInvalidTerrain)
							ScheduleLethalChronoshift(self, target, cs, targetCell, drownInWater: false);

						continue;
					}

					resolvedCell = nearby.Value;
					telefragVictims = null;
				}

				if (!cs.Info.ReturnToOrigin && info.Duration <= 0)
					orderedShifts.Add((target, cs, resolvedCell, telefragVictims));
				else
					cs.Teleport(target, resolvedCell, info.Duration, info.KillCargo, self);
			}

			if (orderedShifts.Count > 0)
			{
				var killCargo = info.KillCargo;
				var chronoDelay = info.ChronoDelay;
				var chronoDelayCondition = info.ChronoDelayCondition;

				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing)
						return;

					var anyShifted = false;
					var maxSearchRange = w.Map.Grid.MaximumTileSearchRange;
					foreach (var (target, cs, desiredCell, telefragVictims) in orderedShifts)
					{
						if (target.IsDead || target.Disposed || !target.IsInWorld || cs.IsTraitDisabled)
							continue;

						if (target.OccupiesSpace is not IPositionable pos)
							continue;

						// Telefrag non-invulnerable mobile occupants on the destination cell before landing.
						if (telefragVictims != null)
						{
							for (var i = 0; i < telefragVictims.Count; i++)
							{
								var occupant = telefragVictims[i];
								if (occupant.IsDead || occupant.Disposed || !occupant.IsInWorld || occupant.Location != desiredCell)
									continue;

								if (IsActorInvulnerable(occupant, self, cs.Info.DamageTypes))
									continue;

								occupant.Kill(self, cs.Info.DamageTypes);
							}
						}

						bool CanLandOnCell(CPos cell)
						{
							if (!self.Owner.Shroud.IsExplored(cell))
								return false;

							if (pos.CanEnterCell(cell, target))
								return true;

							if (!pos.CanEnterCell(cell, check: BlockedByActor.None))
								return false;

							// Telefragged occupants killed on this tick remain in ActorMap until their frame-end disposal;
							// allow the arriving unit to claim the exact cell immediately when no living blocker remains.
							foreach (var occupant in w.ActorMap.GetActorsAt(cell))
							{
								if (occupant != target && !occupant.IsDead && !occupant.Disposed)
									return false;
							}

							return true;
						}

						var destCell = desiredCell;
						if (!CanLandOnCell(destCell))
						{
							CPos? fallback = null;
							foreach (var tile in w.Map.FindTilesInCircle(desiredCell, maxSearchRange))
							{
								if (CanLandOnCell(tile))
								{
									fallback = tile;
									break;
								}
							}

							if (fallback == null)
								continue;

							destCell = fallback.Value;
						}

						var sourcePos = target.CenterPosition;
						var destPos = w.Map.CenterOfCell(destCell);

						TemporalErasable.ReleaseBeamsFromAttacker(target);

						target.CancelActivity();
						pos.SetPosition(target, destCell);
						target.Generation++;

						if (killCargo)
							KillCargoPassengers(target, self);

						var parasiteable = target.TraitOrDefault<Parasiteable>();
						if (parasiteable != null && parasiteable.IsParasitized)
							parasiteable.PurgeParasite(killParasite: true, purgedBy: self);

						// Retail RA2/YR ChronoDelay (60): apply post-Chronoshift phase-in lock (chronodisable).
						if (chronoDelay > 0 && !string.IsNullOrEmpty(chronoDelayCondition))
						{
							var ext = target.TraitsImplementing<ExternalCondition>()
								.FirstOrDefault(t => t.Info.Condition == chronoDelayCondition && t.CanGrantCondition(self));
							ext?.GrantCondition(target, self, chronoDelay);
						}

						if (!string.IsNullOrEmpty(cs.Info.ChronoshiftSound))
						{
							Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, sourcePos);
							Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, destPos);
						}

						if (cs is ChronoshiftableWithSpriteEffect csSprite)
							csSprite.PlayWarpEffects(w, target, sourcePos, destPos);

						anyShifted = true;
					}

					if (anyShifted)
					{
						foreach (var a in w.ActorsWithTrait<ChronoshiftPostProcessEffect>())
							a.Trait.Enable();

						if (!self.Disposed && self.TraitOrDefault<WithSuperweaponChargeOverlay>() == null)
						{
							var building = self.TraitOrDefault<WithSpriteBody>();
							if (building != null && building.DefaultAnimation.HasSequence("active"))
								building.PlayCustomAnimation(self, "active");
						}
					}
				});
			}
		}

		public IEnumerable<Actor> UnitsInRange(CPos xy)
		{
			var tiles = CellsMatching(xy, footprint, dimensions);
			var units = new HashSet<Actor>();
			foreach (var t in tiles)
			{
				if (Self.World.Map.Contains(t))
					units.UnionWith(Self.World.ActorMap.GetActorsAt(t));
			}

			return units.Where(a => a.TraitsImplementing<Chronoshiftable>().Any(cs => !cs.IsTraitDisabled));
		}

		sealed class SelectChronoshiftSource : OrderGenerator
		{
			readonly RA2ChronoshiftPower power;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite tile, invalidTile;
			readonly float alpha, invalidAlpha;
			readonly SupportPowerManager manager;
			readonly string order;

			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			public override bool AllowMinimapOrders => false;

			public SelectChronoshiftSource(World world, string order, SupportPowerManager manager, RA2ChronoshiftPower power)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;

				var s = world.Map.Sequences.GetSequence(power.info.FootprintImage, power.info.SourceFootprintSequence);
				footprint = power.footprint;
				dimensions = power.dimensions;
				tile = s.GetSprite(0);
				alpha = s.GetAlpha(0);

				var inv = world.Map.Sequences.GetSequence(power.info.FootprintImage, power.info.InvalidFootprintSequence);
				invalidTile = inv.GetSprite(0);
				invalidAlpha = inv.GetAlpha(0);
			}

			bool IsValidSource(World world, CPos cell)
			{
				if (!world.Map.Contains(cell) || !manager.Self.Owner.Shroud.IsExplored(cell))
					return false;

				return power.UnitsInRange(cell)
					.Any(a => !world.FogObscures(a) && a.CanBeViewedByPlayer(manager.Self.Owner));
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (!IsValidSource(world, cell))
					yield break;

				if (!string.IsNullOrEmpty(power.info.ChronoSelectSound))
					Game.Sound.Play(SoundType.World, power.info.ChronoSelectSound, world.Map.CenterOfCell(cell));

				world.CancelInputMode();
				world.OrderGenerator = new SelectChronoshiftDestination(world, order, manager, power, cell);
			}

			protected override void Tick(World world)
			{
				if (!manager.Powers.TryGetValue(order, out var p) || !p.Active || !p.Ready)
					world.CancelInputMode();
			}

			protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }

			protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var targetUnits = power.UnitsInRange(xy).Where(a => !world.FogObscures(a));

				foreach (var unit in targetUnits)
				{
					if (unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
						if (decorations != null)
							foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Red))
								yield return d;
					}
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var tiles = power.CellsMatching(xy, footprint, dimensions);
				var palette = wr.Palette(power.info.TargetOverlayPalette);
				foreach (var t in tiles)
				{
					var explored = world.Map.Contains(t) && manager.Self.Owner.Shroud.IsExplored(t);
					yield return new SpriteRenderable(
						explored ? tile : invalidTile,
						wr.World.Map.CenterOfCell(t),
						WVec.Zero,
						-511,
						palette,
						1f,
						explored ? alpha : invalidAlpha,
						Vector3.One,
						TintModifiers.IgnoreWorldTint,
						true);
				}
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return IsValidSource(world, cell) ? power.info.SelectionCursor : power.info.TargetBlockedCursor;
			}
		}

		sealed class SelectChronoshiftDestination : OrderGenerator
		{
			static readonly Vector3 GhostTint = new(0.55f, 0.85f, 1f);

			readonly RA2ChronoshiftPower power;
			readonly CPos sourceLocation;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite validTile, invalidTile, sourceTile;
			readonly float validAlpha, invalidAlpha, sourceAlpha;
			readonly SupportPowerManager manager;
			readonly string order;
			readonly Animation placementAnim;
			ISound selectLoopSound;
			bool launched;

			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			public override bool AllowMinimapOrders => false;

			public SelectChronoshiftDestination(World world, string order, SupportPowerManager manager, RA2ChronoshiftPower power, CPos sourceLocation)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;
				this.sourceLocation = sourceLocation;

				footprint = power.footprint;
				dimensions = power.dimensions;

				var sequences = world.Map.Sequences;
				var tilesetValid = power.info.ValidFootprintSequence + "-" + world.Map.Tileset.ToLowerInvariant();
				var validSequence = sequences.HasSequence(power.info.FootprintImage, tilesetValid)
					? sequences.GetSequence(power.info.FootprintImage, tilesetValid)
					: sequences.GetSequence(power.info.FootprintImage, power.info.ValidFootprintSequence);
				validTile = validSequence.GetSprite(0);
				validAlpha = validSequence.GetAlpha(0);

				var invalidSequence = sequences.GetSequence(power.info.FootprintImage, power.info.InvalidFootprintSequence);
				invalidTile = invalidSequence.GetSprite(0);
				invalidAlpha = invalidSequence.GetAlpha(0);

				var sourceSequence = sequences.GetSequence(power.info.FootprintImage, power.info.SourceFootprintSequence);
				sourceTile = sourceSequence.GetSprite(0);
				sourceAlpha = sourceSequence.GetAlpha(0);

				if (!string.IsNullOrEmpty(power.info.EffectImage) && sequences.Images.Contains(power.info.EffectImage))
				{
					var hasOpen = !string.IsNullOrEmpty(power.info.ChronoPlacementOpenSequence)
						&& sequences.HasSequence(power.info.EffectImage, power.info.ChronoPlacementOpenSequence);
					var hasLoop = !string.IsNullOrEmpty(power.info.ChronoPlacementSequence)
						&& sequences.HasSequence(power.info.EffectImage, power.info.ChronoPlacementSequence);

					if (hasOpen && hasLoop)
					{
						placementAnim = new Animation(world, power.info.EffectImage);
						placementAnim.PlayThen(power.info.ChronoPlacementOpenSequence, () =>
							placementAnim.PlayRepeating(power.info.ChronoPlacementSequence));
					}
					else if (hasLoop)
					{
						placementAnim = new Animation(world, power.info.EffectImage);
						placementAnim.PlayRepeating(power.info.ChronoPlacementSequence);
					}
				}

				if (power.info.ChronoSelectLoopSounds != null && power.info.ChronoSelectLoopSounds.Length > 0)
				{
					var loopClip = power.info.ChronoSelectLoopSounds.Random(Game.CosmeticRandom);
					if (!string.IsNullOrEmpty(loopClip))
						selectLoopSound = Game.Sound.PlayLooped(SoundType.World, loopClip, world.Map.CenterOfCell(sourceLocation));
				}
			}

			protected override void Deactivate()
			{
				if (selectLoopSound != null)
				{
					Game.Sound.StopSound(selectLoopSound);
					selectLoopSound = null;
				}

				if (!launched && !string.IsNullOrEmpty(power.info.ChronoSelectCancelSound) && !manager.Self.World.Disposing)
					Game.Sound.Play(SoundType.World, power.info.ChronoSelectCancelSound, manager.Self.World.Map.CenterOfCell(sourceLocation));

				base.Deactivate();
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (!IsValidTarget(cell))
					yield break;

				launched = true;
				world.CancelInputMode();
				yield return new Order(order, manager.Self, Target.FromCell(manager.Self.World, cell), false)
				{
					ExtraLocation = sourceLocation,
					SuppressVisualFeedback = true
				};
			}

			protected override void Tick(World world)
			{
				placementAnim?.Tick();

				if (!manager.Powers.TryGetValue(order, out var p) || !p.Active || !p.Ready)
					world.CancelInputMode();
			}

			protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var palette = wr.Palette(power.info.TargetOverlayPalette);

				var delta = xy - sourceLocation;
				foreach (var t in power.CellsMatching(sourceLocation, footprint, dimensions))
				{
					var destCell = t + delta;
					var isValid = world.Map.Contains(destCell) && manager.Self.Owner.Shroud.IsExplored(destCell);
					var tile = isValid ? validTile : invalidTile;
					var alpha = isValid ? validAlpha : invalidAlpha;
					yield return new SpriteRenderable(
						tile, wr.World.Map.CenterOfCell(destCell), WVec.Zero, -511, palette, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
				}

				var offset = world.Map.CenterOfCell(xy) - world.Map.CenterOfCell(sourceLocation);
				foreach (var unit in power.UnitsInRange(sourceLocation))
				{
					if (!world.FogObscures(unit) && unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						foreach (var r in unit.Render(wr))
						{
							var shifted = r.OffsetBy(offset);
							if (!shifted.IsDecoration && shifted is IModifyableRenderable mr)
								yield return mr.WithTint(GhostTint, mr.TintModifiers | TintModifiers.ReplaceColor).WithAlpha(0.6f);
							else
								yield return shifted;
						}
					}
				}
			}

			protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
			{
				foreach (var unit in power.UnitsInRange(sourceLocation))
				{
					if (!world.FogObscures(unit) && unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
						if (decorations != null)
							foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Red))
								yield return d;
					}
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var palette = wr.Palette(power.info.TargetOverlayPalette);
				foreach (var t in power.CellsMatching(sourceLocation, footprint, dimensions))
					yield return new SpriteRenderable(
						sourceTile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, palette, 1f, sourceAlpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);

				if (placementAnim != null)
				{
					var effectPal = wr.Palette(power.info.EffectPalette);
					foreach (var r in placementAnim.Render(world.Map.CenterOfCell(sourceLocation), effectPal))
						yield return r;
				}
			}

			bool IsValidTarget(CPos xy)
			{
				var world = manager.Self.World;
				if (!world.Map.Contains(xy) || !manager.Self.Owner.Shroud.IsExplored(xy))
					return false;

				return power.UnitsInRange(sourceLocation)
					.Any(a => !world.FogObscures(a) && a.CanBeViewedByPlayer(manager.Self.Owner));
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return IsValidTarget(cell) ? power.info.TargetCursor : power.info.TargetBlockedCursor;
			}
		}
	}
}

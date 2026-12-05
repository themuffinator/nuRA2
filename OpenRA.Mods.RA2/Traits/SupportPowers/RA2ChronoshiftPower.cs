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
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	[Desc("RA2 Chronosphere support power: permanently teleports armored units in a 3x3 area,",
		"kills organic infantry, and destroys vehicles/ships shifted onto lethal terrain.")]
	public class RA2ChronoshiftPowerInfo : SupportPowerInfo
	{
		[FieldLoader.Require]
		public readonly CVec Dimensions = new(3, 3);

		[FieldLoader.Require]
		public readonly string Footprint = "xxx xxx xxx";

		[Desc("Ticks until return-to-origin (ignored when Chronoshiftable.ReturnToOrigin is false).")]
		public readonly int Duration = 0;

		[Desc("Kill cargo inside chronoshifted transports?")]
		public readonly bool KillCargo = false;

		[Desc("Destroy units shifted onto incompatible terrain (e.g. ground tanks into water, ships onto land).")]
		public readonly bool KillOnInvalidTerrain = true;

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
		public readonly string TargetCursor = "chronosphere";

		[CursorReference]
		public readonly string TargetBlockedCursor = "move-blocked";

		[Desc("Sprite image for lethal-terrain chronoshift warp effects.")]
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
		[Desc("Retail ChronoPlacement (CHRONOAR) portal animation rendered on the selected source area while picking destination.")]
		public readonly string ChronoPlacementSequence = "chronoplace";

		[PaletteReference]
		public readonly string EffectPalette = "effect75";

		[Desc("Sound played when locking the Chronosphere source 3x3 selection.")]
		public readonly string ChronoSelectSound = "schrlo1.wav";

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
			var orderedShifts = new List<(Actor Target, Chronoshiftable Chronoshiftable, CPos TargetCell)>();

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

				// Infantry / organic actors with ExplodeInstead die immediately on chronoshift
				if (cs.Info.ExplodeInstead)
				{
					cs.Teleport(target, targetCell, info.Duration, info.KillCargo, self);
					continue;
				}

				var canShift = cs.CanChronoshiftTo(target, targetCell);
				if (!canShift && target.OccupiesSpace is IPositionable pos && pos.CanEnterCell(targetCell, check: BlockedByActor.Immovable))
				{
					// Destination terrain is passable; allow shifting onto cells occupied solely by units shifting out in the same batch.
					canShift = self.World.ActorMap.GetActorsAt(targetCell).All(a => a == target || batchSet.Contains(a));
				}

				if (canShift)
				{
					if (!cs.Info.ReturnToOrigin && info.Duration <= 0)
						orderedShifts.Add((target, cs, targetCell));
					else
						cs.Teleport(target, targetCell, info.Duration, info.KillCargo, self);
				}
				else if (info.KillOnInvalidTerrain)
				{
					// Iron-Curtained or invulnerable targets cannot be killed by lethal terrain chronoshift
					var invulnerable = false;
					var probe = new Damage(1, cs.Info.DamageTypes);
					foreach (var mod in target.TraitsImplementing<IDamageModifier>())
					{
						if (mod.GetDamageModifier(self, probe) <= 0)
						{
							invulnerable = true;
							break;
						}
					}

					if (invulnerable)
						continue;

					// RA2 lethal chronoshift: tanks dropped in water or ships dropped on land are destroyed
					var sourcePos = target.CenterPosition;
					var destPos = self.World.Map.CenterOfCell(targetCell);

					var parasiteable = target.TraitOrDefault<Parasiteable>();
					if (parasiteable != null && parasiteable.IsParasitized)
						parasiteable.PurgeParasite(killParasite: true, purgedBy: self);

					if (!string.IsNullOrEmpty(cs.Info.ChronoshiftSound))
					{
						Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, sourcePos);
						Game.Sound.Play(SoundType.World, cs.Info.ChronoshiftSound, destPos);
					}

					var victim = target;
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

						if (!victim.Disposed && !victim.IsDead)
							victim.Kill(self, cs.Info.DamageTypes);
					});
				}
			}

			if (orderedShifts.Count > 0)
			{
				var killCargo = info.KillCargo;
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing)
						return;

					var anyShifted = false;
					var maxSearchRange = w.Map.Grid.MaximumTileSearchRange;
					foreach (var (target, cs, desiredCell) in orderedShifts)
					{
						if (target.IsDead || target.Disposed || !target.IsInWorld || cs.IsTraitDisabled)
							continue;

						if (target.OccupiesSpace is not IPositionable pos)
							continue;

						var destCell = desiredCell;
						if (!pos.CanEnterCell(destCell, target) || !self.Owner.Shroud.IsExplored(destCell))
						{
							CPos? fallback = null;
							foreach (var tile in w.Map.FindTilesInCircle(desiredCell, maxSearchRange))
							{
								if (self.Owner.Shroud.IsExplored(tile) && pos.CanEnterCell(tile, target))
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

						target.CancelActivity();
						pos.SetPosition(target, destCell);
						target.Generation++;

						if (killCargo)
						{
							var cargo = target.TraitOrDefault<Cargo>();
							if (cargo != null)
							{
								while (!cargo.IsEmpty())
								{
									var passenger = cargo.Unload(target);
									passenger.Kill(self);
								}
							}
						}

						var parasiteable = target.TraitOrDefault<Parasiteable>();
						if (parasiteable != null && parasiteable.IsParasitized)
							parasiteable.PurgeParasite(killParasite: true, purgedBy: self);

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

						if (!self.Disposed)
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
			readonly Sprite tile;
			readonly float alpha;
			readonly SupportPowerManager manager;
			readonly string order;

			protected override MouseActionType ActionType => MouseActionType.SupportPower;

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
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (!string.IsNullOrEmpty(power.info.ChronoSelectSound))
					Game.Sound.Play(SoundType.World, power.info.ChronoSelectSound, world.Map.CenterOfCell(cell));

				world.CancelInputMode();
				world.OrderGenerator = new SelectChronoshiftDestination(world, order, manager, power, cell);
				yield break;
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
					yield return new SpriteRenderable(
						tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, palette, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return power.info.SelectionCursor;
			}
		}

		sealed class SelectChronoshiftDestination : OrderGenerator
		{
			readonly RA2ChronoshiftPower power;
			readonly CPos sourceLocation;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite validTile, invalidTile, sourceTile;
			readonly float validAlpha, invalidAlpha, sourceAlpha;
			readonly SupportPowerManager manager;
			readonly string order;
			readonly Animation placementAnim;

			protected override MouseActionType ActionType => MouseActionType.SupportPower;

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

				if (!string.IsNullOrEmpty(power.info.EffectImage)
					&& !string.IsNullOrEmpty(power.info.ChronoPlacementSequence)
					&& sequences.Images.Contains(power.info.EffectImage)
					&& sequences.HasSequence(power.info.EffectImage, power.info.ChronoPlacementSequence))
				{
					placementAnim = new Animation(world, power.info.EffectImage);
					placementAnim.PlayRepeating(power.info.ChronoPlacementSequence);
				}
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (!IsValidTarget(cell))
					yield break;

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
						foreach (var r in unit.Render(wr))
							yield return r.OffsetBy(offset);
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

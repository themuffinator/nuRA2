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
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	[Desc("RA2 Iron Curtain support power: makes armored vehicles, ships, and buildings invulnerable",
		"while instantly frying organic/infantry units and purging parasites.")]
	public class IronCurtainPowerInfo : SupportPowerInfo
	{
		[FieldLoader.Require]
		[Desc("Condition granted to armored targets (must match ExternalCondition on targets).")]
		public readonly string Condition = "invulnerability";

		[Desc("Duration of invulnerability in ticks (retail RA2 IronCurtainDuration = 750).")]
		public readonly int Duration = 750;

		[FieldLoader.Require]
		[Desc("Size of the affected footprint.")]
		public readonly CVec Dimensions = new(3, 3);

		[FieldLoader.Require]
		[Desc("Affected cells marked with 'x'.")]
		public readonly string Footprint = "xxx xxx xxx";

		[Desc("Target types of organic/fleshy units that are instantly killed ('fried') by the Iron Curtain.")]
		public readonly BitSet<TargetableType> KillTargetTypes = new("Infantry", "Organic");

		[Desc("Damage types inflicted when frying organic/infantry units.")]
		public readonly BitSet<DamageType> KillDamageTypes = new("ElectroDeath");

		[Desc("Sound played at the target location when the Iron Curtain activates.")]
		public readonly string OnFireSound = "siroon.wav";

		[Desc("Sound played when the Iron Curtain invulnerability wears off (retail IronCurtainOff = siroof.wav).")]
		public readonly string ExpireSound = "siroof.wav";

		[Desc("Sprite image for the Iron Curtain invoke animation (retail IronCurtainInvokeAnim = IRONBLST).")]
		public readonly string EffectImage = "explosion";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Sequence played at target center when the Iron Curtain activates.")]
		public readonly string EffectSequence = "iron_blast";

		[PaletteReference]
		public readonly string EffectPalette = "effect50alpha";

		[SequenceReference]
		[Desc("Fallback sequence to play on the Iron Curtain building when activated if no WithSuperweaponChargeOverlay is present.")]
		public readonly string Sequence = "active";

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string FootprintSequence = "target-select";

		public override object Create(ActorInitializer init) { return new IronCurtainPower(init.Self, this); }
	}

	public class IronCurtainPower : SupportPower
	{
		readonly IronCurtainPowerInfo info;
		readonly char[] footprint;

		public IronCurtainPower(Actor self, IronCurtainPowerInfo info)
			: base(self, info)
		{
			this.info = info;
			footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new SelectIronCurtainTarget(Self.World, order, manager, this);
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type == TargetType.Invalid)
				return;

			base.Activate(self, order, manager);
			PlayLaunchSounds();

			if (self.TraitOrDefault<WithSuperweaponChargeOverlay>() == null)
			{
				var wsb = self.TraitOrDefault<WithSpriteBody>();
				if (wsb != null && !string.IsNullOrEmpty(info.Sequence) && wsb.DefaultAnimation.HasSequence(info.Sequence))
					wsb.PlayCustomAnimation(self, info.Sequence);
			}

			var targetPos = order.Target.CenterPosition;
			if (!string.IsNullOrEmpty(info.OnFireSound))
				Game.Sound.Play(SoundType.World, info.OnFireSound, targetPos);

			if (Game.Renderer != null
				&& !string.IsNullOrEmpty(info.EffectImage)
				&& !string.IsNullOrEmpty(info.EffectSequence)
				&& self.World.Map.Sequences.HasImage(info.EffectImage)
				&& self.World.Map.Sequences.HasSequence(info.EffectImage, info.EffectSequence))
			{
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(targetPos, w, info.EffectImage, info.EffectSequence, info.EffectPalette));
				});
			}

			var centerCell = self.World.Map.CellContaining(targetPos);
			var protectedAny = false;
			var killProbeDamage = new Damage(1, info.KillDamageTypes);
			foreach (var actor in ActorsInFootprint(centerCell).OrderBy(a => a.ActorID))
			{
				if (actor.IsDead || actor.Disposed)
					continue;

				if (actor.TraitOrDefault<TemporalErasable>() is { IsFrozen: true })
					continue;

				// Fry fleshy/organic units (both friendly and enemy, matching retail RA2), respecting invulnerability.
				if (!info.KillTargetTypes.IsEmpty && actor.GetEnabledTargetTypes().Overlaps(info.KillTargetTypes))
				{
					var dmgMod = Common.Util.ApplyPercentageModifiers(
						100,
						actor.TraitsImplementing<IDamageModifier>().Select(m => m.GetDamageModifier(self, killProbeDamage)));
					if (dmgMod > 0)
						actor.Kill(self, info.KillDamageTypes);
					continue;
				}

				// Protect armored units and structures, and purge any attached parasites (Terror Drones / Giant Squids)
				var ext = actor.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(t => t.Info.Condition == info.Condition && t.CanGrantCondition(self));
				if (ext != null)
				{
					ext.GrantCondition(actor, self, info.Duration);
					protectedAny = true;

					var parasiteable = actor.TraitOrDefault<Parasiteable>();
					if (parasiteable != null && parasiteable.IsParasitized)
						parasiteable.PurgeParasite(killParasite: true, purgedBy: self);
				}
			}

			if (protectedAny && info.Duration > 0 && !string.IsNullOrEmpty(info.ExpireSound))
			{
				var expireSound = info.ExpireSound;
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new DelayedAction(info.Duration, () => Game.Sound.Play(SoundType.World, expireSound, targetPos)));
				});
			}
		}

		public IEnumerable<Actor> ActorsInFootprint(CPos xy)
		{
			var tiles = CellsMatching(xy, footprint, info.Dimensions);
			var units = new HashSet<Actor>();
			foreach (var t in tiles)
			{
				if (!Self.World.Map.Contains(t))
					continue;

				foreach (var a in Self.World.ActorMap.GetActorsAt(t))
					units.Add(a);
			}

			return units.Where(IsAffectable);
		}

		bool IsAffectable(Actor a)
		{
			if (a.IsDead || a.Disposed)
				return false;

			if (!info.KillTargetTypes.IsEmpty && a.GetEnabledTargetTypes().Overlaps(info.KillTargetTypes))
				return true;

			return a.TraitsImplementing<ExternalCondition>()
				.Any(t => t.Info.Condition == info.Condition && t.CanGrantCondition(Self));
		}

		sealed class SelectIronCurtainTarget : OrderGenerator
		{
			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			public override bool AllowMinimapOrders => false;
			readonly IronCurtainPower power;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite tile;
			readonly float alpha;
			readonly SupportPowerManager manager;
			readonly string order;

			public SelectIronCurtainTarget(World world, string order, SupportPowerManager manager, IronCurtainPower power)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;
				footprint = power.footprint;
				dimensions = power.info.Dimensions;

				var sequence = world.Map.Sequences.GetSequence(power.info.FootprintImage, power.info.FootprintSequence);
				tile = sequence.GetSprite(0);
				alpha = sequence.GetAlpha(0);
			}

			bool HasVisibleTarget(World world, CPos cell)
			{
				return power.ActorsInFootprint(cell)
					.Any(a => !world.FogObscures(a) && a.CanBeViewedByPlayer(manager.Self.Owner));
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				world.CancelInputMode();
				if (HasVisibleTarget(world, cell))
					yield return new Order(order, manager.Self, Target.FromCell(world, cell), false) { SuppressVisualFeedback = true };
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
				foreach (var unit in power.ActorsInFootprint(xy))
				{
					if (world.FogObscures(unit) || !unit.CanBeViewedByPlayer(manager.Self.Owner))
						continue;

					var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
					if (decorations != null)
						foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Red))
							yield return d;
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var pal = wr.Palette(TileSet.TerrainPaletteInternalName);

				foreach (var t in power.CellsMatching(xy, footprint, dimensions))
					yield return new SpriteRenderable(tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, pal, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return HasVisibleTarget(world, cell) ? power.info.Cursor : power.info.BlockedCursor;
			}
		}
	}
}

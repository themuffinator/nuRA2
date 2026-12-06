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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	[Desc("Yuri's Revenge Force Shield support power: shields friendly structures in radius against damage while shutting down base power temporarily.")]
	public sealed class ForceShieldPowerInfo : SupportPowerInfo
	{
		[FieldLoader.Require]
		[Desc("Condition granted to shielded structures (must match ExternalCondition on structures).")]
		public readonly string Condition = "forceshield";

		[Desc("Duration of structure invulnerability in ticks (retail ForceShieldDuration = 500).")]
		public readonly int Duration = 500;

		[Desc("Duration of the owner's base power blackout in ticks (retail ForceShieldBlackoutDuration = 1000).")]
		public readonly int PowerOutageDuration = 1000;

		[Desc("Radius around the target cell within which friendly structures are shielded (retail ForceShieldRadius = 4).")]
		public readonly WDist Radius = WDist.FromCells(4);

		[Desc("Target types eligible to receive Force Shield protection.")]
		public readonly BitSet<TargetableType> ValidTargetTypes = new("Structure");

		[Desc("Sound played when the Force Shield activates (retail ForceShieldStarting = sforceon.wav).")]
		public readonly string OnFireSound = "sforceon.wav";

		[Desc("Sound played shortly before the Force Shield expires (retail ForceShieldFading = sforceof.wav).")]
		public readonly string FadeSound = "sforceof.wav";

		[Desc("Ticks before Force Shield expiry to play FadeSound (retail ForceShieldPlayFadeSoundTime = 75).")]
		public readonly int FadeSoundAdvance = 75;

		[Desc("Sprite image for the Force Shield invoke animation (retail ForceShieldInvokeAnim = FORCSHLD).")]
		public readonly string EffectImage = "explosion";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		[Desc("Sequence played at target center when the Force Shield activates.")]
		public readonly string EffectSequence = "force_shield";

		[PaletteReference]
		public readonly string EffectPalette = "effect75";

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string FootprintSequence = "target-select";

		public override object Create(ActorInitializer init) { return new ForceShieldPower(init.Self, this); }
	}

	public sealed class ForceShieldPower : SupportPower
	{
		readonly ForceShieldPowerInfo info;

		public ForceShieldPower(Actor self, ForceShieldPowerInfo info)
			: base(self, info)
		{
			this.info = info;
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new SelectForceShieldTarget(Self.World, order, manager, this);
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type == TargetType.Invalid)
				return;

			var targetPos = order.Target.CenterPosition;
			var targetCell = self.World.Map.CellContaining(targetPos);
			if (!self.World.Map.Contains(targetCell))
				return;

			var shielded = false;
			foreach (var actor in EligibleStructuresAt(targetPos))
			{
				foreach (var ext in actor.TraitsImplementing<ExternalCondition>())
				{
					if (ext.Info.Condition == info.Condition && ext.CanGrantCondition(self))
					{
						ext.GrantCondition(actor, self, info.Duration);
						shielded = true;
						break;
					}
				}
			}

			if (!shielded)
				return;

			base.Activate(self, order, manager);
			PlayLaunchSounds();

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

			if (!string.IsNullOrEmpty(info.FadeSound) && info.Duration > 0)
			{
				var fadeDelay = System.Math.Max(1, info.Duration - info.FadeSoundAdvance);
				var fadeSound = info.FadeSound;
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new DelayedAction(fadeDelay, () => Game.Sound.Play(SoundType.World, fadeSound, targetPos)));
				});
			}

			if (info.PowerOutageDuration > 0)
			{
				var powerManager = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
				if (powerManager != null && info.PowerOutageDuration > powerManager.PowerOutageRemainingTicks)
					powerManager.TriggerPowerOutage(info.PowerOutageDuration);
			}
		}

		public IEnumerable<Actor> EligibleStructuresAt(WPos center)
		{
			foreach (var actor in Self.World.FindActorsInCircle(center, info.Radius))
			{
				if (actor.IsDead || actor.Disposed || !actor.IsInWorld || actor.Owner != Self.Owner)
					continue;

				if (!info.ValidTargetTypes.IsEmpty && !actor.GetEnabledTargetTypes().Overlaps(info.ValidTargetTypes))
					continue;

				foreach (var ext in actor.TraitsImplementing<ExternalCondition>())
				{
					if (ext.Info.Condition == info.Condition && ext.CanGrantCondition(Self))
					{
						yield return actor;
						break;
					}
				}
			}
		}

		sealed class SelectForceShieldTarget : OrderGenerator
		{
			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			public override bool AllowMinimapOrders => false;
			readonly ForceShieldPower power;
			readonly SupportPowerManager manager;
			readonly string order;
			readonly Sprite tile;
			readonly float alpha;
			readonly int cellRadius;

			public SelectForceShieldTarget(World world, string order, SupportPowerManager manager, ForceShieldPower power)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;
				cellRadius = System.Math.Max(1, power.info.Radius.Length / 1024);

				var sequence = world.Map.Sequences.GetSequence(power.info.FootprintImage, power.info.FootprintSequence);
				tile = sequence.GetSprite(0);
				alpha = sequence.GetAlpha(0);
			}

			bool HasValidTarget(World world, CPos cell)
			{
				return power.EligibleStructuresAt(world.Map.CenterOfCell(cell)).Any();
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				world.CancelInputMode();
				if (HasValidTarget(world, cell))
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
				foreach (var unit in power.EligibleStructuresAt(world.Map.CenterOfCell(xy)))
				{
					var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
					if (decorations != null)
						foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Cyan))
							yield return d;
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var pal = wr.Palette(TileSet.TerrainPaletteInternalName);

				foreach (var t in world.Map.FindTilesInCircle(xy, cellRadius))
					yield return new SpriteRenderable(tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, pal, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return HasValidTarget(world, cell) ? power.info.Cursor : power.info.BlockedCursor;
			}
		}
	}
}

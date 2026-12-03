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
	[Desc("Yuri Psychic Dominator superweapon: inflicts heavy psychic blast damage and",
		"permanently mind-controls surviving capturable units in the inner 3x3 strike zone.")]
	public sealed class PsychicDominatorPowerInfo : SupportPowerInfo
	{
		[WeaponReference]
		[Desc("Weapon detonated for the psychic blast wave.")]
		public readonly string BlastWeapon = "PsychicDominatorBlast";

		[Desc("Delay in ticks between activation and psychic strike impact.")]
		public readonly int ImpactDelay = 75;

		[Desc("Size of the inner permanent mind-control footprint.")]
		public readonly CVec CaptureDimensions = new(3, 3);

		[Desc("Inner permanent mind-control cells marked with 'x'.")]
		public readonly string CaptureFootprint = "xxx xxx xxx";

		[Desc("Target types excluded from permanent mind control (structures are damaged instead of captured; airborne units are immune).")]
		public readonly BitSet<TargetableType> ExcludedCaptureTargetTypes = new("Structure", "Air");

		[Desc("Sound played when the Psychic Dominator activates.")]
		public readonly string ActivateSound = "spsyact.wav";

		[Desc("Sound played when the psychic shockwave strikes.")]
		public readonly string ImpactSound = "spsyimp.wav";

		[Desc("Optional visual effect sprite image played at impact.")]
		public readonly string EffectImage = "ring1";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string EffectSequence = "idle";

		[PaletteReference]
		public readonly string EffectPalette = "effect";

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string FootprintSequence = "target-select";

		public override object Create(ActorInitializer init) { return new PsychicDominatorPower(init.Self, this); }
	}

	public sealed class PsychicDominatorPower : SupportPower
	{
		readonly PsychicDominatorPowerInfo info;
		readonly char[] captureFootprint;

		public PsychicDominatorPower(Actor self, PsychicDominatorPowerInfo info)
			: base(self, info)
		{
			this.info = info;
			captureFootprint = info.CaptureFootprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new SelectPsychicDominatorTarget(Self.World, order, manager, this);
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type == TargetType.Invalid)
				return;

			base.Activate(self, order, manager);
			PlayLaunchSounds();

			var world = self.World;
			var firingOwner = self.Owner;
			var targetPos = order.Target.CenterPosition;
			var centerCell = world.Map.CellContaining(targetPos);

			if (!string.IsNullOrEmpty(info.ActivateSound))
				Game.Sound.Play(SoundType.World, info.ActivateSound, targetPos);

			static bool IsProtectedFromMindControl(Actor victim, Actor attacker)
			{
				var temporal = victim.TraitOrDefault<TemporalErasable>();
				if (temporal != null && temporal.IsFrozen)
					return true;

				var probe = new Damage(1);
				foreach (var mod in victim.TraitsImplementing<IDamageModifier>())
					if (mod.GetDamageModifier(attacker, probe) <= 0)
						return true;

				return false;
			}

			void ExecuteStrike()
			{
				if (world.Disposing)
					return;

				var strikeSource = !self.Disposed && self.Owner == firingOwner ? self : firingOwner.PlayerActor;

				if (!string.IsNullOrEmpty(info.ImpactSound))
					Game.Sound.Play(SoundType.World, info.ImpactSound, targetPos);

				if (Game.Renderer != null
					&& !string.IsNullOrEmpty(info.EffectImage)
					&& !string.IsNullOrEmpty(info.EffectSequence)
					&& world.Map.Sequences.Images.Contains(info.EffectImage)
					&& world.Map.Sequences.HasSequence(info.EffectImage, info.EffectSequence))
				{
					world.Add(new SpriteEffect(targetPos, world, info.EffectImage, info.EffectSequence, info.EffectPalette));
				}

				// 1. Permanently capture eligible units in the inner 3x3 domination core in deterministic ActorID order
				var captured = new HashSet<Actor>();
				var candidates = new List<Actor>();
				foreach (var cell in CellsMatching(centerCell, captureFootprint, info.CaptureDimensions))
				{
					if (!world.Map.Contains(cell))
						continue;

					foreach (var actor in world.ActorMap.GetActorsAt(cell))
					{
						if (actor.IsDead || actor.Disposed || !actor.IsInWorld || !captured.Add(actor))
							continue;

						candidates.Add(actor);
					}
				}

				candidates.Sort((a, b) => a.ActorID.CompareTo(b.ActorID));

				foreach (var actor in candidates)
				{
					if (actor.IsDead || actor.Disposed || !actor.IsInWorld)
						continue;

					if (actor.Owner == firingOwner || actor.Owner.NonCombatant)
						continue;

					if (!info.ExcludedCaptureTargetTypes.IsEmpty && actor.GetEnabledTargetTypes().Overlaps(info.ExcludedCaptureTargetTypes))
						continue;

					if (IsProtectedFromMindControl(actor, strikeSource))
						continue;

					var mc = actor.TraitOrDefault<MindControllable>();
					if (mc != null && !mc.IsTraitDisabled && !mc.IsTraitPaused)
						mc.ApplyPermanentMindControl(actor, firingOwner);
				}

				// 2. Defer psychic shockwave blast until queued ChangeOwner tasks flush so newly captured units are not blasted as enemies
				if (!string.IsNullOrEmpty(info.BlastWeapon) && world.Map.Rules.Weapons.TryGetValue(info.BlastWeapon.ToLowerInvariant(), out var weapon))
				{
					world.AddFrameEndTask(w =>
					{
						if (w.Disposing)
							return;

						var blastSource = !self.Disposed && self.Owner == firingOwner ? self : firingOwner.PlayerActor;
						weapon.Impact(Target.FromPos(targetPos), blastSource);
					});
				}
			}

			if (info.ImpactDelay <= 0)
				world.AddFrameEndTask(_ => ExecuteStrike());
			else
				world.AddFrameEndTask(w => w.Add(new DelayedAction(info.ImpactDelay, ExecuteStrike)));
		}

		sealed class SelectPsychicDominatorTarget : OrderGenerator
		{
			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			readonly PsychicDominatorPower power;
			readonly SupportPowerManager manager;
			readonly string order;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite tile;
			readonly float alpha;

			public SelectPsychicDominatorTarget(World world, string order, SupportPowerManager manager, PsychicDominatorPower power)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;
				footprint = power.captureFootprint;
				dimensions = power.info.CaptureDimensions;

				var sequence = world.Map.Sequences.GetSequence(power.info.FootprintImage, power.info.FootprintSequence);
				tile = sequence.GetSprite(0);
				alpha = sequence.GetAlpha(0);
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				world.CancelInputMode();
				if (world.Map.Contains(cell))
					yield return new Order(order, manager.Self, Target.FromCell(world, cell), false) { SuppressVisualFeedback = true };
			}

			protected override void Tick(World world)
			{
				if (!manager.Powers.TryGetValue(order, out var p) || !p.Active || !p.Ready)
					world.CancelInputMode();
			}

			protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }
			protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world) { yield break; }

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var pal = wr.Palette(TileSet.TerrainPaletteInternalName);

				foreach (var t in power.CellsMatching(xy, footprint, dimensions))
					yield return new SpriteRenderable(tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, pal, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return world.Map.Contains(cell) ? power.info.Cursor : power.info.BlockedCursor;
			}
		}
	}
}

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

using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	[Desc("Yuri Genetic Mutator superweapon: transforms all eligible infantry in a 3x3 area into Brutes controlled by the firing player.")]
	public sealed class GeneticMutatorPowerInfo : SupportPowerInfo
	{
		[ActorReference]
		[Desc("Actor type created from each mutated infantry unit.")]
		public readonly string MutatedActor = "brute";

		[Desc("Circular mutation radius (retail YR GeneticConverterSpecial Range = 5). Set to 0 to fall back to Footprint.")]
		public readonly WDist Radius = WDist.FromCells(5);

		[Desc("Size of the affected footprint when Radius is 0.")]
		public readonly CVec Dimensions = new(3, 3);

		[Desc("Affected cells marked with 'x' when Radius is 0.")]
		public readonly string Footprint = "xxx xxx xxx";

		[Desc("Target types eligible for genetic mutation.")]
		public readonly BitSet<TargetableType> ValidTargetTypes = new("Infantry");

		[Desc("Actor types immune to Genetic Mutator (retail YR mutates human heroes like Tanya, Boris, and Yuri Prime, but not Brutes or non-human animals).")]
		public readonly FrozenSet<string> ImmuneActors = new HashSet<string>
		{
			"brute", "dog", "adog", "cow", "all", "polarb", "josh", "caml", "dnoa", "dnob"
		}.ToFrozenSet();

		[Desc("Sound played when the Genetic Mutator strikes.")]
		public readonly string OnFireSound = "sgenon.wav";

		[Desc("Sound played when infantry melt/mutate into Brutes (retail GENDEATH InfantryMelt).")]
		public readonly string VictimMutateSound = "igenmela.wav";

		[Desc("Visual effect sprite image played on each mutated victim (retail InfantryMutate = GENDEATH).")]
		public readonly string EffectImage = "gendeath";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string EffectSequence = "idle";

		[PaletteReference]
		public readonly string EffectPalette = "effect";

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string FootprintSequence = "target-select";

		public override object Create(ActorInitializer init) { return new GeneticMutatorPower(init.Self, this); }
	}

	public sealed class GeneticMutatorPower : SupportPower
	{
		readonly GeneticMutatorPowerInfo info;
		readonly char[] footprint;

		public GeneticMutatorPower(Actor self, GeneticMutatorPowerInfo info)
			: base(self, info)
		{
			this.info = info;
			footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			self.World.OrderGenerator = new SelectGeneticMutatorTarget(Self.World, order, manager, this);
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

			if (!string.IsNullOrEmpty(info.OnFireSound))
				Game.Sound.Play(SoundType.World, info.OnFireSound, targetPos);

			var canPlayEffect = Game.Renderer != null
				&& !string.IsNullOrEmpty(info.EffectImage)
				&& !string.IsNullOrEmpty(info.EffectSequence)
				&& world.Map.Sequences.Images.Contains(info.EffectImage)
				&& world.Map.Sequences.HasSequence(info.EffectImage, info.EffectSequence);

			var victims = CollectEligibleInfantry(centerCell, targetPos, self).OrderBy(a => a.ActorID).ToArray();
			var mutatedType = info.MutatedActor.ToLowerInvariant();
			if (victims.Length == 0 || !world.Map.Rules.Actors.TryGetValue(mutatedType, out var mutatedActorInfo))
			{
				if (canPlayEffect)
					world.AddFrameEndTask(w => w.Add(new SpriteEffect(targetPos, w, info.EffectImage, info.EffectSequence, info.EffectPalette)));

				return;
			}

			if (!string.IsNullOrEmpty(info.VictimMutateSound))
				Game.Sound.Play(SoundType.World, info.VictimMutateSound, targetPos);

			var mutatedMobileInfo = mutatedActorInfo.TraitInfoOrDefault<MobileInfo>();

			world.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				Locomotor mutatedLocomotor = null;
				if (mutatedMobileInfo != null)
				{
					foreach (var loc in w.WorldActor.TraitsImplementing<Locomotor>())
					{
						if (loc.Info.Name == mutatedMobileInfo.Locomotor)
						{
							mutatedLocomotor = loc;
							break;
						}
					}
				}

				foreach (var victim in victims)
				{
					if (victim.IsDead || victim.Disposed || !victim.IsInWorld)
						continue;

					var victimPos = victim.CenterPosition;
					var cell = victim.Location;
					var facing = victim.TraitOrDefault<IFacing>()?.Facing ?? WAngle.Zero;
					var subCell = victim.TraitOrDefault<Mobile>()?.FromSubCell ?? SubCell.Any;

					if (canPlayEffect)
						w.Add(new SpriteEffect(victimPos, w, info.EffectImage, info.EffectSequence, info.EffectPalette));

					// Do not strand mutated Brutes on impassable terrain (e.g. swimming Navy SEALs over Water)
					if (mutatedLocomotor != null && (!w.Map.Contains(cell) || mutatedLocomotor.MovementCostForCell(cell) == short.MaxValue))
					{
						victim.Kill(!self.Disposed ? self : firingOwner.PlayerActor);
						continue;
					}

					// Release any mind-control link cleanly before replacing the actor.
					var mc = victim.TraitOrDefault<MindControllable>();
					if (mc != null && mc.Master != null)
						mc.UnlinkMaster(victim, mc.Master);

					// Remove from World/ActorMap immediately so FreeSubCell sees the vacated subcell before spawning the Brute.
					w.Remove(victim);
					victim.Dispose();

					var freeSubCell = w.ActorMap.FreeSubCell(cell, subCell);
					if (freeSubCell == SubCell.Invalid)
						freeSubCell = w.ActorMap.FreeSubCell(cell);
					if (freeSubCell == SubCell.Invalid)
						freeSubCell = SubCell.First;

					w.CreateActor(mutatedType,
					[
						new OwnerInit(firingOwner),
						new LocationInit(cell),
						new SubCellInit(freeSubCell),
						new FacingInit(facing),
					]);
				}
			});
		}

		IEnumerable<CPos> AffectedCells(CPos centerCell)
		{
			if (info.Radius > WDist.Zero)
			{
				var cellRadius = (info.Radius.Length + 1023) / 1024;
				return Self.World.Map.FindTilesInCircle(centerCell, cellRadius);
			}

			return CellsMatching(centerCell, footprint, info.Dimensions);
		}

		IEnumerable<Actor> CollectEligibleInfantry(CPos centerCell, WPos targetPos, Actor attacker)
		{
			var seen = new HashSet<Actor>();
			var probe = new Damage(1);
			var candidates = info.Radius > WDist.Zero
				? Self.World.FindActorsInCircle(targetPos, info.Radius)
				: CellsMatching(centerCell, footprint, info.Dimensions)
					.Where(Self.World.Map.Contains)
					.SelectMany(Self.World.ActorMap.GetActorsAt);

			foreach (var actor in candidates)
			{
				if (!seen.Add(actor) || actor.IsDead || actor.Disposed || !actor.IsInWorld)
					continue;

				if (info.ImmuneActors.Contains(actor.Info.Name))
					continue;

				if (!info.ValidTargetTypes.IsEmpty && !actor.GetEnabledTargetTypes().Overlaps(info.ValidTargetTypes))
					continue;

				var temporal = actor.TraitOrDefault<TemporalErasable>();
				if (temporal != null && temporal.IsFrozen)
					continue;

				var invulnerable = false;
				foreach (var mod in actor.TraitsImplementing<IDamageModifier>())
				{
					if (mod.GetDamageModifier(attacker, probe) <= 0)
					{
						invulnerable = true;
						break;
					}
				}

				if (invulnerable)
					continue;

				yield return actor;
			}
		}

		sealed class SelectGeneticMutatorTarget : OrderGenerator
		{
			protected override MouseActionType ActionType => MouseActionType.SupportPower;
			readonly GeneticMutatorPower power;
			readonly SupportPowerManager manager;
			readonly string order;
			readonly Sprite tile;
			readonly float alpha;

			public SelectGeneticMutatorTarget(World world, string order, SupportPowerManager manager, GeneticMutatorPower power)
				: base(world)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;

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

				foreach (var t in power.AffectedCells(xy))
					yield return new SpriteRenderable(tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, pal, 1f, alpha, Vector3.One, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return world.Map.Contains(cell) ? power.info.Cursor : power.info.BlockedCursor;
			}
		}
	}
}

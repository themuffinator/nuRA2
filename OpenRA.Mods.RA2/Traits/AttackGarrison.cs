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
using System.Collections.Immutable;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows occupants inside a Garrisonable building to fire their garrison armaments out of the structure using retail round-robin cadence.")]
	public class AttackGarrisonInfo : AttackOmniInfo, Requires<GarrisonableInfo>
	{
		[Desc("Image containing the muzzle flash sequence played when occupants fire.")]
		public readonly string MuzzleImage = "ucflash";

		[SequenceReference(nameof(MuzzleImage), allowNullImage: true)]
		[Desc("Muzzle flash sequence played at a window offset when occupants fire.")]
		public readonly string MuzzleSequence = "idle";

		[PaletteReference]
		public readonly string MuzzlePalette = "effect";

		[Desc("Percentage damage multiplier applied to garrisoned weapon shots (100 in classic RA2, 120 in Yuri's Revenge).")]
		public readonly int DamageMultiplier = 100;

		[Desc("Percentage rate-of-fire multiplier applied to the shared building ROF timer (100 in classic RA2, 120 in Yuri's Revenge).")]
		public readonly int RofMultiplier = 100;

		[Desc("If non-zero, overrides garrison range to (min(Width, Height) / 2) cells + OccupyWeaponRange (5c0 in Yuri's Revenge).")]
		public readonly WDist OccupyWeaponRange = WDist.Zero;

		[Desc("Optional flattened screen-pixel muzzle flash offsets (x0, y0, x1, y1, ...) relative to the building top vertex (retail art.ini MuzzleFlash0..N).")]
		public readonly ImmutableArray<int> MuzzlePixelOffsets = [];

		public override object Create(ActorInitializer init) { return new AttackGarrison(init.Self, this); }
	}

	public class AttackGarrison : AttackOmni, ISync, INotifyGarrisonChanged, IRender
	{
		public new readonly AttackGarrisonInfo Info;

		readonly List<Armament> garrisonArmaments = [];
		readonly Dictionary<Actor, IFacing> occupantFacings = [];
		readonly Dictionary<Actor, IPositionable> occupantPositions = [];
		readonly Dictionary<Actor, string> occupantMuzzleImages = [];
		readonly List<(Animation Animation, WVec RenderOffset)> muzzles = [];
		Garrisonable garrisonable;
		INotifyAttack[] notifyAttacks;
		IFirepowerModifier[] buildingFirepowerModifiers;
		WVec[] fireOffsets;
		int muzzleZOffset;
		int muzzleDepthPush;

		[VerifySync]
		public int FiringOccupantIndex { get; private set; }

		[VerifySync]
		public int ReloadTicks { get; private set; }

		public AttackGarrison(Actor self, AttackGarrisonInfo info)
			: base(self, info)
		{
			Info = info;
		}

		protected override void Created(Actor self)
		{
			garrisonable = self.Trait<Garrisonable>();
			notifyAttacks = self.TraitsImplementing<INotifyAttack>().ToArray();
			buildingFirepowerModifiers = self.TraitsImplementing<IFirepowerModifier>().ToArray();
			var building = self.Info.TraitInfoOrDefault<BuildingInfo>();
			var w = building != null ? building.Dimensions.X : 1;
			var h = building != null ? building.Dimensions.Y : 1;
			var tileScale = self.World.Map.Grid.TileScale;
			muzzleDepthPush = (w + h) * tileScale / 4 + 512;
			muzzleZOffset = (w + h) * tileScale / 2 + 1024;
			fireOffsets = BuildFireOffsets(self);
			base.Created(self);
		}

		public WDist GetRetailOccupyRange(Actor self)
		{
			var building = self.Info.TraitInfoOrDefault<BuildingInfo>();
			var halfMinDim = building != null ? Math.Min(building.Dimensions.X, building.Dimensions.Y) / 2 : 0;
			return new WDist(halfMinDim * 1024 + Info.OccupyWeaponRange.Length);
		}

		WVec[] BuildFireOffsets(Actor self)
		{
			var building = self.Info.TraitInfoOrDefault<BuildingInfo>();
			if (Info.MuzzlePixelOffsets.Length >= 2)
			{
				var w = building != null ? building.Dimensions.X : 1;
				var h = building != null ? building.Dimensions.Y : 1;
				var tileSize = self.World.Map.Rules.TerrainInfo.TileSize;
				var tileScale = self.World.Map.Grid.TileScale;

				// Retail BuildingClass::GetRenderCoords (vtbl+0xAC) anchors MuzzleFlash pixels at the footprint's top vertex.
				var originPxX = -(w - h) * tileSize.Width / 4;
				var originPxY = -(w + h) * tileSize.Height / 4;

				var count = Info.MuzzlePixelOffsets.Length / 2;
				var result = new WVec[count];
				for (var i = 0; i < count; i++)
				{
					var relPxX = originPxX + Info.MuzzlePixelOffsets[i * 2];
					var relPxY = originPxY + Info.MuzzlePixelOffsets[i * 2 + 1];
					var wx = relPxX * tileScale / tileSize.Width;
					var wy = relPxY >= 0 ? relPxY * tileScale / tileSize.Height : 0;
					var wz = relPxY < 0 ? -relPxY * tileScale / tileSize.Height : 0;
					result[i] = new WVec(wx, wy, wz);
				}

				return result;
			}

			var halfX = building != null ? Math.Max(256, building.Dimensions.X * 256) : 384;
			var halfY = building != null ? Math.Max(256, building.Dimensions.Y * 256) : 384;
			const int Z = 512;

			return
			[
				new WVec(halfX, 0, Z),
				new WVec(-halfX, 0, Z),
				new WVec(0, halfY, Z),
				new WVec(0, -halfY, Z),
				new WVec(halfX / 2, halfY / 2, Z + 256),
				new WVec(-halfX / 2, -halfY / 2, Z + 256),
				new WVec(halfX / 2, -halfY / 2, Z + 256),
				new WVec(-halfX / 2, halfY / 2, Z + 256),
			];
		}

		protected override Func<IEnumerable<Armament>> InitializeGetArmaments(Actor self)
		{
			return () => garrisonArmaments;
		}

		void INotifyGarrisonChanged.OnOccupantEntered(Actor self, Actor occupant)
		{
			var occFacing = occupant.TraitOrDefault<IFacing>();
			if (occFacing != null)
				occupantFacings[occupant] = occFacing;

			var occPos = occupant.TraitOrDefault<IPositionable>();
			if (occPos != null)
				occupantPositions[occupant] = occPos;

			var garrisonerMuzzle = occupant.Info.TraitInfoOrDefault<GarrisonerInfo>()?.MuzzleImage;
			if (!string.IsNullOrEmpty(garrisonerMuzzle))
				occupantMuzzleImages[occupant] = garrisonerMuzzle;

			foreach (var armament in occupant.TraitsImplementing<Armament>())
			{
				if (!Info.Armaments.Contains(armament.Info.Name))
					continue;

				armament.AddNotifyAttacks(self, notifyAttacks);
				garrisonArmaments.Add(armament);
			}
		}

		void INotifyGarrisonChanged.OnOccupantExited(Actor self, Actor occupant)
		{
			occupantFacings.Remove(occupant);
			occupantPositions.Remove(occupant);
			occupantMuzzleImages.Remove(occupant);

			for (var i = garrisonArmaments.Count - 1; i >= 0; i--)
			{
				var armament = garrisonArmaments[i];
				if (armament.Actor == occupant)
				{
					armament.RemoveNotifyAttacks(notifyAttacks);
					garrisonArmaments.RemoveAt(i);
				}
			}

			if (garrisonable.OccupantCount == 0)
			{
				FiringOccupantIndex = 0;
				ReloadTicks = 0;
			}
			else if (FiringOccupantIndex >= garrisonable.OccupantCount)
			{
				FiringOccupantIndex %= garrisonable.OccupantCount;
			}
		}

		protected override void Tick(Actor self)
		{
			base.Tick(self);

			if (ReloadTicks > 0)
				ReloadTicks--;

			// Note: World.Tick already ticks ITick traits (including Armament) for actors removed from the world while garrisoned.
			for (var i = muzzles.Count - 1; i >= 0; i--)
				muzzles[i].Animation.Tick();
		}

		Armament FindActiveArmamentForOccupant(Actor self, Actor occupant, in Target target)
		{
			for (var i = 0; i < garrisonArmaments.Count; i++)
			{
				var arm = garrisonArmaments[i];
				if (arm.Actor != occupant || arm.IsTraitDisabled || arm.IsTraitPaused)
					continue;

				if (!arm.Weapon.IsValidAgainst(target, self.World, self))
					continue;

				if (!target.IsInRange(self.CenterPosition, arm.MaxRange()))
					continue;

				if (arm.Weapon.MinRange != WDist.Zero && target.IsInRange(self.CenterPosition, arm.Weapon.MinRange))
					continue;

				return arm;
			}

			return null;
		}

		public override void DoAttack(Actor self, in Target target)
		{
			if (ReloadTicks > 0 || !CanAttack(self, target))
				return;

			var occupants = garrisonable.Occupants;
			var occCount = occupants.Count;
			if (occCount == 0)
				return;

			var startSlot = FiringOccupantIndex % occCount;
			Actor firingOccupant = null;
			Armament firingArmament = null;
			var chosenSlot = startSlot;

			for (var step = 0; step < occCount; step++)
			{
				var slot = (startSlot + step) % occCount;
				var candidate = occupants[slot];
				if (candidate.IsDead || candidate.Disposed)
					continue;

				var arm = FindActiveArmamentForOccupant(self, candidate, target);
				if (arm != null)
				{
					firingOccupant = candidate;
					firingArmament = arm;
					chosenSlot = slot;
					break;
				}
			}

			if (firingOccupant == null || firingArmament == null)
				return;

			var pos = self.CenterPosition;
			var windowOffset = fireOffsets[chosenSlot % fireOffsets.Length];
			var muzzlePos = pos + windowOffset;
			var targetPos = GetTargetPosition(pos, target);
			var targetYaw = (targetPos - pos).Yaw;

			if (occupantFacings.TryGetValue(firingOccupant, out var occFacing))
				occFacing.Facing = targetYaw;

			if (occupantPositions.TryGetValue(firingOccupant, out var occPos))
				occPos.SetCenterPosition(firingOccupant, muzzlePos);

			var weapon = firingArmament.Weapon;
			var barrel = firingArmament.Barrels.Length > 0 ? firingArmament.Barrels[0] : null;
			if (barrel != null)
			{
				for (var i = 0; i < notifyAttacks.Length; i++)
					notifyAttacks[i].PreparingAttack(self, target, firingArmament, barrel);
			}

			var passiveTarget = weapon.TargetActorCenter
				? target.CenterPosition
				: target.Positions.ClosestToIgnoringPath(muzzlePos);

			var rangeBonus = WDist.Zero;
			var garrisoner = firingOccupant.TraitOrDefault<Garrisoner>();
			if (garrisoner != null)
				rangeBonus = ((IRangeBonus)garrisoner).GetRangeBonus();

			// Retail TechnoClass::Fire applies building-level firepower modifiers (e.g. handicaps/crates) and
			// Rules->OccupyDamageMultiplier without stacking occupant veteran/elite firepower bonuses.
			var damageModifiers = BuildDamageModifiers();
			var args = new ProjectileArgs
			{
				Weapon = weapon,
				Facing = targetYaw,
				CurrentMuzzleFacing = () => targetYaw,

				DamageModifiers = damageModifiers,
				InaccuracyModifiers = [],
				RangeModifiers = [],
				RangeBonus = rangeBonus,

				Source = muzzlePos,
				CurrentSource = () => muzzlePos,
				SourceActor = firingOccupant,
				PassiveTarget = passiveTarget,
				GuidedTarget = target
			};

			if (weapon.Projectile != null)
			{
				var projectile = weapon.Projectile.Create(args);
				if (projectile != null)
					self.World.Add(projectile);

				if (weapon.Report != null && weapon.Report.Length > 0)
					Game.Sound.Play(SoundType.World, weapon.Report, self.World, muzzlePos);
			}

			if (barrel != null)
			{
				for (var i = 0; i < notifyAttacks.Length; i++)
					notifyAttacks[i].Attacking(self, target, firingArmament, barrel);
			}

			var muzzleImage = occupantMuzzleImages.TryGetValue(firingOccupant, out var customMuzzle)
				? customMuzzle
				: Info.MuzzleImage;
			SpawnMuzzleFlash(self, windowOffset, muzzleImage);

			// Retail round-robin advance & shared building ROF: floor(floor(weapon.ROF / count) / OccupyROFMultiplier).
			FiringOccupantIndex = (chosenSlot + 1) % occCount;
			var perOccupantRof = Math.Max(1, weapon.ReloadDelay / occCount);
			var rofMult = Math.Max(1, Info.RofMultiplier);
			ReloadTicks = Math.Max(1, perOccupantRof * 100 / rofMult);
		}

		int[] BuildDamageModifiers()
		{
			var hasOccupyMult = Info.DamageMultiplier != 100;
			var count = buildingFirepowerModifiers.Length + (hasOccupyMult ? 1 : 0);
			if (count == 0)
				return [];

			var mods = new int[count];
			for (var i = 0; i < buildingFirepowerModifiers.Length; i++)
				mods[i] = buildingFirepowerModifiers[i].GetFirepowerModifier();

			if (hasOccupyMult)
				mods[buildingFirepowerModifiers.Length] = Info.DamageMultiplier;

			return mods;
		}

		void SpawnMuzzleFlash(Actor self, WVec windowOffset, string muzzleImage)
		{
			if (Game.Renderer == null || string.IsNullOrEmpty(muzzleImage) || string.IsNullOrEmpty(Info.MuzzleSequence))
				return;

			var sequences = self.World.Map.Sequences;
			if (!sequences.Images.Contains(muzzleImage) || !sequences.HasSequence(muzzleImage, Info.MuzzleSequence))
			{
				muzzleImage = Info.MuzzleImage;
				if (string.IsNullOrEmpty(muzzleImage) || !sequences.Images.Contains(muzzleImage) || !sequences.HasSequence(muzzleImage, Info.MuzzleSequence))
					return;
			}

			var muzzleAnim = new Animation(self.World, muzzleImage);

			// Push equally in +Y and +Z so ScreenPosition.Y is unchanged while GPU depth clears the building's sprite Offset.Z.
			var renderOffset = new WVec(windowOffset.X, windowOffset.Y + muzzleDepthPush, windowOffset.Z + muzzleDepthPush);
			var entry = (muzzleAnim, renderOffset);
			muzzles.Add(entry);
			muzzleAnim.PlayThen(Info.MuzzleSequence, () => muzzles.Remove(entry));
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (muzzles.Count == 0)
				return [];

			return RenderMuzzles(self, wr);
		}

		IEnumerable<IRenderable> RenderMuzzles(Actor self, WorldRenderer wr)
		{
			var palette = wr.Palette(Info.MuzzlePalette);
			var center = self.CenterPosition;
			for (var i = 0; i < muzzles.Count; i++)
			{
				var (anim, renderOffset) = muzzles[i];
				var pos = center + renderOffset;
				foreach (var r in anim.Render(pos, WVec.Zero, center.Y - pos.Y + muzzleZOffset, palette))
					yield return r;
			}
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			return [];
		}
	}
}

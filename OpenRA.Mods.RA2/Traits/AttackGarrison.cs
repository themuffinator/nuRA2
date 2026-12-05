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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows occupants inside a Garrisonable building to fire their garrison armaments out of the structure.")]
	public class AttackGarrisonInfo : AttackOmniInfo, Requires<GarrisonableInfo>
	{
		[Desc("Image containing the muzzle flash sequence played when occupants fire.")]
		public readonly string MuzzleImage = "ucflash";

		[SequenceReference(nameof(MuzzleImage), allowNullImage: true)]
		[Desc("Muzzle flash sequence played at a window offset when occupants fire.")]
		public readonly string MuzzleSequence = "idle";

		[PaletteReference]
		public readonly string MuzzlePalette = "effect";

		public override object Create(ActorInitializer init) { return new AttackGarrison(init.Self, this); }
	}

	public class AttackGarrison : AttackOmni, INotifyGarrisonChanged, IRender
	{
		public new readonly AttackGarrisonInfo Info;

		readonly List<Armament> garrisonArmaments = [];
		readonly Dictionary<Actor, IFacing> occupantFacings = [];
		readonly Dictionary<Actor, IPositionable> occupantPositions = [];
		readonly Dictionary<Actor, string> occupantMuzzleImages = [];
		readonly List<AnimationWithOffset> muzzles = [];
		INotifyAttack[] notifyAttacks;
		WVec[] fireOffsets;

		public AttackGarrison(Actor self, AttackGarrisonInfo info)
			: base(self, info)
		{
			Info = info;
		}

		protected override void Created(Actor self)
		{
			notifyAttacks = self.TraitsImplementing<INotifyAttack>().ToArray();
			fireOffsets = BuildFireOffsets(self);
			base.Created(self);
		}

		static WVec[] BuildFireOffsets(Actor self)
		{
			var building = self.Info.TraitInfoOrDefault<BuildingInfo>();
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
		}

		protected override void Tick(Actor self)
		{
			base.Tick(self);

			// Note: World.Tick already ticks ITick traits (including Armament) for actors removed from the world while garrisoned.
			for (var i = muzzles.Count - 1; i >= 0; i--)
				muzzles[i].Animation.Tick();
		}

		public override void DoAttack(Actor self, in Target target)
		{
			if (!CanAttack(self, target))
				return;

			var pos = self.CenterPosition;
			var targetPos = GetTargetPosition(pos, target);
			var targetYaw = (targetPos - pos).Yaw;

			for (var i = 0; i < garrisonArmaments.Count; i++)
			{
				var armament = garrisonArmaments[i];
				if (armament.IsTraitDisabled)
					continue;

				var occupant = armament.Actor;
				if (occupant.IsDead || occupant.Disposed)
					continue;

				var windowOffset = fireOffsets[self.World.SharedRandom.Next(fireOffsets.Length)];

				if (occupantFacings.TryGetValue(occupant, out var occFacing))
					occFacing.Facing = targetYaw;

				if (occupantPositions.TryGetValue(occupant, out var occPos))
					occPos.SetCenterPosition(occupant, pos + windowOffset);

				if (!armament.CheckFire(occupant, null, target))
					continue;

				var muzzleImage = occupantMuzzleImages.TryGetValue(occupant, out var customMuzzle)
					? customMuzzle
					: Info.MuzzleImage;
				SpawnMuzzleFlash(self, windowOffset, muzzleImage);
			}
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
			var muzzleFlash = new AnimationWithOffset(muzzleAnim, () => windowOffset, () => false, p => RenderUtils.ZOffsetFromCenter(self, p, 1024));
			muzzles.Add(muzzleFlash);
			muzzleAnim.PlayThen(Info.MuzzleSequence, () => muzzles.Remove(muzzleFlash));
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
			for (var i = 0; i < muzzles.Count; i++)
				foreach (var r in muzzles[i].Render(self, palette))
					yield return r;
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			return [];
		}
	}
}

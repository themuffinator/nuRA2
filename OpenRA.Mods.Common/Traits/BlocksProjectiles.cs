#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("This actor blocks bullets and missiles with 'Blockable' property.")]
	public class BlocksProjectilesInfo : ConditionalTraitInfo, IBlocksProjectilesInfo
	{
		public readonly WDist Height = WDist.FromCells(1);

		[Desc("Determines what projectiles to block based on their allegiance to the wall owner.")]
		public readonly PlayerRelationship ValidRelationships = PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy;

		public override object Create(ActorInitializer init) { return new BlocksProjectiles(this); }
	}

	public class BlocksProjectiles : ConditionalTrait<BlocksProjectilesInfo>, IBlocksProjectiles
	{
		public BlocksProjectiles(BlocksProjectilesInfo info)
			: base(info) { }

		WDist IBlocksProjectiles.BlockingHeight => Info.Height;

		PlayerRelationship IBlocksProjectiles.ValidRelationships { get { return Info.ValidRelationships; } }

		public static bool AnyBlockingActorAt(World world, WPos pos)
		{
			var dat = world.Map.DistanceAboveTerrain(pos);

			foreach (var a in world.ActorMap.GetActorsAt(world.Map.CellContaining(pos)))
			{
				if (!a.Info.HasTraitInfo<IBlocksProjectilesInfo>())
					continue;

				foreach (var t in a.TraitsImplementing<IBlocksProjectiles>())
				{
					if (t.BlockingHeight > dat && t.IsTraitEnabled())
						return true;
				}
			}

			return false;
		}

		public static bool AnyBlockingActorsBetween(World world, Player owner, WPos start, WPos end, WDist width, out WPos hit)
		{
			var xDiff = end.X - start.X;
			var yDiff = end.Y - start.Y;
			var dir = new WVec(xDiff < 0 ? -1 : 1, yDiff < 0 ? -1 : 1, 0);
			var overselect = dir * (1024 + width.Length + world.ActorMap.LargestBlockingActorRadius.Length);
			var halfLineWidth = width.Length / 2;
			var length = (end - start).Length;

			foreach (var a in world.ActorMap.ActorsInBox(end + overselect, start - overselect))
			{
				if (!a.Info.HasTraitInfo<IBlocksProjectilesInfo>())
					continue;

				var projection = start.MinimumPointLineProjection(end, a.CenterPosition);
				var intersected = false;
				var hasHitShape = false;
				foreach (var targetPos in a.EnabledTargetablePositions)
				{
					if (targetPos is HitShape hitshape)
					{
						hasHitShape = true;
						if (hitshape.DistanceFromEdge(a, new WPos(projection.X, projection.Y, a.CenterPosition.Z)).Length <= halfLineWidth)
						{
							intersected = true;
							break;
						}
					}
				}

				if (!hasHitShape && (a.CenterPosition - projection).HorizontalLength <= halfLineWidth)
					intersected = true;

				if (!intersected || (projection - start).Length >= length)
					continue;

				var relationship = a.Owner.RelationshipWith(owner);
				var datComputed = false;
				var dat = WDist.Zero;
				foreach (var t in a.TraitsImplementing<IBlocksProjectiles>())
				{
					if (!t.IsTraitEnabled() || !t.ValidRelationships.HasRelationship(relationship))
						continue;

					if (!datComputed)
					{
						dat = world.Map.DistanceAboveTerrain(projection);
						datComputed = true;
					}

					if (t.BlockingHeight > dat)
					{
						hit = projection;
						return true;
					}
				}
			}

			hit = WPos.Zero;
			return false;
		}
	}
}

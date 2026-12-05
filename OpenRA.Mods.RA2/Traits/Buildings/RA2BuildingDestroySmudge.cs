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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Creates retail Red Alert 2 / Yuri's Revenge scorch marks and craters when a building is destroyed.")]
	public class RA2BuildingDestroySmudgeInfo : TraitInfo, Requires<BuildingInfo>
	{
		[Desc("Maximum random scatter offset per footprint cell (retail: +-128 leptons = 512 WDist).")]
		public readonly WDist CellScatterOffset = new(512);

		public override object Create(ActorInitializer init) { return new RA2BuildingDestroySmudge(init.Self, this); }
	}

	public class RA2BuildingDestroySmudge : INotifyKilled
	{
		readonly RA2BuildingDestroySmudgeInfo info;
		readonly Building building;

		public RA2BuildingDestroySmudge(Actor self, RA2BuildingDestroySmudgeInfo info)
		{
			this.info = info;
			building = self.Trait<Building>();
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			var smudgeLayer = self.World.WorldActor.TraitOrDefault<RA2SmudgeLayer>();
			if (smudgeLayer == null)
				return;

			// Retail BuildingClass::Destroy (0x4415F0): buildings >= 2x2 place a 2x2 scorch or crater at top-left.
			var dims = building.Info.Dimensions;
			if (dims.X >= 2 && dims.Y >= 2)
				smudgeLayer.CreateRandomBurnOrCrater(self.Location, 100, 100, forceBig: true, ignoredBuilding: self);

			// Retail BuildingClass::Drop_Survivors cleanup (0x443220): scatter 50/50 scorch or crater per footprint cell.
			var scatter = info.CellScatterOffset.Length;
			foreach (var tile in building.Info.Tiles(self.Location))
			{
				var pos = self.World.Map.CenterOfCell(tile);
				if (scatter > 0)
				{
					var dx = smudgeLayer.NextRandomRange(-scatter, scatter + 1);
					var dy = smudgeLayer.NextRandomRange(-scatter, scatter + 1);
					pos += new WVec(dx, dy, 0);
				}

				var targetCell = self.World.Map.CellContaining(pos);
				smudgeLayer.CreateRandomBurnOrCrater(targetCell, 100, 100, forceBig: false, ignoredBuilding: self);
			}
		}
	}
}

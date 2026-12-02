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

using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class UtilTest
	{
		[TestCase(4)]
		[TestCase(6)]
		[TestCase(8)]
		[TestCase(12)]
		[TestCase(16)]
		[TestCase(24)]
		[TestCase(32)]
		[TestCase(36)]
		public void IndexFacingAlwaysWithinFrameBounds(int numFrames)
		{
			for (var angle = 0; angle < 1024; angle++)
			{
				var index = Util.IndexFacing(new WAngle(angle), numFrames);
				Assert.That(index, Is.InRange(0, numFrames - 1),
					$"Angle {angle} with {numFrames} facings produced out-of-range index {index}.");
			}
		}

		[TestCase(8)]
		[TestCase(16)]
		[TestCase(32)]
		public void IndexFacingMatchesPowerOfTwoReference(int numFrames)
		{
			var step = 1024 / numFrames;
			for (var angle = 0; angle < 1024; angle++)
			{
				var expected = ((angle + step / 2) & 1023) / step;
				var actual = Util.IndexFacing(new WAngle(angle), numFrames);
				Assert.That(actual, Is.EqualTo(expected), $"Mismatch at angle {angle} for {numFrames} facings.");
			}
		}

		[TestCase(TestName = "SpreadDamageWarhead rejects duplicate adjacent Range values to prevent divide-by-zero")]
		public void SpreadDamageWarheadRejectsDuplicateRangeValues()
		{
			var yaml = MiniYaml.FromString("Range: 256, 256\nFalloff: 100, 0", "UtilTest");
			var warhead = FieldLoader.Load<SpreadDamageWarhead>(new MiniYaml("", yaml));
			Assert.Throws<YamlException>(() => ((IRulesetLoaded<WeaponInfo>)warhead).RulesetLoaded(null, null));
		}
	}
}

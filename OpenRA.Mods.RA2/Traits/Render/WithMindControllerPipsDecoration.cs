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

using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public class WithMindControllerPipsDecorationInfo : WithDecorationBaseInfo, Requires<MindControllerInfo>
	{
		[Desc("Number of pips to display. Defaults to MindControllerInfo.Capacity.")]
		public readonly int PipCount = 0;

		[Desc("If non-zero, override the spacing between adjacent pips.")]
		public readonly int2 PipStride = int2.Zero;

		[Desc("Image that defines the pip sequences.")]
		public readonly string Image = "pips";

		[SequenceReference(nameof(Image))]
		[Desc("Sequence used for indicating unused mindcontrol slots.")]
		public readonly string EmptySequence = "pip-empty";

		[SequenceReference(nameof(Image))]
		[Desc("Sequence used for indicating mindcontrolled units.")]
		public readonly string FullSequence = "pip-green";

		[SequenceReference(nameof(Image))]
		[Desc("Extra overload pip sequence shown when an infinite controller exceeds its safe limit (retail Mastermind 4th red pip).")]
		public readonly string OverloadSequence = "pip-red";

		[SequenceReference(nameof(Image))]
		[Desc("Flash sequence used for the extra overload pip during an overload damage pulse (retail OverloadPipState > 0 white pip).")]
		public readonly string OverloadFlashSequence = "pip-gray";

		[Desc("Whether to append the extra red/white overload pip when MindController.IsOverloaded.")]
		public readonly bool ShowOverloadPip = true;

		[PaletteReference]
		[FieldLoader.Require]
		public readonly string Palette = string.Empty;

		public override object Create(ActorInitializer init) { return new WithMindControllerPipsDecoration(init.Self, this); }
	}

	public class WithMindControllerPipsDecoration : WithDecorationBase<WithMindControllerPipsDecorationInfo>
	{
		readonly MindController mindController;
		readonly Animation pips;
		readonly int pipCount;

		public WithMindControllerPipsDecoration(Actor self, WithMindControllerPipsDecorationInfo info)
			: base(self, info)
		{
			mindController = self.Trait<MindController>();
			pips = new Animation(self.World, info.Image);
			pipCount = Info.PipCount > 0 ? Info.PipCount : mindController.SafeCapacity;
		}

		protected override IEnumerable<IRenderable> RenderDecoration(Actor self, WorldRenderer wr, int2 screenPos)
		{
			pips.PlayRepeating(Info.EmptySequence);

			var palette = wr.Palette(Info.Palette);
			var pipSize = int2.FromVector(pips.Image.Size);
			var pipStride = Info.PipStride != int2.Zero ? Info.PipStride : new int2(pipSize.X, 0);

			screenPos -= pipSize / 2;

			var slaveCount = mindController.SlaveCount;
			var count = pipCount > 0 ? pipCount : slaveCount;
			for (var i = 0; i < count; i++)
			{
				var sequence = i < slaveCount ? Info.FullSequence : Info.EmptySequence;
				pips.PlayRepeating(sequence);
				yield return new UISpriteRenderable(pips.Image, self.CenterPosition, screenPos.ToVector2(), 0, palette);

				screenPos += pipStride;
			}

			// Retail DrawPips (0x7095DC): append an extra 4th overload pip (red, flashing white on overload pulse)
			if (Info.ShowOverloadPip && mindController.IsOverloaded)
			{
				var overloadSeq = mindController.IsOverloadPipFlashing ? Info.OverloadFlashSequence : Info.OverloadSequence;
				pips.PlayRepeating(overloadSeq);
				yield return new UISpriteRenderable(pips.Image, self.CenterPosition, screenPos.ToVector2(), 0, palette);
			}
		}
	}
}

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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Displays occupant capacity pips for Garrisonable civilian buildings.")]
	public class WithGarrisonPipsDecorationInfo : WithDecorationBaseInfo, Requires<GarrisonableInfo>
	{
		[Desc("Number of pips to display. Defaults to Garrisonable.MaxOccupants.")]
		public readonly int PipCount = 0;

		[Desc("If non-zero, override the spacing between adjacent pips.")]
		public readonly int2 PipStride = int2.Zero;

		[Desc("Image that defines the pip sequences.")]
		public readonly string Image = "pips";

		[SequenceReference(nameof(Image))]
		[Desc("Sequence used for empty garrison slots.")]
		public readonly string EmptySequence = "pip-person-empty";

		[SequenceReference(nameof(Image))]
		[Desc("Sequence used for occupied slots that aren't defined in CustomPipSequences.")]
		public readonly string FullSequence = "pip-person-green";

		[SequenceReference(nameof(Image), dictionaryReference: LintDictionaryReference.Values)]
		[Desc("Pip sequence to use for specific occupant pip types.")]
		public readonly FrozenDictionary<string, string> CustomPipSequences = FrozenDictionary<string, string>.Empty;

		[PaletteReference]
		public readonly string Palette = "pips";

		[Desc("Uniform scale multiplier applied when rendering garrison pips.")]
		public readonly float Scale = 1f;

		[Desc("Show garrison capacity pips to all players (including enemies), matching retail RA2/YR.")]
		public readonly bool ShowToAllPlayers = true;

		public override object Create(ActorInitializer init) { return new WithGarrisonPipsDecoration(init.Self, this); }
	}

	public class WithGarrisonPipsDecoration : WithDecorationBase<WithGarrisonPipsDecorationInfo>
	{
		readonly Garrisonable garrisonable;
		readonly Animation pips;
		readonly int pipCount;

		public WithGarrisonPipsDecoration(Actor self, WithGarrisonPipsDecorationInfo info)
			: base(self, info)
		{
			garrisonable = self.Trait<Garrisonable>();
			pips = new Animation(self.World, info.Image);
			pipCount = info.PipCount > 0 ? info.PipCount : garrisonable.MaxOccupants;
		}

		string GetPipSequence(int index)
		{
			var occupants = garrisonable.Occupants;
			if (index >= occupants.Count)
				return Info.EmptySequence;

			var garrisoner = occupants[index].Info.TraitInfoOrDefault<GarrisonerInfo>();
			if (garrisoner?.CustomPipType != null && Info.CustomPipSequences.TryGetValue(garrisoner.CustomPipType, out var sequence))
				return sequence;

			return Info.FullSequence;
		}

		protected override bool ShouldRender(Actor self)
		{
			if (Info.ShowToAllPlayers)
				return !self.World.FogObscures(self);

			return base.ShouldRender(self);
		}

		protected override IEnumerable<IRenderable> RenderDecoration(Actor self, WorldRenderer wr, int2 screenPos)
		{
			pips.PlayRepeating(Info.EmptySequence);

			var palette = wr.Palette(Info.Palette);
			var scale = Info.Scale > 0f ? Info.Scale : 1f;
			var emptySize = pips.Image.Size;
			var slotSize = new int2((int)(emptySize.X * scale), (int)(emptySize.Y * scale));
			var pipStride = Info.PipStride != int2.Zero
				? Info.PipStride
				: new int2(slotSize.X + 1, 0);

			var cursorPos = screenPos - slotSize / 2;
			for (var i = 0; i < pipCount; i++)
			{
				pips.PlayRepeating(GetPipSequence(i));
				var currentSize = pips.Image.Size;
				var centerOffsetX = (slotSize.X - currentSize.X * scale) * 0.5f;
				var centerOffsetY = (slotSize.Y - currentSize.Y * scale) * 0.5f;
				var drawPos = cursorPos.ToVector2() + new Vector2(centerOffsetX, centerOffsetY);
				yield return new UISpriteRenderable(pips.Image, self.CenterPosition, drawPos, 0, palette, scale);

				cursorPos += pipStride;
			}
		}
	}
}

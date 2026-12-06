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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.Render
{
	[Desc("Clones the actor sprite with another palette below it.")]
	public class WithShadowInfo : ConditionalTraitInfo
	{
		[Desc("Color to draw shadow.")]
		public readonly Color ShadowColor = Color.FromArgb(140, 0, 0, 0);

		[Desc("Shadow position offset relative to actor position (ground level).")]
		public readonly WVec Offset = WVec.Zero;

		[Desc("Shadow Z offset relative to actor sprite.")]
		public readonly int ZOffset = -5;

		public override object Create(ActorInitializer init) { return new WithShadow(this); }
	}

	public class WithShadow : ConditionalTrait<WithShadowInfo>, IRenderModifier
	{
		readonly WithShadowInfo info;
		readonly Vector3 shadowColor;
		readonly float shadowAlpha;

		public WithShadow(WithShadowInfo info)
			: base(info)
		{
			this.info = info;

			var sColor = info.ShadowColor.ToVector4();
			shadowColor = sColor.AsVector3();
			shadowAlpha = sColor.W;
		}

		readonly List<IRenderable> inputRenderablesBuffer = [];
		readonly List<IRenderable> resultRenderablesBuffer = [];
		readonly List<Rectangle> inputBoundsBuffer = [];
		readonly List<Rectangle> resultBoundsBuffer = [];

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (IsTraitDisabled)
				return r;

			List<IRenderable> renderables;
			if (r is List<IRenderable> existingList)
				renderables = existingList;
			else
			{
				inputRenderablesBuffer.Clear();
				inputRenderablesBuffer.AddRange(r);
				renderables = inputRenderablesBuffer;
			}

			if (renderables.Count == 0)
				return renderables;

			var height = self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length;
			var shadowOffset = info.Offset - new WVec(0, 0, height);
			var zShift = height + info.ZOffset;

			resultRenderablesBuffer.Clear();
			for (var i = 0; i < renderables.Count; i++)
			{
				var s = renderables[i];
				if (!s.IsDecoration && s is IModifyableRenderable ma)
				{
					resultRenderablesBuffer.Add(ma.WithTint(shadowColor, ma.TintModifiers | TintModifiers.ReplaceColor)
						.WithAlpha(shadowAlpha)
						.OffsetBy(shadowOffset)
						.WithZOffset(s.ZOffset + zShift)
						.AsDecoration());
				}
			}

			resultRenderablesBuffer.AddRange(renderables);
			return resultRenderablesBuffer;
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			if (IsTraitDisabled)
				return bounds;

			List<Rectangle> boundsList;
			if (bounds is List<Rectangle> existingList)
				boundsList = existingList;
			else
			{
				inputBoundsBuffer.Clear();
				inputBoundsBuffer.AddRange(bounds);
				boundsList = inputBoundsBuffer;
			}

			if (boundsList.Count == 0)
				return boundsList;

			var height = self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length;
			var offset = wr.ScreenPxOffset(info.Offset - new WVec(0, 0, height));
			resultBoundsBuffer.Clear();
			resultBoundsBuffer.AddRange(boundsList);
			for (var i = 0; i < boundsList.Count; i++)
			{
				var rect = boundsList[i];
				resultBoundsBuffer.Add(new Rectangle(rect.X + offset.X, rect.Y + offset.Y, rect.Width, rect.Height));
			}

			return resultBoundsBuffer;
		}
	}
}

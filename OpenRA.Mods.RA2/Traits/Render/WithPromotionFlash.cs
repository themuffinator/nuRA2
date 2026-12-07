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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders the retail Red Alert 2 / Yuri's Revenge EliteFlashTimer blinking highlight when a unit promotes to Elite rank.")]
	public sealed class WithPromotionFlashInfo : ConditionalTraitInfo
	{
		[Desc("Minimum veterancy level reached to trigger the promotion flash (retail: 2 = Elite).")]
		public readonly int MinimumLevel = 2;

		[Desc("Duration of the promotion flash in ticks (retail EliteFlashTimer = 150 frames at 15fps = 250 ticks at 25fps).")]
		public readonly int Duration = 250;

		[Desc("Ticks per on/off blink phase (retail FlasherClass toggles every ~2 frames).")]
		public readonly int BlinkInterval = 3;

		[Desc("Brightness multiplier applied during flash-on ticks (matches retail FlasherClass intensity boost).")]
		public readonly float Intensity = 2.2f;

		public override object Create(ActorInitializer init) { return new WithPromotionFlash(this); }
	}

	public sealed class WithPromotionFlash : ConditionalTrait<WithPromotionFlashInfo>, INotifyCreated, INotifyLevelUp, ITick, IRenderModifier
	{
		readonly Vector3 tint;

		Mirage mirage;

		public bool IsFlashing => RemainingTicks > 0;
		public int RemainingTicks { get; private set; }

		public WithPromotionFlash(WithPromotionFlashInfo info)
			: base(info)
		{
			tint = new Vector3(info.Intensity);
		}

		protected override void Created(Actor self)
		{
			mirage = self.TraitOrDefault<Mirage>();
			base.Created(self);
		}

		void INotifyLevelUp.LeveledUp(Actor self, int oldLevel, int newLevel, bool silent)
		{
			if (silent || IsTraitDisabled || Info.Duration <= 0)
				return;

			if (newLevel >= Info.MinimumLevel && oldLevel < Info.MinimumLevel)
				RemainingTicks = Info.Duration;
		}

		void ITick.Tick(Actor self)
		{
			if (RemainingTicks > 0)
				RemainingTicks--;
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (RemainingTicks <= 0 || IsTraitDisabled || self.IsDead || !self.IsInWorld)
				return r;

			var renderPlayer = self.World.RenderPlayer;
			if (renderPlayer != null && !self.Owner.IsAlliedWith(renderPlayer))
			{
				if (!self.CanBeViewedByPlayer(renderPlayer))
					return r;

				if (mirage != null && mirage.IsVisuallyMiraged)
					return r;
			}

			var interval = Math.Max(1, Info.BlinkInterval);
			if ((RemainingTicks / interval & 1) == 0)
				return r;

			return RenderFlashed(r);
		}

		IEnumerable<IRenderable> RenderFlashed(IEnumerable<IRenderable> r)
		{
			foreach (var a in r)
			{
				if (!a.IsDecoration && a is IModifyableRenderable ma)
					yield return ma.WithTint(ma.Tint * tint, ma.TintModifiers);
				else
					yield return a;
			}
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}
	}
}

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

using System.Collections.Generic;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders RA2/YR chrono phase-in translucency, cyan-white shimmer, and periodic ChronoSparkle1 (CHRONOSK) effects while chronodisable is active.")]
	public sealed class WithChronoPhaseVisualInfo : ConditionalTraitInfo
	{
		[Desc("Base opacity of the unit while phasing in (0..1).")]
		public readonly float Alpha = 0.56f;

		[Desc("Multiplicative RGB tint applied to the phasing-in unit (values > 1 brighten that channel).")]
		public readonly Vector3 TintMultiplier = new(0.72f, 1.08f, 1.55f);

		[Desc("Sprite image used for periodic chrono sparkles (retail ChronoSparkle1 = CHRONOSK).")]
		public readonly string SparkleImage = "explosion";

		[SequenceReference(nameof(SparkleImage), allowNullImage: true)]
		[Desc("Sequence used for periodic chrono sparkles.")]
		public readonly string SparkleSequence = "chronosk";

		[PaletteReference]
		public readonly string SparklePalette = "effect";

		[Desc("Ticks between periodic chrono sparkle spawns while phasing in. Set to 0 to disable.")]
		public readonly int SparkleInterval = 12;

		public override object Create(ActorInitializer init) { return new WithChronoPhaseVisual(this); }
	}

	public sealed class WithChronoPhaseVisual : ConditionalTrait<WithChronoPhaseVisualInfo>, IRenderModifier, ITick
	{
		readonly Vector3 tint;
		TemporalErasable temporal;
		int sparkleCooldown;

		public WithChronoPhaseVisual(WithChronoPhaseVisualInfo info)
			: base(info)
		{
			tint = new Vector3(info.TintMultiplier.X, info.TintMultiplier.Y, info.TintMultiplier.Z);
		}

		protected override void Created(Actor self)
		{
			temporal = self.TraitOrDefault<TemporalErasable>();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			sparkleCooldown = 0;
		}

		bool ShouldRenderPhaseVisual => !IsTraitDisabled && (temporal == null || !temporal.IsErasing);

		void ITick.Tick(Actor self)
		{
			if (!ShouldRenderPhaseVisual || Info.SparkleInterval <= 0 || Game.Renderer == null
				|| self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (sparkleCooldown > 0)
			{
				sparkleCooldown--;
				return;
			}

			sparkleCooldown = Info.SparkleInterval;

			if (string.IsNullOrEmpty(Info.SparkleImage) || string.IsNullOrEmpty(Info.SparkleSequence))
				return;

			var pos = self.CenterPosition;
			var image = Info.SparkleImage;
			var sequence = Info.SparkleSequence;
			var palette = Info.SparklePalette;
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || !w.Map.Sequences.HasImage(image) || !w.Map.Sequences.HasSequence(image, sequence))
					return;

				w.Add(new SpriteEffect(pos, w, image, sequence, palette));
			});
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (!ShouldRenderPhaseVisual)
				return r;

			return RenderPhased(r);
		}

		IEnumerable<IRenderable> RenderPhased(IEnumerable<IRenderable> r)
		{
			foreach (var a in r)
			{
				if (!a.IsDecoration && a is IModifyableRenderable ma)
					yield return ma.WithTint(tint, ma.TintModifiers).WithAlpha(Info.Alpha);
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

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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Draws an arc between a mindcontroller actor and all its victims",
		"or an actively mindcontrolled actor and it's controller.")]
	public class WithMindControlArcInfo : TraitInfo
	{
		[Desc("Color of the arc.")]
		public readonly Color Color = Color.Red;

		public readonly bool UsePlayerColor = false;

		public readonly int Transparency = 255;

		[Desc("Relative offset from the actor's center position where the arc should start.")]
		public readonly WVec Offset = new(0, 0, 0);

		[Desc("The angle of the arc.")]
		public readonly WAngle Angle = new(64);

		[Desc("The width of the arc.")]
		public readonly WDist Width = new(43);

		[Desc("Controls how fine-grained the resulting arc should be.")]
		public readonly int QuantizedSegments = 16;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 0;

		[Desc("Ticks to display the psychic capture wave arc unconditionally after capturing a target (retail MindControlAttackLineFrames = 20).")]
		public readonly int CaptureFlashTicks = 20;

		public override object Create(ActorInitializer init) { return new WithMindControlArc(this); }
	}

	public class WithMindControlArc : IRenderAboveShroudWhenSelected, IRenderAboveShroud, INotifySelected, INotifyCreated
	{
		readonly WithMindControlArcInfo info;
		readonly List<(Actor Target, int ExpireTick)> captureFlashes = [];
		readonly List<IRenderable> flashRenderables = [];
		readonly List<IRenderable> selectedRenderables = [];
		MindController mindController;
		MindControllable mindControllable;
		Cargo cargo;

		public WithMindControlArc(WithMindControlArcInfo info)
		{
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			mindController = self.TraitOrDefault<MindController>();
			mindControllable = self.TraitOrDefault<MindControllable>();
			cargo = self.TraitOrDefault<Cargo>();
		}

		public void FlashCaptureArc(Actor self, Actor target)
		{
			if (Game.Renderer == null || info.CaptureFlashTicks <= 0 || target == null || target.IsDead || target.Disposed)
				return;

			var worldTick = self.World.WorldTick;
			var expireTick = worldTick + info.CaptureFlashTicks;
			var updated = false;
			for (var i = captureFlashes.Count - 1; i >= 0; i--)
			{
				var entry = captureFlashes[i];
				if (entry.Target == target)
				{
					captureFlashes[i] = (target, expireTick);
					updated = true;
				}
				else if (worldTick >= entry.ExpireTick || entry.Target == null || entry.Target.IsDead || entry.Target.Disposed)
				{
					captureFlashes.RemoveAt(i);
				}
			}

			if (!updated)
				captureFlashes.Add((target, expireTick));
		}

		void INotifySelected.Selected(Actor a) { }

		static Actor ResolveVisibleAnchor(Actor actor)
		{
			if (actor == null || actor.IsDead || actor.Disposed)
				return null;

			if (actor.IsInWorld)
				return actor;

			var transport = actor.TraitOrDefault<Passenger>()?.Transport;
			if (transport != null && !transport.IsDead && !transport.Disposed && transport.IsInWorld)
				return transport;

			return null;
		}

		IEnumerable<IRenderable> IRenderAboveShroud.RenderAboveShroud(Actor self, WorldRenderer wr)
		{
			if (captureFlashes.Count == 0)
				return SpriteRenderable.None;

			flashRenderables.Clear();
			var worldTick = self.World.WorldTick;
			var origin = ResolveVisibleAnchor(self);
			for (var i = captureFlashes.Count - 1; i >= 0; i--)
			{
				var (target, expireTick) = captureFlashes[i];
				if (worldTick >= expireTick || target == null || target.IsDead || target.Disposed || !target.IsInWorld)
				{
					captureFlashes.RemoveAt(i);
					continue;
				}

				if (origin == null || (wr.World.FogObscures(origin) && wr.World.FogObscures(target)))
					continue;

				var remaining = expireTick - worldTick;
				var alpha = System.Math.Clamp(info.Transparency * remaining / info.CaptureFlashTicks, 0, 255);
				var color = Color.FromArgb(alpha, info.UsePlayerColor ? self.Owner.Color : info.Color);
				flashRenderables.Add(new ArcRenderable(
					origin.CenterPosition + info.Offset,
					target.CenterPosition + info.Offset,
					info.ZOffset, info.Angle, color, info.Width, info.QuantizedSegments));
			}

			return flashRenderables.Count > 0 ? flashRenderables : SpriteRenderable.None;
		}

		IEnumerable<IRenderable> IRenderAboveShroudWhenSelected.RenderAboveShroud(Actor self, WorldRenderer wr)
		{
			var hasOwnSlaves = mindController != null && mindController.SlaveCount > 0;
			var hasMaster = mindControllable != null && mindControllable.Master != null;
			var hasPassengers = cargo != null && cargo.PassengerCount > 0;
			if (!hasOwnSlaves && !hasMaster && !hasPassengers)
				return SpriteRenderable.None;

			selectedRenderables.Clear();
			if (hasOwnSlaves)
				AppendControllerArcs(self, self, mindController, wr, selectedRenderables);

			if (hasPassengers)
			{
				foreach (var passenger in cargo.Passengers)
				{
					var passengerMc = passenger.TraitOrDefault<MindController>();
					if (passengerMc == null || passengerMc.SlaveCount == 0)
						continue;

					AppendControllerArcs(self, self, passengerMc, wr, selectedRenderables);
				}
			}

			if (hasMaster)
			{
				var masterAnchor = ResolveVisibleAnchor(mindControllable.Master);
				if (masterAnchor != null && !wr.World.FogObscures(masterAnchor))
				{
					var color = Color.FromArgb(info.Transparency, info.UsePlayerColor ? self.Owner.Color : info.Color);
					selectedRenderables.Add(new ArcRenderable(
						masterAnchor.CenterPosition + info.Offset,
						self.CenterPosition + info.Offset,
						info.ZOffset, info.Angle, color, info.Width, info.QuantizedSegments));
				}
			}

			return selectedRenderables.Count > 0 ? selectedRenderables : SpriteRenderable.None;
		}

		void AppendControllerArcs(Actor self, Actor origin, MindController controller, WorldRenderer wr, List<IRenderable> output)
		{
			var color = Color.FromArgb(info.Transparency, info.UsePlayerColor ? self.Owner.Color : info.Color);
			foreach (var s in controller.Slaves)
			{
				if (s.IsDead || s.Disposed || !s.IsInWorld || wr.World.FogObscures(s))
					continue;

				output.Add(new ArcRenderable(
					origin.CenterPosition + info.Offset,
					s.CenterPosition + info.Offset,
					info.ZOffset, info.Angle, color, info.Width, info.QuantizedSegments));
			}
		}

		bool IRenderAboveShroud.SpatiallyPartitionable => false;
		bool IRenderAboveShroudWhenSelected.SpatiallyPartitionable => false;
	}
}

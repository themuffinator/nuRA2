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

		public override object Create(ActorInitializer init) { return new WithMindControlArc(this); }
	}

	public class WithMindControlArc : IRenderAboveShroudWhenSelected, INotifySelected, INotifyCreated
	{
		readonly WithMindControlArcInfo info;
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

		IEnumerable<IRenderable> IRenderAboveShroudWhenSelected.RenderAboveShroud(Actor self, WorldRenderer wr)
		{
			if (mindController != null && mindController.SlaveCount > 0)
			{
				foreach (var r in RenderControllerArcs(self, self, mindController, wr))
					yield return r;
			}

			if (cargo != null)
			{
				foreach (var passenger in cargo.Passengers)
				{
					var passengerMc = passenger.TraitOrDefault<MindController>();
					if (passengerMc == null || passengerMc.SlaveCount == 0)
						continue;

					foreach (var r in RenderControllerArcs(self, self, passengerMc, wr))
						yield return r;
				}
			}

			if (mindControllable != null && mindControllable.Master != null)
			{
				var masterAnchor = ResolveVisibleAnchor(mindControllable.Master);
				if (masterAnchor != null && !wr.World.FogObscures(masterAnchor))
				{
					var color = Color.FromArgb(info.Transparency, info.UsePlayerColor ? self.Owner.Color : info.Color);
					yield return new ArcRenderable(
						masterAnchor.CenterPosition + info.Offset,
						self.CenterPosition + info.Offset,
						info.ZOffset, info.Angle, color, info.Width, info.QuantizedSegments);
				}
			}
		}

		IEnumerable<IRenderable> RenderControllerArcs(Actor self, Actor origin, MindController controller, WorldRenderer wr)
		{
			var color = Color.FromArgb(info.Transparency, info.UsePlayerColor ? self.Owner.Color : info.Color);
			foreach (var s in controller.Slaves)
			{
				if (s.IsDead || s.Disposed || !s.IsInWorld || wr.World.FogObscures(s))
					continue;

				yield return new ArcRenderable(
					origin.CenterPosition + info.Offset,
					s.CenterPosition + info.Offset,
					info.ZOffset, info.Angle, color, info.Width, info.QuantizedSegments);
			}
		}

		bool IRenderAboveShroudWhenSelected.SpatiallyPartitionable => false;
	}
}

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
using System.Collections.Immutable;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Mods.RA2.Traits.Render;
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

		public readonly bool UsePlayerColor = true;

		public readonly int Transparency = 235;

		[Desc("Relative offset from the actor's center position where the arc should start or end.")]
		public readonly WVec Offset = new(0, 0, 768);

		[Desc("Optional per-slave local offsets cycled by slave index (e.g. Mastermind AlternateFLH0..4 brain jars).")]
		public readonly ImmutableArray<WVec> AlternateOffsets = [];

		[Desc("The angle of the arc.")]
		public readonly WAngle Angle = new(72);

		[Desc("The width of the arc.")]
		public readonly WDist Width = new(52);

		[Desc("Controls how fine-grained the resulting arc should be.")]
		public readonly int QuantizedSegments = 16;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 2047;

		[Desc("Ticks to display the psychic capture wave arc unconditionally after capturing a target (retail MindControlAttackLineFrames = 20).")]
		public readonly int CaptureFlashTicks = 20;

		public override object Create(ActorInitializer init) { return new WithMindControlArc(this); }
	}

	public class WithMindControlArc : IRenderAboveShroudWhenSelected, IRenderAboveShroud, INotifySelected, INotifyCreated
	{
		readonly WithMindControlArcInfo info;
		readonly List<(Actor Target, int SlaveIndex, int ExpireTick)> captureFlashes = [];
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

			var slaveIndex = 0;
			if (mindController != null)
			{
				for (var idx = 0; idx < mindController.Slaves.Count; idx++)
				{
					if (mindController.Slaves[idx] == target)
					{
						slaveIndex = idx;
						break;
					}
				}
			}

			var worldTick = self.World.WorldTick;
			var expireTick = worldTick + info.CaptureFlashTicks;
			var updated = false;
			for (var i = captureFlashes.Count - 1; i >= 0; i--)
			{
				var entry = captureFlashes[i];
				if (entry.Target == target)
				{
					captureFlashes[i] = (target, slaveIndex, expireTick);
					updated = true;
				}
				else if (worldTick >= entry.ExpireTick || entry.Target == null || entry.Target.IsDead || entry.Target.Disposed)
				{
					captureFlashes.RemoveAt(i);
				}
			}

			if (!updated)
				captureFlashes.Add((target, slaveIndex, expireTick));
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

		static WPos ResolveOriginPosition(Actor origin, Actor controllerActor, int slaveIndex)
		{
			var originArc = origin.TraitOrDefault<WithMindControlArc>();
			var arcInfo = originArc?.info ?? controllerActor.TraitOrDefault<WithMindControlArc>()?.info;
			if (arcInfo == null)
				return origin.CenterPosition;

			if (origin == controllerActor && !arcInfo.AlternateOffsets.IsDefaultOrEmpty)
			{
				var local = arcInfo.AlternateOffsets[slaveIndex % arcInfo.AlternateOffsets.Length];
				var body = origin.TraitOrDefault<BodyOrientation>();
				var facing = origin.TraitOrDefault<IFacing>();
				if (body != null && facing != null)
					return origin.CenterPosition + body.LocalToWorld(local.Rotate(body.QuantizeOrientation(origin.Orientation)));

				return origin.CenterPosition + local;
			}

			return origin.CenterPosition + arcInfo.Offset;
		}

		static WPos ResolveTargetPosition(Actor target)
		{
			var overlay = target.Info.TraitInfoOrDefault<WithMindControlOverlayInfo>();
			if (overlay != null)
				return target.CenterPosition + overlay.Offset;

			var targetArc = target.Info.TraitInfoOrDefault<WithMindControlArcInfo>();
			if (targetArc != null)
				return target.CenterPosition + targetArc.Offset;

			return target.CenterPosition + new WVec(0, 0, 768);
		}

		static float ComputePulsePhase(int worldTick, int slaveIndex)
		{
			return (worldTick + slaveIndex * 5) % 24 / 24f;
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
				var (target, slaveIndex, expireTick) = captureFlashes[i];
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
					ResolveOriginPosition(origin, self, slaveIndex),
					ResolveTargetPosition(target),
					info.ZOffset,
					info.Angle,
					color,
					info.Width,
					info.QuantizedSegments,
					psychicTether: true,
					pulsePhase: ComputePulsePhase(worldTick, slaveIndex)));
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

					AppendControllerArcs(passenger, self, passengerMc, wr, selectedRenderables);
				}
			}

			if (hasMaster)
			{
				var master = mindControllable.Master;
				var masterAnchor = ResolveVisibleAnchor(master);
				if (masterAnchor != null && !wr.World.FogObscures(masterAnchor))
				{
					var masterMc = master.TraitOrDefault<MindController>();
					var slaveIndex = 0;
					if (masterMc != null)
					{
						for (var i = 0; i < masterMc.Slaves.Count; i++)
						{
							if (masterMc.Slaves[i] == self)
							{
								slaveIndex = i;
								break;
							}
						}
					}

					var masterArc = master.TraitOrDefault<WithMindControlArc>();
					var arcInfo = masterArc?.info ?? info;
					var color = Color.FromArgb(arcInfo.Transparency, arcInfo.UsePlayerColor ? master.Owner.Color : arcInfo.Color);
					selectedRenderables.Add(new ArcRenderable(
						ResolveOriginPosition(masterAnchor, master, slaveIndex),
						ResolveTargetPosition(self),
						arcInfo.ZOffset,
						arcInfo.Angle,
						color,
						arcInfo.Width,
						arcInfo.QuantizedSegments,
						psychicTether: true,
						pulsePhase: ComputePulsePhase(self.World.WorldTick, slaveIndex)));
				}
			}

			return selectedRenderables.Count > 0 ? selectedRenderables : SpriteRenderable.None;
		}

		void AppendControllerArcs(Actor controllerActor, Actor origin, MindController controller, WorldRenderer wr, List<IRenderable> output)
		{
			var controllerArc = controllerActor.TraitOrDefault<WithMindControlArc>();
			var arcInfo = controllerArc?.info ?? info;
			var color = Color.FromArgb(arcInfo.Transparency, arcInfo.UsePlayerColor ? controllerActor.Owner.Color : arcInfo.Color);
			var worldTick = origin.World.WorldTick;

			for (var i = 0; i < controller.Slaves.Count; i++)
			{
				var s = controller.Slaves[i];
				if (s.IsDead || s.Disposed || !s.IsInWorld || wr.World.FogObscures(s))
					continue;

				output.Add(new ArcRenderable(
					ResolveOriginPosition(origin, controllerActor, i),
					ResolveTargetPosition(s),
					arcInfo.ZOffset,
					arcInfo.Angle,
					color,
					arcInfo.Width,
					arcInfo.QuantizedSegments,
					psychicTether: true,
					pulsePhase: ComputePulsePhase(worldTick, i)));
			}
		}

		bool IRenderAboveShroud.SpatiallyPartitionable => false;
		bool IRenderAboveShroudWhenSelected.SpatiallyPartitionable => false;
	}
}

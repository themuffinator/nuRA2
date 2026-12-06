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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Retail Red Alert 2 Psychic Sensor attack-precognition: detects hostile attack orders aimed within Range " +
		"and displays crimson targeting lines with radar warnings.")]
	public sealed class PsychicSensorInfo : PausableConditionalTraitInfo
	{
		[Desc("Detection radius in cells (retail NAPSIS PsychicDetectionRadius = 15).")]
		public readonly WDist Range = WDist.FromCells(15);

		[Desc("Interval in ticks between precognition scans.")]
		public readonly int ScanInterval = 5;

		[Desc("Minimum ticks between radar ping / alert notifications.")]
		public readonly int NotifyInterval = 250;

		[Desc("Color of the rendered psychic attack-precognition targeting line.")]
		public readonly Color LineColor = Color.FromArgb(220, 255, 48, 48);

		[Desc("Width of the rendered psychic attack-precognition targeting line.")]
		public readonly float LineWidth = 2f;

		[Desc("Color of the radar ping triggered when a new incoming attack is detected.")]
		public readonly Color RadarPingColor = Color.FromArgb(255, 255, 48, 48);

		[Desc("Duration of the radar ping in ticks.")]
		public readonly int RadarPingDuration = 75;

		public override object Create(ActorInitializer init) { return new PsychicSensor(this); }
	}

	public sealed class PsychicSensor : PausableConditionalTrait<PsychicSensorInfo>, ITick, IRenderAnnotations, ISync
	{
		readonly struct DetectedThreat
		{
			public readonly Actor Attacker;
			public readonly WPos TargetPos;

			public DetectedThreat(Actor attacker, WPos targetPos)
			{
				Attacker = attacker;
				TargetPos = targetPos;
			}
		}

		readonly List<DetectedThreat> threats = [];
		RadarPings radarPings;

		[VerifySync]
		int scanTicks;

		[VerifySync]
		int notifyCooldown;

		[VerifySync]
		public int ActiveThreatCount => threats.Count;

		public PsychicSensor(PsychicSensorInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			radarPings = self.World.WorldActor.TraitOrDefault<RadarPings>();
			base.Created(self);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead || !self.IsInWorld)
			{
				threats.Clear();
				return;
			}

			if (notifyCooldown > 0)
				notifyCooldown--;

			if (--scanTicks > 0)
				return;

			scanTicks = Info.ScanInterval;
			var previousCount = threats.Count;
			threats.Clear();

			var selfPos = self.CenterPosition;
			var rangeSq = Info.Range.LengthSquared;
			WPos? firstTargetPos = null;

			foreach (var actor in self.World.Actors)
			{
				if (actor.IsDead || actor.Disposed || !actor.IsInWorld)
					continue;

				if (self.Owner.RelationshipWith(actor.Owner) != PlayerRelationship.Enemy)
					continue;

				var activity = actor.CurrentActivity;
				var hasAttackFollow = actor.Info.HasTraitInfo<AttackFollowInfo>();
				if (activity == null && !hasAttackFollow)
					continue;

				WPos? threatTargetPos = null;

				// 1. Inspect AttackFollow targets (works for player orders, AI bots, and auto-targeting even without targetLineColor)
				if (hasAttackFollow)
				{
					foreach (var attackFollow in actor.TraitsImplementing<AttackFollow>())
					{
						threatTargetPos = TryMatchThreatTarget(self, selfPos, rangeSq, attackFollow.RequestedTarget)
							?? TryMatchThreatTarget(self, selfPos, rangeSq, attackFollow.OpportunityTarget);
						if (threatTargetPos != null)
							break;
					}
				}

				// 2. Inspect active Attack activities (covers non-turreted infantry AttackFrontal and child activities)
				if (threatTargetPos == null && activity != null)
				{
					foreach (var attackActivity in activity.ActivitiesImplementing<Attack>())
					{
						threatTargetPos = TryMatchThreatTarget(self, selfPos, rangeSq, attackActivity.CurrentTarget);
						if (threatTargetPos != null)
							break;
					}
				}

				// 3. Fall back to activity target line nodes (covers Demolition, Infiltrate, Capture, and queued attack orders)
				if (threatTargetPos == null && activity != null)
				{
					foreach (var node in activity.TargetLineNodes(actor))
					{
						threatTargetPos = TryMatchThreatTarget(self, selfPos, rangeSq, node.Target);
						if (threatTargetPos != null)
							break;
					}
				}

				if (threatTargetPos != null)
				{
					threats.Add(new DetectedThreat(actor, threatTargetPos.Value));
					firstTargetPos ??= threatTargetPos.Value;
				}
			}

			if (threats.Count > 0 && previousCount == 0 && notifyCooldown <= 0 && firstTargetPos != null)
			{
				notifyCooldown = Info.NotifyInterval;
				if (radarPings != null && self.Owner.IsAlliedWith(self.World.RenderPlayer))
					radarPings.Add(() => true, firstTargetPos.Value, Info.RadarPingColor, Info.RadarPingDuration);
			}
		}

		static WPos? TryMatchThreatTarget(Actor self, WPos selfPos, long rangeSq, in Target t)
		{
			if (t.Type == TargetType.Actor && t.Actor != null && !t.Actor.IsDead && !t.Actor.Disposed)
			{
				if (self.Owner.IsAlliedWith(t.Actor.Owner))
				{
					var pos = t.Actor.CenterPosition;
					if ((pos - selfPos).HorizontalLengthSquared <= rangeSq)
						return pos;
				}
			}
			else if (t.Type == TargetType.FrozenActor && t.FrozenActor != null && self.Owner.IsAlliedWith(t.FrozenActor.Owner))
			{
				var pos = t.FrozenActor.CenterPosition;
				if ((pos - selfPos).HorizontalLengthSquared <= rangeSq)
					return pos;
			}

			return null;
		}

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (IsTraitDisabled || IsTraitPaused || threats.Count == 0 || self.World.FogObscures(self))
				yield break;

			var renderPlayer = self.World.RenderPlayer;
			if (renderPlayer != null && !self.Owner.IsAlliedWith(renderPlayer))
				yield break;

			var pulse = self.World.WorldTick % 16 < 8 ? 220 : 120;
			var lineColor = Color.FromArgb(pulse, Info.LineColor.R, Info.LineColor.G, Info.LineColor.B);

			for (var i = 0; i < threats.Count; i++)
			{
				var threat = threats[i];
				if (threat.Attacker.IsDead || threat.Attacker.Disposed || !threat.Attacker.IsInWorld)
					continue;

				yield return new LineAnnotationRenderable(threat.Attacker.CenterPosition, threat.TargetPos, Info.LineWidth, lineColor);
			}
		}

		bool IRenderAnnotations.SpatiallyPartitionable => false;

		protected override void TraitPaused(Actor self)
		{
			threats.Clear();
		}

		protected override void TraitDisabled(Actor self)
		{
			threats.Clear();
		}
	}
}

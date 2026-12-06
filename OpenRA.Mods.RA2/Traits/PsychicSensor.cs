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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Retail Red Alert 2 & Yuri's Revenge Psychic Sensor precognition: detects hostile attack and movement orders " +
		"aimed within PsychicDetectionRadius, plays bpsydet.wav, displays pulsing crimson targeting lines with endpoint markers, " +
		"radar pings, and concentric radial indicator rings.")]
	public sealed class PsychicSensorInfo : PausableConditionalTraitInfo
	{
		[Desc("Detection radius in cells (retail NAPSIS PsychicDetectionRadius = 15).")]
		public readonly WDist Range = WDist.FromCells(15);

		[Desc("Interval in ticks between precognition scans.")]
		public readonly int ScanInterval = 5;

		[Desc("Minimum ticks between radar ping / alert sound notifications.")]
		public readonly int NotifyInterval = 250;

		[Desc("Alert sound played to the sensor owner when incoming hostile orders are detected (retail PsychicSensorDetects = bpsydet.wav).")]
		public readonly string AlertSound = "bpsydet.wav";

		[Desc("Whether to detect hostile movement orders aimed within Range in addition to attack orders (retail 0x43B296).")]
		public readonly bool DetectMovementOrders = true;

		[Desc("Color of the rendered psychic attack-precognition targeting line.")]
		public readonly Color LineColor = Color.FromArgb(220, 255, 48, 48);

		[Desc("Color of the rendered psychic movement-precognition targeting line.")]
		public readonly Color MoveLineColor = Color.FromArgb(190, 255, 110, 48);

		[Desc("Width of the rendered psychic precognition targeting line.")]
		public readonly float LineWidth = 2f;

		[Desc("Whether to draw pulsing concentric radial rings when selected (retail ConcentricRadialIndicator = true).")]
		public readonly bool RenderConcentricRings = true;

		[Desc("Color of the concentric radial indicator rings when selected.")]
		public readonly Color RadialRingColor = Color.FromArgb(115, 255, 64, 96);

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
			public readonly bool IsAttack;

			public DetectedThreat(Actor attacker, WPos targetPos, bool isAttack)
			{
				Attacker = attacker;
				TargetPos = targetPos;
				IsAttack = isAttack;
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
				var isAttackThreat = true;

				// 1. Inspect AttackFollow targets (works for player orders, AI bots, and auto-targeting even without targetLineColor)
				if (hasAttackFollow)
				{
					foreach (var attackFollow in actor.TraitsImplementing<AttackFollow>())
					{
						threatTargetPos = TryMatchThreatTarget(self, selfPos, rangeSq, attackFollow.RequestedTarget, allowTerrainPos: false)
							?? TryMatchThreatTarget(self, selfPos, rangeSq, attackFollow.OpportunityTarget, allowTerrainPos: false);
						if (threatTargetPos != null)
							break;
					}
				}

				// 2. Inspect active Attack activities (covers non-turreted infantry AttackFrontal and child activities)
				if (threatTargetPos == null && activity != null)
				{
					foreach (var attackActivity in activity.ActivitiesImplementing<Attack>())
					{
						threatTargetPos = TryMatchThreatTarget(self, selfPos, rangeSq, attackActivity.CurrentTarget, allowTerrainPos: true);
						if (threatTargetPos != null)
							break;
					}
				}

				// 3. Fall back to activity target line nodes (covers Demolition, Infiltrate, Capture, queued attacks, and retail Move destinations)
				if (threatTargetPos == null && activity != null)
				{
					foreach (var node in activity.TargetLineNodes(actor))
					{
						var matchedActorTarget = TryMatchThreatTarget(self, selfPos, rangeSq, node.Target, allowTerrainPos: false);
						if (matchedActorTarget != null)
						{
							threatTargetPos = matchedActorTarget;
							isAttackThreat = true;
							break;
						}

						if (Info.DetectMovementOrders && node.Target.Type == TargetType.Terrain)
						{
							var pos = node.Target.CenterPosition;
							if ((pos - selfPos).HorizontalLengthSquared <= rangeSq)
							{
								threatTargetPos = pos;
								isAttackThreat = false;
								break;
							}
						}
					}
				}

				// 4. Inspect active Move activities directly (covers AI and scripted move orders whose targetLineColor is null)
				if (threatTargetPos == null && Info.DetectMovementOrders && activity != null)
				{
					foreach (var moveActivity in activity.ActivitiesImplementing<Move>())
					{
						var finalTarget = Target.Invalid;
						foreach (var t in moveActivity.GetTargets(actor))
							finalTarget = t;

						if (finalTarget.Type == TargetType.Terrain)
						{
							var pos = finalTarget.CenterPosition;
							if ((pos - selfPos).HorizontalLengthSquared <= rangeSq)
							{
								threatTargetPos = pos;
								isAttackThreat = false;
								break;
							}
						}
					}
				}

				if (threatTargetPos != null)
				{
					threats.Add(new DetectedThreat(actor, threatTargetPos.Value, isAttackThreat));
					firstTargetPos ??= threatTargetPos.Value;
				}
			}

			if (threats.Count > 0 && previousCount == 0 && notifyCooldown <= 0 && firstTargetPos != null)
			{
				notifyCooldown = Info.NotifyInterval;
				if (!string.IsNullOrEmpty(Info.AlertSound))
					Game.Sound.PlayToPlayer(SoundType.UI, self.Owner, Info.AlertSound);

				if (radarPings != null && self.Owner.IsAlliedWith(self.World.RenderPlayer))
					radarPings.Add(() => true, firstTargetPos.Value, Info.RadarPingColor, Info.RadarPingDuration);
			}
		}

		static WPos? TryMatchThreatTarget(Actor self, WPos selfPos, long rangeSq, in Target t, bool allowTerrainPos)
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
			else if (allowTerrainPos && t.Type == TargetType.Terrain)
			{
				var pos = t.CenterPosition;
				if ((pos - selfPos).HorizontalLengthSquared <= rangeSq)
					return pos;
			}

			return null;
		}

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (IsTraitDisabled || IsTraitPaused || self.World.FogObscures(self))
				yield break;

			var renderPlayer = self.World.RenderPlayer;
			if (renderPlayer != null && !self.Owner.IsAlliedWith(renderPlayer))
				yield break;

			// Retail ConcentricRadialIndicator=true: render 3 gently expanding concentric psychic detection rings when selected
			if (Info.RenderConcentricRings && self.World.Selection.Contains(self))
			{
				const int RingCount = 3;
				const int CycleTicks = 90;
				for (var r = 0; r < RingCount; r++)
				{
					var phase = (self.World.WorldTick + r * (CycleTicks / RingCount)) % CycleTicks / (float)CycleTicks;
					var radius = new WDist((int)(Info.Range.Length * (0.18f + 0.82f * phase)));
					var alpha = (int)(Info.RadialRingColor.A * (1f - phase * 0.75f));
					var ringColor = Color.FromArgb(alpha, Info.RadialRingColor.R, Info.RadialRingColor.G, Info.RadialRingColor.B);
					yield return new RangeCircleAnnotationRenderable(
						self.CenterPosition,
						radius,
						0,
						ringColor,
						1.5f,
						Color.FromArgb(alpha / 2, 0, 0, 0),
						3f);
				}
			}

			if (threats.Count == 0)
				yield break;

			var pulse = self.World.WorldTick % 16 < 8 ? 225 : 135;

			for (var i = 0; i < threats.Count; i++)
			{
				var threat = threats[i];
				if (threat.Attacker.IsDead || threat.Attacker.Disposed || !threat.Attacker.IsInWorld)
					continue;

				var baseColor = threat.IsAttack ? Info.LineColor : Info.MoveLineColor;
				var lineColor = Color.FromArgb(pulse, baseColor.R, baseColor.G, baseColor.B);
				yield return new LineAnnotationRenderable(threat.Attacker.CenterPosition, threat.TargetPos, Info.LineWidth, lineColor);
				yield return new CircleAnnotationRenderable(threat.TargetPos, new WDist(256), Math.Max(1, (int)MathF.Round(Info.LineWidth)), lineColor);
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

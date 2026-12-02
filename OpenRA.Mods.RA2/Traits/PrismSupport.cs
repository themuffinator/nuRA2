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
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows allied Prism Towers to chain support beams into a firing tower to amplify its damage.")]
	public class PrismSupportInfo : PausableConditionalTraitInfo
	{
		[Desc("Maximum distance from which a supporting Prism Tower can link to another tower.")]
		public readonly WDist SupportRange = WDist.FromCells(8);

		[Desc("Damage bonus percentage added per supporting Prism Tower (retail RA2: 150%).")]
		public readonly int SupportBonusPercent = 150;

		[Desc("Maximum number of supporting towers that can chain into a single firing tower (retail RA2: 8).")]
		public readonly int MaxSupportTowers = 8;

		[Desc("Cooldown in ticks before a tower that lent support can fire or support again.")]
		public readonly int SupportCooldown = 60;

		[Desc("Duration in ticks of the rendered support beam.")]
		public readonly int BeamDuration = 15;

		[Desc("Visual offset from actor center for the prism emitter tip.")]
		public readonly WVec BeamOffset = new(0, 0, 2500);

		[Desc("Width of support beams between towers.")]
		public readonly WDist SupportBeamWidth = new(56);

		[Desc("Base width of the amplified primary beam overlay.")]
		public readonly WDist PrimaryBoostBaseWidth = new(86);

		[Desc("Extra width added per supporting tower to the amplified primary beam overlay.")]
		public readonly WDist PrimaryBoostExtraWidth = new(18);

		[GrantedConditionReference]
		[Desc("Optional condition granted while this tower is recharging after lending support.")]
		public readonly string CooldownCondition = null;

		[Desc("Sound played when supporting beams link up.")]
		public readonly string SupportSound = "bpriat1a.wav";

		public override object Create(ActorInitializer init) { return new PrismSupport(init.Self, this); }
	}

	public class PrismSupport : PausableConditionalTrait<PrismSupportInfo>,
		INotifyAttack, IFirepowerModifier, ITick, ISync
	{
		readonly Actor self;
		int cooldownToken = Actor.InvalidConditionToken;

		[VerifySync]
		int supportCooldown;

		[VerifySync]
		int activeSupportCount;

		public int LastSupportCount { get; private set; }
		public bool IsAvailableForSupport => !IsTraitDisabled && !IsTraitPaused && supportCooldown <= 0 && !self.IsDead && !self.Disposed && self.IsInWorld;

		public PrismSupport(Actor self, PrismSupportInfo info)
			: base(info)
		{
			this.self = self;
		}

		void StartSupportCooldown(int ticks)
		{
			if (ticks <= 0)
				return;

			supportCooldown = ticks;
			if (cooldownToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.CooldownCondition))
				cooldownToken = self.GrantCondition(Info.CooldownCondition);
		}

		void ITick.Tick(Actor self)
		{
			if (supportCooldown > 0)
			{
				supportCooldown--;
				if (supportCooldown <= 0 && cooldownToken != Actor.InvalidConditionToken)
					cooldownToken = self.RevokeCondition(cooldownToken);
			}
		}

		protected override void TraitDisabled(Actor self)
		{
			activeSupportCount = 0;
			supportCooldown = 0;
			if (cooldownToken != Actor.InvalidConditionToken)
				cooldownToken = self.RevokeCondition(cooldownToken);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel)
		{
			activeSupportCount = 0;
			if (IsTraitDisabled || IsTraitPaused || Info.MaxSupportTowers <= 0)
				return;

			var links = GatherSupportChain(self);
			if (links.Count == 0)
			{
				LastSupportCount = 0;
				return;
			}

			activeSupportCount = links.Count;
			LastSupportCount = links.Count;

			var beamDuration = Info.BeamDuration;
			var beamWidth = Info.SupportBeamWidth;
			var offset = Info.BeamOffset;

			foreach (var (supporter, recipient) in links)
			{
				var supporterTrait = supporter.Trait<PrismSupport>();
				supporter.CancelActivity();
				supporterTrait.StartSupportCooldown(supporterTrait.Info.SupportCooldown);

				var start = supporter.CenterPosition + supporterTrait.Info.BeamOffset;
				var end = recipient.CenterPosition + offset;
				var color = supporter.OwnerColor();

				self.World.AddFrameEndTask(w =>
					w.Add(new PrismBeamEffect(start, end, color, beamWidth, beamDuration)));

				if (!string.IsNullOrEmpty(supporterTrait.Info.SupportSound))
					Game.Sound.Play(SoundType.World, supporterTrait.Info.SupportSound, supporter.CenterPosition);
			}
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			var count = activeSupportCount;
			activeSupportCount = 0;

			if (count > 0 && target.IsValidFor(self))
			{
				var start = self.CenterPosition + Info.BeamOffset;
				var end = target.CenterPosition;
				var width = new WDist(Info.PrimaryBoostBaseWidth.Length + count * Info.PrimaryBoostExtraWidth.Length);
				var color = self.OwnerColor();
				var duration = Info.BeamDuration;

				self.World.AddFrameEndTask(w =>
					w.Add(new PrismBeamEffect(start, end, color, width, duration)));
			}
		}

		List<(Actor Supporter, Actor Recipient)> GatherSupportChain(Actor primary)
		{
			var links = new List<(Actor Supporter, Actor Recipient)>();
			var visited = new HashSet<uint> { primary.ActorID };
			var frontier = new Queue<Actor>();
			frontier.Enqueue(primary);

			// Collect all eligible allied PrismSupport towers in deterministic ActorID order
			var allCandidates = primary.World.ActorsWithTrait<PrismSupport>()
				.Where(p => p.Actor != primary
					&& p.Actor.Owner.IsAlliedWith(primary.Owner)
					&& p.Trait.IsAvailableForSupport)
				.OrderBy(p => p.Actor.ActorID)
				.ToList();

			while (frontier.Count > 0 && links.Count < Info.MaxSupportTowers)
			{
				var receiver = frontier.Dequeue();
				var receiverPos = receiver.CenterPosition;

				foreach (var candidate in allCandidates)
				{
					if (links.Count >= Info.MaxSupportTowers)
						break;

					if (visited.Contains(candidate.Actor.ActorID))
						continue;

					var maxDist = candidate.Trait.Info.SupportRange.Length;
					if ((candidate.Actor.CenterPosition - receiverPos).HorizontalLengthSquared > (long)maxDist * maxDist)
						continue;

					visited.Add(candidate.Actor.ActorID);
					links.Add((candidate.Actor, receiver));
					frontier.Enqueue(candidate.Actor);
				}
			}

			return links;
		}

		int IFirepowerModifier.GetFirepowerModifier()
		{
			if (IsTraitDisabled || activeSupportCount <= 0)
				return 100;

			return 100 + activeSupportCount * Info.SupportBonusPercent;
		}
	}
}

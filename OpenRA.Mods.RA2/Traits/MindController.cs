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
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor can mind control other actors.")]
	public class MindControllerInfo : PausableConditionalTraitInfo, Requires<ArmamentInfo>, Requires<HealthInfo>
	{
		[Desc("Name of the armaments that grant this condition.")]
		public readonly HashSet<string> ArmamentNames = ["primary"];

		[Desc("Up to how many units can this unit control?",
			"Use 0 or negative numbers for infinite.")]
		public readonly int Capacity = 1;

		[Desc("If the capacity is reached, discard the oldest mind controlled unit and control the new one",
			"If false, controlling new units is forbidden after capacity is reached.")]
		public readonly bool DiscardOldest = true;

		[Desc("Target types eligible to be mind controlled by this controller. Leave empty to allow all non-structure MindControllable actors.")]
		public readonly BitSet<TargetableType> ValidTargetTypes = default;

		[Desc("Target types that cannot be mind controlled by this controller.")]
		public readonly BitSet<TargetableType> InvalidTargetTypes = new("Structure");

		[Desc("Condition to grant to self when controlling actors. Can stack up by the number of enslaved actors.",
			"You can use this to forbid firing of the dummy MC weapon.")]
		[GrantedConditionReference]
		[FieldLoader.Require]
		public readonly string ControllingCondition = null;

		[Desc("Slave count thresholds for Mastermind-style psychic overload (retail OverloadCount = 3, 6, 10, 50). Leave empty to disable overload.")]
		public readonly ImmutableArray<int> OverloadCounts = [];

		[Desc("Self-damage applied at each overload tier matching OverloadCounts (retail OverloadDamage = 0, 50, 100, 500).")]
		public readonly ImmutableArray<int> OverloadDamages = [];

		[Desc("Tick intervals between overload damage pulses at each tier matching OverloadCounts (retail OverloadFrames = 30, 60, 60, 60).")]
		public readonly ImmutableArray<int> OverloadIntervals = [];

		[Desc("Condition granted while the controller is actively suffering psychic overload.")]
		[GrantedConditionReference]
		public readonly string OverloadCondition = null;

		[Desc("Damage types used for psychic overload self-damage.")]
		public readonly BitSet<DamageType> OverloadDamageTypes = default;

		[Desc("Ticks to flash the extra 4th overload pip white on each overload damage pulse (retail OverloadPipState = 10).")]
		public readonly int OverloadPipFlashDuration = 10;

		[Desc("One-shot voice/sound played when psychic overload damage first begins (retail MasterMindOverloadDeathSound = vmasdib.wav).")]
		public readonly string OverloadSound = null;

		[Desc("Number of electric overload spark arcs spawned around the controller on each overload pulse (retail SparkSys loop = 5).")]
		public readonly int OverloadSparkCount = 0;

		[Desc("Colors used for psychic overload spark arcs.")]
		public readonly Color[] OverloadSparkColors =
		[
			Color.FromArgb(255, 255, 110, 220),
			Color.FromArgb(255, 160, 190, 255),
			Color.FromArgb(255, 255, 255, 255)
		];

		[Desc("The sound played when the unit is mindcontrolled.")]
		public readonly string[] Sounds = [];

		[Desc("Optional sprite image played on the victim at capture (retail Controller AnimList = YURICNTL).")]
		public readonly string CaptureAnimImage = "mindcontrol-anim";

		[SequenceReference(nameof(CaptureAnimImage), allowNullImage: true)]
		[Desc("Sequence played on the victim at capture.")]
		public readonly string CaptureAnimSequence = "burst";

		[PaletteReference]
		public readonly string CaptureAnimPalette = "effect";

		public override object Create(ActorInitializer init) { return new MindController(this); }
	}

	public class MindController : PausableConditionalTrait<MindControllerInfo>,
		ISync, ITick, INotifyAttack, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing
	{
		readonly List<Actor> slaves = [];

		readonly Stack<int> controllingTokens = new();

		int overloadToken = Actor.InvalidConditionToken;

		[VerifySync]
		int overloadDamageDelay;

		[VerifySync]
		int overloadPipFlashTicks;

		[VerifySync]
		bool overloadSoundPlayed;

		public IReadOnlyList<Actor> Slaves => slaves;

		[VerifySync]
		public int SlaveCount => slaves.Count;

		public int SafeCapacity => !Info.OverloadCounts.IsDefaultOrEmpty ? Info.OverloadCounts[0] : Info.Capacity;

		public bool IsOverloaded => ResolveOverloadTier().Damage > 0;

		public bool IsOverloadPipFlashing => overloadPipFlashTicks > 0;

		public MindController(MindControllerInfo info)
			: base(info)
		{
			if (!info.OverloadIntervals.IsDefaultOrEmpty)
				overloadDamageDelay = info.OverloadIntervals[0];
		}

		(int Damage, int Interval) ResolveOverloadTier()
		{
			if (Info.OverloadCounts.IsDefaultOrEmpty || Info.OverloadDamages.IsDefaultOrEmpty || Info.OverloadIntervals.IsDefaultOrEmpty)
				return (0, 0);

			var count = slaves.Count;
			var tiers = System.Math.Min(Info.OverloadCounts.Length, System.Math.Min(Info.OverloadDamages.Length, Info.OverloadIntervals.Length));
			if (tiers <= 0)
				return (0, 0);

			// Retail 4-tier format (e.g. Counts: 3,6,10,50; Damages: 0,50,100,500; Frames: 30,60,60,60):
			// index 0 is the safe tier (<= OverloadCounts[0], 0 damage).
			if (Info.OverloadDamages[0] == 0)
			{
				var tier = 0;
				while (count > Info.OverloadCounts[tier] && tier < tiers - 1)
					tier++;

				return (Info.OverloadDamages[tier], Info.OverloadIntervals[tier]);
			}

			// Legacy 3-tier format where every entry has >0 damage triggered when count > OverloadCounts[i].
			var tierDamage = 0;
			var tierInterval = 0;
			for (var i = 0; i < tiers; i++)
			{
				if (count > Info.OverloadCounts[i])
				{
					tierDamage = Info.OverloadDamages[i];
					tierInterval = Info.OverloadIntervals[i];
				}
			}

			return (tierDamage, tierInterval);
		}

		void UpdateOverloadCondition(Actor self)
		{
			if (string.IsNullOrEmpty(Info.OverloadCondition))
				return;

			var overloaded = IsOverloaded;
			if (overloaded && overloadToken == Actor.InvalidConditionToken)
				overloadToken = self.GrantCondition(Info.OverloadCondition);
			else if (!overloaded && overloadToken != Actor.InvalidConditionToken)
				overloadToken = self.RevokeCondition(overloadToken);
		}

		void SpawnOverloadSparks(Actor self)
		{
			if (Game.Renderer == null || Info.OverloadSparkCount <= 0 || !self.IsInWorld)
				return;

			var center = self.CenterPosition;
			var world = self.World;
			var rng = Game.CosmeticRandom;
			var sparkCount = Info.OverloadSparkCount;
			var colors = Info.OverloadSparkColors;

			world.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				for (var i = 0; i < sparkCount; i++)
				{
					// Retail HandleOverload spawns 5 sparks at random [-200..+200] X/Y, +100..+420 Z around the Mastermind brain tank.
					var start = center + new WVec(rng.Next(-220, 221), rng.Next(-220, 221), rng.Next(180, 420));
					var end = center + new WVec(rng.Next(-420, 421), rng.Next(-420, 421), rng.Next(260, 720));
					w.Add(new ElectricBoltEffect(
						start,
						end,
						colors,
						new WDist(36),
						duration: 8,
						distortion: 112,
						angle: WAngle.FromDegrees(70),
						segmentLength: new WDist(220),
						zOffset: 2047));
				}
			});
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead)
				return;

			if (overloadPipFlashTicks > 0)
				overloadPipFlashTicks--;

			if (Info.OverloadCounts.IsDefaultOrEmpty || Info.OverloadDamages.IsDefaultOrEmpty || Info.OverloadIntervals.IsDefaultOrEmpty)
				return;

			UpdateOverloadCondition(self);

			var (damage, interval) = ResolveOverloadTier();
			if (damage <= 0)
			{
				overloadDamageDelay = Info.OverloadIntervals[0];
				overloadSoundPlayed = false;
				return;
			}

			if (overloadDamageDelay > 1)
			{
				overloadDamageDelay--;
				return;
			}

			overloadDamageDelay = interval > 0 ? interval : 30;

			overloadPipFlashTicks = Info.OverloadPipFlashDuration;
			self.InflictDamage(self, new Damage(damage, Info.OverloadDamageTypes));

			if (!overloadSoundPlayed && !string.IsNullOrEmpty(Info.OverloadSound))
			{
				overloadSoundPlayed = true;
				Game.Sound.Play(SoundType.World, Info.OverloadSound, self.CenterPosition);
			}

			SpawnOverloadSparks(self);
		}

		void StackControllingCondition(Actor self, string condition)
		{
			if (string.IsNullOrEmpty(condition))
				return;

			controllingTokens.Push(self.GrantCondition(condition));
		}

		void UnstackControllingCondition(Actor self, string condition)
		{
			if (string.IsNullOrEmpty(condition) || controllingTokens.Count == 0)
				return;

			self.RevokeCondition(controllingTokens.Pop());
		}

		public void UnlinkSlave(Actor self, Actor slave)
		{
			if (slaves.Remove(slave))
			{
				UnstackControllingCondition(self, Info.ControllingCondition);
				UpdateOverloadCondition(self);
				if (!IsOverloaded)
					overloadSoundPlayed = false;
			}
		}

		static readonly Damage ProbeDamage = new(1);

		static bool IsTargetInvulnerableOrFrozen(Actor target, Actor attacker)
		{
			var temporal = target.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return true;

			foreach (var mod in target.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(attacker, ProbeDamage) <= 0)
					return true;

			return false;
		}

		static bool TryResolveWorldAnchor(Actor self, out Actor worldAnchor)
		{
			if (self.IsInWorld)
			{
				worldAnchor = self;
				return true;
			}

			var transport = self.TraitOrDefault<Passenger>()?.Transport;
			if (transport != null && !transport.IsDead && !transport.Disposed && transport.IsInWorld)
			{
				var temporal = transport.TraitOrDefault<TemporalErasable>();
				if (temporal == null || !temporal.IsFrozen)
				{
					worldAnchor = transport;
					return true;
				}
			}

			worldAnchor = null;
			return false;
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || IsTraitPaused || self.IsDead || self.Disposed || self.AreActionsBlocked()
				|| !TryResolveWorldAnchor(self, out var worldAnchor))
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			if (target.Actor == null || target.Actor == self || target.Actor == worldAnchor || target.Actor.IsDead || target.Actor.Disposed
				|| !target.Actor.IsInWorld || !target.IsValidFor(worldAnchor))
				return;

			if (self.Owner.RelationshipWith(target.Actor.Owner) == PlayerRelationship.Ally)
				return;

			if (IsTargetInvulnerableOrFrozen(target.Actor, self))
				return;

			var targetTypes = target.Actor.GetEnabledTargetTypes();
			if (!Info.ValidTargetTypes.IsEmpty && !targetTypes.Overlaps(Info.ValidTargetTypes))
				return;

			if (!Info.InvalidTargetTypes.IsEmpty && targetTypes.Overlaps(Info.InvalidTargetTypes))
				return;

			var mindControllable = target.Actor.TraitOrDefault<MindControllable>();
			if (mindControllable == null)
			{
				if (target.Actor.HasVoice("PsyResist"))
					target.Actor.PlayVoice("PsyResist");

				return;
			}

			// Retail CaptureManagerClass::CanCapture (0x471C90): reject disabled/paused, selling,
			// or already mind-controlled (temporary or permanent) targets.
			if (mindControllable.IsTraitDisabled || mindControllable.IsTraitPaused
				|| mindControllable.IsSelling || mindControllable.IsMindControlled)
				return;

			if (slaves.Contains(target.Actor))
				return;

			if (Info.Capacity > 0 && !Info.DiscardOldest && slaves.Count >= Info.Capacity)
				return;

			slaves.Add(target.Actor);
			StackControllingCondition(self, Info.ControllingCondition);
			UpdateOverloadCondition(self);

			mindControllable.LinkMaster(target.Actor, self);

			// Retail MindControlAttackLineFrames=20 visual capture pulse
			foreach (var arc in self.TraitsImplementing<WithMindControlArc>())
				arc.FlashCaptureArc(self, target.Actor);

			// Retail Controller warhead AnimList=YURICNTL capture burst on the victim
			if (Game.Renderer != null
				&& !string.IsNullOrEmpty(Info.CaptureAnimImage)
				&& !string.IsNullOrEmpty(Info.CaptureAnimSequence)
				&& self.World.Map.Sequences.HasImage(Info.CaptureAnimImage)
				&& self.World.Map.Sequences.HasSequence(Info.CaptureAnimImage, Info.CaptureAnimSequence))
			{
				var burstPos = target.Actor.CenterPosition + new WVec(0, 0, 512);
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(burstPos, w, Info.CaptureAnimImage, Info.CaptureAnimSequence, Info.CaptureAnimPalette));
				});
			}

			if (Info.Sounds.Length != 0)
				Game.Sound.Play(SoundType.World, Info.Sounds.Random(Game.CosmeticRandom), worldAnchor.CenterPosition);

			if (Info.Capacity > 0 && Info.DiscardOldest)
			{
				while (slaves.Count > Info.Capacity)
				{
					var oldest = slaves[0];
					if (oldest.IsDead || oldest.Disposed)
					{
						UnlinkSlave(self, oldest);
						continue;
					}

					var oldestMc = oldest.TraitOrDefault<MindControllable>();
					if (oldestMc != null && oldestMc.Master == self)
						oldestMc.RevokeMindControl(oldest);
					else
						UnlinkSlave(self, oldest);
				}
			}
		}

		internal void ReleaseSlaves(Actor self)
		{
			var currentSlaves = slaves.ToArray();
			slaves.Clear();
			overloadDamageDelay = !Info.OverloadIntervals.IsDefaultOrEmpty ? Info.OverloadIntervals[0] : 0;
			overloadPipFlashTicks = 0;
			overloadSoundPlayed = false;
			while (controllingTokens.Count != 0)
				UnstackControllingCondition(self, Info.ControllingCondition);

			if (overloadToken != Actor.InvalidConditionToken)
				overloadToken = self.RevokeCondition(overloadToken);

			if (self.World.Disposing)
				return;

			foreach (var s in currentSlaves)
			{
				if (s.IsDead || s.Disposed)
					continue;

				var mc = s.TraitOrDefault<MindControllable>();
				if (mc != null && mc.Master == self)
					mc.RevokeMindControl(s);
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			ReleaseSlaves(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			ReleaseSlaves(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			ReleaseSlaves(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			ReleaseSlaves(self);
		}
	}
}

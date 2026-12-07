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

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[RequireExplicitImplementation]
	public interface INotifyExperienceGained
	{
		void ExperienceGained(Actor self, int amount, bool silent);
	}

	[RequireExplicitImplementation]
	public interface INotifyLevelUp
	{
		void LeveledUp(Actor self, int oldLevel, int newLevel, bool silent);
	}

	[IncludeStaticFluentReferences(typeof(GainsExperience))]
	[Desc("This actor's experience increases when it has killed a GivesExperience actor.")]
	public class GainsExperienceInfo : TraitInfo
	{
		[Desc("Condition to grant at each level.",
			"Key is the XP requirements for each level as a percentage of our own value.",
			"Value is the condition to grant.")]
		public readonly FrozenDictionary<int, string> Conditions = FrozenDictionary<int, string>.Empty;

		[GrantedConditionReference]
		public IEnumerable<string> LinterConditions => Conditions.Values;

		[Desc("Image for the level up sprite.")]
		public readonly string LevelUpImage = null;

		[SequenceReference(nameof(LevelUpImage), allowNullImage: true)]
		[Desc("Sequence for the level up sprite. Needs to be present on LevelUpImage.")]
		public readonly string LevelUpSequence = "levelup";

		[PaletteReference]
		[Desc("Palette for the level up sprite.")]
		public readonly string LevelUpPalette = "effect";

		[Desc("Multiplier to apply to the Conditions keys. Defaults to the actor's value.")]
		public readonly int ExperienceModifier = -1;

		[Desc("Should the level-up animation be suppressed when actor is created?")]
		public readonly bool SuppressLevelupAnimation = true;

		[NotificationReference("Sounds")]
		public readonly string LevelUpNotification = null;

		[NotificationReference("Speech")]
		public readonly string LevelUpSpeechNotification = null;

		[FluentReference(optional: true)]
		public readonly string LevelUpTextNotification = null;

		public override object Create(ActorInitializer init) { return new GainsExperience(init, this); }
	}

	public class GainsExperience : INotifyCreated, ISync, IResolveOrder, ITransformActorInitModifier
	{
		[FluentReference("cheat", "player", "suffix")]
		const string CheatUsed = "notification-cheat-used";

		public const string CommandName = "levelup";
		public const string OrderName = "DevLevelUp";

		readonly Actor self;
		readonly GainsExperienceInfo info;
		readonly int initialExperience;

		readonly List<(int RequiredExperience, string Condition)> nextLevel = [];
		INotifyExperienceGained[] notifyExperienceGained;
		INotifyLevelUp[] notifyLevelUp;

		// Stored as a percentage of our value
		[VerifySync]
		public int Experience { get; private set; }

		[VerifySync]
		public int Level { get; private set; }
		public readonly int MaxLevel;

		public GainsExperience(ActorInitializer init, GainsExperienceInfo info)
		{
			self = init.Self;
			this.info = info;

			Experience = 0;
			MaxLevel = info.Conditions.Count;
			initialExperience = init.GetValue<ExperienceInit, int>(info, 0);
		}

		public static Actor ResolveExperienceRecipient(Actor attacker)
		{
			if (attacker == null || attacker.Disposed)
				return null;

			// Retail TechnoClass::Record_The_Kill (0x70232D):
			// When a passenger fires from inside a trainable open-topped transport (e.g. Battle Fortress),
			// kill XP is credited to the transport rather than the passenger.
			// Non-trainable bunkers (e.g. Tank Bunker) fall through to credit the passenger directly.
			if (!attacker.IsInWorld)
			{
				var transport = attacker.TraitOrDefault<Passenger>()?.Transport;
				if (transport != null && !transport.IsDead && !transport.Disposed)
				{
					var transportExp = transport.TraitOrDefault<GainsExperience>();
					if (transportExp != null && transportExp.MaxLevel > 0)
						return transport;
				}
			}

			return attacker;
		}

		void INotifyCreated.Created(Actor self)
		{
			notifyExperienceGained = self.TraitsImplementing<INotifyExperienceGained>().ToArray();
			notifyLevelUp = self.TraitsImplementing<INotifyLevelUp>().ToArray();
			var valued = self.Info.TraitInfoOrDefault<ValuedInfo>();
			var requiredExperience = info.ExperienceModifier < 0 ? (valued != null ? valued.Cost : 1) : info.ExperienceModifier;
			foreach (var kv in info.Conditions)
				nextLevel.Add(((int)Math.Min((long)kv.Key * requiredExperience, int.MaxValue), kv.Value));

			nextLevel.Sort((a, b) =>
			{
				var cmp = a.RequiredExperience.CompareTo(b.RequiredExperience);
				return cmp != 0 ? cmp : string.CompareOrdinal(a.Condition, b.Condition);
			});

			if (initialExperience > 0)
				GiveExperience(initialExperience, info.SuppressLevelupAnimation);
		}

		public bool CanGainLevel => Level < MaxLevel;

		public void GiveLevels(int numLevels, bool silent = false)
		{
			if (MaxLevel == 0 || numLevels <= 0)
				return;

			var newLevel = Math.Min(Level + numLevels, MaxLevel);
			if (newLevel <= Level)
				return;

			var delta = nextLevel[newLevel - 1].RequiredExperience - Experience;
			if (delta > 0)
				GiveExperience(delta, silent);
		}

		public void GiveExperience(int amount, bool silent = false)
		{
			if (amount < 0)
				throw new ArgumentException("Revoking experience is not implemented.", nameof(amount));

			if (amount > 0 && notifyExperienceGained != null)
				foreach (var n in notifyExperienceGained)
					n.ExperienceGained(self, amount, silent);

			if (MaxLevel == 0)
				return;

			Experience = (int)Math.Clamp((long)Experience + amount, 0L, nextLevel[MaxLevel - 1].RequiredExperience);

			var oldLevel = Level;
			while (Level < MaxLevel && Experience >= nextLevel[Level].RequiredExperience)
			{
				self.GrantCondition(nextLevel[Level].Condition);

				Level++;
			}

			if (Level > oldLevel)
			{
				if (notifyLevelUp != null)
					foreach (var n in notifyLevelUp)
						n.LeveledUp(self, oldLevel, Level, silent);

				if (!silent)
				{
					Game.Sound.PlayNotification(self.World.Map.Rules, self.Owner, "Sounds", info.LevelUpNotification, self.Owner.Faction.InternalName);
					Game.Sound.PlayNotification(self.World.Map.Rules, self.Owner, "Speech", info.LevelUpSpeechNotification, self.Owner.Faction.InternalName);
					TextNotificationsManager.AddTransientLine(self.Owner, info.LevelUpTextNotification);

					if (info.LevelUpImage != null && info.LevelUpSequence != null)
						self.World.AddFrameEndTask(w => w.Add(new SpriteEffect(self, w, info.LevelUpImage, info.LevelUpSequence, info.LevelUpPalette)));
				}
			}
		}

		public void ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString == OrderName)
			{
				var developerMode = self.Owner.PlayerActor.Trait<DeveloperMode>();
				if (!developerMode.Enabled)
					return;

				if ((int)order.ExtraData > 0)
					GiveLevels((int)order.ExtraData);
				else
					GiveLevels(1);

				TextNotificationsManager.Debug(FluentProvider.GetMessage(CheatUsed,
					"cheat", OrderName,
					"player", self.Owner.ResolvedPlayerName,
					"suffix", ""));
			}
		}

		void ITransformActorInitModifier.ModifyTransformActorInit(Actor self, TypeDictionary init)
		{
			init.Add(new ExperienceInit(info, Experience));
		}
	}

	sealed class ExperienceInit : ValueActorInit<int>
	{
		public ExperienceInit(TraitInfo info, int value)
			: base(info, value) { }
	}
}

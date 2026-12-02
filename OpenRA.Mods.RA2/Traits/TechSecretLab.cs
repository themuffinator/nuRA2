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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri's Revenge Tech Secret Lab: deterministically unlocks a bonus secret unit prerequisite for its capturing player.")]
	public sealed class TechSecretLabInfo : TraitInfo, ITechTreePrerequisiteInfo
	{
		[Desc("Pool of secret unit prerequisites that this Secret Lab can unlock on capture.")]
		public readonly ImmutableArray<string> SecretPrerequisites =
		[
			"secret.snipe",
			"secret.terror",
			"secret.deso",
			"secret.yuri",
			"secret.tnkd",
			"secret.ttnk",
			"secret.dtruck",
			"secret.gtgcan"
		];

		[Desc("Map of secret prerequisite to faction internal names that already natively own that unit and should skip rolling it.")]
		public readonly FrozenDictionary<string, string> NativeFactions = FrozenDictionary<string, string>.Empty;

		IEnumerable<string> ITechTreePrerequisiteInfo.Prerequisites(ActorInfo info) { return SecretPrerequisites; }

		public override object Create(ActorInitializer init) { return new TechSecretLab(init.Self, this); }
	}

	public sealed class TechSecretLab : ITechTreePrerequisite, INotifyOwnerChanged, INotifyCreated, ISync
	{
		readonly TechSecretLabInfo info;

		[VerifySync]
		int grantedIndex = -1;

		public string GrantedPrerequisite =>
			!info.SecretPrerequisites.IsDefaultOrEmpty && grantedIndex >= 0 && grantedIndex < info.SecretPrerequisites.Length
				? info.SecretPrerequisites[grantedIndex]
				: null;

		public TechSecretLab(Actor self, TechSecretLabInfo info)
		{
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			if (!self.Owner.NonCombatant)
				SelectSecretPrerequisite(self, self.Owner);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (newOwner == null || newOwner.NonCombatant)
			{
				grantedIndex = -1;
				return;
			}

			SelectSecretPrerequisite(self, newOwner);
		}

		void SelectSecretPrerequisite(Actor self, Player owner)
		{
			if (info.SecretPrerequisites.IsDefaultOrEmpty)
			{
				grantedIndex = -1;
				return;
			}

			var faction = owner.Faction?.InternalName ?? "";
			var candidateIndices = Enumerable.Range(0, info.SecretPrerequisites.Length)
				.Where(i => !IsNativeToFaction(info.SecretPrerequisites[i], faction))
				.ToArray();

			if (candidateIndices.Length == 0)
				candidateIndices = Enumerable.Range(0, info.SecretPrerequisites.Length).ToArray();

			grantedIndex = candidateIndices[self.World.SharedRandom.Next(candidateIndices.Length)];
			owner.PlayerActor.TraitOrDefault<TechTree>()?.Update();
		}

		bool IsNativeToFaction(string prerequisite, string faction)
		{
			if (string.IsNullOrEmpty(faction) || !info.NativeFactions.TryGetValue(prerequisite, out var native))
				return false;

			return native.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
				.Any(f => string.Equals(f, faction, StringComparison.OrdinalIgnoreCase));
		}

		IEnumerable<string> ITechTreePrerequisite.ProvidesPrerequisites
		{
			get
			{
				if (!string.IsNullOrEmpty(GrantedPrerequisite))
					yield return GrantedPrerequisite;
			}
		}
	}
}

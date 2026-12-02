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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Makes low bridges, elevated bridges, and bridge repair huts immune to damage and demolition when the Destroyable Bridges lobby option is disabled.")]
	public sealed class BridgeDestructionProtectionInfo : TraitInfo
	{
		[GrantedConditionReference]
		[Desc("Condition granted while bridge destruction is disabled.")]
		public readonly string Condition = "indestructible-bridge";

		public override object Create(ActorInitializer init) { return new BridgeDestructionProtection(this); }
	}

	public sealed class BridgeDestructionProtection : INotifyCreated, IDamageModifier
	{
		readonly BridgeDestructionProtectionInfo info;
		bool indestructible;

		public BridgeDestructionProtection(BridgeDestructionProtectionInfo info)
		{
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			var option = self.World.WorldActor.TraitOrDefault<DestroyableBridges>();
			if (option != null && !option.Enabled)
			{
				indestructible = true;
				if (!string.IsNullOrEmpty(info.Condition))
					self.GrantCondition(info.Condition);
			}
		}

		int IDamageModifier.GetDamageModifier(Actor attacker, Damage damage)
		{
			return indestructible ? 0 : 100;
		}
	}
}

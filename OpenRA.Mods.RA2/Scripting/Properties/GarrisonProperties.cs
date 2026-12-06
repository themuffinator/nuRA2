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

using System.Linq;
using Eluant;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Scripting;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Scripting
{
	[ScriptPropertyGroup("Garrison")]
	public class GarrisonProperties : ScriptActorProperties, Requires<GarrisonableInfo>
	{
		readonly Garrisonable garrisonable;

		public GarrisonProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			garrisonable = self.Trait<Garrisonable>();
		}

		[Desc("Returns references to occupants inside the garrisoned building.")]
		public Actor[] GarrisonOccupants => garrisonable.Occupants.ToArray();

		[Desc("Specifies whether the building has any garrisoned occupants.")]
		public bool HasGarrisonOccupants => !garrisonable.IsEmpty;

		[Desc("Specifies the number of garrisoned occupants inside the building.")]
		public int GarrisonOccupantCount => garrisonable.OccupantCount;

		[Desc("Immediately load an existing actor inside this garrisonable building.")]
		public void LoadGarrisonOccupant(Actor a)
		{
			if (a == null || a.Disposed || a.IsDead)
				throw new LuaException("LoadGarrisonOccupant requires a valid living actor.");

			if (!a.IsIdle)
				throw new LuaException("LoadGarrisonOccupant requires the occupant to be idle.");

			if (!garrisonable.Enter(a))
				throw new LuaException($"Actor '{a.Info.Name}' cannot garrison '{Self.Info.Name}'.");

			if (a.IsInWorld)
			{
				Self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing && !a.Disposed && a.IsInWorld)
						w.Remove(a);
				});
			}
		}

		[Desc("Evacuate all occupants from this garrisoned building.")]
		public void EvacuateGarrison()
		{
			garrisonable.Evacuate();
		}
	}

	[ScriptPropertyGroup("Garrison")]
	public class GarrisonerProperties : ScriptActorProperties, Requires<GarrisonerInfo>
	{
		readonly Garrisoner garrisoner;

		public GarrisonerProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			garrisoner = self.Trait<Garrisoner>();
		}

		[ScriptActorPropertyActivity]
		[Desc("Command infantry to enter a garrisonable building.")]
		public void EnterGarrison(Actor building)
		{
			Self.QueueActivity(new EnterGarrison(Self, Target.FromActor(building), garrisoner.Info.TargetLineColor));
		}
	}
}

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
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages build limits and pre-requisites.", " Attach this to the player actor.")]
	public class TechTreeInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new TechTree(init); }
	}

	public class TechTree
	{
		readonly List<Watcher> watchers = [];
		readonly Dictionary<string, bool> itemOverrides = new(System.StringComparer.OrdinalIgnoreCase);

		public TechTree(ActorInitializer init)
		{
			Owner = init.Self.Owner;
			init.World.ActorAdded += ActorChanged;
			init.World.ActorRemoved += ActorChanged;
		}

		public void ActorChanged(Actor a)
		{
			var bi = a.Info.TraitInfoOrDefault<BuildableInfo>();
			if (a.Owner == Owner && (a.Info.HasTraitInfo<ITechTreePrerequisiteInfo>() || (bi != null && bi.BuildLimit > 0)))
				Update();
		}

		public void SetItemOverride(string key, bool? enabled)
		{
			if (string.IsNullOrEmpty(key))
				return;

			if (enabled.HasValue)
				itemOverrides[key] = enabled.Value;
			else
				itemOverrides.Remove(key);

			Update();
		}

		public void Update()
		{
			var ownedPrerequisites = GatherOwnedPrerequisites(Owner);
			foreach (var w in watchers)
			{
				bool? itemOverride = itemOverrides.TryGetValue(w.Key, out var ov) ? ov : null;
				w.Update(ownedPrerequisites, itemOverride);
			}
		}

		public void Add(string key, ImmutableArray<string> prerequisites, int limit, ITechTreeElement tte)
		{
			watchers.Add(new Watcher(key, prerequisites, limit, tte));
		}

		public void Remove(string key)
		{
			watchers.RemoveAll(x => x.Key == key);
		}

		public void Remove(ITechTreeElement tte)
		{
			watchers.RemoveAll(x => x.RegisteredBy == tte);
		}

		public bool HasPrerequisites(IEnumerable<string> prerequisites)
		{
			var ownedPrereqs = GatherOwnedPrerequisites(Owner);
			return prerequisites.All(p => !(p.Replace("~", "").StartsWith('!')
					^ !ownedPrereqs.ContainsKey(p.Replace("!", "").Replace("~", ""))));
		}

		static Dictionary<string, int> GatherOwnedPrerequisites(Player player)
		{
			var ret = new Dictionary<string, int>();
			if (player == null)
				return ret;

			// Add all actors that provide prerequisites
			foreach (var b in player.World.ActorsWithTrait<ITechTreePrerequisite>())
			{
				if (b.Actor.Owner != player || !b.Actor.IsInWorld || b.Actor.IsDead)
					continue;

				foreach (var p in b.Trait.ProvidesPrerequisites)
				{
					// Ignore bogus prerequisites
					if (p == null)
						continue;

					ret.TryGetValue(p, out var count);
					ret[p] = count + 1;
				}
			}

			// Add buildables that have a build limit set and are not already provided by ITechTreePrerequisite.
			// Track separately first so multiple instances of the same BuildLimit > 1 actor are all counted.
			Dictionary<string, int> buildableCounts = null;
			foreach (var buildable in player.World.ActorsWithTrait<Buildable>())
			{
				var actor = buildable.Actor;
				if (actor.Owner != player || !actor.IsInWorld || actor.IsDead)
					continue;

				var name = actor.Info.Name;
				if (ret.ContainsKey(name))
					continue;

				if (actor.Info.TraitInfo<BuildableInfo>().BuildLimit <= 0)
					continue;

				buildableCounts ??= [];
				buildableCounts.TryGetValue(name, out var count);
				buildableCounts[name] = count + 1;
			}

			if (buildableCounts != null)
				foreach (var kv in buildableCounts)
					ret[kv.Key] = kv.Value;

			return ret;
		}

		public Player Owner { get; }

		sealed class Watcher
		{
			readonly record struct ParsedPrerequisite(string Name, bool Negated, bool Hidden);

			public readonly string Key;
			public ITechTreeElement RegisteredBy { get; }

			// Pre-parsed prerequisites to avoid repeated string allocations on every tech tree update.
			readonly ParsedPrerequisite[] prerequisites;
			bool hasPrerequisites;
			readonly int limit;
			bool hidden;
			bool initialized = false;

			public Watcher(string key, ImmutableArray<string> prerequisites, int limit, ITechTreeElement watcher)
			{
				Key = key;
				this.prerequisites = new ParsedPrerequisite[prerequisites.Length];
				for (var i = 0; i < prerequisites.Length; i++)
				{
					var prereq = prerequisites[i];
					var isHidden = prereq.StartsWith('~');
					var withoutTilde = prereq.Replace("~", "");
					var isNegated = withoutTilde.StartsWith('!');
					var name = withoutTilde.Replace("!", "");
					this.prerequisites[i] = new ParsedPrerequisite(name, isNegated, isHidden);
				}

				RegisteredBy = watcher;
				hasPrerequisites = false;
				this.limit = limit;
				hidden = false;
			}

			bool HasPrerequisites(Dictionary<string, int> ownedPrerequisites)
			{
				for (var i = 0; i < prerequisites.Length; i++)
				{
					var prereq = prerequisites[i];
					if (prereq.Negated ^ !ownedPrerequisites.ContainsKey(prereq.Name))
						return false;
				}

				return true;
			}

			bool IsHidden(Dictionary<string, int> ownedPrerequisites)
			{
				for (var i = 0; i < prerequisites.Length; i++)
				{
					var prereq = prerequisites[i];
					if (!prereq.Hidden)
						continue;

					if (prereq.Negated ^ !ownedPrerequisites.ContainsKey(prereq.Name))
						return true;
				}

				return false;
			}

			public void Update(Dictionary<string, int> ownedPrerequisites, bool? itemOverride = null)
			{
				var hasReachedLimit = limit > 0 && ownedPrerequisites.TryGetValue(Key, out var count) && count >= limit;

				// The '!' annotation inverts prerequisites: "I'm buildable if this prerequisite *isn't* met"
				bool nowHasPrerequisites;
				bool nowHidden;
				if (itemOverride.HasValue)
				{
					nowHasPrerequisites = itemOverride.Value && !hasReachedLimit;
					nowHidden = !itemOverride.Value;
				}
				else
				{
					nowHasPrerequisites = !hasReachedLimit && HasPrerequisites(ownedPrerequisites);
					nowHidden = IsHidden(ownedPrerequisites);
				}

				if (!initialized)
				{
					initialized = true;
					hasPrerequisites = !nowHasPrerequisites;
					hidden = !nowHidden;
				}

				// Hide the item from the UI if a prereq annotated with '~' is not met.
				if (nowHidden && !hidden)
					RegisteredBy.PrerequisitesItemHidden(Key);

				if (!nowHidden && hidden)
					RegisteredBy.PrerequisitesItemVisible(Key);

				if (nowHasPrerequisites && !hasPrerequisites)
					RegisteredBy.PrerequisitesAvailable(Key);

				if (!nowHasPrerequisites && hasPrerequisites)
					RegisteredBy.PrerequisitesUnavailable(Key);

				hidden = nowHidden;
				hasPrerequisites = nowHasPrerequisites;
			}
		}
	}
}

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
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA
{
	/// <summary>
	/// A unit/building inside the game. Every rules starts with one and adds trait to it.
	/// </summary>
	public class ActorInfo
	{
		public const char AbstractActorPrefix = '^';
		public const char TraitInstanceSeparator = '@';

		/// <summary>
		/// The actor name can be anything, but the sprites used in the Render*: traits default to this one.
		/// If you add an ^ in front of the name, the engine will recognize this as a collection of traits
		/// that can be inherited by others (using Inherits:) and not a real unit.
		/// You can remove inherited traits by adding a - in front of them as in -TraitName: to inherit everything, but this trait.
		/// </summary>
		public readonly string Name;
		readonly TypeDictionary traits = [];
		TraitInfo[] constructOrderCache = null;

		public ActorInfo(ObjectCreator creator, string name, MiniYaml node)
		{
			try
			{
				Name = name;

				foreach (var t in node.Nodes)
				{
					try
					{
						// HACK: The linter does not want to crash when a trait doesn't exist but only print an error instead
						// LoadTraitInfo will only return null to signal us to abort here if the linter is running
						var trait = LoadTraitInfo(creator, t.Key, t.Value);
						if (trait != null)
							traits.Add(trait);
					}
					catch (FieldLoader.MissingFieldsException e)
					{
						throw new YamlException(e.Message);
					}
				}

				traits.TrimExcess();
			}
			catch (YamlException e)
			{
				throw new YamlException($"Actor type {name}: {e.Message}");
			}
		}

		public ActorInfo(string name, params TraitInfo[] traitInfos)
		{
			Name = name;
			foreach (var t in traitInfos)
				traits.Add(t);
			traits.TrimExcess();
		}

		static readonly System.Reflection.FieldInfo InstanceNameField =
			typeof(TraitInfo).GetField(nameof(Traits.TraitInfo.InstanceName));

		static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (Type[] Requires, Type[] NotBefore)> TraitDependencyCache = new();

		static (Type[] Requires, Type[] NotBefore) GetTraitDependencies(Type traitType)
		{
			return TraitDependencyCache.GetOrAdd(traitType, static t =>
			{
				List<Type> requires = null;
				List<Type> notBefore = null;
				foreach (var iface in t.GetInterfaces())
				{
					if (!iface.IsGenericType)
						continue;

					var def = iface.GetGenericTypeDefinition();
					if (def == typeof(Requires<>))
					{
						requires ??= [];
						requires.Add(iface.GetGenericArguments()[0]);
					}
					else if (def == typeof(NotBefore<>))
					{
						notBefore ??= [];
						notBefore.Add(iface.GetGenericArguments()[0]);
					}
				}

				return (requires?.ToArray() ?? [], notBefore?.ToArray() ?? []);
			});
		}

		static TraitInfo LoadTraitInfo(ObjectCreator creator, string traitName, MiniYaml my)
		{
			if (!string.IsNullOrEmpty(my.Value))
				throw new YamlException($"Junk value `{my.Value}` on trait node {traitName}");

			// HACK: The linter does not want to crash when a trait doesn't exist but only print an error instead
			// ObjectCreator will only return null to signal us to abort here if the linter is running
			var sepIndex = traitName.IndexOf(TraitInstanceSeparator);
			var traitTypeName = sepIndex >= 0 ? traitName[..sepIndex] : traitName;
			var info = creator.CreateObject<TraitInfo>(traitTypeName + "Info");
			if (info == null)
				return null;

			try
			{
				if (sepIndex >= 0)
					InstanceNameField.SetValue(info, traitName[(sepIndex + 1)..]);

				FieldLoader.Load(info, my);
			}
			catch (FieldLoader.MissingFieldsException e)
			{
				var header = "Trait name " + traitName + ": " + (e.Missing.Length > 1 ? "Required properties missing" : "Required property missing");
				throw new FieldLoader.MissingFieldsException(e.Missing, header);
			}

			return info;
		}

		readonly struct TraitConstructNode(TraitInfo trait, Type type, Type[] dependencies, Type[] optionalDependencies)
		{
			public readonly TraitInfo Trait = trait;
			public readonly Type Type = type;
			public readonly Type[] Dependencies = dependencies;
			public readonly Type[] OptionalDependencies = optionalDependencies;
		}

		public IEnumerable<TraitInfo> TraitsInConstructOrder()
		{
			if (constructOrderCache != null)
				return constructOrderCache;

			var traitCollection = traits.WithInterface<TraitInfo>();
			var source = new List<TraitConstructNode>(traitCollection.Count);
			var resolved = new List<TraitConstructNode>(traitCollection.Count);
			var unresolved = new List<TraitConstructNode>();

			foreach (var t in traitCollection)
			{
				var type = t.GetType();
				var (deps, optDeps) = GetTraitDependencies(type);
				var node = new TraitConstructNode(t, type, deps, optDeps);
				source.Add(node);
				if (deps.Length == 0 && optDeps.Length == 0)
					resolved.Add(node);
				else
					unresolved.Add(node);
			}

			static bool AreResolvable(Type a, Type b) => a.IsAssignableFrom(b);

			if (unresolved.Count != 0)
			{
				var readyToResolve = new List<TraitConstructNode>(unresolved.Count);
				while (unresolved.Count != 0)
				{
					readyToResolve.Clear();
					for (var i = 0; i < unresolved.Count; i++)
					{
						var u = unresolved[i];
						var canResolve = true;

						for (var dIdx = 0; dIdx < u.Dependencies.Length; dIdx++)
						{
							var d = u.Dependencies[dIdx];
							var hasResolved = false;
							for (var rIdx = 0; rIdx < resolved.Count; rIdx++)
							{
								if (AreResolvable(d, resolved[rIdx].Type))
								{
									hasResolved = true;
									break;
								}
							}

							if (!hasResolved)
							{
								canResolve = false;
								break;
							}

							for (var uIdx = 0; uIdx < unresolved.Count; uIdx++)
							{
								if (AreResolvable(d, unresolved[uIdx].Type))
								{
									canResolve = false;
									break;
								}
							}

							if (!canResolve)
								break;
						}

						if (!canResolve)
							continue;

						for (var dIdx = 0; dIdx < u.OptionalDependencies.Length; dIdx++)
						{
							var d = u.OptionalDependencies[dIdx];
							for (var uIdx = 0; uIdx < unresolved.Count; uIdx++)
							{
								if (AreResolvable(d, unresolved[uIdx].Type))
								{
									canResolve = false;
									break;
								}
							}

							if (!canResolve)
								break;
						}

						if (canResolve)
							readyToResolve.Add(u);
					}

					if (readyToResolve.Count == 0)
						break;

					for (var i = 0; i < readyToResolve.Count; i++)
						resolved.Add(readyToResolve[i]);

					var writeIdx = 0;
					for (var i = 0; i < unresolved.Count; i++)
					{
						var item = unresolved[i];
						var wasResolved = false;
						for (var j = 0; j < readyToResolve.Count; j++)
						{
							if (ReferenceEquals(readyToResolve[j].Trait, item.Trait))
							{
								wasResolved = true;
								break;
							}
						}

						if (!wasResolved)
							unresolved[writeIdx++] = item;
					}

					unresolved.RemoveRange(writeIdx, unresolved.Count - writeIdx);
				}
			}

			if (unresolved.Count != 0)
			{
				var exceptionString = "ActorInfo(\"" + Name + "\") failed to initialize because of the following:\n";
				var missing = unresolved.SelectMany(u => u.Dependencies.Where(d => !source.Any(s => AreResolvable(d, s.Type)))).Distinct();

				exceptionString += "Missing:\n";
				foreach (var m in missing)
					exceptionString += m + " \n";

				exceptionString += "Unresolved:\n";
				foreach (var u in unresolved)
				{
					var deps = u.Dependencies.Where(d => !resolved.Exists(r => r.Type == d));
					var optDeps = u.OptionalDependencies.Where(d => !resolved.Exists(r => r.Type == d));
					var allDeps = string.Join(", ", deps.Select(o => o.ToString()).Concat(optDeps.Select(o => $"[{o}]")));
					exceptionString += $"{u.Type}: {{ {allDeps} }}\n";
				}

				throw new YamlException(exceptionString);
			}

			var result = new TraitInfo[resolved.Count];
			for (var i = 0; i < resolved.Count; i++)
				result[i] = resolved[i].Trait;

			constructOrderCache = result;
			return constructOrderCache;
		}

		public static IEnumerable<Type> PrerequisitesOf(TraitInfo info)
		{
			return GetTraitDependencies(info.GetType()).Requires;
		}

		public static IEnumerable<Type> OptionalPrerequisitesOf(TraitInfo info)
		{
			return GetTraitDependencies(info.GetType()).NotBefore;
		}

		public bool HasTraitInfo<T>() where T : ITraitInfoInterface { return traits.Contains<T>(); }
		public T TraitInfo<T>() where T : ITraitInfoInterface { return traits.Get<T>(); }
		public T TraitInfoOrDefault<T>() where T : ITraitInfoInterface { return traits.GetOrDefault<T>(); }
		public IReadOnlyCollection<T> TraitInfos<T>() where T : ITraitInfoInterface { return traits.WithInterface<T>(); }

		public BitSet<TargetableType> GetAllTargetTypes()
		{
			// PERF: Avoid LINQ.
			var targetTypes = default(BitSet<TargetableType>);
			foreach (var targetable in TraitInfos<ITargetableInfo>())
				targetTypes = targetTypes.Union(targetable.GetTargetTypes());
			return targetTypes;
		}
	}
}

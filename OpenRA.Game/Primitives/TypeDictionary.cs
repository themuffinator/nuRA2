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
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace OpenRA.Primitives
{
	public class TypeDictionary : IEnumerable<object>
	{
		static readonly MethodInfo CreateContainerMethod = typeof(TypeDictionary)
			.GetMethod(nameof(CreateContainerGeneric), BindingFlags.Static | BindingFlags.NonPublic);
		static readonly ConcurrentDictionary<Type, Func<ITypeContainer>> ContainerFactories = new();
		static readonly Func<Type, ITypeContainer> CreateTypeContainer = t =>
			ContainerFactories.GetOrAdd(t, static type =>
				CreateContainerMethod.MakeGenericMethod(type).CreateDelegate<Func<ITypeContainer>>())();

		static ITypeContainer CreateContainerGeneric<T>() => new TypeContainer<T>();

		static readonly ConcurrentDictionary<Type, Type[]> HierarchyCache = new();

		readonly Dictionary<Type, ITypeContainer> data;

		static Type[] GetTypeHierarchy(Type t)
		{
			return HierarchyCache.GetOrAdd(t, static type =>
			{
				var interfaces = type.GetInterfaces();
				var list = new List<Type>(interfaces.Length + 4);
				list.AddRange(interfaces);
				for (var bt = type; bt != null; bt = bt.BaseType)
					list.Add(bt);
				return list.ToArray();
			});
		}

		public TypeDictionary()
		{
			data = [];
		}

		public TypeDictionary(TypeDictionary cloneFrom)
		{
			data = cloneFrom.data.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Clone());
		}

		ITypeContainer InnerGet(Type t)
		{
			return data.GetOrAdd(t, CreateTypeContainer);
		}

		public void Add(object val)
		{
			foreach (var tt in GetTypeHierarchy(val.GetType()))
				InnerAdd(tt, val);
		}

		void InnerAdd(Type t, object val)
		{
			InnerGet(t).Add(val);
		}

		public bool Contains<T>()
		{
			return data.ContainsKey(typeof(T));
		}

		public bool Contains(Type t)
		{
			return data.ContainsKey(t);
		}

		public T Get<T>()
		{
			return Get<T>(true);
		}

		public T GetOrDefault<T>()
		{
			return Get<T>(false);
		}

		T Get<T>(bool throwsIfMissing)
		{
			if (!data.TryGetValue(typeof(T), out var container))
			{
				if (throwsIfMissing)
					throw new InvalidOperationException($"TypeDictionary does not contain instance of type `{typeof(T)}`");
				return default;
			}

			var list = ((TypeContainer<T>)container).Objects;
			if (list.Count > 1)
				throw new InvalidOperationException($"TypeDictionary contains multiple instances of type `{typeof(T)}`");
			return list[0];
		}

		public IReadOnlyCollection<T> WithInterface<T>()
		{
			if (data.TryGetValue(typeof(T), out var container))
				return ((TypeContainer<T>)container).Objects;
			return [];
		}

		public void Remove<T>(T val)
		{
			foreach (var tt in GetTypeHierarchy(val.GetType()))
				InnerRemove(tt, val);
		}

		void InnerRemove(Type t, object val)
		{
			if (!data.TryGetValue(t, out var container))
				return;

			container.Remove(val);
			if (container.Count == 0)
				data.Remove(t);
		}

		public void TrimExcess()
		{
			data.TrimExcess();
			foreach (var t in data.Keys)
				InnerGet(t).TrimExcess();
		}

		public IEnumerator<object> GetEnumerator()
		{
			return WithInterface<object>().GetEnumerator();
		}

		IEnumerator IEnumerable.GetEnumerator()
		{
			return GetEnumerator();
		}

		interface ITypeContainer
		{
			int Count { get; }
			void Add(object value);
			void Remove(object value);
			void TrimExcess();
			ITypeContainer Clone();
		}

		sealed class TypeContainer<T> : ITypeContainer
		{
			public List<T> Objects { get; private init; } = [];

			public int Count => Objects.Count;

			public void Add(object value)
			{
				Objects.Add((T)value);
			}

			public void Remove(object value)
			{
				Objects.Remove((T)value);
			}

			public void TrimExcess()
			{
				Objects.TrimExcess();
			}

			public ITypeContainer Clone()
			{
				return new TypeContainer<T>() { Objects = Objects.ToList() };
			}
		}
	}

	public static class TypeExts
	{
		public static IEnumerable<Type> BaseTypes(this Type t)
		{
			while (t != null)
			{
				yield return t;
				t = t.BaseType;
			}
		}
	}
}

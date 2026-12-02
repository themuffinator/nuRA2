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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using OpenRA.Primitives;

namespace OpenRA
{
	public sealed class ObjectCreator : IDisposable
	{
		// .NET does not support unloading assemblies, so mod libraries will leak across mod changes.
		// This tracks the assemblies that have been loaded since game start so that we don't load multiple copies
		static readonly Dictionary<string, Assembly> ResolvedAssemblies = [];
		static readonly Dictionary<string, object> EmptyArgs = [];
		static readonly ConcurrentDictionary<Type, Func<object>> BasicFactoryCache = new();
		static readonly ConcurrentDictionary<ConstructorInfo, string[]> CtorParameterNamesCache = new();

		readonly ConcurrentCache<string, Type> typeCache;
		readonly ConcurrentCache<Type, ConstructorInfo> ctorCache;
		readonly (Assembly Assembly, string Namespace)[] assemblies;
		readonly Dictionary<string, Type> typesByShortName = [];

		public ObjectCreator(Manifest manifest, InstalledMods mods)
		{
			typeCache = new ConcurrentCache<string, Type>(FindType);
			ctorCache = new ConcurrentCache<Type, ConstructorInfo>(GetCtor);

			// Allow mods to load types from the core Game assembly, and any additional assemblies they specify.
			// Assemblies must exist in the game binary directory next to the main game executable.
			var assemblyList = new List<Assembly>() { typeof(Game).Assembly };
			foreach (var filename in manifest.Assemblies)
				LoadAssembly(assemblyList, Path.Combine(Platform.BinDir, filename));

			AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
			assemblies = assemblyList.SelectMany(asm => asm.GetNamespaces().Select(ns => (asm, ns))).ToArray();

			// Pre-index types by short name (preserving exact assembly/namespace search precedence).
			foreach (var asm in assemblyList)
			{
				foreach (var t in asm.GetTypes())
				{
					if (string.IsNullOrEmpty(t.Namespace))
						continue;

					// Nested types use DeclaringType+NestedName relative to namespace
					var prefixLen = t.Namespace.Length + 1;
					if (t.FullName != null && t.FullName.Length > prefixLen)
						typesByShortName.TryAdd(t.FullName[prefixLen..], t);
				}
			}
		}

		static void LoadAssembly(List<Assembly> assemblyList, string resolvedPath)
		{
			// .NET doesn't provide any way of querying the metadata of an assembly without either:
			//   (a) loading duplicate data into the application domain, breaking the world.
			//   (b) crashing if the assembly has already been loaded.
			// We can't check the internal name of the assembly, so we'll work off the data instead
			string hash;
			using (var stream = File.OpenRead(resolvedPath))
				hash = CryptoUtil.SHA1Hash(stream);

			if (!ResolvedAssemblies.TryGetValue(hash, out var assembly))
			{
				var fullPath = Path.GetFullPath(resolvedPath);
				assembly = AppDomain.CurrentDomain.GetAssemblies()
					.FirstOrDefault(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)
						&& string.Equals(Path.GetFullPath(a.Location), fullPath, StringComparison.OrdinalIgnoreCase));

				if (assembly == null)
				{
					var loader = new Support.AssemblyLoader(resolvedPath);
					assembly = loader.LoadDefaultAssembly();
				}

				ResolvedAssemblies.Add(hash, assembly);
			}

			assemblyList.Add(assembly);
		}

		Assembly ResolveAssembly(object sender, ResolveEventArgs e)
		{
			foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
				if (a.FullName == e.Name)
					return a;

			return assemblies?.Select(a => a.Assembly).FirstOrDefault(a => a.FullName == e.Name);
		}

		// Only used by the linter to prevent exceptions from being thrown during a lint run
		public static Action<string> MissingTypeAction = null;

		public T CreateObject<T>(string className)
		{
			return CreateObject<T>(className, EmptyArgs);
		}

		public T CreateObject<T>(string className, Dictionary<string, object> args)
		{
			var type = typeCache[className];
			if (type == null)
			{
				// HACK: The linter does not want to crash but only print an error instead
				if (MissingTypeAction != null)
					MissingTypeAction(className);
				else
					throw new InvalidOperationException($"Cannot locate type: {className}");

				return default;
			}

			var ctor = ctorCache[type];
			if (ctor == null)
				return (T)CreateBasic(type);
			else
				return (T)CreateUsingArgs(ctor, args);
		}

		public Type FindType(string className)
		{
			if (typesByShortName.TryGetValue(className, out var cached))
				return cached;

			foreach (var pair in assemblies)
			{
				var t = pair.Assembly.GetType(pair.Namespace + "." + className, false);
				if (t != null)
					return t;
			}

			return null;
		}

		public ConstructorInfo GetCtor(Type type)
		{
			const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
			var ctors = type.GetConstructors(Flags).Where(x => x.HasAttribute<UseCtorAttribute>()).ToList();
			if (ctors.Count > 1)
				throw new InvalidOperationException("ObjectCreator: UseCtor on multiple constructors; invalid.");
			return ctors.FirstOrDefault();
		}

		public object CreateBasic(Type type)
		{
			var factory = BasicFactoryCache.GetOrAdd(type, static t =>
			{
				var ctor = t.GetConstructor(Type.EmptyTypes);
				if (ctor == null)
					return () => t.GetConstructor([]).Invoke([]);

				return Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(ctor), typeof(object))).Compile();
			});

			return factory();
		}

		public object CreateUsingArgs(ConstructorInfo ctor, Dictionary<string, object> args)
		{
			var paramNames = CtorParameterNamesCache.GetOrAdd(ctor, static c =>
			{
				var ps = c.GetParameters();
				var names = new string[ps.Length];
				for (var i = 0; i < ps.Length; i++)
					names[i] = ps[i].Name;
				return names;
			});

			var a = new object[paramNames.Length];
			for (var i = 0; i < paramNames.Length; i++)
			{
				var key = paramNames[i];
				if (!args.TryGetValue(key, out var arg)) throw new InvalidOperationException($"ObjectCreator: key `{key}' not found");
				a[i] = arg;
			}

			return ctor.Invoke(a);
		}

		public IEnumerable<Type> GetTypesImplementing<T>()
		{
			var it = typeof(T);
			return GetTypes().Where(t => t != it && it.IsAssignableFrom(t));
		}

		public IEnumerable<Type> GetTypes()
		{
			return assemblies.Select(ma => ma.Assembly).Distinct()
				.SelectMany(ma => ma.GetTypes());
		}

		public TLoader GetLoader<TLoader>(string format, string name)
		{
			var loader = FindType(format + "Loader");
			if (loader == null || !loader.GetInterfaces().Contains(typeof(TLoader)))
				throw new InvalidOperationException($"Unable to find a {name} loader for type '{format}'.");

			return (TLoader)CreateBasic(loader);
		}

		public TLoader[] GetLoaders<TLoader>(IEnumerable<string> formats, string name)
		{
			var loaders = new List<TLoader>();
			foreach (var format in formats)
				loaders.Add(GetLoader<TLoader>(format, name));

			return loaders.ToArray();
		}

		~ObjectCreator()
		{
			Dispose(false);
		}

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		void Dispose(bool disposing)
		{
			if (disposing)
				AppDomain.CurrentDomain.AssemblyResolve -= ResolveAssembly;
		}

		[AttributeUsage(AttributeTargets.Constructor)]
		public sealed class UseCtorAttribute : Attribute { }
	}
}

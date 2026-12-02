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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using OpenRA.Primitives;
using OpenRA.Support;

namespace OpenRA
{
	public static class FieldLoader
	{
		const char Comma = ',';

		public class MissingFieldsException : YamlException
		{
			public readonly string[] Missing;
			public readonly string Header;
			public override string Message
			{
				get
				{
					return (string.IsNullOrEmpty(Header) ? "" : Header + ": ") + Missing[0]
						+ string.Concat(Missing.Skip(1).Select(m => ", " + m));
				}
			}

			public MissingFieldsException(string[] missing, string header = null, string headerSingle = null)
				: base(null)
			{
				Header = missing.Length > 1 ? header : headerSingle ?? header;
				Missing = missing;
			}
		}

		public delegate object InvalidValueActionDelegate(ReadOnlySpan<char> value, Type fieldType, string fieldName);
		public delegate void UnknownFieldActionDelegate(string fieldName);

		public static InvalidValueActionDelegate InvalidValueAction = (value, fieldType, fieldName) =>
			throw new YamlException($"FieldLoader: Cannot parse `{value}` into field `{fieldName}` of type `{fieldType}`");

		public static UnknownFieldActionDelegate UnknownFieldAction = (fieldName) =>
			throw new NotImplementedException($"FieldLoader: Missing field `{fieldName}`");

		static readonly ConcurrentCache<Type, TypeLoadPlan> TypeLoadPlans =
			new(BuildTypeLoadPlan);
		static readonly ConcurrentCache<string, BooleanExpression> BooleanExpressionCache =
			new(expression => new BooleanExpression(expression));
		static readonly ConcurrentCache<string, IntegerExpression> IntegerExpressionCache =
			new(expression => new IntegerExpression(expression));

		delegate object ParseValueDelegate(string fieldName, Type fieldType, YamlValue value);
		delegate object ParseNodesDelegate(string fieldName, Type fieldType, ImmutableArray<MiniYamlNode> nodes);

		static readonly ConcurrentDictionary<Type, ParseValueDelegate> ClosedValueParsers = new();
		static readonly ConcurrentDictionary<Type, ParseNodesDelegate> ClosedNodesParsers = new();

		static readonly FrozenDictionary<Type, ParseValueDelegate> TypeParsers =
			new Dictionary<Type, ParseValueDelegate>
			{
				{ typeof(byte), ParseByte },
				{ typeof(ushort), ParseUShort },
				{ typeof(short), ParseShort },
				{ typeof(int), ParseInt },
				{ typeof(float), ParseFloat },
				{ typeof(decimal), ParseDecimal },
				{ typeof(string), ParseString },
				{ typeof(Color), ParseColor },
				{ typeof(Hotkey), ParseHotkey },
				{ typeof(HotkeyReference), ParseHotkeyReference },
				{ typeof(WDist), ParseWDist },
				{ typeof(WVec), ParseWVec },
				{ typeof(WVec[]), ParseWVecArray },
				{ typeof(WPos), ParseWPos },
				{ typeof(WAngle), ParseWAngle },
				{ typeof(WRot), ParseWRot },
				{ typeof(CPos), ParseCPos },
				{ typeof(CPos[]), ParseCPosArray },
				{ typeof(CVec), ParseCVec },
				{ typeof(CVec[]), ParseCVecArray },
				{ typeof(BooleanExpression), ParseBooleanExpression },
				{ typeof(IntegerExpression), ParseIntegerExpression },
				{ typeof(bool), ParseBool },
				{ typeof(int2[]), ParseInt2Array },
				{ typeof(Size), ParseSize },
				{ typeof(int2), ParseInt2 },
				{ typeof(Vector2), ParseVector2 },
				{ typeof(Vector3), ParseVector3 },
				{ typeof(Rectangle), ParseRectangle },
				{ typeof(DateTime), ParseDateTime }
			}.ToFrozenDictionary();

		static readonly FrozenDictionary<Type, ParseValueDelegate> GenericTypeValueParsers =
			new Dictionary<Type, ParseValueDelegate>
			{
				{ typeof(HashSet<>), ParseHashSetOrList },
				{ typeof(List<>), ParseHashSetOrList },
				{ typeof(ImmutableArray<>), ParseImmutableArray },
				{ typeof(FrozenSet<>), ParseFrozenSet },
				{ typeof(BitSet<>), ParseBitSet },
				{ typeof(Nullable<>), ParseNullable },
			}.ToFrozenDictionary();

		static readonly FrozenDictionary<Type, ParseNodesDelegate> GenericTypeNodesParsers =
			new Dictionary<Type, ParseNodesDelegate>
			{
				{ typeof(Dictionary<,>), ParseDictionary },
				{ typeof(FrozenDictionary<,>), ParseFrozenDictionary },
			}.ToFrozenDictionary();

		static readonly object BoxedTrue = true;
		static readonly object BoxedFalse = false;
		static readonly object[] BoxedInts = Exts.MakeArray(33, i => (object)i);

		static readonly MethodInfo ParseArrayTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseArrayTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseListTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseListTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseHashSetTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseHashSetTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseDictionaryTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseDictionaryTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseImmutableArrayTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseImmutableArrayTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseFrozenSetTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseFrozenSetTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseFrozenDictionaryTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseFrozenDictionaryTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static readonly MethodInfo ParseBitSetTypedMethod =
			typeof(FieldLoader).GetMethod(nameof(ParseBitSetTyped), BindingFlags.NonPublic | BindingFlags.Static);

		static object ParseByte(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseByteInvariant(value.Span, out var res))
				return res;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseUShort(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseUInt16Invariant(value.Span, out var res))
				return res;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseShort(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseInt16Invariant(value.Span, out var res))
				return res;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseInt(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseInt32Invariant(value.Span, out var res))
			{
				if (res >= 0 && res < BoxedInts.Length)
					return BoxedInts[res];
				return res;
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseFloat(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseFloatOrPercentInvariant(value.Span, out var res))
				return res;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseDecimal(string fieldName, Type fieldType, YamlValue value)
		{
			var raw = value.Span;
			var mult = 1m;
			if (value.Span.Contains('%'))
			{
				raw = value.ToString().Replace("%", "");
				mult = 0.01m;
			}

			if (decimal.TryParse(raw, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out var res))
				return res * mult;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseString(string fieldName, Type fieldType, YamlValue value)
		{
			return value.ToString();
		}

		static object ParseColor(string fieldName, Type fieldType, YamlValue value)
		{
			if (Color.TryParse(value.Span, out var color))
				return color;

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseHotkey(string fieldName, Type fieldType, YamlValue value)
		{
			if (Hotkey.TryParse(value.Span, out var res))
				return res;

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseHotkeyReference(string fieldName, Type fieldType, YamlValue value)
		{
			return Game.ModData.Hotkeys[value.ToString()];
		}

		static object ParseWDist(string fieldName, Type fieldType, YamlValue value)
		{
			if (WDist.TryParse(value.Span, out var res))
				return res;

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseWVec(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[4];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 3
					&& WDist.TryParse(value.Span[ranges[0]], out var rx)
					&& WDist.TryParse(value.Span[ranges[1]], out var ry)
					&& WDist.TryParse(value.Span[ranges[2]], out var rz))
					return new WVec(rx, ry, rz);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseWVecArray(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				var res = new List<WVec>();
				var parts = value.Span.Split(Comma);
				Span<WDist> elements = stackalloc WDist[3];
				var index = 0;
				foreach (var part in parts)
				{
					var p = part.Trim(); // StringSplitOptions.TrimEntries
					if (p.IsEmpty) continue; // StringSplitOptions.RemoveEmptyEntries

					if (!WDist.TryParse(p, out var element))
						return InvalidValueAction(value.Span, fieldType, fieldName);

					elements[index++] = element;
					if (index == elements.Length)
					{
						index = 0;
						res.Add(new WVec(elements[0], elements[1], elements[2]));
					}
				}

				if (index != 0)
					return InvalidValueAction(value.Span, fieldType, fieldName);

				return res.ToArray();
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseWPos(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[4];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 3
					&& WDist.TryParse(value.Span[ranges[0]], out var rx)
					&& WDist.TryParse(value.Span[ranges[1]], out var ry)
					&& WDist.TryParse(value.Span[ranges[2]], out var rz))
					return new WPos(rx, ry, rz);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseWAngle(string fieldName, Type fieldType, YamlValue value)
		{
			if (Exts.TryParseInt32Invariant(value.Span, out var res))
				return new WAngle(res);
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseWRot(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[4];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 3
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var rr)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var rp)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[2]], out var ry))
					return new WRot(new WAngle(rr), new WAngle(rp), new WAngle(ry));
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseCPos(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[4];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 3
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var y)
					&& Exts.TryParseByteInvariant(value.Span[ranges[2]], out var layer))
					return new CPos(x, y, layer);

				if (parts == 2
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out x)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out y))
					return new CPos(x, y);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseCPosArray(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				var res = new List<CPos>();
				var parts = value.Span.Split(Comma);
				Span<int> elements = stackalloc int[2];
				var index = 0;
				foreach (var part in parts)
				{
					var p = part.Trim(); // StringSplitOptions.TrimEntries
					if (p.IsEmpty) continue; // StringSplitOptions.RemoveEmptyEntries

					if (!Exts.TryParseInt32Invariant(p, out var element))
						return InvalidValueAction(value.Span, fieldType, fieldName);

					elements[index++] = element;
					if (index == elements.Length)
					{
						index = 0;
						res.Add(new CPos(elements[0], elements[1]));
					}
				}

				if (index != 0)
					return InvalidValueAction(value.Span, fieldType, fieldName);

				return res.ToArray();
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseCVec(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[3];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 2
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var y))
					return new CVec(x, y);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseCVecArray(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				var res = new List<CVec>();
				var parts = value.Span.Split(Comma);
				Span<int> elements = stackalloc int[2];
				var index = 0;
				foreach (var part in parts)
				{
					var p = part.Trim(); // StringSplitOptions.TrimEntries
					if (p.IsEmpty) continue; // StringSplitOptions.RemoveEmptyEntries

					if (!Exts.TryParseInt32Invariant(p, out var element))
						return InvalidValueAction(value.Span, fieldType, fieldName);

					elements[index++] = element;
					if (index == elements.Length)
					{
						index = 0;
						res.Add(new CVec(elements[0], elements[1]));
					}
				}

				if (index != 0)
					return InvalidValueAction(value.Span, fieldType, fieldName);

				return res.ToArray();
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseBooleanExpression(string fieldName, Type fieldType, YamlValue value)
		{
			try
			{
				return BooleanExpressionCache[value.ToString()];
			}
			catch (InvalidDataException e)
			{
				throw new YamlException($"FieldLoader: Cannot parse `{value.Span}` into field `{fieldName}` of type `{fieldType}`: {e.Message}");
			}
		}

		static object ParseIntegerExpression(string fieldName, Type fieldType, YamlValue value)
		{
			try
			{
				return IntegerExpressionCache[value.ToString()];
			}
			catch (InvalidDataException e)
			{
				throw new YamlException($"FieldLoader: Cannot parse `{value.Span}` into field `{fieldName}` of type `{fieldType}`: {e.Message}");
			}
		}

		static object ParseEnum(string fieldName, Type fieldType, YamlValue value)
		{
			// Will allow numeric values that fit the underlying type of the enum, even if they aren't defined enumeration members.
			if (Enum.TryParse(fieldType, value.Span, true, out var enumValue))
			{
				return enumValue;
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseBool(string fieldName, Type fieldType, YamlValue value)
		{
			if (bool.TryParse(value.Span, out var result))
				return result ? BoxedTrue : BoxedFalse;

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseInt2Array(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				var res = new List<int2>();
				var parts = value.Span.Split(Comma);
				Span<int> elements = stackalloc int[2];
				var index = 0;
				foreach (var part in parts)
				{
					var p = part.Trim(); // StringSplitOptions.TrimEntries
					if (p.IsEmpty) continue; // StringSplitOptions.RemoveEmptyEntries

					if (!Exts.TryParseInt32Invariant(p, out var element))
						return InvalidValueAction(value.Span, fieldType, fieldName);

					elements[index++] = element;
					if (index == elements.Length)
					{
						index = 0;
						res.Add(new int2(elements[0], elements[1]));
					}
				}

				if (index != 0)
					return InvalidValueAction(value.Span, fieldType, fieldName);

				return res.ToArray();
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseSize(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[3];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 2
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var width)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var height))
					return new Size(width, height);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseInt2(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[3];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 2
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var y))
					return new int2(x, y);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseVector2(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[3];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 2
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[1]], out var y))
					return new Vector2(x, y);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseVector3(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[4];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 3
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[1]], out var y)
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[2]], out var z))
					return new Vector3(x, y, z);

				// z component is optional for compatibility with older Vector2 definitions
				if (parts == 2
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[0]], out x)
					&& Exts.TryParseFloatOrPercentInvariant(value.Span[ranges[1]], out y))
					return new Vector3(x, y, 0);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseRectangle(string fieldName, Type fieldType, YamlValue value)
		{
			if (!value.Span.IsEmpty)
			{
				Span<Range> ranges = stackalloc Range[5];
				var parts = value.Span.Split(ranges, Comma, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (parts == 4
					&& Exts.TryParseInt32Invariant(value.Span[ranges[0]], out var x)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[1]], out var y)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[2]], out var width)
					&& Exts.TryParseInt32Invariant(value.Span[ranges[3]], out var height))
					return new Rectangle(x, y, width, height);
			}

			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseDateTime(string fieldName, Type fieldType, YamlValue value)
		{
			if (DateTime.TryParseExact(value.Span, "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture,
					DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
				return dt;
			return InvalidValueAction(value.Span, fieldType, fieldName);
		}

		static object ParseArray(string fieldName, Type fieldType, YamlValue value)
		{
			var parser = ClosedValueParsers.GetOrAdd(fieldType, static t =>
				(ParseValueDelegate)Delegate.CreateDelegate(
					typeof(ParseValueDelegate),
					ParseArrayTypedMethod.MakeGenericMethod(t.GetElementType())));
			return parser(fieldName, fieldType, value);
		}

#pragma warning disable IDE0060 // Parameters required to match ParseValueDelegate/ParseNodesDelegate signatures
		static object ParseArrayTyped<T>(string fieldName, Type fieldType, YamlValue value)
		{
			if (value.Span.IsEmpty)
				return Array.Empty<T>();

			var list = new List<T>();
			var parts = value.Span.Split(Comma);
			foreach (var part in parts)
			{
				var p = part.Trim();
				if (p.IsEmpty)
					continue;

				list.Add((T)GetValue(fieldName, typeof(T), new YamlValue(p)));
			}

			return list.ToArray();
		}

		static object ParseHashSetOrList(string fieldName, Type fieldType, YamlValue value)
		{
			var parser = ClosedValueParsers.GetOrAdd(fieldType, static t =>
			{
				var method = t.GetGenericTypeDefinition() == typeof(HashSet<>) ? ParseHashSetTypedMethod : ParseListTypedMethod;
				return (ParseValueDelegate)Delegate.CreateDelegate(
					typeof(ParseValueDelegate),
					method.MakeGenericMethod(t.GetGenericArguments()[0]));
			});
			return parser(fieldName, fieldType, value);
		}

		static object ParseListTyped<T>(string fieldName, Type fieldType, YamlValue value)
		{
			var list = new List<T>();
			if (value.Span.IsEmpty)
				return list;

			var parts = value.Span.Split(Comma);
			foreach (var part in parts)
			{
				var p = part.Trim();
				if (p.IsEmpty)
					continue;

				list.Add((T)GetValue(fieldName, typeof(T), new YamlValue(p)));
			}

			return list;
		}

		static object ParseHashSetTyped<T>(string fieldName, Type fieldType, YamlValue value)
		{
			var set = new HashSet<T>();
			if (value.Span.IsEmpty)
				return set;

			var parts = value.Span.Split(Comma);
			foreach (var part in parts)
			{
				var p = part.Trim();
				if (p.IsEmpty)
					continue;

				set.Add((T)GetValue(fieldName, typeof(T), new YamlValue(p)));
			}

			return set;
		}

		static object ParseDictionary(string fieldName, Type fieldType, ImmutableArray<MiniYamlNode> nodes)
		{
			var parser = ClosedNodesParsers.GetOrAdd(fieldType, static t =>
				(ParseNodesDelegate)Delegate.CreateDelegate(
					typeof(ParseNodesDelegate),
					ParseDictionaryTypedMethod.MakeGenericMethod(t.GetGenericArguments())));
			return parser(fieldName, fieldType, nodes);
		}

		static object ParseDictionaryTyped<TKey, TValue>(string fieldName, Type fieldType, ImmutableArray<MiniYamlNode> nodes)
		{
			if (nodes.Length == 0)
				return new Dictionary<TKey, TValue>();

			var dict = new Dictionary<TKey, TValue>(nodes.Length);
			foreach (var node in nodes)
			{
				var key = (TKey)GetValue(fieldName, typeof(TKey), new YamlValue(node.Key));
				var val = (TValue)GetValue(fieldName, typeof(TValue), node.Value);
				dict.Add(key, val);
			}

			return dict;
		}

		static object ParseImmutableArray(string fieldName, Type fieldType, YamlValue value)
		{
			var parser = ClosedValueParsers.GetOrAdd(fieldType, static t =>
				(ParseValueDelegate)Delegate.CreateDelegate(
					typeof(ParseValueDelegate),
					ParseImmutableArrayTypedMethod.MakeGenericMethod(t.GenericTypeArguments[0])));
			return parser(fieldName, fieldType, value);
		}

		static object ParseImmutableArrayTyped<T>(string fieldName, Type fieldType, YamlValue value)
		{
			if (value.Span.IsEmpty)
				return ImmutableArray<T>.Empty;

			T[] array;
			if (typeof(T) == typeof(WVec))
				array = (T[])ParseWVecArray(fieldName, typeof(WVec[]), value);
			else if (typeof(T) == typeof(CPos))
				array = (T[])ParseCPosArray(fieldName, typeof(CPos[]), value);
			else if (typeof(T) == typeof(CVec))
				array = (T[])ParseCVecArray(fieldName, typeof(CVec[]), value);
			else if (typeof(T) == typeof(int2))
				array = (T[])ParseInt2Array(fieldName, typeof(int2[]), value);
			else
				array = (T[])ParseArrayTyped<T>(fieldName, typeof(T[]), value);

			return ImmutableCollectionsMarshal.AsImmutableArray(array);
		}

		static object ParseFrozenSet(string fieldName, Type fieldType, YamlValue value)
		{
			var parser = ClosedValueParsers.GetOrAdd(fieldType, static t =>
				(ParseValueDelegate)Delegate.CreateDelegate(
					typeof(ParseValueDelegate),
					ParseFrozenSetTypedMethod.MakeGenericMethod(t.GenericTypeArguments[0])));
			return parser(fieldName, fieldType, value);
		}

		static object ParseFrozenSetTyped<T>(string fieldName, Type fieldType, YamlValue value)
		{
			if (value.Span.IsEmpty)
				return FrozenSet<T>.Empty;

			var set = (HashSet<T>)ParseHashSetTyped<T>(fieldName, typeof(HashSet<T>), value);
			return set.ToFrozenSet();
		}

		static object ParseFrozenDictionary(string fieldName, Type fieldType, ImmutableArray<MiniYamlNode> nodes)
		{
			var parser = ClosedNodesParsers.GetOrAdd(fieldType, static t =>
				(ParseNodesDelegate)Delegate.CreateDelegate(
					typeof(ParseNodesDelegate),
					ParseFrozenDictionaryTypedMethod.MakeGenericMethod(t.GenericTypeArguments)));
			return parser(fieldName, fieldType, nodes);
		}

		static object ParseFrozenDictionaryTyped<TKey, TValue>(string fieldName, Type fieldType, ImmutableArray<MiniYamlNode> nodes)
		{
			if (nodes.Length == 0)
				return FrozenDictionary<TKey, TValue>.Empty;

			var dict = (Dictionary<TKey, TValue>)ParseDictionaryTyped<TKey, TValue>(fieldName, typeof(Dictionary<TKey, TValue>), nodes);
			return dict.ToFrozenDictionary();
		}

		static object ParseBitSet(string fieldName, Type fieldType, YamlValue value)
		{
			var parser = ClosedValueParsers.GetOrAdd(fieldType, static t =>
				(ParseValueDelegate)Delegate.CreateDelegate(
					typeof(ParseValueDelegate),
					ParseBitSetTypedMethod.MakeGenericMethod(t.GetGenericArguments()[0])));
			return parser(fieldName, fieldType, value);
		}

		static object ParseBitSetTyped<T>(string fieldName, Type fieldType, YamlValue value)
			where T : class
		{
			if (value.Span.IsEmpty)
				return default(BitSet<T>);

			var values = new List<string>();
			var parts = value.Span.Split(Comma);
			foreach (var part in parts)
			{
				var p = part.Trim();
				if (p.IsEmpty)
					continue;

				values.Add(p.ToString());
			}

			return new BitSet<T>(values.ToArray());
		}
#pragma warning restore IDE0060

		static object ParseNullable(string fieldName, Type fieldType, YamlValue value)
		{
			if (value.Span.IsEmpty)
				return null;

			var innerType = fieldType.GetGenericArguments()[0];
			return GetValue("Nullable<T>", innerType, value);
		}

		public static void Load(object self, MiniYaml my)
		{
			var plan = TypeLoadPlans[self.GetType()];
			List<string> missing = null;
			var nodes = my.Nodes;

			if (nodes.Length == 0)
			{
				foreach (var fli in plan.RequiredNormalFields)
				{
					missing ??= [];
					missing.Add(fli.YamlName);
				}

				foreach (var fli in plan.CustomLoaderFields)
				{
					if (fli.Attribute.Required)
					{
						missing ??= [];
						missing.Add(fli.YamlName);
					}
					else
						fli.SetValue(self, fli.Loader(my));
				}

				if (missing != null)
					throw new MissingFieldsException(missing.ToArray());

				return;
			}

			if (plan.CustomLoaderFields.Length == 0 && nodes.Length <= 8)
			{
				var requiredFound = 0;
				for (var i = 0; i < nodes.Length; i++)
				{
					var node = nodes[i];
					var key = node.Key;
					for (var j = 0; j < i; j++)
						if (nodes[j].Key == key)
							throw new InvalidDataException($"Duplicate key '{key}' in {node.Location}");

					if (plan.NormalFieldsByName.TryGetValue(key, out var fli))
					{
						fli.SetValue(self, GetValue(fli.Field.Name, fli.Field.FieldType, node.Value));
						if (fli.Attribute.Required)
							requiredFound++;
					}
				}

				if (requiredFound < plan.RequiredNormalFields.Length)
				{
					foreach (var fli in plan.RequiredNormalFields)
					{
						var found = false;
						for (var i = 0; i < nodes.Length; i++)
						{
							if (nodes[i].Key == fli.YamlName)
							{
								found = true;
								break;
							}
						}

						if (!found)
						{
							missing ??= [];
							missing.Add(fli.YamlName);
						}
					}

					if (missing != null)
						throw new MissingFieldsException(missing.ToArray());
				}

				return;
			}

			var md = my.ToDictionary();
			foreach (var fli in plan.CustomLoaderFields)
			{
				if (!fli.Attribute.Required || md.ContainsKey(fli.YamlName))
					fli.SetValue(self, fli.Loader(my));
				else
				{
					missing ??= [];
					missing.Add(fli.YamlName);
				}
			}

			var matchedRequired = 0;
			foreach (var (key, yaml) in md)
			{
				if (plan.NormalFieldsByName.TryGetValue(key, out var fli))
				{
					fli.SetValue(self, GetValue(fli.Field.Name, fli.Field.FieldType, yaml));
					if (fli.Attribute.Required)
						matchedRequired++;
				}
			}

			if (matchedRequired < plan.RequiredNormalFields.Length)
			{
				foreach (var fli in plan.RequiredNormalFields)
				{
					if (!md.ContainsKey(fli.YamlName))
					{
						missing ??= [];
						missing.Add(fli.YamlName);
					}
				}
			}

			if (missing != null)
				throw new MissingFieldsException(missing.ToArray());
		}

		public static T Load<T>(MiniYaml y) where T : new()
		{
			var t = new T();
			Load(t, y);
			return t;
		}

		static readonly ConcurrentDictionary<(Type TargetType, string Key), (string Name, Type MemberType, Action<object, object> Setter)?>
			FieldOrPropertySetterCache = new();

		static Action<object, object> CompilePropertySetter(PropertyInfo prop)
		{
			var setMethod = prop.GetSetMethod(true);
			if (setMethod == null)
				return (target, value) => prop.SetValue(target, value, null);

			var declaringType = prop.DeclaringType;
			if (declaringType == null || declaringType.IsValueType)
				return (target, value) => setMethod.Invoke(target, [value]);

			var dm = new DynamicMethod(
				"Set_" + declaringType.Name + "_" + prop.Name,
				typeof(void),
				[typeof(object), typeof(object)],
				declaringType.Module,
				skipVisibility: true);
			var il = dm.GetILGenerator();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Castclass, declaringType);
			il.Emit(OpCodes.Ldarg_1);
			if (prop.PropertyType.IsValueType)
				il.Emit(OpCodes.Unbox_Any, prop.PropertyType);
			else
				il.Emit(OpCodes.Castclass, prop.PropertyType);
			il.Emit(setMethod.IsVirtual ? OpCodes.Callvirt : OpCodes.Call, setMethod);
			il.Emit(OpCodes.Ret);
			return dm.CreateDelegate<Action<object, object>>();
		}

		public static void LoadFieldOrProperty(object target, string key, string value)
		{
			const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

			key = key.Trim();

			var member = FieldOrPropertySetterCache.GetOrAdd((target.GetType(), key), static k =>
			{
				var field = k.TargetType.GetField(k.Key, Flags);
				if (field != null)
					return (field.Name, field.FieldType, CompileFieldOrPropertySetter(field));

				var prop = k.TargetType.GetProperty(k.Key, Flags);
				if (prop != null)
					return (prop.Name, prop.PropertyType, CompilePropertySetter(prop));

				return null;
			});

			if (member.HasValue)
			{
				var (memberName, memberType, setter) = member.Value;
				setter(target, GetValue(memberName, memberType, new YamlValue(value)));
				return;
			}

			UnknownFieldAction(key);
		}

		static Action<object, object> CompileFieldOrPropertySetter(FieldInfo field)
		{
			var declaringType = field.DeclaringType;
			if (declaringType == null || declaringType.IsValueType)
				return field.SetValue;

			var dm = new DynamicMethod(
				"Set_" + declaringType.Name + "_" + field.Name,
				typeof(void),
				[typeof(object), typeof(object)],
				declaringType.Module,
				skipVisibility: true);
			var il = dm.GetILGenerator();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Castclass, declaringType);
			il.Emit(OpCodes.Ldarg_1);
			if (field.FieldType.IsValueType)
				il.Emit(OpCodes.Unbox_Any, field.FieldType);
			else
				il.Emit(OpCodes.Castclass, field.FieldType);
			il.Emit(OpCodes.Stfld, field);
			il.Emit(OpCodes.Ret);
			return dm.CreateDelegate<Action<object, object>>();
		}

		public static T GetValue<T>(string field, string value)
		{
			return (T)GetValue(field, typeof(T), new YamlValue(value));
		}

		static object GetValue(string fieldName, Type fieldType, YamlValue value)
		{
			return GetValue(fieldName, fieldType, value, []);
		}

		static object GetValue(string fieldName, Type fieldType, MiniYaml yaml)
		{
			return GetValue(fieldName, fieldType, new YamlValue(yaml.Value), yaml.Nodes);
		}

		static object GetValue(string fieldName, Type fieldType, YamlValue value, ImmutableArray<MiniYamlNode> nodes)
		{
			value = value.Trim();
			if (fieldType.IsGenericType)
			{
				if (GenericTypeValueParsers.TryGetValue(fieldType.GetGenericTypeDefinition(), out var parseValueFuncGeneric))
					return parseValueFuncGeneric(fieldName, fieldType, value);

				if (GenericTypeNodesParsers.TryGetValue(fieldType.GetGenericTypeDefinition(), out var parseNodesFuncGeneric))
					return parseNodesFuncGeneric(fieldName, fieldType, nodes);
			}
			else
			{
				if (TypeParsers.TryGetValue(fieldType, out var parseFunc))
					return parseFunc(fieldName, fieldType, value);

				if (fieldType.IsArray && fieldType.GetArrayRank() == 1)
					return ParseArray(fieldName, fieldType, value);

				if (fieldType.IsEnum)
					return ParseEnum(fieldName, fieldType, value);
			}

			var conv = TypeDescriptor.GetConverter(fieldType);
			if (conv.CanConvertFrom(typeof(string)))
			{
				try
				{
					return conv.ConvertFromInvariantString(value.ToString());
				}
				catch
				{
					return InvalidValueAction(value.Span, fieldType, fieldName);
				}
			}

			UnknownFieldAction(fieldName);
			return null;
		}

		readonly ref struct YamlValue
		{
			public YamlValue(string value)
				: this(value.AsSpan())
			{
				this.value = value;
			}

			public YamlValue(ReadOnlySpan<char> valueSpan)
			{
				this.valueSpan = valueSpan;
			}

			readonly string value;
			readonly ReadOnlySpan<char> valueSpan;

			public readonly ReadOnlySpan<char> Span => valueSpan;

			public readonly YamlValue Trim()
			{
				var trimmed = valueSpan.Trim();
				if (trimmed != valueSpan)
					return new YamlValue(trimmed);
				return this;
			}

			/// <summary>
			/// If the input came from a string, returns the original string instance. Otherwise, allocates a string from the span.
			/// </summary>
			public override readonly string ToString()
			{
				// When the source string is null, valueSpan.ToString() will return an empty string.
				// We don't want to return an empty string, we want to return null, so special case this.
				if (value == null && valueSpan == ReadOnlySpan<char>.Empty)
					return null;

				// If the input value came from a string, we can return it directly and avoid allocating a new one from the span.
				// This can be quite important as MiniYaml may have de-duplicated repeated strings from config files.
				// When we take a span over the original string, having to ToString it again recreates the duplicates, so we are keen to avoid that.
				return value ?? valueSpan.ToString();
			}
		}

		sealed class TypeLoadPlan
		{
			public readonly FieldLoadInfo[] AllFields;
			public readonly FieldLoadInfo[] CustomLoaderFields;
			public readonly FieldLoadInfo[] RequiredNormalFields;
			public readonly FrozenDictionary<string, FieldLoadInfo> NormalFieldsByName;

			public TypeLoadPlan(FieldLoadInfo[] allFields)
			{
				AllFields = allFields;
				var custom = new List<FieldLoadInfo>();
				var required = new List<FieldLoadInfo>();
				var normal = new Dictionary<string, FieldLoadInfo>(allFields.Length);
				foreach (var fli in allFields)
				{
					if (fli.Loader != null)
						custom.Add(fli);
					else
					{
						normal[fli.YamlName] = fli;
						if (fli.Attribute.Required)
							required.Add(fli);
					}
				}

				CustomLoaderFields = custom.ToArray();
				RequiredNormalFields = required.ToArray();
				NormalFieldsByName = normal.ToFrozenDictionary();
			}
		}

		public sealed class FieldLoadInfo
		{
			public readonly FieldInfo Field;
			public readonly SerializeAttribute Attribute;
			public readonly Func<MiniYaml, object> Loader;
			public string YamlName => Field.Name;
			readonly Action<object, object> setter;

			public FieldLoadInfo(FieldInfo field, SerializeAttribute attr, Func<MiniYaml, object> loader = null)
			{
				Field = field;
				Attribute = attr;
				Loader = loader;
				setter = CreateFieldSetter(field);
			}

			internal void SetValue(object target, object value)
			{
				setter(target, value);
			}

			static Action<object, object> CreateFieldSetter(FieldInfo field)
			{
				var declaringType = field.DeclaringType;
				if (declaringType == null || declaringType.IsValueType)
					return field.SetValue;

				var dm = new DynamicMethod(
					$"set_{declaringType.Name}_{field.Name}",
					typeof(void),
					[typeof(object), typeof(object)],
					declaringType.Module,
					skipVisibility: true);
				var il = dm.GetILGenerator();
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Castclass, declaringType);
				il.Emit(OpCodes.Ldarg_1);
				if (field.FieldType.IsValueType)
					il.Emit(OpCodes.Unbox_Any, field.FieldType);
				else
					il.Emit(OpCodes.Castclass, field.FieldType);
				il.Emit(OpCodes.Stfld, field);
				il.Emit(OpCodes.Ret);
				return dm.CreateDelegate<Action<object, object>>();
			}
		}

		public static IEnumerable<FieldLoadInfo> GetTypeLoadInfo(Type type)
		{
			return TypeLoadPlans[type].AllFields.Where(fli => fli.Field.IsPublic || (fli.Attribute.Serialize && !fli.Attribute.IsDefault));
		}

		static TypeLoadPlan BuildTypeLoadPlan(Type type)
		{
			var ret = new List<FieldLoadInfo>();

			foreach (var ff in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
			{
				var field = ff;

				var sa = field.GetCustomAttributes<SerializeAttribute>(false).DefaultIfEmpty(SerializeAttribute.Default).First();
				if (!sa.Serialize)
					continue;

				var loader = sa.GetLoader(type);

				var fli = new FieldLoadInfo(field, sa, loader);
				ret.Add(fli);
			}

			return new TypeLoadPlan(ret.ToArray());
		}

		[AttributeUsage(AttributeTargets.Field)]
		public sealed class IgnoreAttribute : SerializeAttribute
		{
			public IgnoreAttribute()
				: base(serialize: false) { }
		}

		[AttributeUsage(AttributeTargets.Field)]
		public sealed class RequireAttribute : SerializeAttribute
		{
			public RequireAttribute()
				: base(serialize: true, required: true) { }
		}

		[AttributeUsage(AttributeTargets.Field)]
		public sealed class LoadUsingAttribute : SerializeAttribute
		{
			public LoadUsingAttribute(string loader, bool required = false)
				: base(serialize: true, required, loader) { }
		}

		[AttributeUsage(AttributeTargets.Field)]
		public class SerializeAttribute : Attribute
		{
			public static readonly SerializeAttribute Default = new(true);

			public bool IsDefault => this == Default;

			public readonly bool Serialize;
			public readonly bool Required;
			public readonly string Loader;

			protected SerializeAttribute(bool serialize = true, bool required = false, string loader = null)
			{
				Serialize = serialize;
				Required = required;
				Loader = loader;
			}

			internal Func<MiniYaml, object> GetLoader(Type type)
			{
				const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;

				if (!string.IsNullOrEmpty(Loader))
				{
					var method = type.GetMethod(Loader, Flags);
					if (method == null)
						throw new InvalidOperationException($"{type.Name} does not specify a loader function '{Loader}'");

					return (Func<MiniYaml, object>)Delegate.CreateDelegate(typeof(Func<MiniYaml, object>), method);
				}

				return null;
			}
		}
	}
}

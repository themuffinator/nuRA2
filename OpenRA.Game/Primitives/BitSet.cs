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
using System.Collections.Generic;
using System.Threading;

namespace OpenRA.Primitives
{
	readonly struct BitSetValue : IEquatable<BitSetValue>
	{
		public readonly UInt128 Low;

		// Only allocated when a bit index >= 128 is set; canonicalized so Overflow[^1] != 0.
		public readonly ulong[] Overflow;

		public BitSetValue(UInt128 low, ulong[] overflow)
		{
			Low = low;
			Overflow = overflow;
		}

		public bool IsEmpty => Low == 0 && Overflow == null;

		public static BitSetValue FromBitIndex(int bitIndex)
		{
			if (bitIndex < 128)
				return new BitSetValue(UInt128.One << bitIndex, null);

			var overflowIndex = bitIndex - 128;
			var word = overflowIndex >> 6;
			var overflow = new ulong[word + 1];
			overflow[word] = 1UL << (overflowIndex & 63);
			return new BitSetValue(0, overflow);
		}

		public static BitSetValue Union(in BitSetValue a, in BitSetValue b)
		{
			var low = a.Low | b.Low;
			if (a.Overflow == null && b.Overflow == null)
				return new BitSetValue(low, null);

			if (a.Overflow == null)
				return new BitSetValue(low, b.Overflow);

			if (b.Overflow == null)
				return new BitSetValue(low, a.Overflow);

			var maxLen = Math.Max(a.Overflow.Length, b.Overflow.Length);
			var result = new ulong[maxLen];
			var minLen = Math.Min(a.Overflow.Length, b.Overflow.Length);
			for (var i = 0; i < minLen; i++)
				result[i] = a.Overflow[i] | b.Overflow[i];

			if (a.Overflow.Length > minLen)
				Array.Copy(a.Overflow, minLen, result, minLen, a.Overflow.Length - minLen);
			else if (b.Overflow.Length > minLen)
				Array.Copy(b.Overflow, minLen, result, minLen, b.Overflow.Length - minLen);

			return new BitSetValue(low, result);
		}

		public static BitSetValue Intersect(in BitSetValue a, in BitSetValue b)
		{
			var low = a.Low & b.Low;
			if (a.Overflow == null || b.Overflow == null)
				return new BitSetValue(low, null);

			var minLen = Math.Min(a.Overflow.Length, b.Overflow.Length);
			var lastNonZero = -1;
			for (var i = minLen - 1; i >= 0; i--)
			{
				if ((a.Overflow[i] & b.Overflow[i]) != 0)
				{
					lastNonZero = i;
					break;
				}
			}

			if (lastNonZero < 0)
				return new BitSetValue(low, null);

			var result = new ulong[lastNonZero + 1];
			for (var i = 0; i <= lastNonZero; i++)
				result[i] = a.Overflow[i] & b.Overflow[i];

			return new BitSetValue(low, result);
		}

		public static BitSetValue Except(in BitSetValue a, in BitSetValue b)
		{
			var low = a.Low & ~b.Low;
			if (a.Overflow == null)
				return new BitSetValue(low, null);

			if (b.Overflow == null)
				return new BitSetValue(low, a.Overflow);

			var len = a.Overflow.Length;
			var lastNonZero = -1;
			for (var i = len - 1; i >= 0; i--)
			{
				var mask = i < b.Overflow.Length ? b.Overflow[i] : 0UL;
				if ((a.Overflow[i] & ~mask) != 0)
				{
					lastNonZero = i;
					break;
				}
			}

			if (lastNonZero < 0)
				return new BitSetValue(low, null);

			var result = new ulong[lastNonZero + 1];
			for (var i = 0; i <= lastNonZero; i++)
			{
				var mask = i < b.Overflow.Length ? b.Overflow[i] : 0UL;
				result[i] = a.Overflow[i] & ~mask;
			}

			return new BitSetValue(low, result);
		}

		public static BitSetValue SymmetricExcept(in BitSetValue a, in BitSetValue b)
		{
			var low = a.Low ^ b.Low;
			if (a.Overflow == null && b.Overflow == null)
				return new BitSetValue(low, null);

			if (a.Overflow == null)
				return new BitSetValue(low, b.Overflow);

			if (b.Overflow == null)
				return new BitSetValue(low, a.Overflow);

			var maxLen = Math.Max(a.Overflow.Length, b.Overflow.Length);
			var lastNonZero = -1;
			for (var i = maxLen - 1; i >= 0; i--)
			{
				var av = i < a.Overflow.Length ? a.Overflow[i] : 0UL;
				var bv = i < b.Overflow.Length ? b.Overflow[i] : 0UL;
				if ((av ^ bv) != 0)
				{
					lastNonZero = i;
					break;
				}
			}

			if (lastNonZero < 0)
				return new BitSetValue(low, null);

			var result = new ulong[lastNonZero + 1];
			for (var i = 0; i <= lastNonZero; i++)
			{
				var av = i < a.Overflow.Length ? a.Overflow[i] : 0UL;
				var bv = i < b.Overflow.Length ? b.Overflow[i] : 0UL;
				result[i] = av ^ bv;
			}

			return new BitSetValue(low, result);
		}

		public bool Overlaps(in BitSetValue other)
		{
			if ((Low & other.Low) != 0)
				return true;

			if (Overflow == null || other.Overflow == null)
				return false;

			var minLen = Math.Min(Overflow.Length, other.Overflow.Length);
			for (var i = 0; i < minLen; i++)
				if ((Overflow[i] & other.Overflow[i]) != 0)
					return true;

			return false;
		}

		public bool IsSubsetOf(in BitSetValue other)
		{
			if ((Low | other.Low) != other.Low)
				return false;

			if (Overflow == null)
				return true;

			if (other.Overflow == null || Overflow.Length > other.Overflow.Length)
				return false;

			for (var i = 0; i < Overflow.Length; i++)
				if ((Overflow[i] | other.Overflow[i]) != other.Overflow[i])
					return false;

			return true;
		}

		public bool Equals(BitSetValue other)
		{
			if (Low != other.Low)
				return false;

			if (ReferenceEquals(Overflow, other.Overflow))
				return true;

			if (Overflow == null || other.Overflow == null || Overflow.Length != other.Overflow.Length)
				return false;

			return Overflow.AsSpan().SequenceEqual(other.Overflow);
		}

		public static bool operator ==(in BitSetValue left, in BitSetValue right) => left.Equals(right);
		public static bool operator !=(in BitSetValue left, in BitSetValue right) => !left.Equals(right);

		public override bool Equals(object obj) => obj is BitSetValue other && Equals(other);

		public override int GetHashCode()
		{
			var hash = Low.GetHashCode();
			if (Overflow != null)
				for (var i = 0; i < Overflow.Length; i++)
					hash = HashCode.Combine(hash, Overflow[i]);

			return hash;
		}
	}

	static class BitSetAllocator<T> where T : class
	{
		static readonly Lock SyncObject = new();
		static readonly Cache<string, BitSetValue> Bits = new(Allocate);
		static int nextBitIndex;

		static BitSetValue Allocate(string value)
		{
			lock (SyncObject)
				return BitSetValue.FromBitIndex(nextBitIndex++);
		}

		public static BitSetValue GetBits(string[] values)
		{
			var bits = default(BitSetValue);
			lock (SyncObject)
				foreach (var value in values)
					bits = BitSetValue.Union(bits, Bits[value]);

			return bits;
		}

		public static BitSetValue GetBitsNoAlloc(string[] values)
		{
			// Map strings to existing bits; do not allocate missing values new bits
			var bits = default(BitSetValue);

			lock (SyncObject)
				foreach (var value in values)
					if (Bits.TryGetValue(value, out var valueBit))
						bits = BitSetValue.Union(bits, valueBit);

			return bits;
		}

		public static IEnumerable<string> GetStrings(in BitSetValue bits)
		{
			var values = new List<string>();
			lock (SyncObject)
				foreach (var kvp in Bits)
					if (kvp.Value.Overlaps(bits))
						values.Add(kvp.Key);

			return values;
		}

		public static bool BitsContainString(in BitSetValue bits, string value)
		{
			BitSetValue valueBit;
			lock (SyncObject)
				if (!Bits.TryGetValue(value, out valueBit))
					return false;
			return bits.Overlaps(valueBit);
		}
	}

	public readonly struct BitSet<T> : IEnumerable<string>, IEquatable<BitSet<T>> where T : class
	{
		readonly BitSetValue bits;

		public BitSet(params string[] values)
			: this(BitSetAllocator<T>.GetBits(values)) { }

		BitSet(BitSetValue bits) { this.bits = bits; }

		public static BitSet<T> FromStringsNoAlloc(string[] values)
		{
			return new BitSet<T>(BitSetAllocator<T>.GetBitsNoAlloc(values));
		}

		public override string ToString()
		{
			return BitSetAllocator<T>.GetStrings(bits).JoinWith(",");
		}

		public static bool operator ==(BitSet<T> me, BitSet<T> other) { return me.bits.Equals(other.bits); }
		public static bool operator !=(BitSet<T> me, BitSet<T> other) { return !(me == other); }

		public bool Equals(BitSet<T> other) { return other == this; }
		public override bool Equals(object obj) { return obj is BitSet<T> bitSet && Equals(bitSet); }
		public override int GetHashCode() { return bits.GetHashCode(); }

		public bool IsEmpty => bits.IsEmpty;

		public bool IsProperSubsetOf(BitSet<T> other)
		{
			return IsSubsetOf(other) && !SetEquals(other);
		}

		public bool IsProperSupersetOf(BitSet<T> other)
		{
			return IsSupersetOf(other) && !SetEquals(other);
		}

		public bool IsSubsetOf(BitSet<T> other)
		{
			return bits.IsSubsetOf(other.bits);
		}

		public bool IsSupersetOf(BitSet<T> other)
		{
			return other.bits.IsSubsetOf(bits);
		}

		public bool Overlaps(BitSet<T> other)
		{
			return bits.Overlaps(other.bits);
		}

		public bool SetEquals(BitSet<T> other)
		{
			return bits.Equals(other.bits);
		}

		public bool Contains(string value)
		{
			return BitSetAllocator<T>.BitsContainString(bits, value);
		}

		public IEnumerator<string> GetEnumerator()
		{
			return BitSetAllocator<T>.GetStrings(bits).GetEnumerator();
		}

		IEnumerator IEnumerable.GetEnumerator()
		{
			return GetEnumerator();
		}

		public BitSet<T> Except(BitSet<T> other)
		{
			return new BitSet<T>(BitSetValue.Except(bits, other.bits));
		}

		public BitSet<T> Intersect(BitSet<T> other)
		{
			return new BitSet<T>(BitSetValue.Intersect(bits, other.bits));
		}

		public BitSet<T> SymmetricExcept(BitSet<T> other)
		{
			return new BitSet<T>(BitSetValue.SymmetricExcept(bits, other.bits));
		}

		public BitSet<T> Union(BitSet<T> other)
		{
			return new BitSet<T>(BitSetValue.Union(bits, other.bits));
		}
	}
}

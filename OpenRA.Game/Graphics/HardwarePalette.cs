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
using System.Runtime.InteropServices;
using OpenRA.Traits;

namespace OpenRA.Graphics
{
	public sealed class HardwarePalette : IDisposable
	{
		public ITexture Texture { get; }
		public ITexture ColorShifts { get; }

		public int Height { get; private set; }
		readonly Dictionary<string, ImmutablePalette> palettes = [];
		readonly Dictionary<string, MutablePalette> mutablePalettes = [];
		readonly List<(string Name, int Index, ImmutablePalette Original, MutablePalette Mutable)> mutableEntries = [];
		readonly Dictionary<string, int> indices = [];
		byte[] buffer = [];
		float[] colorShiftBuffer = [];
		bool[] rowHasTranslucentEntries = [];
		bool textureInitialized;
		bool colorShiftsDirty = true;

		public HardwarePalette()
		{
			Texture = Game.Renderer.Context.CreateTexture();
			ColorShifts = Game.Renderer.Context.CreateTexture();
		}

		public bool Contains(string name)
		{
			return mutablePalettes.ContainsKey(name) || palettes.ContainsKey(name);
		}

		public IPalette GetPalette(string name)
		{
			if (mutablePalettes.TryGetValue(name, out var mutable))
				return mutable.AsReadOnly();
			if (palettes.TryGetValue(name, out var immutable))
				return immutable;
			throw new InvalidOperationException($"Palette `{name}` does not exist");
		}

		public int GetPaletteIndex(string name)
		{
			if (!indices.TryGetValue(name, out var ret))
				throw new InvalidOperationException($"Palette `{name}` does not exist");
			return ret;
		}

		public void AddPalette(string name, ImmutablePalette p, bool allowModifiers)
		{
			if (palettes.ContainsKey(name))
				throw new InvalidOperationException($"Palette {name} has already been defined");

			// PERF: the first row in the palette textures is reserved as a placeholder for non-indexed sprites
			// that do not have a color-shift applied. This provides a quick shortcut to avoid querying the
			// color-shift texture for every pixel only to find that most are not shifted.
			var index = palettes.Count + 1;
			indices.Add(name, index);
			palettes.Add(name, p);

			if (index >= Height)
			{
				Height = Exts.NextPowerOf2(index + 1);
				Array.Resize(ref buffer, Height * Palette.Size * 4);
				Array.Resize(ref colorShiftBuffer, Height * 8);
				Array.Resize(ref rowHasTranslucentEntries, Height);
				textureInitialized = false;
				colorShiftsDirty = true;
			}

			rowHasTranslucentEntries[index] = ComputeHasTranslucentEntries(p);

			if (allowModifiers)
			{
				var mutable = new MutablePalette(p);
				mutablePalettes.Add(name, mutable);
				mutableEntries.Add((name, index, p, mutable));
			}
			else
				CopyPaletteToBuffer(index, p);
		}

		[System.Diagnostics.CodeAnalysis.SuppressMessage(
			"Performance", "CA1854:Prefer the 'IDictionary.TryGetValue(TKey, out TValue)' method",
			Justification = "False positive - indexer is a set not a get.")]
		public void ReplacePalette(string name, IPalette p)
		{
			if (mutablePalettes.ContainsKey(name))
			{
				var immutable = new ImmutablePalette(p);
				var mutable = new MutablePalette(p);
				var index = indices[name];
				palettes[name] = immutable;
				mutablePalettes[name] = mutable;
				for (var i = 0; i < mutableEntries.Count; i++)
				{
					if (mutableEntries[i].Name == name)
					{
						mutableEntries[i] = (name, index, immutable, mutable);
						break;
					}
				}

				CopyPaletteToBuffer(index, mutable);
				rowHasTranslucentEntries[index] = ComputeHasTranslucentEntries(mutable);
			}
			else if (palettes.ContainsKey(name))
			{
				var index = indices[name];
				var immutable = new ImmutablePalette(p);
				CopyPaletteToBuffer(index, palettes[name] = immutable);
				rowHasTranslucentEntries[index] = ComputeHasTranslucentEntries(immutable);
			}
			else
				throw new InvalidOperationException($"Palette `{name}` does not exist");
			CopyBufferToTexture();
		}

		public void SetColorShift(string name, float hueOffset, float satOffset, float valueMultiplier, float minHue, float maxHue)
		{
			var index = GetPaletteIndex(name);
			colorShiftBuffer[8 * index + 0] = minHue;
			colorShiftBuffer[8 * index + 1] = maxHue;
			colorShiftBuffer[8 * index + 4] = hueOffset;
			colorShiftBuffer[8 * index + 5] = satOffset;
			colorShiftBuffer[8 * index + 6] = valueMultiplier;
			colorShiftsDirty = true;
		}

		public bool HasColorShift(string name)
		{
			var index = GetPaletteIndex(name);
			return colorShiftBuffer[8 * index] != 0 || colorShiftBuffer[8 * index + 1] != 0;
		}

		public bool HasTranslucentEntries(int textureIndex)
		{
			return (uint)textureIndex < (uint)rowHasTranslucentEntries.Length && rowHasTranslucentEntries[textureIndex];
		}

		static bool ComputeHasTranslucentEntries(IPalette p)
		{
			for (var i = 0; i < Palette.Size; i++)
			{
				var a = p[i] >> 24;
				if (a > 0 && a < 255)
					return true;
			}

			return false;
		}

		static bool ComputeHasTranslucentEntries(ReadOnlySpan<uint> colors)
		{
			for (var i = 0; i < colors.Length; i++)
			{
				var a = colors[i] >> 24;
				if (a > 0 && a < 255)
					return true;
			}

			return false;
		}

		public void Initialize()
		{
			CopyModifiablePalettesToBuffer();
			colorShiftsDirty = true;
			textureInitialized = false;
			CopyBufferToTexture();
		}

		void CopyPaletteToBuffer(int index, IPalette p)
		{
			p.CopyToArray(buffer, index * Palette.Size);
		}

		void CopyModifiablePalettesToBuffer()
		{
			for (var i = 0; i < mutableEntries.Count; i++)
			{
				var entry = mutableEntries[i];
				CopyPaletteToBuffer(entry.Index, entry.Mutable);
			}
		}

		void CopyBufferToTexture()
		{
			Texture.SetData(buffer, Palette.Size, Height);
			textureInitialized = true;
			if (colorShiftsDirty)
			{
				ColorShifts.SetFloatData(colorShiftBuffer, 2, Height);
				colorShiftsDirty = false;
			}
		}

		public void ApplyModifiers(IEnumerable<IPaletteModifier> paletteMods)
		{
			foreach (var mod in paletteMods)
				mod.AdjustPalette(mutablePalettes);

			// Update our texture only if any mutable palette row actually changed (or on initial/resized upload).
			var minDirtyRow = int.MaxValue;
			var maxDirtyRow = -1;
			var bufferUints = MemoryMarshal.Cast<byte, uint>(buffer.AsSpan());
			for (var i = 0; i < mutableEntries.Count; i++)
			{
				var entry = mutableEntries[i];
				var rowOffset = entry.Index * Palette.Size;
				var dstRow = bufferUints.Slice(rowOffset, Palette.Size);
				var srcRow = entry.Mutable.Colors;
				if (!dstRow.SequenceEqual(srcRow))
				{
					srcRow.CopyTo(dstRow);
					rowHasTranslucentEntries[entry.Index] = ComputeHasTranslucentEntries(srcRow);
					if (entry.Index < minDirtyRow)
						minDirtyRow = entry.Index;
					if (entry.Index > maxDirtyRow)
						maxDirtyRow = entry.Index;
				}

				// Reset modified palettes back to their original colors, ready for next time.
				if (!srcRow.SequenceEqual(entry.Original.Colors))
					entry.Mutable.SetFromPalette(entry.Original);
			}

			if (!textureInitialized)
			{
				Texture.SetData(buffer, Palette.Size, Height);
				textureInitialized = true;
			}
			else if (minDirtyRow <= maxDirtyRow)
				Texture.SetSubData(buffer, 0, minDirtyRow, Palette.Size, maxDirtyRow - minDirtyRow + 1);

			if (colorShiftsDirty)
			{
				ColorShifts.SetFloatData(colorShiftBuffer, 2, Height);
				colorShiftsDirty = false;
			}
		}

		public void Dispose()
		{
			Texture.Dispose();
			ColorShifts.Dispose();
		}
	}
}

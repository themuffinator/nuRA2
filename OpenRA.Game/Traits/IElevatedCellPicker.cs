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

namespace OpenRA.Traits
{
	/// <summary>
	/// Implemented by elevated custom movement layers (such as ElevatedBridgeLayer)
	/// so Viewport picking and Target creation can resolve clicks and positions on elevated decks.
	/// </summary>
	[RequireExplicitImplementation]
	public interface IElevatedCellPicker
	{
		bool HasElevatedCells { get; }
		byte LayerIndex { get; }
		bool ContainsCell(CPos cell);
		WPos CenterOfCell(CPos cell);
	}
}

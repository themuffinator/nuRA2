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

using System.Collections.Generic;
using OpenRA.FileSystem;

namespace OpenRA
{
	/// <summary>
	/// Optional mod-provided hook that supplies additional read-only map packages
	/// (for example, retail maps loaded directly from mounted game archives) to <see cref="MapCache"/>.
	/// </summary>
	public interface IMapPackageProvider : IGlobalModData
	{
		IEnumerable<(IReadOnlyPackage Package, MapClassification Classification)> LoadMapPackages(ModData modData);
	}
}

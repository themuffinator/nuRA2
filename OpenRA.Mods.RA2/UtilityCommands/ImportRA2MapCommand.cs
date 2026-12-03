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
using System.IO;
using OpenRA.FileSystem;
using OpenRA.Mods.RA2.Maps;

namespace OpenRA.Mods.RA2.UtilityCommands
{
	sealed class ImportRA2MapCommand : IUtilityCommand
	{
		string IUtilityCommand.Name => "--import-ra2-map";
		bool IUtilityCommand.ValidateArguments(string[] args) => args.Length >= 2;

		[Desc("FILENAME", "Convert a Red Alert 2 or Yuri's Revenge map (.map/.mpr/.yrm) to the OpenRA format.")]
		void IUtilityCommand.Run(Utility utility, string[] args)
		{
			// HACK: The engine code assumes that Game.ModData is set.
			Game.ModData = utility.ModData;

			if (args.Length < 2)
				throw new InvalidDataException("Usage: --import-ra2-map FILENAME");

			var filename = args[1];
			ConvertedRA2Map converted;
			using (var stream = File.OpenRead(filename))
			{
				converted = RA2MapConverter.Convert(
					utility.ModData,
					stream,
					filename,
					new RA2MapConversionOptions(LogDiagnostic: Console.WriteLine));
			}

			var dest = Path.GetFileNameWithoutExtension(filename) + ".oramap";
			using (var package = ZipFileLoader.Create(dest))
			{
				package.Update("map.yaml", converted.MapYamlBytes);
				package.Update("map.bin", converted.MapBinBytes);
				package.Update("map.png", converted.RenderPreviewPng());
			}

			Console.WriteLine(dest + " saved.");
		}
	}
}

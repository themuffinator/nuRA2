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

using System.Linq;
using System.Numerics;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Common.LoadScreens;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.LoadScreens
{
	public sealed class RA2LoadScreen : SheetLoadScreen
	{
		[FluentReference]
		const string Loading = "loadscreen-loading";

		Rectangle stripeRect;
		Vector2 logoPos;
		Sprite stripe;
		Sprite logo;

		Sheet lastSheet;
		int lastDensity;
		Size lastResolution;

		string[] messages = [];

		public override void Init(Manifest manifest, IReadOnlyFileSystem fileSystem)
		{
			base.Init(manifest, fileSystem);

			messages = FluentProvider.GetMessage(Loading).Split(',').Select(x => x.Trim()).ToArray();
		}

		public override bool BeforeLoad(ModData modData)
		{
			if (!base.BeforeLoad(modData))
				return false;

			if (RA2ExpansionManager.TryRedirectOnStartup(modData))
				return false;

			// Pre-populate lazily created global mod data before parallel map cache loading begins.
			modData.GetOrCreate<DefaultPlayer>();

			return true;
		}

		public override void DisplayInner(Renderer r, Sheet s, int density)
		{
			if (s != null && (s != lastSheet || density != lastDensity))
			{
				lastSheet = s;
				lastDensity = density;
				logo = CreateSprite(s, density, new Rectangle(0, 0, 256, 256));
				stripe = CreateSprite(s, density, new Rectangle(258, 0, 253, 256));
			}

			if (r.Resolution != lastResolution)
			{
				lastResolution = r.Resolution;
				stripeRect = new Rectangle(0, lastResolution.Height / 2 - 128, lastResolution.Width, 256);
				logoPos = new Vector2(lastResolution.Width / 2 - 128, lastResolution.Height / 2 - 128);
			}

			if (stripe != null)
				WidgetUtils.FillRectWithSprite(stripeRect, stripe);

			if (logo != null)
				r.RgbaSpriteRenderer.DrawSprite(logo, logoPos.AsVector3());

			if (r.Fonts != null && messages.Length > 0 && r.Fonts.TryGetValue("Bold", out var boldFont))
			{
				var text = messages.Random(Game.CosmeticRandom);
				var textSize = boldFont.Measure(text);
				boldFont.DrawText(text, new Vector2(r.Resolution.Width - textSize.X - 20, r.Resolution.Height - textSize.Y - 20), Color.White);
			}
		}
	}
}

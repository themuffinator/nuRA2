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

using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class InstantDisplaySettingsTest
	{
		[TestCase(TestName = "Live display mode, resolution, monitor, and UI changes do not require restart")]
		public void LiveDisplayChangesNeverRequireRestart()
		{
			var controllers = new[]
			{
				new DisplayController("gpu-dgpu", "Discrete GPU", isHighPerformance: true),
				new DisplayController("gpu-igpu", "Integrated GPU", isHighPerformance: false)
			};

			var settings = new GraphicSettings
			{
				Mode = WindowMode.Windowed,
				WindowedSize = new int2(1920, 1080),
				FullscreenSize = new int2(2560, 1440),
				VideoDisplay = 1,
				UIScale = 1.5f,
				VSync = false,
				ViewportDistance = WorldViewport.Far,
				CursorDouble = true,
				GLProfile = GLProfile.Automatic,
				DisplayController = null
			};

			var supported = new[] { GLProfile.ANGLE, GLProfile.Modern };

			Assert.That(
				DisplaySettingsLogic.RequiresRestart(settings, GLProfile.ANGLE, supported, "gpu-dgpu", controllers),
				Is.False);

			// Selecting the already-active profile or GPU explicitly also does not require restart.
			settings.GLProfile = GLProfile.ANGLE;
			settings.DisplayController = "gpu-dgpu";
			Assert.That(
				DisplaySettingsLogic.RequiresRestart(settings, GLProfile.ANGLE, supported, "gpu-dgpu", controllers),
				Is.False);

			// Switching to a genuinely different GL profile or physical GPU requires restart.
			settings.GLProfile = GLProfile.Modern;
			Assert.That(
				DisplaySettingsLogic.RequiresRestart(settings, GLProfile.ANGLE, supported, "gpu-dgpu", controllers),
				Is.True);

			settings.GLProfile = GLProfile.ANGLE;
			settings.DisplayController = "gpu-igpu";
			Assert.That(
				DisplaySettingsLogic.RequiresRestart(settings, GLProfile.ANGLE, supported, "gpu-dgpu", controllers),
				Is.True);
		}

		[TestCase(TestName = "ClampUIScale steps down safely when shrinking resolution")]
		public void ClampUIScaleStepsDownSafely()
		{
			var minRes = new Size(1024, 720);

			// 4K supports 2.0x scale cleanly.
			Assert.That(DisplaySettingsLogic.ClampUIScale(2f, new Size(3840, 2160), minRes), Is.EqualTo(2f));

			// Shrinking to 1920x1080 caps 2.0x down to 1.5x (1920/1024=1.875, 1080/720=1.5).
			Assert.That(DisplaySettingsLogic.ClampUIScale(2f, new Size(1920, 1080), minRes), Is.EqualTo(1.5f));

			// Shrinking to 1280x720 caps to 1.0x.
			Assert.That(DisplaySettingsLogic.ClampUIScale(1.5f, new Size(1280, 720), minRes), Is.EqualTo(1f));

			// Invalid scale values recover to 1.0x.
			Assert.That(DisplaySettingsLogic.ClampUIScale(float.NaN, new Size(1920, 1080), minRes), Is.EqualTo(1f));
			Assert.That(DisplaySettingsLogic.ClampUIScale(-1f, new Size(1920, 1080), minRes), Is.EqualTo(1f));
		}

		[TestCase(TestName = "ClampWindowedSize enforces minimum and maximum safe bounds")]
		public void ClampWindowedSizeBounds()
		{
			var minRes = new Size(1024, 720);
			Assert.That(DisplaySettingsLogic.ClampWindowedSize(new int2(200, 100), minRes), Is.EqualTo(new int2(1024, 720)));
			Assert.That(DisplaySettingsLogic.ClampWindowedSize(new int2(1600, 900), minRes), Is.EqualTo(new int2(1600, 900)));
			Assert.That(DisplaySettingsLogic.ClampWindowedSize(new int2(99999, 99999), minRes), Is.EqualTo(new int2(16384, 16384)));
		}

		[TestCase(TestName = "Ui.RecalculateLayout updates widget expressions, preserves null-expression bounds, and clamps mouse")]
		public void RecalculateLayoutUpdatesWidgetsAndClampsMouse()
		{
			var previousRoot = Ui.Root;
			var callbackInvoked = false;
			void OnLayout() => callbackInvoked = true;

			try
			{
				Ui.Root = new ContainerWidget();
				Ui.OnLayoutRecalculated += OnLayout;

				var dialog = new ContainerWidget
				{
					Id = "TEST_DIALOG",
					Width = new IntegerExpression("500"),
					Height = new IntegerExpression("300"),
					X = new IntegerExpression("(WINDOW_WIDTH - WIDTH) / 2"),
					Y = new IntegerExpression("(WINDOW_HEIGHT - HEIGHT) / 2")
				};

				var dynamicChild = new ContainerWidget
				{
					Id = "DYNAMIC_CHILD",
					Bounds = new WidgetBounds(12, 34, 120, 40)
				};

				dialog.AddChild(dynamicChild);
				Ui.Root.AddChild(dialog);

				Viewport.LastMousePos = new int2(3000, 2000);
				Ui.RecalculateLayout(new Size(1280, 720));

				Assert.That(callbackInvoked, Is.True);
				Assert.That(dialog.Bounds.X, Is.EqualTo((1280 - 500) / 2));
				Assert.That(dialog.Bounds.Y, Is.EqualTo((720 - 300) / 2));
				Assert.That(dialog.Bounds.Width, Is.EqualTo(500));
				Assert.That(dialog.Bounds.Height, Is.EqualTo(300));

				// Programmatically-sized child with null expressions must preserve its bounds instead of collapsing to 0x0.
				Assert.That(dynamicChild.Bounds, Is.EqualTo(new WidgetBounds(12, 34, 120, 40)));

				// Mouse position is clamped inside the new resolution.
				Assert.That(Viewport.LastMousePos, Is.EqualTo(new int2(1279, 719)));
			}
			finally
			{
				Ui.OnLayoutRecalculated -= OnLayout;
				Ui.Root = previousRoot;
			}
		}
	}
}

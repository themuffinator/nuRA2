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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public class PowerMeterWidget : Widget
	{
		Widget sidebarProduction;
		int lastMeterCheck;
		int barHeight;
		bool bypassAnimation;
		int warningFlash;
		int lastTotalPowerDisplay;

		protected readonly World World;

		[Desc("The name of the Container Widget to tie the Y axis to")]
		[FieldLoader.Require]
		public readonly string MeterAlongside = "";

		[Desc("The name of the Container with the items to get the height from")]
		[FieldLoader.Require]
		public readonly string ParentContainer = "";

		[Desc("Height of each meter bar")]
		[FieldLoader.Require]
		public readonly int MeterHeight = 3;

		[Desc("How many units of power each bar represents")]
		[FieldLoader.Require]
		public readonly int PowerUnitsPerBar = 25;

		[Desc("How many Ticks to wait before animating the bar")]
		[FieldLoader.Require]
		public readonly int TickWait = 4;

		[Desc("Blank Image for the meter bar")]
		[FieldLoader.Require]
		public readonly string NoPowerImage = "";

		[Desc("When you have access power to use")]
		[FieldLoader.Require]
		public readonly string AvailablePowerImage = "";

		[Desc("Used power image")]
		[FieldLoader.Require]
		public readonly string UsedPowerImage = "";

		[Desc("Too much poer used meter image")]
		[FieldLoader.Require]
		public readonly string OverUsedPowerImage = "";

		[Desc("How many Ticks to wait before animating the bar")]
		[FieldLoader.Require]
		public readonly string FlashPowerImage = "";

		[Desc("The collection of images to get the meter images from")]
		[FieldLoader.Require]
		public readonly string ImageCollection = "";

		[ObjectCreator.UseCtor]
		public PowerMeterWidget(World world)
		{
			World = world;
		}

		public void CalculateMeterBarDimensions()
		{
			// Height of power meter in pixels
			var newBarHeight = 0;
			foreach (var child in sidebarProduction.Children)
				if (child.Id == MeterAlongside)
					newBarHeight += child.Bounds.Height;

			if (newBarHeight != barHeight)
			{
				barHeight = newBarHeight;

				// Don't animate the meter after changing sidebars
				bypassAnimation = true;
			}
		}

		public Widget GetSidebar()
		{
			if (Parent == null)
				return null;

			if (sidebarProduction != null)
				return sidebarProduction;

			sidebarProduction = Parent.GetOrNull(ParentContainer);
			return sidebarProduction;
		}

		public void CheckBarNumber()
		{
			var meterDistance = MeterHeight;
			if (meterDistance <= 0 || barHeight <= 0)
			{
				RemoveChildren();
				return;
			}

			var numberOfBars = barHeight / meterDistance;

			if (Children.Count == numberOfBars)
				return;

			RemoveChildren();

			// Create a list of new bars
			for (var i = 0; i < numberOfBars; i++)
			{
				var newPower = new ImageWidget
				{
					ImageCollection = ImageCollection,
					ImageName = NoPowerImage
				};

				newPower.Bounds.Y = -(i * meterDistance) + barHeight;
				newPower.Bounds.X = 0;
				newPower.GetImageName = () => newPower.ImageName;
				AddChild(newPower);
			}
		}

		public void CheckFlash(PowerManager powerManager, int totalPowerDisplay)
		{
			var startWarningFlash = powerManager.PowerState != PowerState.Normal;

			if (lastTotalPowerDisplay != totalPowerDisplay)
			{
				startWarningFlash = true;
				lastTotalPowerDisplay = totalPowerDisplay;
			}

			if (startWarningFlash && warningFlash <= 0)
				warningFlash = 10;
		}

		public override void Tick()
		{
			if (GetSidebar() == null)
				return;

			CalculateMeterBarDimensions();
			CheckBarNumber();

			// If just changed power level or low power, flash the last bar meter
			lastMeterCheck++;
			if (lastMeterCheck < TickWait)
				return;

			lastMeterCheck = 0;

			// Number of power units represent each bar
			var stepSize = PowerUnitsPerBar;
			var player = World.RenderPlayer ?? World.LocalPlayer;
			if (stepSize <= 0 || Children.Count == 0 || player == null)
				return;

			var powerManager = player.PlayerActor.TraitOrDefault<PowerManager>();
			if (powerManager == null)
				return;

			var rawTotalPower = Math.Max(powerManager.PowerProvided, powerManager.PowerDrained);
			CheckFlash(powerManager, rawTotalPower);

			var totalPowerStep = rawTotalPower / stepSize;
			var powerUsedStep = powerManager.PowerDrained / stepSize;
			var powerAvailableStep = powerManager.PowerProvided / stepSize;

			// Display a percentage if the bar is maxed out
			if (totalPowerStep > Children.Count)
			{
				var powerFraction = Children.Count / (float)totalPowerStep;
				totalPowerStep = Children.Count;
				powerUsedStep = (int)(powerUsedStep * powerFraction);
				powerAvailableStep = (int)(powerAvailableStep * powerFraction);
			}

			var topBarIndex = Math.Min(Children.Count - 1, totalPowerStep - 1);

			for (var i = 0; i < Children.Count; i++)
			{
				if (Children[i] is not ImageWidget image)
					continue;

				if (i >= totalPowerStep || totalPowerStep <= 0)
				{
					image.ImageName = NoPowerImage;
					continue;
				}

				var targetIcon = AvailablePowerImage;

				if (i < powerUsedStep)
					targetIcon = UsedPowerImage;

				if (i >= powerAvailableStep)
					targetIcon = OverUsedPowerImage;

				if (i == topBarIndex && powerManager.PowerState == PowerState.Low)
					targetIcon = OverUsedPowerImage;

				// Flash the top bar if something is wrong
				if (i == topBarIndex)
				{
					if (warningFlash % 2 != 0)
						targetIcon = FlashPowerImage;
					if (warningFlash > 0)
						warningFlash--;
				}

				// We exit if updating a bar meter. This gives a nice animation effect
				if (image.ImageName != targetIcon)
				{
					image.ImageName = targetIcon;
					if (!bypassAnimation)
						return;
				}
			}

			bypassAnimation = false;
		}
	}
}

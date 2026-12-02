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
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class DisplayControllerManagerTest
	{
		[TestCase(TestName = "GraphicSettings defaults DisplayController to null (Auto)")]
		public void GraphicSettingsDefaultsToAuto()
		{
			var settings = new GraphicSettings();
			Assert.That(settings.DisplayController, Is.Null);
		}

		[TestCase(TestName = "Auto selects high-performance discrete GPU over integrated GPU")]
		public void AutoSelectsHighPerformanceDevice()
		{
			var candidates = new[]
			{
				new DisplayControllerCandidate("Intel(R) Iris(R) Xe Graphics", vendorId: 0x8086, dedicatedVideoMemory: 128UL * 1024 * 1024, isBootDevice: true),
				new DisplayControllerCandidate("NVIDIA GeForce RTX 4060 Laptop GPU", vendorId: 0x10DE, dedicatedVideoMemory: 8192UL * 1024 * 1024, isBootDevice: false)
			};

			var controllers = DisplayControllerManager.BuildOrderedControllers(candidates, preserveOrder: false);
			Assert.That(controllers.Length, Is.EqualTo(2));
			Assert.That(controllers[0].Descriptor.Name, Is.EqualTo("NVIDIA GeForce RTX 4060 Laptop GPU"));
			Assert.That(controllers[0].Descriptor.IsHighPerformance, Is.True);
			Assert.That(controllers[1].Descriptor.IsHighPerformance, Is.False);

			var autoSelected = DisplayControllerManager.ResolveSelection(controllers, null);
			Assert.That(autoSelected, Is.Not.Null);
			Assert.That(autoSelected.Descriptor.Name, Is.EqualTo("NVIDIA GeForce RTX 4060 Laptop GPU"));
		}

		[TestCase(TestName = "Explicit selection chooses matching controller and unknown falls back to high-performance")]
		public void ExplicitSelectionAndFallback()
		{
			var candidates = new[]
			{
				new DisplayControllerCandidate("NVIDIA GeForce RTX 4060 Laptop GPU", vendorId: 0x10DE, dedicatedVideoMemory: 8192UL * 1024 * 1024),
				new DisplayControllerCandidate("Intel(R) Iris(R) Xe Graphics", vendorId: 0x8086, dedicatedVideoMemory: 128UL * 1024 * 1024)
			};

			var controllers = DisplayControllerManager.BuildOrderedControllers(candidates, preserveOrder: true);

			var explicitSelection = DisplayControllerManager.ResolveSelection(controllers, "Intel(R) Iris(R) Xe Graphics");
			Assert.That(explicitSelection, Is.Not.Null);
			Assert.That(explicitSelection.Descriptor.Name, Is.EqualTo("Intel(R) Iris(R) Xe Graphics"));

			var fallbackSelection = DisplayControllerManager.ResolveSelection(controllers, "Removed GPU Model");
			Assert.That(fallbackSelection, Is.Not.Null);
			Assert.That(fallbackSelection.Descriptor.Name, Is.EqualTo("NVIDIA GeForce RTX 4060 Laptop GPU"));
		}

		[TestCase(TestName = "Duplicate controller names receive unique identifiers")]
		public void DuplicateNamesAreDisambiguated()
		{
			var candidates = new[]
			{
				new DisplayControllerCandidate("NVIDIA GeForce RTX 4090", vendorId: 0x10DE, dedicatedVideoMemory: 24576UL * 1024 * 1024),
				new DisplayControllerCandidate("NVIDIA GeForce RTX 4090", vendorId: 0x10DE, dedicatedVideoMemory: 24576UL * 1024 * 1024)
			};

			var controllers = DisplayControllerManager.BuildOrderedControllers(candidates, preserveOrder: true);
			Assert.That(controllers.Length, Is.EqualTo(2));
			Assert.That(controllers[0].Descriptor.Id, Is.EqualTo("NVIDIA GeForce RTX 4090"));
			Assert.That(controllers[1].Descriptor.Id, Is.EqualTo("NVIDIA GeForce RTX 4090 #2"));

			var second = DisplayControllerManager.ResolveSelection(controllers, "NVIDIA GeForce RTX 4090 #2");
			Assert.That(second, Is.SameAs(controllers[1]));
		}
	}
}

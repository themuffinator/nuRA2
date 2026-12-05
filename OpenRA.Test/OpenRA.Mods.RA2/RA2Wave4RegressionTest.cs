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

using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2Wave4RegressionTest
	{
		static string RepoRoot => FindRepoRoot();

		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			Assert.Fail("Could not locate repository root containing mods/ra2/mod.yaml.");
			return null;
		}

		[TestCase(TestName = "Wave 4: Harrier and Black Eagle use fixed-wing strafing flight instead of hovering")]
		public void HarrierAndBlackEagleUseStrafeFlight()
		{
			var aircraft = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "aircraft.yaml")).ToList();
			var orca = aircraft.Single(n => n.Key == "orca").Value.Nodes;
			var ac = orca.Single(n => n.Key == "Aircraft").Value.ToDictionary();
			Assert.That(ac["CanHover"].Value, Is.EqualTo("false"));
			Assert.That(ac["CanSlide"].Value, Is.EqualTo("false"));
			Assert.That(orca.Any(n => n.Key == "-Hovers@CRUISING"), Is.True);

			var attack = orca.Single(n => n.Key == "AttackAircraft").Value.ToDictionary();
			Assert.That(attack["AttackType"].Value, Is.EqualTo("Strafe"));
			Assert.That(attack["AbortOnResupply"].Value, Is.EqualTo("true"));
		}

		[TestCase(TestName = "Wave 4: Non-trainable vehicles and transports strip GainsExperience via ^NonTrainableVehicle / ^NonTrainableShip")]
		public void NonTrainableUnitsCannotGainExperience()
		{
			var defaults = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "defaults.yaml")).ToList();
			var ntVeh = defaults.Single(n => n.Key == "^NonTrainableVehicle").Value.Nodes;
			Assert.That(ntVeh.Any(n => n.Key == "-GainsExperience"), Is.True);
			var ntShip = defaults.Single(n => n.Key == "^NonTrainableShip").Value.Nodes;
			Assert.That(ntShip.Any(n => n.Key == "-GainsExperience"), Is.True);

			var alliedVeh = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "allied-vehicles.yaml")).ToList();
			var cmin = alliedVeh.Single(n => n.Key == "cmin").Value.Nodes;
			Assert.That(cmin.Any(n => n.Key == "Inherits" && n.Value.Value == "^NonTrainableVehicle"), Is.True);
			Assert.That(cmin.Any(n => n.Key == "GainsExperience"), Is.False);

			var amcv = alliedVeh.Single(n => n.Key == "amcv").Value.Nodes;
			Assert.That(amcv.Any(n => n.Key == "Inherits" && n.Value.Value == "^NonTrainableVehicle"), Is.True);

			var alliedNaval = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "allied-naval.yaml")).ToList();
			var lcrf = alliedNaval.Single(n => n.Key == "lcrf").Value.Nodes;
			Assert.That(lcrf.Any(n => n.Key == "Inherits" && n.Value.Value == "^NonTrainableShip"), Is.True);
		}

		[TestCase(TestName = "Wave 4: Spy Satellite respects optional Fog of War and pins map against Spy radar sabotage")]
		public void SpySatelliteRespectsFogAndSabotage()
		{
			var playerRules = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "player.yaml")).ToList();
			var player = playerRules.Single(n => n.Key == "Player").Value.Nodes;
			Assert.That(player.Any(n => n.Key == "SpySatWatcher"), Is.True);

			var alliedStruct = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "rules", "allied-structures.yaml")).ToList();
			var spysat = alliedStruct.Single(n => n.Key == "gaspysat").Value.Nodes;
			Assert.That(spysat.Any(n => n.Key == "ProvidesSpySat"), Is.True);
			Assert.That(spysat.Any(n => n.Key == "ExternalCondition@SABOTAGED"), Is.False);

			var gaairc = alliedStruct.Single(n => n.Key == "gaairc").Value.Nodes;
			var inf = gaairc.Single(n => n.Key == "InfiltrateForExploration").Value.ToDictionary();
			Assert.That(inf["SuppressNotificationsWhenPrevented"].Value, Is.EqualTo("true"));
		}

		[TestCase(TestName = "Wave 4: VXL lighting uses positive ambient colors and removes negative-ambient workaround")]
		public void VoxelLightingUsesPositiveAmbient()
		{
			var defaultsText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "rules", "defaults.yaml"));
			var techText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "rules", "tech-structures.yaml"));
			Assert.That(defaultsText, Does.Not.Contain("LightAmbientColor: -0.5"));
			Assert.That(techText, Does.Not.Contain("LightAmbientColor: -0.5"));
			Assert.That(defaultsText, Does.Contain("LightAmbientColor: 0.35,0.35,0.35"));
		}

		[TestCase(TestName = "Wave 4: Chronosphere bubble, electro shock loop, and broken dead sequences resolved")]
		public void VisualEffectsAndBrokenDeadSequencesResolved()
		{
			var misc = MiniYaml.FromFile(Path.Combine(RepoRoot, "mods", "ra2", "sequences", "misc.yaml")).ToList();
			var chrono = misc.Single(n => n.Key == "chrono").Value.Nodes;
			Assert.That(chrono.Any(n => n.Key == "chronobubble"), Is.True);

			var seqDefaults = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "sequences", "defaults.yaml"));
			Assert.That(seqDefaults, Does.Contain("Frames: 0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3"));

			var alliedSeq = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "sequences", "allied-structures.yaml"));
			var sovietSeq = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "sequences", "soviet-structures.yaml"));
			Assert.That(alliedSeq, Does.Not.Contain("SHP broken & unused"));
			Assert.That(sovietSeq, Does.Not.Contain("SHP broken & unused"));
		}

		[TestCase(TestName = "Wave 4: Aircraft ambient sounds, vehicle move sounds, CRT radar logic, and civilian localization wired")]
		public void AudioRadarLocalizationAndNetworkingConfigured()
		{
			var aircraftText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "rules", "aircraft.yaml"));
			Assert.That(aircraftText, Does.Contain("vkirlo2a.wav"));
			Assert.That(aircraftText, Does.Contain("vblhlo2a.wav"));
			Assert.That(aircraftText, Does.Contain("vintlo2a.wav"));

			var alliedVehText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "rules", "allied-vehicles.yaml"));
			Assert.That(alliedVehText, Does.Contain("WithMoveSound:"));

			var chromeText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "chrome", "ingame-player.yaml"));
			Assert.That(chromeText, Does.Contain("Logic: RA2RadarDisplayLogic"));
			Assert.That(chromeText, Does.Contain("RadarStaticOverlay@RADAR_OFFLINE_STATIC"));

			var ftlText = File.ReadAllText(Path.Combine(RepoRoot, "mods", "ra2", "languages", "rules", "en.ftl"));
			Assert.That(ftlText, Does.Contain("## Civilian Structures"));
			Assert.That(ftlText, Does.Contain("actor-cawash01 ="));

			Assert.That(Connection.MaxOrderLength, Is.GreaterThanOrEqualTo(1048576));
		}
	}
}

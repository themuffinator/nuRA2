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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2Wave2RegressionTest
	{
		string ra2Dir;
		Dictionary<string, MiniYaml> resolvedActors;
		Dictionary<string, MiniYaml> resolvedWeapons;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			ra2Dir = FindModDirectory();
			Assert.That(ra2Dir, Is.Not.Null);

			var rulePaths = new[]
			{
				"rules/proxy-actors.yaml",
				"rules/misc.yaml",
				"rules/ai.yaml",
				"rules/player.yaml",
				"rules/world.yaml",
				"rules/palettes.yaml",
				"rules/defaults.yaml",
				"rules/allied-infantry.yaml",
				"rules/soviet-infantry.yaml",
				"rules/civilians.yaml",
				"rules/bridges.yaml",
				"rules/animals.yaml",
				"rules/allied-structures.yaml",
				"rules/soviet-structures.yaml",
				"rules/civilian-structures.yaml",
				"rules/tech-structures.yaml",
				"rules/allied-vehicles.yaml",
				"rules/soviet-vehicles.yaml",
				"rules/civilian-vehicles.yaml",
				"rules/allied-naval.yaml",
				"rules/soviet-naval.yaml",
				"rules/aircraft.yaml",
				"rules/civilian-props.yaml",
				"rules/trees.yaml",
				"rules/civilian-naval.yaml",
			}.Select(p => Path.Combine(ra2Dir, p)).ToList();

			var weaponPaths = Directory.GetFiles(Path.Combine(ra2Dir, "weapons"), "*.yaml")
				.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
				.ToList();

			resolvedActors = LoadMerged(rulePaths);
			resolvedWeapons = LoadMerged(weaponPaths);
		}

		static string FindModDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				var candidate = Path.Combine(dir.FullName, "mods", "ra2");
				if (File.Exists(Path.Combine(candidate, "mod.yaml")))
					return candidate;

				dir = dir.Parent;
			}

			return null;
		}

		static Dictionary<string, MiniYaml> LoadMerged(List<string> paths)
		{
			var merged = MiniYaml.Merge(paths.ConvertAll(p => MiniYaml.FromFile(p, discardCommentsAndWhitespace: true)));
			var dict = new Dictionary<string, MiniYaml>(StringComparer.OrdinalIgnoreCase);
			foreach (var node in merged)
				dict[node.Key] = node.Value;

			return dict;
		}

		string GetField(string actorKey, string traitKey, string fieldKey)
		{
			Assert.That(resolvedActors.TryGetValue(actorKey, out var actor), Is.True, $"Missing actor '{actorKey}'.");
			return actor.NodeWithKeyOrDefault(traitKey)?.Value.NodeWithKeyOrDefault(fieldKey)?.Value.Value;
		}

		[TestCase(TestName = "Wave 2: Naval units use RepairableNear for 4x4 shipyards")]
		public void NavalUnitsUseRepairableNear()
		{
			foreach (var ship in new[] { "dest", "sub", "dlph", "sqd", "carrier", "dred" })
			{
				Assert.That(GetField(ship, "RepairableNear", "RepairActors"), Does.Contain("gayard"));
				Assert.That(GetField(ship, "RepairableNear", "CloseEnough"), Is.EqualTo("3c512"));
			}
		}

		[TestCase(TestName = "Wave 2: Airforce Command HQ reserves 4 pads and caps Harriers/Black Eagles")]
		public void AirforceCommandSupportsFourPadsAndCap()
		{
			Assert.That(GetField("gaairc", "Reservable", "MaxReservations"), Is.EqualTo("4"));
			Assert.That(GetField("amradr", "Reservable", "MaxReservations"), Is.EqualTo("4"));
			Assert.That(GetField("orca", "Buildable", "LimitToRearmActorPads"), Is.EqualTo("true"));
			Assert.That(GetField("beag", "Buildable", "LimitToRearmActorPads"), Is.EqualTo("true"));
		}

		[TestCase(TestName = "Wave 2: Chrono Miner allows unreachable docks and Tech Outpost offsets repair pad")]
		public void ChronoMinerAndTechOutpostConfigured()
		{
			Assert.That(GetField("cmin", "DockClientManager", "AllowUnreachableDocks"), Is.EqualTo("true"));
			Assert.That(GetField("caoutp", "RepairsUnits", "RepairOffset"), Is.EqualTo("1024,0,0"));
		}

		[TestCase(TestName = "Wave 2: Deployable infantry use SmartDeploy and base defenses expose Defense target type")]
		public void SmartDeployAndDefenseTargetTypes()
		{
			Assert.That(GetField("e1", "GrantConditionOnDeploy", "SmartDeploy"), Is.EqualTo("true"));
			Assert.That(GetField("deso", "GrantConditionOnDeploy", "SmartDeploy"), Is.EqualTo("true"));

			foreach (var def in new[] { "gapill", "nasam", "gtgcan", "atesla", "naflak", "tesla", "nalasr" })
				Assert.That(GetField(def, "Targetable", "TargetTypes"), Does.Contain("Defense"), $"{def} missing Defense TargetType");
		}

		[TestCase(TestName = "Wave 2: Low-power building gating matches retail RA2")]
		public void LowPowerGatingMatchesRetail()
		{
			Assert.That(resolvedActors["gacnst"].NodeWithKeyOrDefault("GrantConditionOnPowerState@LOWPOWER"), Is.Null);
			Assert.That(GetField("gaorep", "ResourcePurifier", "RequiresCondition"), Is.EqualTo("!lowpower && !temporal-frozen"));
			Assert.That(GetField("napsis", "DetectCloaked", "RequiresCondition"), Is.EqualTo("!lowpower && !temporal-frozen"));
			Assert.That(GetField("nairon", "WithSpriteBody", "PauseOnCondition"), Is.EqualTo("lowpower"));
		}

		[TestCase(TestName = "Wave 2: Enemy nuke siren/EVA, Observer EVA DefaultPrefix, cash tick volume, Hornet/Osprey death audio")]
		public void AudioNotificationsAndDeathSoundsConfigured()
		{
			Assert.That(GetField("namisl", "NukePower", "IncomingSound"), Is.EqualTo("snuklaun.wav"));
			Assert.That(GetField("namisl", "NukePower", "IncomingSpeechNotification"), Is.EqualTo("AtomBombLaunchDetected"));
			Assert.That(GetField("crate.nuke", "NukePower", "IncomingSound"), Is.EqualTo("snuklaun.wav"));
			Assert.That(GetField("hornet", "SpawnActorOnDeath", "Actor"), Is.EqualTo("hornethusk"));
			Assert.That(GetField("hornet", "Voiced", "VoiceSet"), Is.EqualTo("HornetVoice"));
			Assert.That(GetField("asw", "Voiced", "VoiceSet"), Is.EqualTo("OspreyVoice"));

			var notifications = MiniYaml.FromFile(Path.Combine(ra2Dir, "audio", "notifications.yaml")).ToList();
			var speech = notifications.First(n => n.Key == "Speech").Value;
			Assert.That(speech.NodeWithKeyOrDefault("DefaultPrefix")?.Value.Value, Is.EqualTo("ceva"));

			var sounds = notifications.First(n => n.Key == "Sounds").Value.NodeWithKey("Notifications").Value;
			Assert.That(sounds.NodeWithKey("CashTickUp").Value.NodeWithKeyOrDefault("VolumeModifier")?.Value.Value, Is.EqualTo("0.35"));
			Assert.That(sounds.NodeWithKey("CashTickDown").Value.NodeWithKeyOrDefault("VolumeModifier")?.Value.Value, Is.EqualTo("0.35"));
		}

		[TestCase(TestName = "Wave 2: DemoTruckTargeting allows ground/water force-attack and MirageGun/SubTorpedo/ASWBomb effects fixed")]
		public void WeaponsParityFixesApplied()
		{
			Assert.That(resolvedWeapons["DemoTruckTargeting"].NodeWithKey("ValidTargets").Value.Value, Does.Contain("Ground"));

			// Retail RA2 & YR [MirageWH] uses AnimList=IRONFX with impact audio.
			Assert.That(resolvedWeapons["MirageGun"].NodeWithKey("Warhead@2Eff").Value.NodeWithKey("Explosions").Value.Value, Is.EqualTo("iron_fx"));
			Assert.That(resolvedWeapons["MirageGun"].NodeWithKey("Warhead@2Eff").Value.NodeWithKey("ImpactSounds").Value.Value, Is.EqualTo("gexp14a.wav"));
			Assert.That(resolvedWeapons["SubTorpedo"].NodeWithKey("Warhead@3EffGround").Value.NodeWithKey("ImpactSounds").Value.Value, Is.Not.EqualTo("gexpwasb.wav"));
			Assert.That(resolvedWeapons["ASWBomb"].NodeWithKey("Warhead@2Eff").Value.NodeWithKey("ValidTargets").Value.Value, Does.Contain("Submergeable"));
		}
	}
}

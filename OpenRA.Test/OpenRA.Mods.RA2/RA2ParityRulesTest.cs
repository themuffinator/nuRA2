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
	sealed class RA2ParityRulesTest
	{
		Dictionary<string, MiniYaml> resolvedActors;
		Dictionary<string, MiniYaml> resolvedWeapons;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			var ra2Dir = FindModDirectory();
			Assert.That(ra2Dir, Is.Not.Null, "Could not locate mods/ra2 directory from test runner.");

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

			resolvedActors = LoadMergedDefinitions(rulePaths);
			resolvedWeapons = LoadMergedDefinitions(weaponPaths);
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

		static Dictionary<string, MiniYaml> LoadMergedDefinitions(List<string> paths)
		{
			var sources = paths.ConvertAll(p => MiniYaml.FromFile(p, discardCommentsAndWhitespace: true));
			var merged = MiniYaml.Merge(sources);
			var dict = new Dictionary<string, MiniYaml>(StringComparer.OrdinalIgnoreCase);
			foreach (var node in merged)
				dict[node.Key] = node.Value;

			return dict;
		}

		MiniYaml GetTrait(string actorKey, string traitKey)
		{
			Assert.That(resolvedActors.TryGetValue(actorKey, out var actor), Is.True, $"Missing actor '{actorKey}'.");
			return actor.NodeWithKeyOrDefault(traitKey)?.Value;
		}

		string GetField(string actorKey, string traitKey, string fieldKey)
		{
			var trait = GetTrait(actorKey, traitKey);
			return trait?.NodeWithKeyOrDefault(fieldKey)?.Value.Value;
		}

		[TestCase(TestName = "Classic RA2 disables Fog of War by default in Player.Shroud")]
		public void FogOfWarDisabledByDefault()
		{
			Assert.That(GetField("Player", "Shroud", "FogCheckboxEnabled"), Is.EqualTo("false"));
		}

		[TestCase("gawall", "1c0")]
		[TestCase("nawall", "1c0")]
		[TestCase("amcv", "6c0")]
		[TestCase("smcv", "6c0")]
		[TestCase("gaairc", "5c0")]
		[TestCase("amradr", "5c0")]
		[TestCase("nasam", "10c0")]
		[TestCase("spy", "9c0")]
		[TestCase("tany", "8c0")]
		[TestCase("civan", "8c0")]
		[TestCase("terror", "9c0")]
		[TestCase("dtruck", "5c0")]
		[TestCase("sub", "4c0")]
		[TestCase("hornet", "2c0")]
		public void RetailSightRangesMatchRulesIni(string actorKey, string expectedRange)
		{
			Assert.That(GetField(actorKey, "RevealsShroud", "Range"), Is.EqualTo(expectedRange));
		}

		[TestCase(TestName = "Player walls are isolated by type, crushable by heavytracked, and fences disable LineBuild")]
		public void WallsAreIsolatedAndCrushable()
		{
			Assert.That(GetField("gawall", "WithWallSpriteBody", "Type"), Is.EqualTo("gawall"));
			Assert.That(GetField("gawall", "LineBuild", "NodeTypes"), Is.EqualTo("gawall"));
			Assert.That(GetField("gawall", "LineBuildNode", "Types"), Is.EqualTo("gawall"));
			Assert.That(GetField("gawall", "LineBuild", "Range"), Is.EqualTo("6"));
			Assert.That(GetField("gawall", "Crushable", "CrushClasses"), Is.EqualTo("wall"));

			Assert.That(GetField("nawall", "WithWallSpriteBody", "Type"), Is.EqualTo("nawall"));
			Assert.That(GetField("nawall", "LineBuild", "NodeTypes"), Is.EqualTo("nawall"));
			Assert.That(GetField("nawall", "LineBuildNode", "Types"), Is.EqualTo("nawall"));
			Assert.That(GetField("nawall", "Crushable", "CrushClasses"), Is.EqualTo("wall"));

			foreach (var fence in new[] { "cafncb", "cafncw", "cafncp", "gasand" })
			{
				Assert.That(GetField(fence, "WithWallSpriteBody", "Type"), Is.EqualTo(fence));
				Assert.That(GetTrait(fence, "LineBuild"), Is.Null, $"{fence} should not allow player LineBuild");
				Assert.That(GetTrait(fence, "LineBuildNode"), Is.Null, $"{fence} should not act as a LineBuildNode");
				Assert.That(GetField(fence, "Crushable", "CrushClasses"), Is.EqualTo("fence"));
			}

			Assert.That(GetField("World", "Locomotor@TRACKED", "Crushes"), Does.Contain("fence"));
			Assert.That(GetField("World", "Locomotor@HEAVYTRACKED", "Crushes"), Does.Contain("wall"));
			Assert.That(GetField("World", "Locomotor@HEAVYTRACKED", "Crushes"), Does.Contain("fence"));
		}

		[TestCase("e1", "AlliedOccupyW")]
		[TestCase("e2", "SovietOccupyW")]
		public void OccupierInfantryHaveGarrisonerAndGarrisonArmament(string actorKey, string expectedWeapon)
		{
			Assert.That(GetTrait(actorKey, "Garrisoner"), Is.Not.Null);
			Assert.That(GetField(actorKey, "Armament@garrison", "Name"), Is.EqualTo("garrison"));
			Assert.That(GetField(actorKey, "Armament@garrison", "Weapon"), Is.EqualTo(expectedWeapon));
			Assert.That(GetField(actorKey, "Armament@garrison", "RequiresCondition"), Is.EqualTo("in-garrison"));
		}

		[TestCase("catexs02", "10")]
		[TestCase("cawash03", "10")]
		[TestCase("cahse07", "5")]
		[TestCase("cafarm01", "6")]
		[TestCase("cafrmb", "1")]
		public void RetailGarrisonableCivilianBuildingsHaveExpectedCapacity(string actorKey, string expectedMax)
		{
			Assert.That(GetTrait(actorKey, "Garrisonable"), Is.Not.Null);
			Assert.That(GetField(actorKey, "Garrisonable", "MaxOccupants"), Is.EqualTo(expectedMax));
			Assert.That(GetTrait(actorKey, "AttackGarrison"), Is.Not.Null);
			Assert.That(GetTrait(actorKey, "WithGarrisonPipsDecoration"), Is.Not.Null);
		}

		[TestCase(TestName = "Washington Monument is not garrisonable in retail RA2 and has no legacy Cargo hack")]
		public void NonOccupiableLandmarkHasNoLegacyCargoGarrison()
		{
			Assert.That(GetTrait("cawsh12", "Garrisonable"), Is.Null);
			Assert.That(GetTrait("cawsh12", "AttackGarrisoned"), Is.Null);
			Assert.That(GetTrait("cawsh12", "Cargo"), Is.Null);
		}

		[TestCase("AlliedOccupyW", "15", "7c0", "30")]
		[TestCase("SovietOccupyW", "20", "7c0", "20")]
		public void RetailOccupyWeaponsMatchRulesIni(string weaponKey, string expectedReload, string expectedRange, string expectedDamage)
		{
			Assert.That(resolvedWeapons.TryGetValue(weaponKey, out var weapon), Is.True, $"Missing weapon '{weaponKey}'.");
			Assert.That(weapon.NodeWithKeyOrDefault("ReloadDelay")?.Value.Value, Is.EqualTo(expectedReload));
			Assert.That(weapon.NodeWithKeyOrDefault("Range")?.Value.Value, Is.EqualTo(expectedRange));
			Assert.That(weapon.NodeWithKeyOrDefault("Projectile")?.Value.NodeWithKeyOrDefault("Blockable")?.Value.Value, Is.EqualTo("false"));
			Assert.That(weapon.NodeWithKeyOrDefault("Warhead@1Dam")?.Value.NodeWithKeyOrDefault("Damage")?.Value.Value, Is.EqualTo(expectedDamage));
		}

		[TestCase(TestName = "Rocketeer does not expose Disguise target type on airborne or ground states")]
		public void RocketeerDoesNotExposeDisguiseTargetType()
		{
			var airborneTargets = GetField("jumpjet", "Targetable@airborne", "TargetTypes") ?? string.Empty;
			var groundTargets = GetField("jumpjet", "Targetable@ground", "TargetTypes") ?? string.Empty;
			Assert.That(airborneTargets, Does.Not.Contain("Disguise"));
			Assert.That(groundTargets, Does.Not.Contain("Disguise"));
		}

		[TestCase(TestName = "All RA2 weapon SpreadDamage Falloff curves use 0..100 percentage scale")]
		public void WeaponFalloffsUsePercentageScale()
		{
			foreach (var (weaponKey, weapon) in resolvedWeapons)
			{
				foreach (var node in weapon.Nodes)
				{
					var falloff = node.Value.NodeWithKeyOrDefault("Falloff")?.Value.Value;
					if (string.IsNullOrWhiteSpace(falloff))
						continue;

					foreach (var part in falloff.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
					{
						var value = Exts.ParseInt32Invariant(part);
						Assert.That(value, Is.InRange(0, 100),
							$"Weapon '{weaponKey}' warhead '{node.Key}' has out-of-range Falloff value {value} (expected 0..100).");
					}
				}
			}
		}
	}
}

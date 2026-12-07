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
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Graphics;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2EnvironmentParityTest
	{
		string ra2Dir;
		Dictionary<string, MiniYaml> resolvedActors;
		Dictionary<string, MiniYaml> resolvedWeapons;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			ra2Dir = FindModDirectory();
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

		[TestCase(TestName = "High and low bridges and Bridge Repair Huts are destructible and repairable")]
		public void HighAndLowBridgesAndHutsConfigured()
		{
			Assert.That(GetTrait("World", "BridgeLayer"), Is.Not.Null);
			Assert.That(GetTrait("World", "ElevatedBridgeLayer"), Is.Not.Null);

			var hutTypes = GetField("cabhut", "BridgeHut", "Types");
			Assert.That(hutTypes, Does.Contain("GroundLevelBridge"));
			Assert.That(hutTypes, Does.Contain("ElevatedBridge"));
			Assert.That(GetTrait("cabhut", "HitShape"), Is.Not.Null);
			Assert.That(GetTrait("engineer", "RepairsBridges"), Is.Not.Null);

			// Destroyed low bridge placeholders must not be targetable or re-killable.
			foreach (var deadLow in new[] { "lobrdb_a_d", "lobrdb_b_d", "lobrdg_a_d", "lobrdg_b_d" })
			{
				Assert.That(GetTrait(deadLow, "BridgePlaceholder"), Is.Not.Null, $"{deadLow} missing BridgePlaceholder");
				Assert.That(GetTrait(deadLow, "Targetable"), Is.Null, $"{deadLow} should not be Targetable");
				Assert.That(GetTrait(deadLow, "Health"), Is.Null, $"{deadLow} should not have Health");
				Assert.That(GetTrait(deadLow, "SpawnActorOnDeath"), Is.Null, $"{deadLow} should not respawn on death");
			}

			// Elevated bridges must be targetable, destructible, and paired with dead repair placeholders.
			foreach (var pair in new[] { ("bridge1", "bridge1_d"), ("bridge2", "bridge2_d"), ("bridgb1", "bridgb1_d"), ("bridgb2", "bridgb2_d") })
			{
				Assert.That(GetTrait(pair.Item1, "ElevatedBridgeSegment"), Is.Not.Null);
				Assert.That(GetTrait(pair.Item1, "Health"), Is.Not.Null);
				Assert.That(GetField(pair.Item1, "Targetable", "RequiresForceFire"), Is.EqualTo("true"));
				Assert.That(GetField(pair.Item1, "SpawnActorOnDeath", "Actor"), Is.EqualTo(pair.Item2));
				Assert.That(GetField(pair.Item1, "WithBridgeSpriteBody", "Type"), Is.EqualTo("ElevatedBridge"));

				Assert.That(GetField(pair.Item2, "ElevatedBridgeSegment", "IsDead"), Is.EqualTo("true"));
				Assert.That(GetField(pair.Item2, "ElevatedBridgeSegment", "ReplaceWithActor"), Is.EqualTo(pair.Item1));
				Assert.That(GetTrait(pair.Item2, "Targetable"), Is.Null);
			}
		}

		[TestCase(TestName = "Mystery crate table matches retail RA2 powerup pool and water crates")]
		public void MysteryCrateTableMatchesRA2Pool()
		{
			var crateTerrains = GetField("crate", "Crate", "TerrainTypes");
			Assert.That(crateTerrains, Does.Contain("Water"));
			Assert.That(crateTerrains, Does.Contain("Clear"));
			Assert.That(crateTerrains, Does.Contain("Beach"));
			Assert.That(GetField("crate", "Crate", "FallbackOnIneligible"), Is.EqualTo("true"));

			// Retail CrateRadius = 3.0 cells for area buff crates.
			Assert.That(GetField("crate", "LevelUpCrateAction", "Range"), Is.EqualTo("3c0"));
			Assert.That(GetField("crate", "GrantExternalConditionCrateAction@armor", "Range"), Is.EqualTo("3c0"));
			Assert.That(GetField("crate", "GrantExternalConditionCrateAction@firepower", "Range"), Is.EqualTo("3c0"));
			Assert.That(GetField("crate", "GrantExternalConditionCrateAction@speed", "Range"), Is.EqualTo("3c0"));

			// Retail RA2 [Powerups] active pool: Money (20, $2000-$2900), Unit (20, no water), HealBase (10),
			// Reveal (10), Armor (10), Firepower (10), Speed (10), Veteran (20).
			Assert.That(GetField("crate", "GiveCashCrateAction", "Amount"), Is.EqualTo("2000"));
			Assert.That(GetField("crate", "GiveCashCrateAction", "MaxAmount"), Is.EqualTo("2900"));
			Assert.That(GetField("crate", "GiveCashCrateAction", "SelectionShares"), Is.EqualTo("20"));
			Assert.That(GetField("crate", "GiveCashCrateAction", "IsFallback"), Is.EqualTo("true"));
			Assert.That(GetTrait("crate", "HealActorsCrateAction"), Is.Not.Null);
			Assert.That(GetTrait("crate", "RevealMapCrateAction"), Is.Not.Null);
			Assert.That(GetField("crate", "HideMapCrateAction", "SelectionShares"), Is.EqualTo("0"));

			// Retail disabled TS/RA1 leftovers (ICBM=0, Explosion=0) must not be active on crates.
			Assert.That(GetTrait("crate", "SupportPowerCrateAction@nuke"), Is.Null);
			Assert.That(GetTrait("crate", "ExplodeCrateAction@explosion"), Is.Null);

			// Retail RA2 CrateGoodie=yes unit pool (10 vehicles, no naval ships).
			Assert.That(GetField("crate", "RA2GiveUnitCrateAction", "SelectionShares"), Is.EqualTo("20"));
			Assert.That(GetField("crate", "RA2GiveUnitCrateAction", "AllowOnWater"), Is.EqualTo("false"));
			var unitPool = GetField("crate", "RA2GiveUnitCrateAction", "Units");
			Assert.That(unitPool, Does.Contain("apoc"));
			Assert.That(unitPool, Does.Contain("sref"));
			Assert.That(unitPool, Does.Contain("amcv"));
			Assert.That(unitPool, Does.Contain("smcv"));
			Assert.That(unitPool, Does.Not.Contain("dest"));
			Assert.That(unitPool, Does.Not.Contain("sub"));

			// Retail stat multipliers (Firepower 2.0, Armor 1.5 -> 67% dmg, Speed 1.2).
			Assert.That(GetField("mtnk", "FirepowerMultiplier@CRATES", "Modifier"), Is.EqualTo("200"));
			Assert.That(GetField("mtnk", "DamageMultiplier@CRATES", "Modifier"), Is.EqualTo("67"));
			Assert.That(GetField("mtnk", "SpeedMultiplier@CRATES", "Modifier"), Is.EqualTo("120"));
		}

		[TestCase(TestName = "Retail theater lamps, ambient lighting, and single storm palette effect are configured")]
		public void TheaterLampsAndStormLightingConfigured()
		{
			// Single WeatherPaletteEffect on World (from ^Palettes) with valid fade settings.
			Assert.That(GetTrait("World", "WeatherPaletteEffect@LIGHTNINGSTORM"), Is.Not.Null);
			Assert.That(GetTrait("World", "WeatherPaletteEffect@LightningStorm"), Is.Null);
			Assert.That(GetField("World", "WeatherPaletteEffect@LIGHTNINGSTORM", "Color"), Is.EqualTo("08112E"));

			// Cursor and UI utility palettes must not be modified by storm darkening.
			Assert.That(GetField("World", "PaletteFromFile@mousepal", "AllowModifiers"), Is.EqualTo("false"));
			Assert.That(GetField("World", "PaletteFromRGBA@highlight", "AllowModifiers"), Is.EqualTo("false"));
			Assert.That(GetField("World", "PaletteFromRGBA@moveflash", "AllowModifiers"), Is.EqualTo("false"));

			// Visible and invisible retail lamps present with TerrainLightSource.
			foreach (var lamp in new[]
			{
				"galite", "redlamp", "negred", "grenlamp", "bluelamp", "yelwlamp", "purplamp",
				"TEMMORLAMP", "TEMDAYLAMP", "TEMDUSLAMP", "TEMNITLAMP",
				"SNOMORLAMP", "SNODAYLAMP", "SNODUSLAMP", "SNONITLAMP"
			})
				Assert.That(GetTrait(lamp, "TerrainLightSource"), Is.Not.Null, $"Lamp '{lamp}' missing TerrainLightSource");
		}

		[TestCase(TestName = "Radiation layer uses retail linear decay and buildings have fire/smoke damage overlays")]
		public void RadiationRulesAndBuildingDamageOverlaysConfigured()
		{
			Assert.That(GetField("World", "TintedCellsLayer@radiation", "MaxLevel"), Is.EqualTo("500"));
			Assert.That(GetField("World", "TintedCellsLayer@radiation", "FadeoutType"), Is.EqualTo("Linear"));
			Assert.That(GetField("World", "TintedCellsLayer@radiation", "FadeoutDelay"), Is.EqualTo("250"));

			Assert.That(GetField("e1", "DamagedByTintedCells", "Damage"), Is.EqualTo("20"));
			Assert.That(GetField("e1", "DamagedByTintedCells", "DamageLevel"), Is.EqualTo("100"));
			Assert.That(GetField("e1", "DamagedByTintedCells", "DamageInterval"), Is.EqualTo("16"));

			// Building damage overlays on playable and civilian buildings.
			Assert.That(GetField("gacnst", "WithDamageOverlay@smoke", "Image"), Is.EqualTo("smallsmoke"));
			Assert.That(GetField("gacnst", "WithDamageOverlay@fire", "Image"), Is.EqualTo("mediumfire"));
			Assert.That(GetField("cahse01", "WithDamageOverlay@smoke", "Image"), Is.EqualTo("smallsmoke"));
			Assert.That(GetField("cahse01", "WithDamageOverlay@fire", "Image"), Is.EqualTo("mediumfire"));

			// Environmental / bridge / naval / crate weapons present with retail radiation and splash warheads.
			Assert.That(resolvedWeapons.ContainsKey("BridgeExplode"), Is.True);
			Assert.That(resolvedWeapons.ContainsKey("ShipExplode"), Is.True);
			Assert.That(resolvedWeapons.ContainsKey("ShipExplodeSmall"), Is.True);
			Assert.That(resolvedWeapons.ContainsKey("CrateExplosion"), Is.True);
			Assert.That(resolvedWeapons["RadEruptionWeapon"].NodeWithKey("Warhead@1Radiation").Value.NodeWithKey("Level").Value.Value, Is.EqualTo("500"));
			Assert.That(resolvedWeapons["NukePayload"].NodeWithKey("Warhead@4Radiation").Value.NodeWithKey("Level").Value.Value, Is.EqualTo("500"));
		}

		[TestCase(TestName = "Water/naval transitions, theater Beach types, and non-playable prop parity match retail RA2")]
		public void WaterTransitionsTheatersAndNonPlayableParity()
		{
			// Amphibious hovercraft transports can cross bridges/beaches with retail SpeedType=Hover speeds
			// and switch targetability between land and water.
			Assert.That(GetField("World", "Locomotor@LANDINGCRAFT", "TerrainSpeeds"), Is.Null);
			var lcraftSpeeds = GetTrait("World", "Locomotor@LANDINGCRAFT").NodeWithKey("TerrainSpeeds").Value;
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Clear")?.Value.Value, Is.EqualTo("50"));
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Road")?.Value.Value, Is.EqualTo("75"));
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Bridge")?.Value.Value, Is.EqualTo("75"));
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Water")?.Value.Value, Is.EqualTo("100"));
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Beach")?.Value.Value, Is.EqualTo("75"));
			Assert.That(lcraftSpeeds.NodeWithKeyOrDefault("Rail")?.Value.Value, Is.EqualTo("100"));

			foreach (var transport in new[] { "lcrf", "sapc" })
			{
				Assert.That(GetField(transport, "GrantConditionOnTerrain@Water", "Condition"), Is.EqualTo("on-water"));
				Assert.That(GetField(transport, "Targetable", "RequiresCondition"), Is.EqualTo("on-water"));
				Assert.That(GetField(transport, "Targetable@LAND", "RequiresCondition"), Is.EqualTo("!on-water"));
				var grappleable = GetField(transport, "Targetable@GRAPPLEABLE", "RequiresCondition");
				if (grappleable != null)
					Assert.That(grappleable, Does.Contain("on-water"));
				Assert.That(GetField(transport, "FireWarheadsOnDeath", "Weapon"), Is.EqualTo("ShipExplode"));
			}

			// Swimming commandos leave water wakes and are targetable as Water/Underwater while swimming.
			Assert.That(GetField("tany", "LeavesTrails@Water", "TerrainTypes"), Is.EqualTo("Water"));
			Assert.That(GetField("tany", "Targetable@WaterBorne", "TargetTypes"), Does.Contain("Water"));

			// Non-playable sight/prop parity fixes.
			Assert.That(GetField("trucka", "RevealsShroud", "Range"), Is.EqualTo("5c0"));
			Assert.That(GetField("truckb", "RevealsShroud", "Range"), Is.EqualTo("5c0"));
			Assert.That(GetField("truckb", "SpawnActorOnDeath", "Actor"), Is.EqualTo("crate"));
			Assert.That(GetField("cakrmw", "Valued", "Cost"), Is.EqualTo("25"));
			Assert.That(GetField("cakrmw", "Armor", "Type"), Is.EqualTo("Wood"));
			Assert.That(GetField("civsf", "Tooltip", "Name"), Is.EqualTo("actor-civsf.name"));

			// All three RA2 theaters declare Beach and Bridge terrain types.
			foreach (var tileset in new[] { "temperat.yaml", "snow.yaml", "urban.yaml" })
			{
				var nodes = MiniYaml.FromFile(Path.Combine(ra2Dir, "tilesets", tileset), discardCommentsAndWhitespace: true);
				var terrain = nodes.First(n => n.Key == "Terrain").Value;
				Assert.That(terrain.NodeWithKeyOrDefault("TerrainType@Beach"), Is.Not.Null, $"{tileset} missing TerrainType@Beach");
				Assert.That(terrain.NodeWithKeyOrDefault("TerrainType@Bridge"), Is.Not.Null, $"{tileset} missing TerrainType@Bridge");
				Assert.That(terrain.NodeWithKeyOrDefault("TerrainType@Water"), Is.Not.Null, $"{tileset} missing TerrainType@Water");
				Assert.That(terrain.NodeWithKeyOrDefault("TerrainType@Cliff"), Is.Not.Null, $"{tileset} missing TerrainType@Cliff");
			}
		}

		[TestCase(TestName = "TintedCellsLayer linear decay decreases radiation evenly to zero")]
		public void TintedCellsLayerLinearDecayReachesZeroEvenly()
		{
			var info = new TintedCellsLayerInfo();
			FieldLoader.Load(info, new MiniYaml("",
			[
				new MiniYamlNode("MaxLevel", "500"),
				new MiniYamlNode("UpdateDelay", "15"),
				new MiniYamlNode("FadeoutDelay", "250"),
				new MiniYamlNode("FadeoutType", "Linear"),
			]));

			var layer = new TintedCellsLayer(null, info);
			Assert.That(layer.LinearDecayStep, Is.EqualTo(15));

			var cell = new TintedCell(layer, CPos.Zero, WPos.Zero);
			cell.SetLevel(500);
			cell.Ticks = info.UpdateDelay;

			var totalTicks = 0;
			var previousLevel = cell.Level;
			while (cell.Level > 0 && totalTicks < 1000)
			{
				totalTicks++;
				if (layer.Decay(cell, info.UpdateDelay))
				{
					Assert.That(previousLevel - cell.Level, Is.LessThanOrEqualTo(15));
					previousLevel = cell.Level;
				}
			}

			Assert.That(cell.Level, Is.EqualTo(0));
			Assert.That(totalTicks, Is.InRange(500, 520), "Linear decay from 500 with half-life 250 should reach zero in ~500 ticks");
		}

		[TestCase(TestName = "CreateTintedCellsWarhead computes monotonic single-pass falloff")]
		public void CreateTintedCellsWarheadFalloffIsMonotonic()
		{
			var wh = new CreateTintedCellsWarhead();
			FieldLoader.Load(wh, new MiniYaml("",
			[
				new MiniYamlNode("Spread", "2c0"),
				new MiniYamlNode("Falloff", "100, 75, 50, 25, 0"),
				new MiniYamlNode("Level", "500"),
				new MiniYamlNode("MaxLevel", "500"),
			]));
			wh.RulesetLoaded(null, null);

			Assert.That(wh.GetIntensityFalloff(0), Is.EqualTo(100));
			Assert.That(wh.GetIntensityFalloff(2048), Is.EqualTo(75));
			Assert.That(wh.GetIntensityFalloff(4096), Is.EqualTo(50));
			Assert.That(wh.GetIntensityFalloff(6144), Is.EqualTo(25));
			Assert.That(wh.GetIntensityFalloff(8192), Is.EqualTo(0));
			Assert.That(wh.GetIntensityFalloff(12000), Is.EqualTo(0));
		}

		[TestCase(TestName = "WeatherPaletteEffect fades smoothly in and out and skips excluded UI palettes")]
		public void WeatherPaletteEffectFadesAndRespectsExclusions()
		{
			var info = new WeatherPaletteEffectInfo();
			var effect = new WeatherPaletteEffect(info);

			Assert.That(effect.IsActive, Is.False);
			Assert.That(effect.CurrentIntensity, Is.EqualTo(0f));

			effect.Enable(200);
			Assert.That(effect.IsActive, Is.True);

			var firstTickIntensity = effect.CurrentIntensity;
			Assert.That(firstTickIntensity, Is.GreaterThan(0f).And.LessThan(info.Ratio));

			// Advance past fade-in to peak darkening.
			for (var i = 0; i < info.FadeInTicks; i++)
				effect.Tick();

			Assert.That(effect.CurrentIntensity, Is.EqualTo(info.Ratio).Within(0.001f));

			// Verify excluded palettes (mouse, chrome) stay untouched while terrain palette darkens.
			var baseColor = Color.FromArgb(255, 200, 200, 200);
			var baseColors = Enumerable.Repeat(baseColor.ToArgb(), Palette.Size).ToArray();
			var terrainPal = new MutablePalette(new ImmutablePalette(baseColors));
			var mousePal = new MutablePalette(new ImmutablePalette(baseColors));
			var palettes = new Dictionary<string, MutablePalette>
			{
				{ "terrain", terrainPal },
				{ "mouse", mousePal },
			};

			((IPaletteModifier)effect).AdjustPalette(palettes);
			Assert.That(mousePal.GetColor(10), Is.EqualTo(baseColor), "Excluded cursor palette must not be modified");
			Assert.That(terrainPal.GetColor(10).R, Is.LessThan(baseColor.R), "Terrain palette must darken during storm");

			// Advance to fade-out and completion.
			for (var i = 0; i < 200; i++)
				effect.Tick();

			Assert.That(effect.IsActive, Is.False);
			Assert.That(effect.CurrentIntensity, Is.EqualTo(0f));
		}
	}
}

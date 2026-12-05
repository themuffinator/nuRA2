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
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Maps;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRScorchMarkParityTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string ra2MapTemplateDir;
		string yrUrbanNMapTemplateDir;
		ModData ra2ModData;
		ModData yrModData;
		Ruleset ra2Rules;
		Ruleset yrRules;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-scorch-parity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(ChronoshiftableInfo).Assembly;
			_ = typeof(RA2GameModeInfo).Assembly;

			var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = ScorchSim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrUrbanNMapTemplateDir = ScorchSim.CreateMapTemplate(yrModData, "URBANN");
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			yrModData?.Dispose();
			ra2ModData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			foreach (var dir in new[] { ra2MapTemplateDir, yrUrbanNMapTemplateDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
					// Ignore temp cleanup races on Windows.
				}
			}
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "Scorch Rules: Unified RA2SmudgeLayer on World and EditorWorld, beneath ResourceRenderer, no legacy LeaveSmudge")]
		public void Rules_UnifiedSmudgeLayerAndTraitsParity()
		{
			foreach (var (name, rules) in new[] { ("RA2", ra2Rules), ("YR", yrRules) })
			{
				var world = rules.Actors[SystemActors.World];
				var editorWorld = rules.Actors[SystemActors.EditorWorld];

				Assert.That(world.TraitInfos<SmudgeLayerInfo>(), Is.Empty, $"{name} World must not keep legacy stacked SmudgeLayer traits.");
				Assert.That(world.TraitInfoOrDefault<RA2SmudgeLayerInfo>(), Is.Not.Null, $"{name} World must define RA2SmudgeLayer.");
				Assert.That(editorWorld.TraitInfoOrDefault<RA2SmudgeLayerInfo>(), Is.Not.Null, $"{name} EditorWorld must define RA2SmudgeLayer.");

				var worldTraits = world.TraitInfos<TraitInfo>().ToList();
				var smudgeIdx = worldTraits.FindIndex(t => t is RA2SmudgeLayerInfo);
				var resourceIdx = worldTraits.FindIndex(t => t is ResourceRendererInfo);
				Assert.That(smudgeIdx, Is.LessThan(resourceIdx), $"{name} RA2SmudgeLayer must render before ResourceRenderer so Ore/Gems draw on top.");

				foreach (var weapon in rules.Weapons)
				{
					var legacySmudgeWarheads = weapon.Value.Warheads.OfType<LeaveSmudgeWarhead>().ToList();
					Assert.That(legacySmudgeWarheads, Is.Empty, $"{name} weapon `{weapon.Key}` must not use legacy LeaveSmudge warhead.");
				}

				Assert.That(rules.Actors["gapowr"].TraitInfoOrDefault<RA2BuildingDestroySmudgeInfo>(), Is.Not.Null, $"{name} gapowr must have RA2BuildingDestroySmudge.");
				Assert.That(rules.Actors["gawall"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["cafncb"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["trock01"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["cahse01.rubble"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["crate"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["lobrdb_a"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));
				Assert.That(rules.Actors["bridge1"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.Overlay));

				Assert.That(rules.Actors["tree01"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.None));
				Assert.That(rules.Actors["tree01"].TraitInfo<BuildingInfo>().RemoveSmudgesOnBuild, Is.False);
				Assert.That(rules.Actors["tibtre01"].TraitInfoOrDefault<RA2SmudgeBlockerInfo>()?.Type, Is.EqualTo(SmudgeBlockType.None));
				Assert.That(rules.Actors["tibtre01"].TraitInfo<BuildingInfo>().RemoveSmudgesOnBuild, Is.False);
			}
		}

		[TestCase(TestName = "Scorch Sequences: All 24 smudges use retail Offset 0,-15,1 + ZRamp 1 across all 6 theaters, and anim flags match retail")]
		public void Sequences_OffsetsTheaterFilenamesAndAnimFlagsParity()
		{
			var ra2Seqs = MiniYaml.Load(ra2ModData.DefaultFileSystem, ra2ModData.Manifest.Sequences, null).ToDictionary(n => n.Key, n => n.Value);
			var yrSeqs = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Sequences, null).ToDictionary(n => n.Key, n => n.Value);

			var ra2Smudges = ra2Seqs["smudges"];
			var yrSmudges = yrSeqs["smudges"];

			Assert.That(ra2Smudges.NodeWithKey("Defaults").Value.NodeWithKey("Offset").Value.Value, Is.EqualTo("0, -15, 1"));
			Assert.That(ra2Smudges.NodeWithKey("Defaults").Value.NodeWithKey("ZRamp").Value.Value, Is.EqualTo("1"));

			foreach (var def in RA2SmudgeLayerInfo.GetDefaultDefinitions())
			{
				var ra2Node = ra2Smudges.NodeWithKeyOrDefault(def.Name);
				Assert.That(ra2Node, Is.Not.Null, $"RA2 smudges missing `{def.Name}`.");
				Assert.That(ra2Node.Value.NodeWithKeyOrDefault("Offset"), Is.Null, $"`{def.Name}` must inherit retail Offset 0, -15, 1.");

				var ra2Files = ra2Node.Value.NodeWithKey("TilesetFilenames").Value.Nodes.ToDictionary(n => n.Key, n => n.Value.Value);
				Assert.That(ra2Files["TEMPERATE"], Is.EqualTo(def.Name + ".tem"));
				Assert.That(ra2Files["SNOW"], Is.EqualTo(def.Name + ".sno"));
				Assert.That(ra2Files["URBAN"], Is.EqualTo(def.Name + ".urb"));

				var yrNode = yrSmudges.NodeWithKeyOrDefault(def.Name);
				Assert.That(yrNode, Is.Not.Null, $"YR smudges missing `{def.Name}`.");
				var yrFiles = yrNode.Value.NodeWithKey("TilesetFilenames").Value.Nodes.ToDictionary(n => n.Key, n => n.Value.Value);
				Assert.That(yrFiles["DESERT"], Is.EqualTo(def.Name + ".des"));
				Assert.That(yrFiles["LUNAR"], Is.EqualTo(def.Name + ".lun"));
				Assert.That(yrFiles["URBANN"], Is.EqualTo(def.Name + ".ubn"));
			}

			var exp = ra2Seqs["explosion"].Nodes.ToDictionary(n => n.Key, n => n.Value);
			var scorchAndCrater = new[]
			{
				"building", "small_explosion", "medium_explosion", "large_explosion",
				"tiny_bang", "small_bang", "medium_bang", "large_bang",
				"tiny_brnl", "small_brnl", "medium_brnl", "large_brnl",
				"tiny_tumu", "small_tumu", "medium_tumu", "large_tumu",
				"tiny_twlt", "small_twlt", "medium_twlt", "large_twlt", "verylarge_twlt",
				"weatherboltexplosion"
			};
			foreach (var seq in scorchAndCrater)
			{
				Assert.That(exp[seq].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"), $"`explosion.{seq}` must have Scorch: true.");
				Assert.That(exp[seq].NodeWithKeyOrDefault("Crater")?.Value.Value, Is.EqualTo("true"), $"`explosion.{seq}` must have Crater: true.");
			}

			var craterOnly = new[]
			{
				"tiny_clsn", "small_clsn", "medium_clsn", "large_clsn", "verylarge_clsn",
				"small_barrel_explosion", "large_barrel_explosion",
				"elite_explosion", "apoc_explosion", "kirovtesla",
				"ivan_explosion", "ivan_explosionE"
			};
			foreach (var seq in craterOnly)
			{
				Assert.That(exp[seq].NodeWithKeyOrDefault("Scorch"), Is.Null, $"`explosion.{seq}` must NOT have Scorch.");
				Assert.That(exp[seq].NodeWithKeyOrDefault("Crater")?.Value.Value, Is.EqualTo("true"), $"`explosion.{seq}` must have Crater: true.");
			}

			Assert.That(exp["nuke_ball"].NodeWithKeyOrDefault("Crater")?.Value.Value, Is.EqualTo("true"));
			Assert.That(exp["nuke_ball"].NodeWithKeyOrDefault("ForceBigCraters")?.Value.Value, Is.EqualTo("true"));
			Assert.That(exp["nuke_ball"].NodeWithKeyOrDefault("Scorch"), Is.Null);

			var noSmudgeAnims = new[]
			{
				"nuke_explosion", "demotruck_explosion", "terrorist_explosion",
				"piff", "piffpiff", "tesla_impact", "iron_fx",
				"tiny_grey_explosion", "small_grey_explosion", "medium_grey_explosion", "large_grey_explosion"
			};
			foreach (var seq in noSmudgeAnims)
			{
				Assert.That(exp[seq].NodeWithKeyOrDefault("Scorch"), Is.Null, $"`explosion.{seq}` must not spawn scorches.");
				Assert.That(exp[seq].NodeWithKeyOrDefault("Crater"), Is.Null, $"`explosion.{seq}` must not spawn craters.");
			}

			// Infantry special deaths
			var e1 = ra2Seqs["e1"].Nodes.ToDictionary(n => n.Key, n => n.Value);
			Assert.That(e1["die4"].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"));
			Assert.That(e1["die5"].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"));
			Assert.That(e1["die6"].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"));

			var yrE1 = yrSeqs["e1"].Nodes.ToDictionary(n => n.Key, n => n.Value);
			Assert.That(yrE1["die8"].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"));
			Assert.That(yrE1["die10"].NodeWithKeyOrDefault("Scorch")?.Value.Value, Is.EqualTo("true"));
		}

		[TestCase(TestName = "Scorch Tilesets: Morphable templates match retail across all 6 RA2 and YR theaters")]
		public void Tilesets_RetailMorphableFlagsParity()
		{
			var checks = new (ModData Mod, string Tileset, ushort[] MustBeMorphable, ushort[] MustNotBeMorphable)[]
			{
				(ra2ModData, "TEMPERATE", [0, 1, 131, 132, 147], [49, 148, 200]),
				(ra2ModData, "SNOW", [0, 1, 131, 132, 147], [49, 148, 200]),
				(ra2ModData, "URBAN", [0, 1, 131, 132, 147], [49, 148, 200]),
				(yrModData, "DESERT", [0, 1, 131, 132, 147], [49, 148, 200]),
				(yrModData, "LUNAR", [0, 1, 49, 50, 65], [100]),
				(yrModData, "URBANN", [0, 1, 131, 132, 147, 1105], [49, 148, 200]),
			};

			foreach (var (mod, tileset, mustBeMorphable, mustNotBeMorphable) in checks)
			{
				var ti = (ITemplatedTerrainInfo)mod.DefaultTerrainInfo[tileset];
				foreach (var id in mustBeMorphable)
					Assert.That(ti.Templates[id].Morphable, Is.True, $"{tileset} Template@{id} must be Morphable=true.");

				foreach (var id in mustNotBeMorphable)
				{
					if (ti.Templates.TryGetValue(id, out var tpl))
						Assert.That(tpl.Morphable, Is.False, $"{tileset} Template@{id} must be Morphable=false.");
				}
			}
		}

		[TestCase(TestName = "Scorch Placement: CanPlace enforces Morphable, flat ramp, uniform height, occupancy, overlays, trees, and buildings")]
		public void Placement_CanPlaceEnforcesAllRetailRules()
		{
			using var sim = new ScorchSim(ra2ModData, ra2MapTemplateDir);
			var layer = sim.World.WorldActor.Trait<RA2SmudgeLayer>();
			var ti = (ITemplatedTerrainInfo)sim.World.Map.Rules.TerrainInfo;

			// Find a non-morphable template id (e.g., road or water) in TEMPERATE
			var nonMorphableId = ti.Templates.Values.First(t => !t.Morphable).Id;

			var baseCell = sim.Cell(12, 12);
			Assert.That(layer.CanPlace(baseCell, 1, 1), Is.True);
			Assert.That(layer.CanPlace(baseCell, 2, 2), Is.True);

			// Non-morphable terrain blocks placement
			var nonMorphCell = sim.Cell(16, 12);
			sim.World.Map.Tiles[nonMorphCell] = new TerrainTile(nonMorphableId, 0);
			Assert.That(layer.CanPlace(nonMorphCell, 1, 1), Is.False);

			// Non-zero ramp blocks placement
			var rampCell = sim.Cell(18, 12);
			sim.World.Map.Ramp[rampCell] = 1;
			Assert.That(layer.CanPlace(rampCell, 1, 1), Is.False);

			// Height mismatch on secondary cell blocks 2x2 but not 1x1 on origin
			var stepOrigin = sim.Cell(20, 12);
			sim.World.Map.Height[stepOrigin + new CVec(1, 1)] = 4;
			Assert.That(layer.CanPlace(stepOrigin, 1, 1), Is.True);
			Assert.That(layer.CanPlace(stepOrigin, 2, 2), Is.False);

			// Existing smudge blocks stacking/overlap across all footprint cells
			var smudgeOrigin = sim.Cell(12, 18);
			Assert.That(layer.TryPlaceSpecific(smudgeOrigin, "burnt11"), Is.True);
			Assert.That(layer.CanPlace(smudgeOrigin, 1, 1), Is.False);
			Assert.That(layer.CanPlace(smudgeOrigin + new CVec(1, 1), 1, 1), Is.False);
			Assert.That(layer.CanPlace(smudgeOrigin - new CVec(1, 0), 2, 1), Is.False);

			// Resource overlay (Ore) blocks even when ignoreBuildings=true
			var oreCell = sim.Cell(16, 18);
			var rl = sim.World.WorldActor.Trait<IResourceLayer>();
			rl.AddResource("Ore", oreCell, 5);
			Assert.That(layer.CanPlace(oreCell, 1, 1, ignoreBuildings: false), Is.False);
			Assert.That(layer.CanPlace(oreCell, 1, 1, ignoreBuildings: true), Is.False);

			// Bridge custom terrain blocks even when ignoreBuildings=true
			var bridgeCell = sim.Cell(18, 18);
			var bridgeIdx = sim.World.Map.Rules.TerrainInfo.GetTerrainIndex("Bridge");
			sim.World.Map.CustomTerrain[bridgeCell] = bridgeIdx;
			Assert.That(layer.CanPlace(bridgeCell, 1, 1, ignoreBuildings: true), Is.False);

			// Wall & Rock & non-Building Overlay (Crate path via ActorMap) block even when ignoreBuildings=true
			var wallCell = sim.Cell(20, 18);
			sim.Spawn("gawall", sim.Allies, wallCell);
			Assert.That(layer.CanPlace(wallCell, 1, 1, ignoreBuildings: false), Is.False);
			Assert.That(layer.CanPlace(wallCell, 1, 1, ignoreBuildings: true), Is.False);

			var rockCell = sim.Cell(22, 18);
			sim.Spawn("trock01", sim.Neutral, rockCell);
			Assert.That(layer.CanPlace(rockCell, 1, 1, ignoreBuildings: true), Is.False);

			var overlayActorCell = sim.Cell(24, 18);
			sim.Spawn("crate", sim.Neutral, overlayActorCell);
			Assert.That(layer.CanPlace(overlayActorCell, 1, 1, ignoreBuildings: true), Is.False);

			// Tree does NOT block smudges and does NOT erase an existing smudge when placed
			var treeCell = sim.Cell(12, 24);
			Assert.That(layer.TryPlaceSpecific(treeCell, "burnt01"), Is.True);
			sim.Spawn("tree01", sim.Neutral, treeCell);
			Assert.That(layer.TryGetSmudgeAt(treeCell, out _), Is.True, "Tree must not erase pre-existing smudge on build.");

			var treeCell2 = sim.Cell(14, 24);
			sim.Spawn("tree01", sim.Neutral, treeCell2);
			Assert.That(layer.CanPlace(treeCell2, 1, 1, ignoreBuildings: false), Is.True, "Tree must not block smudge placement.");

			// Real building blocks when ignoreBuildings=false, allowed when ignoreBuildings=true
			var bldgCell = sim.Cell(18, 24);
			sim.Spawn("gapowr", sim.Allies, bldgCell);
			Assert.That(layer.CanPlace(bldgCell, 1, 1, ignoreBuildings: false), Is.False);
			Assert.That(layer.CanPlace(bldgCell, 1, 1, ignoreBuildings: true), Is.True);

			// New Urban Lat Pavement (Template@1105, clerx01.ubn) is morphable and accepts smudges
			using var yrSim = new ScorchSim(yrModData, yrUrbanNMapTemplateDir);
			var yrLayer = yrSim.World.WorldActor.Trait<RA2SmudgeLayer>();
			var latPaveCell = yrSim.Cell(12, 12);
			yrSim.World.Map.Tiles[latPaveCell] = new TerrainTile(1105, 0);
			Assert.That(yrLayer.CanPlace(latPaveCell, 1, 1), Is.True, "New Urban clerx01.ubn (Template@1105) must accept smudges.");
		}

		[TestCase(TestName = "Scorch Selection: CreateRandomBurn and CreateRandomCrater match retail 60x50 size filter and forceBig fallback")]
		public void Selection_RetailSizeFilterAndForceBigParity()
		{
			using var sim = new ScorchSim(ra2ModData, ra2MapTemplateDir);
			var layer = sim.World.WorldActor.Trait<RA2SmudgeLayer>();
			var ti = (ITemplatedTerrainInfo)sim.World.Map.Rules.TerrainInfo;
			var nonMorphableId = ti.Templates.Values.First(t => !t.Morphable).Id;

			// 1. Small animation (<=60 or <=50) must ONLY select 1x1 scorches/craters
			var cell = sim.Cell(15, 15);
			for (var i = 0; i < 60; i++)
			{
				Assert.That(layer.CreateRandomBurn(cell, 60, 50, forceBig: false), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out var placed), Is.True);
				Assert.That(placed.Definition.Burn, Is.True);
				Assert.That(placed.Definition.Width, Is.EqualTo(1));
				Assert.That(placed.Definition.Height, Is.EqualTo(1));
				layer.RemoveSmudge(cell);

				Assert.That(layer.CreateRandomCrater(cell, 60, 50, forceBig: false), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out placed), Is.True);
				Assert.That(placed.Definition.Crater, Is.True);
				Assert.That(placed.Definition.Width, Is.EqualTo(1));
				Assert.That(placed.Definition.Height, Is.EqualTo(1));
				layer.RemoveSmudge(cell);
			}

			// 2. Large animation (>60 && >50) selects both 1x1 and multi-cell smudges
			var sawBurnMultiCell = false;
			var sawCrater2x2 = false;
			for (var i = 0; i < 120; i++)
			{
				Assert.That(layer.CreateRandomBurn(cell, 80, 70, forceBig: false), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out var placed), Is.True);
				if (placed.Definition.Width > 1 || placed.Definition.Height > 1)
					sawBurnMultiCell = true;
				layer.RemoveSmudge(cell);

				Assert.That(layer.CreateRandomCrater(cell, 80, 70, forceBig: false), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out placed), Is.True);
				if (placed.Definition.Width == 2 && placed.Definition.Height == 2)
					sawCrater2x2 = true;
				layer.RemoveSmudge(cell);
			}

			Assert.That(sawBurnMultiCell, Is.True, "Large burn (>60x50) must allow multi-cell burnt07..12.");
			Assert.That(sawCrater2x2, Is.True, "Large crater (>60x50) must allow 2x2 crater11..12.");

			// 3. forceBig=true on open 2x2 space selects strictly 2x2
			for (var i = 0; i < 30; i++)
			{
				Assert.That(layer.CreateRandomBurn(cell, 100, 100, forceBig: true), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out var placed), Is.True);
				Assert.That(placed.Definition.Width, Is.EqualTo(2));
				Assert.That(placed.Definition.Height, Is.EqualTo(2));
				layer.RemoveSmudge(cell);

				Assert.That(layer.CreateRandomCrater(cell, 300, 300, forceBig: true), Is.True);
				Assert.That(layer.TryGetSmudgeAt(cell, out placed), Is.True);
				Assert.That(placed.Definition.Width, Is.EqualTo(2));
				Assert.That(placed.Definition.Height, Is.EqualTo(2));
				layer.RemoveSmudge(cell);
			}

			// 4. forceBig=true when 2x2 is blocked falls back cleanly to smaller placeable smudge
			sim.World.Map.Tiles[cell + new CVec(1, 1)] = new TerrainTile(nonMorphableId, 0);
			Assert.That(layer.CreateRandomCrater(cell, 300, 300, forceBig: true), Is.True);
			Assert.That(layer.TryGetSmudgeAt(cell, out var fallback), Is.True);
			Assert.That(fallback.Definition.Crater, Is.True);
			Assert.That(fallback.Definition.Width, Is.EqualTo(1));
			Assert.That(fallback.Definition.Height, Is.EqualTo(1));
		}

		[TestCase(TestName = "Scorch Animations: OnAnimationMiddleFrame respects altitude cutoff (120 WDist), Scorch/Crater/ForceBigCraters flags")]
		public void AnimationMiddleFrame_AltitudeAndFlagsParity()
		{
			using var sim = new ScorchSim(ra2ModData, ra2MapTemplateDir);
			var layer = sim.World.WorldActor.Trait<RA2SmudgeLayer>();

			var smallScorchSeq = new FakeSmudgeSequence(length: 10, width: 40, height: 40, scorch: true, crater: false, forceBig: false);
			var nukeBallSeq = new FakeSmudgeSequence(length: 12, width: 100, height: 100, scorch: false, crater: true, forceBig: true);

			// Altitude >= 120 WDist (retail 30 leptons) must NOT spawn smudge
			var highCell = sim.Cell(12, 12);
			var highPos = sim.World.Map.CenterOfCell(highCell) + new WVec(0, 0, 120);
			layer.OnAnimationMiddleFrame(highPos, smallScorchSeq);
			Assert.That(layer.TryGetSmudgeAt(highCell, out _), Is.False, "Animation at altitude >= 120 WDist must not spawn a smudge.");

			// Altitude < 120 WDist (119 WDist) spawns 1x1 scorch for Scorch-only anim (ELECTRO/NUKEDIE/YURIDIE/VIRUSD/BRUTDIE)
			var lowCell = sim.Cell(15, 12);
			var lowPos = sim.World.Map.CenterOfCell(lowCell) + new WVec(0, 0, 119);
			layer.OnAnimationMiddleFrame(lowPos, smallScorchSeq);
			Assert.That(layer.TryGetSmudgeAt(lowCell, out var scorch), Is.True);
			Assert.That(scorch.Definition.Burn, Is.True);
			Assert.That(scorch.Definition.Width, Is.EqualTo(1));
			Assert.That(scorch.Definition.Height, Is.EqualTo(1));

			// ForceBigCraters (NUKEBALL) spawns 2x2 crater
			var nukeCell = sim.Cell(18, 12);
			layer.OnAnimationMiddleFrame(sim.World.Map.CenterOfCell(nukeCell), nukeBallSeq);
			Assert.That(layer.TryGetSmudgeAt(nukeCell, out var nukeCrater), Is.True);
			Assert.That(nukeCrater.Definition.Crater, Is.True);
			Assert.That(nukeCrater.Definition.Width, Is.EqualTo(2));
			Assert.That(nukeCrater.Definition.Height, Is.EqualTo(2));
		}

		[TestCase(TestName = "Scorch Buildings: Placement clears full 2x2 footprint and destruction spawns 2x2 + per-cell smudges")]
		public void BuildingLifecycle_ClearMultiCellAndDestroySmudgesParity()
		{
			using var sim = new ScorchSim(ra2ModData, ra2MapTemplateDir);
			var layer = sim.World.WorldActor.Trait<RA2SmudgeLayer>();

			// Place a 2x2 scorch, then build a 1x1 pillbox on ONLY its bottom-right cell -> all 4 cells cleared atomically
			var origin = sim.Cell(12, 12);
			Assert.That(layer.TryPlaceSpecific(origin, "burnt11"), Is.True);
			Assert.That(layer.ActiveSmudgeCount, Is.EqualTo(1));

			sim.Spawn("gapill", sim.Allies, origin + new CVec(1, 1));
			for (var dy = 0; dy < 2; dy++)
				for (var dx = 0; dx < 2; dx++)
					Assert.That(layer.TryGetSmudgeAt(origin + new CVec(dx, dy), out _), Is.False,
						$"Building on secondary cell must clear entire 2x2 smudge (cell offset {dx},{dy}).");
			Assert.That(layer.ActiveSmudgeCount, Is.EqualTo(0));

			// Destroy a 2x2 Power Plant next to a standing neighbor Power Plant
			var bldgCell = sim.Cell(16, 16);
			var neighborCell = bldgCell + new CVec(2, 0);
			var victim = sim.Spawn("gapowr", sim.Allies, bldgCell);
			var neighbor = sim.Spawn("gapowr", sim.Allies, neighborCell);

			victim.Kill(sim.World.WorldActor);
			sim.Tick(2);

			Assert.That(layer.TryGetSmudgeAt(bldgCell, out var destroySmudge), Is.True, "Destroyed 2x2 building must spawn a smudge at top-left.");
			Assert.That(destroySmudge.Origin, Is.EqualTo(bldgCell));
			Assert.That(destroySmudge.Definition.Width, Is.EqualTo(2));
			Assert.That(destroySmudge.Definition.Height, Is.EqualTo(2));

			// Neighbor standing building footprint must remain completely clean
			foreach (var tile in neighbor.Trait<Building>().Info.Tiles(neighbor.Location))
				Assert.That(layer.TryGetSmudgeAt(tile, out _), Is.False, "Adjacent standing building must not receive destruction smudges.");
		}

		[TestCase(TestName = "Scorch Map Import: RA2MapConverter imports retail [Smudge] DATA=0 entries and skips DATA!=0")]
		public void MapConverter_ImportsRetailSmudgeSectionParity()
		{
			var mapIni = BuildMinimalRetailMapIni(
			[
				"0=BURNT01,10,10,0",
				"1=CRATER11,14,12,0",
				"2=BURNT11,18,12,1",
				"3=CR1,20,12,0"
			]);

			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(mapIni));
			var converted = RA2MapConverter.Convert(ra2ModData, stream, "scorch_test.mpr");
			var yamlText = Encoding.UTF8.GetString(converted.MapYamlBytes);

			Assert.That(yamlText, Does.Contain("RA2SmudgeLayer:"));
			Assert.That(yamlText, Does.Contain("InitialSmudges:"));
			Assert.That(yamlText, Does.Contain("burnt01"));
			Assert.That(yamlText, Does.Contain("crater11"));
			Assert.That(yamlText, Does.Not.Contain("burnt11"), "DATA!=0 entries must be skipped like retail SmudgeClass::Read_INI.");
			Assert.That(yamlText, Does.Not.Contain("cr1"), "Unknown/legacy TS smudge names must be skipped.");

			// Load converted map into a live world and verify multi-cell InitialSmudges occupancy
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-converted-scorch-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(mapDir);
			try
			{
				File.WriteAllBytes(Path.Combine(mapDir, "map.yaml"), converted.MapYamlBytes);
				File.WriteAllBytes(Path.Combine(mapDir, "map.bin"), converted.MapBinBytes);

				var loadedMap = new Map(ra2ModData, new Folder(mapDir));
				var worldRules = loadedMap.Rules.Actors[SystemActors.World];
				var smudgeInfo = worldRules.TraitInfo<RA2SmudgeLayerInfo>();
				Assert.That(smudgeInfo.InitialSmudges.Count, Is.EqualTo(2));
				Assert.That(smudgeInfo.InitialSmudges.Values, Is.EquivalentTo((string[])["burnt01", "crater11"]));
			}
			finally
			{
				try
				{
					Directory.Delete(mapDir, true);
				}
				catch
				{
					// Ignore temp cleanup races on Windows.
				}
			}
		}

		[TestCase(TestName = "Scorch Determinism: Smudge spawning never perturbs World.SharedRandom and reproduces identically per seed")]
		public void Determinism_SharedRandomUntouchedAndSeedReproducible()
		{
			var resultsA = new List<string>();
			var resultsB = new List<string>();

			for (var run = 0; run < 2; run++)
			{
				using var sim = new ScorchSim(ra2ModData, ra2MapTemplateDir, seed: 1337);
				var layer = sim.World.WorldActor.Trait<RA2SmudgeLayer>();
				var sharedBefore = sim.World.SharedRandom.Last;

				var target = run == 0 ? resultsA : resultsB;
				for (var i = 0; i < 20; i++)
				{
					var c = sim.Cell(8 + i % 10, 8 + i / 10 * 3);
					layer.CreateRandomBurnOrCrater(c, 80, 80, forceBig: false);
					if (layer.TryGetSmudgeAt(c, out var s))
						target.Add($"{s.Origin}:{s.Definition.Name}");
				}

				Assert.That(sim.World.SharedRandom.Last, Is.EqualTo(sharedBefore),
					"Smudge spawning must never consume World.SharedRandom.");
			}

			Assert.That(resultsA, Is.Not.Empty);
			Assert.That(resultsB, Is.EqualTo(resultsA), "Identical seeds must produce identical smudge selections.");
		}

		static string BuildMinimalRetailMapIni(IEnumerable<string> smudgeLines)
		{
			var sb = new StringBuilder();
			sb.AppendLine("[Basic]");
			sb.AppendLine("Name=ScorchImportTest");
			sb.AppendLine("[Map]");
			sb.AppendLine("Theater=TEMPERATE");
			sb.AppendLine("Size=0,0,32,32");
			sb.AppendLine("LocalSize=2,4,28,24");
			sb.AppendLine("[IsoMapPack5]");
			sb.AppendLine("1=AAAAAA==");
			sb.AppendLine("[Waypoints]");
			sb.AppendLine("0=10010");
			sb.AppendLine("1=20020");
			sb.AppendLine("[Smudge]");
			foreach (var line in smudgeLines)
				sb.AppendLine(line);
			return sb.ToString();
		}

		sealed class FakeSmudgeSequence : ISpriteSequence, ISmudgeSpawningSequence
		{
			readonly Sprite sprite;

			public string Name => "fake";
			public int Length { get; }
			public int Facings => 1;
			public int Tick => 40;
			public int ZOffset => 0;
			public int ShadowZOffset => 0;
			public bool IgnoreWorldTint => false;
			public float Scale => 1f;
			public Rectangle Bounds { get; }
			public bool Scorch { get; }
			public bool Crater { get; }
			public bool ForceBigCraters { get; }

			public FakeSmudgeSequence(int length, int width, int height, bool scorch, bool crater, bool forceBig)
			{
				Length = length;
				Bounds = new Rectangle(0, 0, width, height);
				Scorch = scorch;
				Crater = crater;
				ForceBigCraters = forceBig;
				var sheet = new Sheet(SheetType.Indexed, new Size(128, 128));
				sprite = new Sprite(sheet, Bounds, TextureChannel.Alpha);
			}

			public Sprite GetSprite(int frame) => sprite;
			public Sprite GetSprite(int frame, WAngle facing) => sprite;
			public (Sprite Sprite, WAngle Rotation) GetSpriteWithRotation(int frame, WAngle facing) => (sprite, WAngle.Zero);
			public Sprite GetShadow(int frame, WAngle facing) => null;
			public float GetAlpha(int frame) => 1f;
			public void ResolveSprites(SpriteCache cache) { }
		}

		sealed class ScorchSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.NonPublic | BindingFlags.Static);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), $"nura2-scorch-map-{modData.Manifest.Id}-{tileset}-{Guid.NewGuid():N}");
				Directory.CreateDirectory(dir);

				var grid = modData.GetOrCreate<MapGrid>();
				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(32, 48))
				{
					Title = $"Scorch Parity Test ({modData.Manifest.Id}/{tileset})",
					Author = "Test",
					Bounds = new Rectangle(2, 4, 28, 40),
					PlayerDefinitions = new MapPlayers(modData.DefaultRules, 2).ToMiniYaml(),
					ActorDefinitions =
					[
						new MiniYamlNode("Actor0", new ActorReference("mpspawn")
						{
							new LocationInit(new MPos(8, 12).ToCPos(grid.Type)),
							new OwnerInit("Neutral")
						}.Save()),
						new MiniYamlNode("Actor1", new ActorReference("mpspawn")
						{
							new LocationInit(new MPos(22, 34).ToCPos(grid.Type)),
							new OwnerInit("Neutral")
						}.Save())
					],
					RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData)),
					WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData))
				};
				map.Save(new Folder(dir));
				return dir;
			}

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData)
			{
				var nodes = new List<MiniYamlNode>();

				var worldTraitsToStrip = new HashSet<string>
				{
					"TerrainRenderer", "ResourceRenderer", "ShroudRenderer", "VoxelCache", "ModelRenderer",
					"TerrainGeometryOverlay", "DebugVisualizations",
					"WarheadDebugOverlay", "CustomTerrainDebugOverlay",
					"PathFinderOverlay", "HierarchicalPathFinderOverlay", "ColorPickerManager",
					"OrderEffects", "LoadWidgetAtGameStart", "StartGameNotification", "ObjectivesPanel",
					"MusicPlaylist", "CrateSpawner", "RA2SpawnStartingUnits"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
				};

				var playerRemovals = new List<MiniYamlNode>();
				foreach (var ti in modData.DefaultRules.Actors["player"].TraitInfos<TraitInfo>())
				{
					var typeName = ti.GetType().Name;
					if (typeName.EndsWith("Info", StringComparison.Ordinal))
						typeName = typeName[..^4];

					var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
					if (playerStripTypes.Contains(typeName))
						playerRemovals.Add(new MiniYamlNode("-" + key, ""));
				}

				if (playerRemovals.Count > 0)
					nodes.Add(new MiniYamlNode("Player", new MiniYaml("", playerRemovals)));

				var worldRemovals = new List<MiniYamlNode>();
				foreach (var ti in modData.DefaultRules.Actors["world"].TraitInfos<TraitInfo>())
				{
					var typeName = ti.GetType().Name;
					if (typeName.EndsWith("Info", StringComparison.Ordinal))
						typeName = typeName[..^4];

					var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
					if (worldTraitsToStrip.Contains(typeName)
						|| typeName.Contains("Palette", StringComparison.Ordinal)
						|| typeName.Contains("PostProcess", StringComparison.Ordinal))
						worldRemovals.Add(new MiniYamlNode("-" + key, ""));
				}

				nodes.Add(new MiniYamlNode("World", new MiniYaml("", worldRemovals)));

				var actorsToStrip = new (string LookupKey, string YamlKey)[]
				{
					("mpspawn", "mpspawn"),
					("gapowr", "gapowr"),
					("gapill", "gapill"),
					("gawall", "gawall"),
					("trock01", "TROCK01"),
					("crate", "crate"),
					("tree01", "TREE01"),
				};
				foreach (var (lookupKey, yamlKey) in actorsToStrip)
				{
					if (!modData.DefaultRules.Actors.TryGetValue(lookupKey, out var actorInfo))
						continue;

					var removals = new List<MiniYamlNode>();
					var removedKeys = new HashSet<string>();
					foreach (var ti in actorInfo.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
						if (typeName == "RenderDebugState" || !removedKeys.Add(key))
							continue;

						if (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
								or "ProductionBar" or "SupportPowerChargeBar"
								or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
								or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
								or "IsometricSelectionDecorations" or "SelectionDecorations"
								or "FireWarheadsOnDeath" or "SpawnActorOnDeath" or "ShakeOnDeath" or "AmbientSound"
								or "Crate" or "GiveCashCrateAction" or "GiveUnitCrateAction" or "HealUnitsCrateAction"
								or "LevelUpCrateAction" or "RevealMapCrateAction" or "HideMapCrateAction"
								or "ExplodeCrateAction" or "DuplicateUnitCrateAction" or "GrantExternalConditionCrateAction"
								or "GiveMcvCrateAction")
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
							if (typeName == "QuantizeFacingsFromSequence")
								removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
						}
					}

					if (lookupKey == "crate")
						removals.Add(new MiniYamlNode("Immobile", new MiniYaml("", [new MiniYamlNode("OccupiesSpace", "True")])));

					if (removals.Count > 0)
						nodes.Add(new MiniYamlNode(yamlKey, new MiniYaml("", removals)));
				}

				return nodes;
			}

			static List<MiniYamlNode> BuildHeadlessWeapons(ModData modData)
			{
				var overridesByWeapon = new Dictionary<string, Dictionary<string, MiniYamlNode>>();
				foreach (var weaponNode in MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Weapons, null))
				{
					if (weaponNode.Key.StartsWith('^'))
						continue;

					foreach (var child in weaponNode.Value.Nodes)
					{
						if (!child.Key.StartsWith("Warhead", StringComparison.Ordinal))
							continue;

						if (child.Value.Value is "CreateEffect" or "FlashEffect" or "ShakeScreen")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];

							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessSkip"),
								new MiniYamlNode("ValidRelationships", "None")
							]));
						}
					}
				}

				return overridesByWeapon.Select(kvp => new MiniYamlNode(kvp.Key, new MiniYaml("", kvp.Value.Values.ToList()))).ToList();
			}

			public ScorchSim(ModData modData, string mapTemplateDir, int seed = 42)
			{
				Game.ModData = modData;
				var map = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(map.InvalidCustomRules, Is.False,
					$"Scorch parity test map custom rules failed to load: {map.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField?.GetValue(null);
				GameOrderManagerField?.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = seed;
				lobbyInfo.GlobalSettings.LobbyOptions["exploreshroud"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
				lobbyInfo.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };

				lobbyInfo.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				var factions = new[] { "america", "russia" };
				var names = new[] { "Allies", "Soviets" };
				var colors = new[] { Color.Blue, Color.Red };
				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					lobbyInfo.Slots[slotName] = new Session.Slot
					{
						PlayerReference = slotName,
						Closed = false,
						AllowBots = true,
						LockFaction = false,
						LockColor = false
					};

					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = i + 2,
						Name = names[i],
						Slot = slotName,
						Faction = factions[i],
						Team = i + 1,
						Color = colors[i]
					});
				}

				World = new World(map, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Allies.Shroud.ExploreAll();
				Soviets.Shroud.ExploreAll();
				Tick(2);
			}

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos cell)
			{
				var actor = World.CreateActor(type,
				[
					new OwnerInit(owner),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero),
				]);
				Tick(1);
				return actor;
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
					World.Tick();
			}

			public void Dispose()
			{
				World?.Dispose();
				orderManager?.Dispose();
				GameOrderManagerField?.SetValue(null, previousOrderManager);
			}
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode windowMode, float scaleModifier,
				int batchSize, int videoDisplay, int glSwapInterval, GLProfile profile, string renderer)
				=> throw new NotSupportedException();

			public ISoundEngine CreateSound(string device) => new HeadlessSoundEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed class HeadlessSoundEngine : ISoundEngine
		{
			public SoundDevice[] AvailableDevices() => [new SoundDevice("Dummy", "Dummy")];
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new HeadlessSoundSource();
			public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => new HeadlessSound();
			public ISound Play2DStream(
				Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
				=> new HeadlessSound();
			public float Volume { get; set; }
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public bool Dummy => true;
			public void Dispose() { }
		}

		sealed class HeadlessSoundSource : ISoundSource
		{
			public void Dispose() { }
		}

		sealed class HeadlessSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0f;
			public bool Complete => true;
			public void SetPosition(WPos pos) { }
		}
	}
}

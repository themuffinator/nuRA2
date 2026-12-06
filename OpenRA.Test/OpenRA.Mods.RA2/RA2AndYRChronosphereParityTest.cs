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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.SpriteLoaders;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRChronosphereParityTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string ra2MapTemplateDir;
		string yrMapTemplateDir;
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-chrono-parity-support-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = ChronoSim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = ChronoSim.CreateMapTemplate(yrModData, "DESERT");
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

			foreach (var dir in new[] { ra2MapTemplateDir, yrMapTemplateDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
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

		[TestCase(TestName = "Chronosphere Rules: GACSPH, Chrono units, ChronoDelay, audio, and visuals match retail RA2/YR")]
		public void Rules_ChronosphereAndChronoUnitsParity()
		{
			foreach (var (label, rules) in new[] { ("ra2", ra2Rules), ("yr", yrRules) })
			{
				var gacsph = rules.Actors["gacsph"];
				var power = gacsph.TraitInfo<RA2ChronoshiftPowerInfo>();
				Assert.That(power.ChargeInterval, Is.EqualTo(10500), $"{label} Chronosphere 7-minute charge");
				Assert.That(power.ChronoDelay, Is.EqualTo(60), $"{label} retail ChronoDelay=60");
				Assert.That(power.ChronoDelayCondition, Is.EqualTo("chronodisable"), $"{label} ChronoDelayCondition");
				Assert.That(power.KillCargo, Is.False, $"{label} RA2 Chronosphere protects transport passengers");
				Assert.That(power.KillOnInvalidTerrain, Is.True, $"{label} lethal terrain chronoshift");
				Assert.That(power.SelectionCursor, Is.EqualTo("chronosphere"), $"{label} source cursor");
				Assert.That(power.TargetCursor, Is.EqualTo("chronowave"), $"{label} destination cursor");
				Assert.That(power.EndChargeSound, Is.Null, $"{label} avoid duplicate schropen on EndChargeSound");
				Assert.That(power.ChronoSelectSound, Is.EqualTo("schrlo1.wav"), $"{label} select attack sound");
				Assert.That(power.ChronoSelectLoopSounds, Is.EqualTo(new[] { "schrlo2a.wav", "schrlo2b.wav", "schrlo2c.wav" }),
					$"{label} select loop sounds");
				Assert.That(power.ChronoSelectCancelSound, Is.EqualTo("schrlo3.wav"), $"{label} select decay sound");
				Assert.That(power.ChronoMoveSound, Is.EqualTo("schrmov.wav"), $"{label} global warp move sound");
				Assert.That(power.ChronoPlacementOpenSequence, Is.EqualTo("chronoplace-open"), $"{label} CHRONOAR opening frames");
				Assert.That(power.ChronoPlacementSequence, Is.EqualTo("chronoplace"), $"{label} CHRONOAR loop frames");
				Assert.That(power.ChronoBlastSourceSequence, Is.EqualTo("chronoblast"), $"{label} CHRONOFD");
				Assert.That(power.ChronoBlastDestSequence, Is.EqualTo("chronoblast-dest"), $"{label} CHRONOTG");

				var overlay = gacsph.TraitInfo<WithSuperweaponChargeOverlayInfo>();
				Assert.That(overlay.OpenSound, Is.EqualTo("schropen.wav"), $"{label} GACSPH_F StartSound");
				Assert.That(overlay.ReadyLoopSounds, Is.EqualTo(new[] { "schrlo5a.wav", "schrlo5b.wav", "schrlo5c.wav" }),
					$"{label} GACSPH_G ReadyLoop sounds");

				// Vehicles, ships, and infantry inherit BlocksActorActions + WithChronoPhaseVisual under chronodisable
				foreach (var actorName in new[] { "mtnk", "amcv", "fv", "dest", "e1", "cleg" })
				{
					var ai = rules.Actors[actorName];
					Assert.That(ai.HasTraitInfo<BlocksActorActionsInfo>(), Is.True, $"{label} {actorName} BlocksActorActions");
					Assert.That(ai.HasTraitInfo<WithChronoPhaseVisualInfo>(), Is.True, $"{label} {actorName} WithChronoPhaseVisual");
				}

				// Organic sea creatures die with chrono sprite effects
				foreach (var seaOrg in new[] { "dlph", "sqd" })
				{
					var cs = rules.Actors[seaOrg].TraitInfo<ChronoshiftableWithSpriteEffectInfo>();
					Assert.That(cs.ExplodeInstead, Is.True, $"{label} {seaOrg} must die on Chronoshift");
					Assert.That(cs.Image, Is.EqualTo("chrono"), $"{label} {seaOrg} chrono warp image");
				}

				// Chrono teleporters match retail DistanceFactor=48, MinPhaseDelay=16 and survive Chronosphere
				foreach (var tele in new[] { "cleg", "ccomand", "civan" })
				{
					var ct = rules.Actors[tele].TraitInfo<ChronoTeleportInfo>();
					Assert.That(ct.DistanceFactor, Is.EqualTo(48), $"{label} {tele} retail ChronoDistanceFactor=48");
					Assert.That(ct.MinPhaseDelay, Is.EqualTo(16), $"{label} {tele} retail ChronoMinimumDelay=16");
					Assert.That(rules.Actors[tele].TraitInfo<ChronoshiftableWithSpriteEffectInfo>().ExplodeInstead, Is.False,
						$"{label} {tele} must survive Chronosphere");
				}

				// Chrono Miner has full warp in/out effects on chrono image
				var cminDelivery = rules.Actors["cmin"].TraitInfo<ChronoResourceDeliveryInfo>();
				Assert.That(cminDelivery.Image, Is.EqualTo("chrono"), $"{label} cmin warp effect image");
				Assert.That(cminDelivery.WarpInSequence, Is.EqualTo("warpin"), $"{label} cmin warpin");
				Assert.That(cminDelivery.WarpOutSequence, Is.EqualTo("warpout"), $"{label} cmin warpout");

				// TemporalErasable uses retail WARPAWAY and YR OpenToppedWarpDistance=7
				var temp = rules.Actors["mtnk"].TraitInfo<TemporalErasableInfo>();
				Assert.That(temp.EraseEffectSequence, Is.EqualTo("warpaway"), $"{label} retail WarpAway sequence");
				Assert.That(temp.OpenToppedWarpDistance, Is.EqualTo(WDist.FromCells(7)), $"{label} retail OpenToppedWarpDistance=7");

				// WaterDrown suppresses dry-land death explosions on vehicles and Demolition Truck
				Assert.That(rules.Actors["mtnk"].TraitInfo<FireWarheadsOnDeathInfo>().ExcludedDeathTypes.Contains("WaterDrown"), Is.True);
				Assert.That(rules.Actors["dtruck"].TraitInfo<FireWarheadsOnDeathInfo>().ExcludedDeathTypes.Contains("WaterDrown"), Is.True);
			}

			// YR Chrono Miner dedicated voice set
			var yrCminVoices = yrRules.Voices["chronominervoice"];
			Assert.That(yrCminVoices.Voices.ContainsKey("Harvest"), Is.True, "YR ChronoMinerVoice must include Harvest lines");
			Assert.That(yrCminVoices.Voices.ContainsKey("Return"), Is.True, "YR ChronoMinerVoice must include Return lines");
		}

		[TestCase(TestName = "Building Depth Guard: isodepth.shp is 640x512 and all RA2/YR solid building footprints clear terrain depth")]
		public void Rules_AllBuildings_IsodepthNoTerrainClippingAndWithinBounds()
		{
			// 1. Verify mods/ra2/bits/isodepth.shp parses cleanly through ShpTDLoader with >= 640x512 V-ridge bounds
			var loader = new ShpTDLoader();
			using (var stream = ra2ModData.DefaultFileSystem.Open("isodepth.shp"))
			{
				Assert.That(loader.TryParseSprite(stream, "isodepth.shp", out var frames, out _), Is.True,
					"isodepth.shp must load cleanly through ShpTDLoader");
				Assert.That(frames.Length, Is.EqualTo(1));
				var frame = frames[0];
				Assert.That(frame.Size.Width, Is.GreaterThanOrEqualTo(640),
					"isodepth.shp width must cover wide asymmetric buildings (6x4, 2x6) with DepthSpriteOffset");
				Assert.That(frame.Size.Height, Is.GreaterThanOrEqualTo(512),
					"isodepth.shp height must cover tall landmark skyscrapers without atlas bleed");
				var mid = frame.Size.Width / 2;
				Assert.That(frame.Data[mid - 1], Is.EqualTo(0), "V-ridge center-left must be 0");
				Assert.That(frame.Data[mid], Is.EqualTo(0), "V-ridge center-right must be 0");
				Assert.That(frame.Data[mid + 20], Is.EqualTo(10), "V-ridge must slope +0.5 depth per horizontal pixel");
				Assert.That(frame.Data[mid - 21], Is.EqualTo(10), "V-ridge must slope symmetrically left");
			}

			// 2. Verify every isodepth.shp building across RA2 and YR has >= 0px depth margin across its solid footprint
			foreach (var (label, modData, rules) in new[] { ("RA2", ra2ModData, ra2Rules), ("YR", yrModData, yrRules) })
			{
				var seqNodes = MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Sequences, null)
					.ToDictionary(n => n.Key.ToLowerInvariant(), n => n.Value);

				var failures = new List<string>();
				var checkedCount = 0;

				foreach (var (actorName, actorInfo) in rules.Actors)
				{
					if (actorName.StartsWith('^') || actorName.EndsWith(".rubble", StringComparison.Ordinal)
						|| actorName.EndsWith(".colorpicker", StringComparison.Ordinal)
						|| actorName == "yaweap")
						continue;

					var building = actorInfo.TraitInfoOrDefault<BuildingInfo>();
					if (building == null)
						continue;

					var image = actorInfo.TraitInfoOrDefault<RenderSpritesInfo>()?.Image ?? actorName;
					if (!seqNodes.TryGetValue(image.ToLowerInvariant(), out var seqYaml))
						continue;

					var defaultsNode = seqYaml.NodeWithKeyOrDefault("Defaults")?.Value;
					var idleNode = seqYaml.NodeWithKeyOrDefault("idle")?.Value;
					var depthSprite = idleNode?.NodeWithKeyOrDefault("DepthSprite")?.Value.Value
						?? defaultsNode?.NodeWithKeyOrDefault("DepthSprite")?.Value.Value;
					if (depthSprite != "isodepth.shp")
						continue;

					checkedCount++;

					var offsetStr = idleNode?.NodeWithKeyOrDefault("Offset")?.Value.Value
						?? defaultsNode?.NodeWithKeyOrDefault("Offset")?.Value.Value ?? "0,0,0";
					var offParts = offsetStr.Split(',').Select(s => float.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
					var ox = offParts.Length > 0 ? offParts[0] : 0f;
					var oz = offParts.Length > 2 ? offParts[2] : 0f;

					var dsoStr = idleNode?.NodeWithKeyOrDefault("DepthSpriteOffset")?.Value.Value
						?? defaultsNode?.NodeWithKeyOrDefault("DepthSpriteOffset")?.Value.Value ?? "0,0";
					var dsoParts = dsoStr.Split(',').Select(s => float.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
					var dox = dsoParts.Length > 0 ? dsoParts[0] : 0f;

					var sxVertex = ox - dox;
					var w = building.Dimensions.X;
					var h = building.Dimensions.Y;

					var worstMargin = float.MaxValue;
					foreach (var (cell, cellType) in building.Footprint)
					{
						if (cellType != FootprintCellType.Occupied)
							continue;

						foreach (var (dx, dy) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
						{
							var gx = cell.X + dx - w * 0.5f;
							var gy = cell.Y + dy - h * 0.5f;
							var sx = (gx - gy) * 30f;
							var sy = (gx + gy) * 15f;
							var margin = oz - 0.5f * Math.Abs(sx - sxVertex) - sy;
							if (margin < worstMargin)
								worstMargin = margin;
						}
					}

					if (worstMargin < 0f)
						failures.Add($"{label} {actorName} ({w}x{h}, img={image}, Off.X={ox}, Off.Z={oz}, DSO.X={dox}): worstMargin={worstMargin:F1}px");
				}

				Assert.That(checkedCount, Is.GreaterThan(200), $"{label} should check all isodepth.shp structures");
				Assert.That(failures, Is.Empty, $"{label} buildings with terrain depth clipping:\n" + string.Join("\n", failures));
			}
		}

		[TestCase(TestName = "Chronosphere Sim: ChronoDelay locks attack/deploy/unload for 60 ticks while leaving units vulnerable, and spares transport cargo")]
		public void Sim_Chronosphere_ChronoDelayLocksActionsAndSparesTransportCargo()
		{
			using var sim = new ChronoSim(ra2ModData, ra2MapTemplateDir);

			var sphere = sim.Spawn("gacsph", sim.Allies, sim.Cell(3, 3));
			var srcCenter = sim.Cell(8, 8);
			var dstCenter = sim.Cell(14, 8);

			var tank = sim.Spawn("mtnk", sim.Allies, srcCenter);
			var ifv = sim.Spawn("fv", sim.Allies, srcCenter + new CVec(0, 1));
			var gi = sim.Spawn("e1", sim.Allies, srcCenter + new CVec(-2, 0));

			// Load GI into IFV before Chronoshift
			var cargo = ifv.Trait<Cargo>();
			sim.World.AddFrameEndTask(w =>
			{
				w.Remove(gi);
				cargo.Load(ifv, gi);
			});
			sim.Tick(2);
			Assert.That(cargo.PassengerCount, Is.EqualTo(1));

			// Place enemy tank adjacent to destination so we can verify tank cannot shoot while phasing in
			var enemy = sim.Spawn("htnk", sim.Soviets, dstCenter + new CVec(2, 0));
			var enemyHpBefore = enemy.Trait<IHealth>().HP;

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, dstCenter), false) { ExtraLocation = srcCenter },
				null);
			sim.Tick(2);

			// Also Chronoshift an MCV onto open ground (clear 4x4 footprint) to verify deploy lock during ChronoDelay
			var mcvSrc = sim.Cell(6, 18);
			var mcvDst = sim.Cell(14, 18);
			var mcv = sim.Spawn("amcv", sim.Allies, mcvSrc);
			Assert.That(mcv.Trait<Transforms>().CanDeploy(), Is.True, "MCV on open ground should be deployable before Chronoshift");
			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, mcvDst), false) { ExtraLocation = mcvSrc },
				null);
			sim.Tick(2);

			// Vehicles shifted; GI inside IFV survived
			Assert.That(tank.Location, Is.EqualTo(dstCenter));
			Assert.That(mcv.Location, Is.EqualTo(mcvDst));
			Assert.That(ifv.Location, Is.EqualTo(dstCenter + new CVec(0, 1)));
			Assert.That(cargo.PassengerCount, Is.EqualTo(1), "Chronosphere must spare infantry inside armored transports");
			Assert.That(gi.IsDead, Is.False);

			// During ChronoDelay (60 ticks), actions are locked: cannot move, shoot, deploy, or unload
			Assert.That(tank.AreActionsBlocked(), Is.True, "Shifted tank must be action-blocked during ChronoDelay");
			Assert.That(tank.Trait<Mobile>().IsTraitPaused, Is.True, "Shifted tank Mobile must be paused during ChronoDelay");
			Assert.That(mcv.Trait<Transforms>().CanDeploy(), Is.False, "Shifted MCV must not deploy during ChronoDelay");
			Assert.That(cargo.CanUnload(), Is.False, "Shifted IFV must not unload during ChronoDelay");

			// Phasing-in unit CANNOT attack, but CAN still take damage (retail parity)
			var tankAttack = tank.Trait<AttackTurreted>();
			tankAttack.DoAttack(tank, Target.FromActor(enemy));
			sim.Tick(5);
			Assert.That(enemy.Trait<IHealth>().HP, Is.EqualTo(enemyHpBefore), "Tank must not fire during ChronoDelay");

			var tankHpBefore = tank.Trait<IHealth>().HP;
			tank.InflictDamage(enemy, new Damage(50));
			Assert.That(tank.Trait<IHealth>().HP, Is.EqualTo(tankHpBefore - 50), "Unit in ChronoDelay must still take damage");

			// After 60 ticks, ChronoDelay expires cleanly
			sim.Tick(60);
			Assert.That(tank.AreActionsBlocked(), Is.False, "Tank must unlock after ChronoDelay expires");
			Assert.That(tank.Trait<Mobile>().IsTraitPaused, Is.False);
			Assert.That(mcv.Trait<Transforms>().CanDeploy(), Is.True, "MCV must be deployable once ChronoDelay expires");
			Assert.That(cargo.CanUnload(), Is.True, "IFV must be able to unload its surviving GI once ChronoDelay expires");
		}

		[TestCase(TestName = "Chronosphere Sim: Telefrags occupying units, Iron Curtained occupant kills arriver, and buildings nudge safely")]
		public void Sim_Chronosphere_TelefragIronCurtainAndBuildingNudge()
		{
			using var sim = new ChronoSim(ra2ModData, ra2MapTemplateDir);

			var sphere = sim.Spawn("gacsph", sim.Allies, sim.Cell(3, 3));

			// 1. Telefrag non-invulnerable enemy tank on destination cell
			var src1 = sim.Cell(8, 6);
			var dst1 = sim.Cell(14, 6);
			var alliedTank = sim.Spawn("mtnk", sim.Allies, src1);
			var victimTank = sim.Spawn("htnk", sim.Soviets, dst1);

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, dst1), false) { ExtraLocation = src1 },
				null);
			sim.Tick(2);

			Assert.That(victimTank.IsDead || victimTank.Disposed, Is.True, "Occupying enemy tank must be telefragged");
			Assert.That(alliedTank.IsDead, Is.False, "Chronoshifted tank must survive telefragging a normal unit");
			Assert.That(alliedTank.Location, Is.EqualTo(dst1));

			// 2. Chronoshifting a normal tank onto an Iron Curtained enemy tank destroys the arriving tank instead
			var src2 = sim.Cell(8, 12);
			var dst2 = sim.Cell(14, 12);
			var arriver = sim.Spawn("mtnk", sim.Allies, src2);
			var icBlocker = sim.Spawn("htnk", sim.Soviets, dst2);
			var icTok = icBlocker.GrantCondition("invulnerability");
			sim.Tick(1);

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, dst2), false) { ExtraLocation = src2 },
				null);
			sim.Tick(2);

			Assert.That(icBlocker.IsDead, Is.False, "Iron Curtained occupant must survive");
			Assert.That(arriver.IsDead || arriver.Disposed, Is.True, "Non-invulnerable unit arriving onto an Iron Curtained unit must die");
			icBlocker.RevokeCondition(icTok);

			// 3. Chronoshifting onto a Building with adjacent free land nudges to nearby passable cell
			var src3 = sim.Cell(8, 18);
			var dst3 = sim.Cell(14, 18);
			var nudgedTank = sim.Spawn("mtnk", sim.Allies, src3);
			var building = sim.Spawn("gapowr", sim.Soviets, dst3);

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, dst3), false) { ExtraLocation = src3 },
				null);
			sim.Tick(2);

			Assert.That(building.IsDead, Is.False, "Building must not be telefragged");
			Assert.That(nudgedTank.IsDead, Is.False, "Tank shifted onto a building with free adjacent space should nudge cleanly");
			Assert.That(nudgedTank.Location, Is.Not.EqualTo(src3), "Nudged tank must leave source cell");
			Assert.That((nudgedTank.Location - dst3).Length, Is.LessThanOrEqualTo(2), "Nudged tank must land adjacent to destination");
		}

		[TestCase(TestName = "Chronosphere Sim: Drowns Iron Curtained tanks & Demo Trucks silently, "
			+ "sinks loaded cargo, kills Dolphins/Squids, spares Amphibious Transport")]
		public void Sim_Chronosphere_WaterDrownIronCurtainDemoTruckAndSeaCreatures()
		{
			using var sim = new ChronoSim(ra2ModData, ra2MapTemplateDir);

			var sphere = sim.Spawn("gacsph", sim.Allies, sim.Cell(3, 3));

			// Water band starts at X >= 20 in ChronoSim map
			var landSrc = sim.Cell(8, 10);
			var waterDst = sim.Cell(23, 10);

			// 1. Iron Curtained Apocalypse Tank + Demolition Truck + bystander + Amphibious Transport
			var icApoc = sim.Spawn("apoc", sim.Soviets, landSrc);
			var dtruck = sim.Spawn("dtruck", sim.Soviets, landSrc + new CVec(1, 0));
			var lcrf = sim.Spawn("lcrf", sim.Allies, landSrc + new CVec(0, 1));
			var bystander = sim.Spawn("mtnk", sim.Allies, landSrc + new CVec(3, 0));
			var bystanderHpBefore = bystander.Trait<IHealth>().HP;

			// Also verify loaded IFV drowns its cargo when shifted into water
			var loadedIfv = sim.Spawn("fv", sim.Soviets, landSrc + new CVec(-1, 0));
			var passenger = sim.Spawn("e2", sim.Soviets, landSrc + new CVec(-3, 0));
			var ifvCargo = loadedIfv.Trait<Cargo>();
			sim.World.AddFrameEndTask(w =>
			{
				w.Remove(passenger);
				ifvCargo.Load(loadedIfv, passenger);
			});
			icApoc.GrantCondition("invulnerability");
			sim.Tick(2);

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, waterDst), false) { ExtraLocation = landSrc },
				null);
			sim.Tick(3);

			Assert.That(icApoc.IsDead || icApoc.Disposed, Is.True, "Iron Curtained Apocalypse Tank Chronoshifted into Water must sink and die");
			Assert.That(dtruck.IsDead || dtruck.Disposed, Is.True, "Demolition Truck Chronoshifted into Water must sink and die");
			Assert.That(bystander.Trait<IHealth>().HP, Is.EqualTo(bystanderHpBefore),
				"Drowning a Demolition Truck in water must NOT detonate its nuclear bomb at the source");
			Assert.That(loadedIfv.IsDead || loadedIfv.Disposed, Is.True, "Loaded IFV shifted into Water must sink");
			Assert.That(passenger.IsDead || passenger.Disposed, Is.True, "Infantry inside a drowned transport must die with it");
			Assert.That(lcrf.IsDead, Is.False, "Amphibious Transport shifted into Water must survive");
			Assert.That(lcrf.Location, Is.EqualTo(waterDst + new CVec(0, 1)));

			// 2. Dolphins and Giant Squids die immediately when Chronoshifted; Dreadnought shifted onto dry land dies
			var seaSrc = sim.Cell(23, 18);
			var landDst = sim.Cell(8, 18);
			var dlph = sim.Spawn("dlph", sim.Allies, seaSrc);
			var sqd = sim.Spawn("sqd", sim.Soviets, seaSrc + new CVec(1, 0));
			var dred = sim.Spawn("dred", sim.Soviets, seaSrc + new CVec(0, 1));
			sim.Tick(1);

			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, landDst), false) { ExtraLocation = seaSrc },
				null);
			sim.Tick(3);

			Assert.That(dlph.IsDead || dlph.Disposed, Is.True, "Organic Dolphin must die on Chronoshift");
			Assert.That(sqd.IsDead || sqd.Disposed, Is.True, "Organic Giant Squid must die on Chronoshift");
			Assert.That(dred.IsDead || dred.Disposed, Is.True, "Dreadnought Chronoshifted onto dry land must be destroyed");
		}

		[TestCase(TestName = "Chrono Units Sim: Retail delay formula, MoveToShroud=no, Chrono Commando C4 waits for phase-in, and Chrono Miner ejects Terror Drone")]
		public void Sim_ChronoUnits_DelayFormulaShroudC4AndChronoMinerParasiteEject()
		{
			using var sim = new ChronoSim(ra2ModData, ra2MapTemplateDir, exploreAll: false);
			sim.Allies.Shroud.ResetExploration();

			var start = sim.Cell(6, 10);
			var cleg = sim.Spawn("cleg", sim.Allies, start);
			var chrono = cleg.Trait<ChronoTeleport>();
			sim.Tick(2);

			// 1. Exact retail formula: max(16, distCells * 256 / 48)
			Assert.That(chrono.ComputePhaseDelay(start, start + new CVec(1, 0)), Is.EqualTo(16), "1-cell jump clamps to ChronoMinimumDelay=16");
			Assert.That(chrono.ComputePhaseDelay(start, start + new CVec(6, 0)), Is.EqualTo(32), "6-cell jump = 6*256/48 = 32 ticks");
			Assert.That(chrono.ComputePhaseDelay(start, start + new CVec(24, 0)), Is.EqualTo(128), "24-cell jump = 24*256/48 = 128 ticks");

			// 2. MoveToShroud=no: ordering Move into unexplored shroud does NOT walk or teleport
			var shroudedCell = sim.Cell(18, 22);
			Assert.That(sim.Allies.Shroud.IsExplored(shroudedCell), Is.False);
			((IResolveOrder)chrono).ResolveOrder(cleg, new Order("Move", cleg, Target.FromCell(sim.World, shroudedCell), false));
			sim.Tick(15);
			Assert.That(cleg.Location, Is.EqualTo(start), "Chrono Legionnaire must not walk or teleport into unexplored shroud");

			// 3. Chrono Commando C4 order: teleports adjacent, waits through phase-in, then demolishes building
			sim.Allies.Shroud.Disabled = true;
			var ccomand = sim.Spawn("ccomand", sim.Allies, sim.Cell(6, 16));
			var enemyPower = sim.Spawn("napowr", sim.Soviets, sim.Cell(14, 16));
			sim.Tick(1);

			var c4Order = new Order("C4", ccomand, Target.FromActor(enemyPower), false);
			ChronoSim.IssueOrder(c4Order);
			sim.Tick(3);

			var ccomChrono = ccomand.Trait<ChronoTeleport>();
			Assert.That((ccomand.Location - enemyPower.Location).Length, Is.LessThanOrEqualTo(3),
				"Chrono Commando must blink adjacent to C4 target");
			Assert.That(ccomChrono.IsPhasing, Is.True, "Chrono Commando must enter phase-in delay after blinking");
			Assert.That(enemyPower.IsDead, Is.False, "Chrono Commando must NOT demolish building while phasing in");

			// Wait for phase-in + enter + C4 detonation delay
			sim.Tick(150);
			Assert.That(enemyPower.IsDead || enemyPower.Disposed, Is.True,
				"Chrono Commando must complete C4 demolition after phase-in delay expires");

			// 4. Chrono Miner teleporting back to refinery ejects an attached Terror Drone alive at the ore field
			var refinery = sim.Spawn("garefn", sim.Allies, sim.Cell(6, 4));
			var cmin = sim.Spawn("cmin", sim.Allies, sim.Cell(14, 4));
			var drone = sim.Spawn("dron", sim.Soviets, sim.Cell(15, 4));
			sim.Tick(1);

			var parasiteable = cmin.Trait<Parasiteable>();
			var attached = parasiteable.AttachParasite(
				drone, "TerrorDrone", 10, 25, 80, false, true, default, null, null, null, null, null, null, null);
			Assert.That(attached, Is.True);
			sim.Tick(2);
			Assert.That(parasiteable.IsParasitized, Is.True);
			Assert.That(drone.IsInWorld, Is.False);

			var dockCell = sim.Cell(9, 5);
			cmin.QueueActivity(false, new ChronoResourceTeleport(dockCell, cmin.Info.TraitInfo<ChronoResourceDeliveryInfo>(), refinery));
			sim.Tick(3);

			Assert.That(cmin.Location, Is.EqualTo(dockCell), "Chrono Miner must teleport to refinery dock");
			Assert.That(parasiteable.IsParasitized, Is.False, "Chrono Miner must no longer be parasitized after teleporting");
			Assert.That(drone.IsDead, Is.False, "Ejected Terror Drone must survive at the ore field (retail ExitUnit parity)");
			Assert.That(drone.IsInWorld, Is.True, "Ejected Terror Drone must re-enter the world at the ore field");
			Assert.That((drone.Location - sim.Cell(14, 4)).Length, Is.LessThanOrEqualTo(4),
				"Ejected Terror Drone must emerge near the ore field where the Chrono Miner warped out");
		}

		[TestCase(TestName = "Temporal Sim: Frees Mind Control immediately, breaks on teleport/switch, "
			+ "enforces Battle Fortress OpenToppedWarpDistance=7, and liberates Slave Miner slaves")]
		public void Sim_TemporalErasable_MindControlReleaseImmediateBreakOpenToppedAndSlaves()
		{
			using var sim = new ChronoSim(yrModData, yrMapTemplateDir);

			// 1. Freezing a Mind Controller (Yuri) immediately releases its controlled victim
			var yuri = sim.Spawn("yuri", sim.Yuri, sim.Cell(12, 8));
			var alliedTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(12, 10));

			var mc = alliedTank.Trait<MindControllable>();
			var yuriMc = yuri.Trait<MindController>();
			var yuriPrimary = yuri.TraitsImplementing<Armament>().First(a => a.Info.Name == "primary");
			((INotifyAttack)yuriMc).Attacking(yuri, Target.FromActor(alliedTank), yuriPrimary, null);
			sim.Tick(1);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Yuri), "Yuri should mind-control the Allied tank");

			var cleg = sim.Spawn("cleg", sim.Allies, sim.Cell(10, 8));
			var rifle = sim.World.Map.Rules.Weapons["neutronrifle"];
			rifle.Impact(Target.FromActor(yuri), cleg);
			sim.Tick(1);

			Assert.That(yuri.Trait<TemporalErasable>().IsFrozen, Is.True);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Allies),
				"Temporally freezing a mind controller must IMMEDIATELY release its mind-controlled slaves");
			Assert.That(mc.Master, Is.Null);

			// 2. Switching target or teleporting away IMMEDIATELY breaks the old temporal beam (no 25-tick linger)
			var tankB = sim.Spawn("ltnk", sim.Yuri, sim.Cell(10, 11));
			rifle.Impact(Target.FromActor(tankB), cleg);
			Assert.That(yuri.Trait<TemporalErasable>().IsFrozen, Is.False,
				"Switching temporal target must immediately unfreeze previous target");
			Assert.That(tankB.Trait<TemporalErasable>().IsFrozen, Is.True);

			Assert.That(cleg.Trait<ChronoTeleport>().TryTeleportTo(cleg, sim.Cell(6, 11)), Is.True);
			Assert.That(tankB.Trait<TemporalErasable>().IsFrozen, Is.False,
				"Teleporting away must immediately release active temporal beam");

			// 3. Battle Fortress OpenToppedWarpDistance=7: Chronoshifting the Battle Fortress away immediately breaks lock
			var bf = sim.Spawn("bfrt", sim.Allies, sim.Cell(8, 16));
			var passengerCleg = sim.Spawn("cleg", sim.Allies, sim.Cell(7, 16));
			var bfTarget = sim.Spawn("ltnk", sim.Yuri, sim.Cell(11, 16));
			var bfCargo = bf.Trait<Cargo>();
			sim.World.AddFrameEndTask(w =>
			{
				w.Remove(passengerCleg);
				bfCargo.Load(bf, passengerCleg);
			});
			sim.Tick(2);

			rifle.Impact(Target.FromActor(bfTarget), passengerCleg);
			sim.Tick(1);
			Assert.That(bfTarget.Trait<TemporalErasable>().IsFrozen, Is.True,
				"Chrono Legionnaire inside Battle Fortress must freeze nearby target");

			// Chronoshift Battle Fortress 12 cells away (> OpenToppedWarpDistance 7)
			var sphere = sim.Spawn("gacsph", sim.Allies, sim.Cell(3, 3));
			sphere.Trait<RA2ChronoshiftPower>().Activate(
				sphere,
				new Order("Chronoshift", sphere, Target.FromCell(sim.World, sim.Cell(8, 28)), false) { ExtraLocation = bf.Location },
				null);
			sim.Tick(3);
			Assert.That(bfTarget.Trait<TemporalErasable>().IsFrozen, Is.False,
				"Moving Battle Fortress beyond OpenToppedWarpDistance (7 cells) must immediately break passenger temporal beam");

			// 4. Erasing a deployed Slave Miner liberates its active Slaves to the erasing player's faction
			var slaveMiner = sim.Spawn("yarefn", sim.Yuri, sim.Cell(14, 22));
			var eraser = sim.Spawn("cleg", sim.Allies, sim.Cell(12, 22));
			sim.Tick(4);
			var slaves = slaveMiner.Trait<SlaveMiner>().Slaves.ToArray();
			Assert.That(slaves.Length, Is.GreaterThan(0), "Deployed Slave Miner should have active slaves");

			var smTemporal = slaveMiner.Trait<TemporalErasable>();
			var perTick = Math.Max(1, smTemporal.MaxWarp / 10 + 1);
			for (var t = 0; t < 30 && !slaveMiner.Disposed; t++)
			{
				smTemporal.ApplyTemporalBeam(eraser, perTick, 10);
				sim.Tick(1);
			}

			Assert.That(slaveMiner.Disposed, Is.True, "Slave Miner must be temporally erased");
			Assert.That(slaves.Any(s => !s.IsDead && !s.Disposed && s.Owner == sim.Allies), Is.True,
				"Temporally erasing a Slave Miner must liberate its active Slaves to the erasing player");
		}

		sealed class ChronoSim : IDisposable
		{
			const string HeadlessPlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: america
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: america
	Enemies: Multi1, Multi2
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: russia
	Enemies: Multi0, Multi2
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: yuri
	Enemies: Multi0, Multi1
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public readonly World World;
			public readonly Player Neutral;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public ChronoSim(ModData modData, string mapTemplateDir, bool exploreAll = true)
			{
				Game.ModData = modData;

				var map = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(map.InvalidCustomRules, Is.False,
					$"Chrono parity test map custom rules failed to load: {map.InvalidCustomRulesException}");
				var isYr = modData.Manifest.Id == "yr";

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField?.GetValue(null);
				GameOrderManagerField?.SetValue(null, orderManager);

				var settings = orderManager.LobbyInfo;
				settings.GlobalSettings.Map = map.Uid;
				settings.GlobalSettings.RandomSeed = 918273;
				var exploreVal = exploreAll ? "True" : "False";
				var fogVal = exploreAll ? "False" : "True";
				settings.GlobalSettings.LobbyOptions["exploreshroud"] = new Session.LobbyOptionState { Value = exploreVal, PreferredValue = exploreVal };
				settings.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = fogVal, PreferredValue = fogVal };

				settings.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				var factions = new[] { "america", "russia", isYr ? "yuri" : "korea" };
				var names = new[] { "Allies", "Soviets", "Yuri" };
				var colors = new[] { Color.Blue, Color.Red, Color.Purple };
				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					settings.Slots[slotName] = new Session.Slot { PlayerReference = slotName };
					settings.Clients.Add(new Session.Client
					{
						Index = i + 2,
						Slot = slotName,
						Name = names[i],
						Faction = factions[i],
						Color = colors[i],
						Team = i + 1
					});
				}

				World = new World(map, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Yuri = World.Players.First(p => p.InternalName == "Multi2");

				if (exploreAll)
				{
					Allies.Shroud.ExploreAll();
					Soviets.Shroud.ExploreAll();
					Yuri.Shroud.ExploreAll();
				}

				Tick(2);
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos cell)
			{
				var headlessType = actorType + ".headless";
				var resolvedType = World.Map.Rules.Actors.ContainsKey(headlessType) ? headlessType : actorType;
				var actor = World.CreateActor(resolvedType,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public static void IssueOrder(Order order)
			{
				foreach (var t in order.Subject.TraitsImplementing<IResolveOrder>())
					t.ResolveOrder(order.Subject, order);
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

			static TerrainTile FindTerrainTile(ITerrainInfo terrainInfo, string terrainTypeName)
			{
				var targetIndex = terrainInfo.GetTerrainIndex(terrainTypeName);
				for (ushort templateId = 0; templateId < 4096; templateId++)
				{
					var tile = new TerrainTile(templateId, 0);
					if (terrainInfo.TryGetTerrainInfo(tile, out var info) && info.TerrainType == targetIndex)
						return tile;
				}

				return terrainInfo.DefaultTerrainTile;
			}

			public static string CreateMapTemplate(ModData modData, string tilesetName)
			{
				var dir = Path.Combine(Path.GetTempPath(), "nura2-chrono-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var tileset = modData.DefaultTerrainInfo[tilesetName];
				var clearTile = FindTerrainTile(tileset, "Clear");
				var waterTile = FindTerrainTile(tileset, "Water");

				var map = new Map(modData, tileset, new Size(32, 32))
				{
					Title = "Chrono Parity Sim",
					Author = "nuRA2 Test",
					Visibility = MapVisibility.Lobby,
					RequiresMod = modData.Manifest.Id
				};
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				for (var y = 0; y < 32; y++)
				{
					for (var x = 0; x < 32; x++)
					{
						var mpos = new MPos(x, y);
						map.Tiles[mpos] = x >= 20 ? waterTile : clearTile;
					}
				}

				var isYr = modData.Manifest.Id == "yr";
				var playersYaml = isYr
					? HeadlessPlayersYaml
					: HeadlessPlayersYaml.Replace("Faction: yuri", "Faction: korea");
				map.PlayerDefinitions = MiniYaml.FromString(playersYaml, "chrono-test-players").ToList();
				map.ActorDefinitions = MiniYaml.FromString(@"
Actor0: mpspawn
	Owner: Neutral
	Location: 4,4
Actor1: mpspawn
	Owner: Neutral
	Location: 16,4
Actor2: mpspawn
	Owner: Neutral
	Location: 12,24
", "chrono-test-actors").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));

				var mapDir = Path.Combine(dir, "testmap");
				map.Save(new Folder(mapDir));
				return mapDir;
			}

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData)
			{
				var nodes = new List<MiniYamlNode>
				{
					new("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])),
					new("^GainsExperience", new MiniYaml("",
					[
						new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
					]))
				};

				var worldTraitsToStrip = new HashSet<string>
				{
					"TerrainRenderer", "ResourceRenderer", "ShroudRenderer", "VoxelCache", "ModelRenderer",
					"TerrainGeometryOverlay", "DebugVisualizations", "WarheadDebugOverlay", "CustomTerrainDebugOverlay",
					"PathFinderOverlay", "HierarchicalPathFinderOverlay", "ColorPickerManager", "OrderEffects",
					"LoadWidgetAtGameStart", "StartGameNotification", "ObjectivesPanel", "MusicPlaylist",
					"RA2SmudgeLayer", "CrateSpawner", "RA2SpawnStartingUnits", "SpawnMapActors"
				};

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

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "RA2SuperweaponBotModule", "ForfeitBotModule"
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

				var rules = modData.DefaultRules;
				var aliasedParents = new HashSet<string> { "ccomand", "amcv", "yuri", "dred", "lcrf" };
				var actorsToStrip = new[]
				{
					"mpspawn",
					"gacsph", "gapowr", "napowr", "garefn", "yarefn",
					"mtnk", "htnk", "apoc", "amcv", "fv", "dtruck", "cmin", "dron", "bfrt", "ltnk",
					"lcrf", "dlph", "sqd", "dred",
					"e1", "e2", "cleg", "ccomand", "yuri", "slav"
				};

				foreach (var actorKey in actorsToStrip)
				{
					if (!rules.Actors.TryGetValue(actorKey, out var ai))
						continue;

					var removals = new List<MiniYamlNode>();
					var isAlias = aliasedParents.Contains(actorKey);
					if (isAlias)
						removals.Add(new MiniYamlNode("Inherits", actorKey));
					var keys = new HashSet<string>();
					foreach (var ti in ai.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
						if (!keys.Add(key))
							continue;

						if (typeName == "RenderDebugState")
							continue;

						if (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "LeavesTrails" or "QuantizeFacingsFromSequence" or "FootprintPlaceBuildingPreview"
								or "ActorPreviewPlaceBuildingPreview" or "SoundOnDamageTransition" or "DeathSounds"
								or "VoiceAnnouncement" or "Voiced" or "AmbientSound" or "ShakeOnDeath" or "SinksOnDeath"
								or "SpawnActorOnDeath" or "Refinery")
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
							if (typeName == "QuantizeFacingsFromSequence")
								removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
						}
						else if (typeName == "ChronoshiftableWithSpriteEffect")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("Image", ""),
								new MiniYamlNode("ChronoshiftSound", "")
							])));
						}
						else if (typeName == "ChronoTeleport")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectImage", ""),
								new MiniYamlNode("TeleportSound", "")
							])));
						}
						else if (typeName == "ChronoResourceDelivery")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("Image", ""),
								new MiniYamlNode("WarpInSound", ""),
								new MiniYamlNode("WarpOutSound", "")
							])));
						}
						else if (typeName == "TemporalErasable")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EraseEffectImage", ""),
								new MiniYamlNode("EraseSound", "")
							])));
						}
						else if (typeName == "RA2ChronoshiftPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectImage", ""),
								new MiniYamlNode("WaterSplashImage", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "AttackGarrison")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("", [new MiniYamlNode("MuzzleImage", "")])));
						}
						else if (typeName is "NukePower" or "WeatherControlSupportPower" or "IronCurtainPower"
							or "PsychicDominatorPower" or "GeneticMutatorPower" or "ForceShieldPower"
							or "ParatroopersPower" or "AirstrikePower" or "SpawnActorPower")
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
						}
					}

					if (removals.Count > 0)
						nodes.Add(new MiniYamlNode(isAlias ? actorKey + ".headless" : actorKey, new MiniYaml("", removals)));
				}

				return nodes;
			}

			static List<MiniYamlNode> BuildHeadlessWeapons(ModData modData)
			{
				var overridesByWeapon = new Dictionary<string, Dictionary<string, MiniYamlNode>>();
				foreach (var weaponFile in modData.Manifest.Weapons)
				{
					foreach (var rawWeapon in MiniYaml.FromStream(modData.DefaultFileSystem.Open(weaponFile), weaponFile))
					{
						foreach (var child in rawWeapon.Value.Nodes)
						{
							if (child.Key == "Projectile")
							{
								var projOverrides = new List<MiniYamlNode>();
								foreach (var prop in child.Value.Nodes)
								{
									if (prop.Key is "Image" or "TrailImage")
										projOverrides.Add(new MiniYamlNode("-" + prop.Key, ""));
									else if (prop.Key == "ContrailLength")
										projOverrides.Add(new MiniYamlNode("ContrailLength", "0"));
								}

								if (projOverrides.Count > 0)
								{
									if (!overridesByWeapon.TryGetValue(rawWeapon.Key, out var map))
										overridesByWeapon[rawWeapon.Key] = map = [];

									map["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml(child.Value.Value, projOverrides));
								}
							}
						}
					}
				}

				foreach (var weaponNode in MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Weapons, null))
				{
					if (weaponNode.Key.StartsWith('^'))
						continue;

					foreach (var child in weaponNode.Value.Nodes)
					{
						if (!child.Key.StartsWith("Warhead", StringComparison.Ordinal))
							continue;

						if (child.Value.Value == "CreateEffect")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];

							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml("CreateEffect",
							[
								new MiniYamlNode("ValidTargets", "HeadlessSkip"),
								new MiniYamlNode("ValidRelationships", "None")
							]));
						}
					}
				}

				var nodes = new List<MiniYamlNode>();
				foreach (var kv in overridesByWeapon)
					nodes.Add(new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value.Values.ToList())));

				return nodes;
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

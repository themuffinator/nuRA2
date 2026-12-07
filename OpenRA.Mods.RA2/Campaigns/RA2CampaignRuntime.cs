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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Maps;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Campaigns
{
	[TraitLocation(SystemActors.World)]
	[Desc("Executes retail Westwood Red Alert 2 and Yuri's Revenge campaign triggers, events, actions, " +
		"tags, celltags, teams, taskforces, scripts, AI triggers, EVA cues, radar movies, and timers.")]
	public sealed class RA2CampaignRuntimeInfo : TraitInfo, Requires<SpawnMapActorsInfo>
	{
		public readonly string MissionFilename = "";
		public readonly string NextMissionFilename = "";
		public readonly string PreferredMoviePrefix = "";
		public readonly bool IsYurisRevenge = false;
		public readonly bool IsCooperative = false;
		public readonly bool FreeRadar = false;
		public readonly string WinMovie = "";
		public readonly string LoseMovie = "";
		public readonly string PostScoreMovie = "";
		public readonly string Theme = "";

		public override object Create(ActorInitializer init)
		{
			return new RA2CampaignRuntime(init.Self, this);
		}
	}

	sealed class CampaignTriggerState
	{
		public readonly CampaignTriggerDef Def;
		public readonly string OwnerHouseName;
		public bool Enabled;
		public bool Destroyed;
		public int OccuredEventsMask;
		public int TimerStartTick;
		public int RandomDelayTicks;
		public bool FiredOnce;

		public CampaignTriggerState(CampaignTriggerDef def, string ownerHouseName, bool enabled, int startTick, int randomDelayTicks)
		{
			Def = def;
			OwnerHouseName = ownerHouseName;
			Enabled = enabled;
			TimerStartTick = startTick;
			RandomDelayTicks = randomDelayTicks;
		}
	}

	sealed class CampaignTagState
	{
		public readonly CampaignTagDef Def;
		public readonly List<Actor> AttachedActors = [];
		public readonly HashSet<uint> SatisfiedActorIds = [];
		public readonly List<CPos> AttachedCells = [];
		public bool Destroyed;

		public CampaignTagState(CampaignTagDef def)
		{
			Def = def;
		}
	}

	public readonly record struct CampaignMovieRequest(string MoviePath, bool Fullscreen, bool PauseGame);

	public sealed class RA2CampaignRuntime : ITick, IWorldLoaded, IResolveOrder, INotifyInfiltrated, ISync, INotifyActorDisposing
	{
		public const string SelectActorOrderName = "CampaignActorSelected";

		readonly World world;
		public readonly RA2CampaignRuntimeInfo Info;

		RA2CampaignRetailTables tables;
		CampaignMissionData data;
		RA2CampaignTeamManager teamManager;
		WorldRenderer worldRenderer;
		Player humanPlayer;

		readonly Dictionary<string, Player> playersByName = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, CampaignTriggerState> triggers = new(StringComparer.OrdinalIgnoreCase);
		readonly List<CampaignTriggerState> orderedTriggers = [];
		readonly Dictionary<string, CampaignTagState> tags = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, List<CampaignTagState>> tagsByTriggerId = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<uint, string> actorTagMap = [];
		readonly Dictionary<uint, int> actorGroupMap = [];
		readonly Dictionary<uint, int> actorLastHp = [];
		readonly Dictionary<uint, int> actorMaxHp = [];
		readonly HashSet<uint> actorDamagedOnce = [];
		readonly HashSet<uint> actorDamagedByPlayer = [];
		readonly HashSet<uint> actorDiscovered = [];
		readonly HashSet<uint> actorSelectedByPlayer = [];
		readonly HashSet<uint> actorInfiltrated = [];
		readonly HashSet<CPos> cellTagDiscovered = [];
		readonly Dictionary<CPos, HashSet<string>> cellTagEnteredHouses = [];
		readonly Dictionary<int, bool> localVars = [];
		readonly Dictionary<int, bool> globalVars = [];
		readonly Dictionary<string, HashSet<string>> builtActorsByHouse = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> destroyedBuildingsCount = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> destroyedUnitsCount = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, bool> houseDiscovered = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> existingObjectiveTexts = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<int, ISound> loopingWaypointSounds = [];
		readonly Dictionary<uint, int> flashingActorTicks = [];
		readonly Queue<CampaignMovieRequest> movieQueue = new();
		string pendingThemeDuringVideo;

		// Presentation & HUD state (read by RA2CampaignHudLogic and RA2RadarDisplayLogic)
		public bool IsLoaded => data != null;
		public RA2CampaignDifficulty Difficulty { get; private set; } = RA2CampaignDifficulty.Normal;
		public bool HasFreeRadar { get; private set; }
		public bool MissionTimerActive { get; private set; }
		public int MissionTimerTicks { get; private set; }
		public string MissionTimerLabel { get; private set; } = "";
		public string ActiveBannerText { get; private set; } = "";
		public int ActiveBannerTicks { get; private set; }
		public string ActiveSubtitleText { get; private set; } = "";
		public int ActiveSubtitleTicks { get; private set; }
		public bool InputLocked { get; private set; }
		public int InputLockRemainingTicks { get; private set; }
		public int ScreenFlashTicks { get; private set; }
		public Color ScreenFlashColor { get; private set; } = Color.White;
		public bool MissionEnded { get; private set; }
		public bool AllowWinTriggered { get; private set; }
		public bool IsVideoPlaying { get; private set; }
		public int ActiveTriggerCount => orderedTriggers.Count(t => t.Enabled && !t.Destroyed);
		public int TotalTriggerCount => orderedTriggers.Count;
		public int FiredTriggerCount { get; private set; }

		[VerifySync]
		public int SimulationTick { get; private set; }

		[VerifySync]
		public int SyncStateHash => localVars.Count ^ (MissionTimerTicks << 4) ^ (FiredTriggerCount << 12);

		bool initialized;
		bool disposed;
		WPos? cameraPanTarget;
		int cameraPanSpeed;
		bool cameraJumpPending;
		WPos cameraJumpPos;

		public RA2CampaignRuntime(Actor self, RA2CampaignRuntimeInfo info)
		{
			world = self.World;
			Info = info;
			HasFreeRadar = info.FreeRadar;
		}

		public bool TryDequeueMovie(out CampaignMovieRequest request)
		{
			if (movieQueue.Count > 0)
			{
				request = movieQueue.Dequeue();
				return true;
			}

			request = default;
			return false;
		}

		public bool TryDequeueRadarMovie(out string moviePath)
		{
			if (TryDequeueMovie(out var request))
			{
				moviePath = request.MoviePath;
				return true;
			}

			moviePath = null;
			return false;
		}

		public void NotifyVideoStarted()
		{
			IsVideoPlaying = true;
		}

		public bool NotifyVideoFinishedAndConsumePendingTheme(out string themeName)
		{
			IsVideoPlaying = false;
			if (!string.IsNullOrEmpty(pendingThemeDuringVideo))
			{
				themeName = pendingThemeDuringVideo;
				pendingThemeDuringVideo = null;
				return true;
			}

			themeName = null;
			return false;
		}

		public bool IsActorFlashing(Actor a)
		{
			return a != null && flashingActorTicks.TryGetValue(a.ActorID, out var remaining) && remaining > 0;
		}

		public void ForceUnlockInput()
		{
			InputLocked = false;
			InputLockRemainingTicks = 0;
		}

		public bool MatchesDifficulty(bool easy, bool normal, bool hard)
		{
			return Difficulty switch
			{
				RA2CampaignDifficulty.Easy => easy,
				RA2CampaignDifficulty.Hard => hard,
				_ => normal
			};
		}

		public Player FindPlayer(string houseName)
		{
			if (string.IsNullOrEmpty(houseName))
				return null;

			return playersByName.TryGetValue(houseName, out var p) ? p : null;
		}

		public int GetActorGroup(Actor a)
		{
			return a != null && actorGroupMap.TryGetValue(a.ActorID, out var g) ? g : -1;
		}

		public void AttachTag(Actor actor, string tagId)
		{
			if (actor == null || string.IsNullOrEmpty(tagId))
				return;

			if (!tags.TryGetValue(tagId, out var tagState))
				return;

			actorTagMap[actor.ActorID] = tagId;
			if (!tagState.AttachedActors.Contains(actor))
				tagState.AttachedActors.Add(actor);
		}

		public void SetLocalVariable(int index, bool value)
		{
			localVars[index] = value;
		}

		public bool GetLocalVariable(int index)
		{
			return localVars.TryGetValue(index, out var v) && v;
		}

		public void SetGlobalVariable(int index, bool value)
		{
			globalVars[index] = value;
		}

		public bool GetGlobalVariable(int index)
		{
			return globalVars.TryGetValue(index, out var v) && v;
		}

		public bool IsActorTagged(Actor actor)
		{
			return actor != null && actorTagMap.ContainsKey(actor.ActorID);
		}

		public void NotifyActorInfiltrated(Actor target)
		{
			if (target != null && !target.Disposed)
				actorInfiltrated.Add(target.ActorID);
		}

		void INotifyInfiltrated.Infiltrated(Actor selfActor, Actor infiltrator, BitSet<TargetableType> types)
		{
			NotifyActorInfiltrated(selfActor);
		}

		public void FlashActor(Actor actor, int ticks)
		{
			if (actor == null || actor.IsDead)
				return;

			var duration = Math.Clamp(ticks, 15, 300);
			if (!flashingActorTicks.TryGetValue(actor.ActorID, out var cur) || duration > cur)
				flashingActorTicks[actor.ActorID] = duration;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			worldRenderer = wr;
			Difficulty = RA2CampaignCatalog.ParseDifficulty(
				w.LobbyInfo.GlobalSettings.OptionOrDefault("difficulty", "normal"));

			foreach (var p in w.Players)
				playersByName[p.InternalName] = p;

			humanPlayer = w.LocalPlayer ?? w.Players.FirstOrDefault(p => p.Playable && !p.IsBot && !p.NonCombatant)
				?? w.Players.FirstOrDefault(p => p.Playable && !p.NonCombatant);

			tables = RA2CampaignRetailTables.GetOrLoad(w.Map.Rules.Actors.Count > 0 ? Game.ModData : null, Info.IsYurisRevenge);

			if (!TryLoadCampaignFiles(w))
				return;

			HasFreeRadar = Info.FreeRadar || data.Basic.FreeRadar;

			// Initialize local variables
			foreach (var v in data.Variables)
				localVars[v.Index] = v.InitialValue;

			// Create Team/Script/AI Trigger manager before initializing houses so high-IQ production can register
			teamManager = new RA2CampaignTeamManager(this, w, data, tables);

			// Initialize starting credits, tech levels, and AI houses
			InitializeHouses();

			// Build tag & trigger state machines
			InitializeTriggersAndTags();

			// Bind spawned map actors (tags, veterancy, initial missions, groups, power state)
			BindMapActors(w);

			// Hook actor lifecycle events
			w.ActorAdded += OnActorAdded;
			w.ActorRemoved += OnActorRemoved;

			// Register base objective in MissionObjectives so Win/Loss & Objectives tab work cleanly
			if (humanPlayer != null && !Info.IsCooperative)
			{
				var mo = humanPlayer.PlayerActor.TraitOrDefault<MissionObjectives>();
				if (mo != null && mo.Objectives.Count == 0)
				{
					var title = string.IsNullOrWhiteSpace(w.Map.Title) ? "Complete mission objectives" : $"Complete {w.Map.Title}";
					mo.Add(humanPlayer, title, "Primary", required: true, inhibitAnnouncement: true);
				}
			}

			// Center initial camera on waypoint 98 (Westwood HomeCell/initial view) or human player's starting units
			CenterInitialCamera(w);

			// Play mission theme if defined and not already selected via MusicPlaylist.StartingMusic
			if (!string.IsNullOrEmpty(Info.Theme) && !Info.Theme.Equals("No theme", StringComparison.OrdinalIgnoreCase))
			{
				var playlist = w.WorldActor.TraitOrDefault<MusicPlaylist>();
				if (playlist != null
					&& tables.TryResolveMusicTrack(Info.Theme, w.Map.Rules.Music, out _, out var resolvedTheme, out var stopReq, out _)
					&& !stopReq
					&& resolvedTheme != null
					&& playlist.CurrentSong() != resolvedTheme)
				{
					TryPlayMissionTheme(Info.Theme);
				}
			}

			initialized = true;
		}

		bool TryLoadCampaignFiles(World w)
		{
			if (!w.Map.Package.Contains("campaign.ini"))
				return false;

			try
			{
				using var iniStream = w.Map.Package.GetStream("campaign.ini");
				if (iniStream == null)
					return false;

				var ini = new IniFile(iniStream);
				var bindings = LoadActorBindings(w);
				data = CampaignMissionData.Parse(ini, tables, w.Map.Grid.Type, bindings);
				return true;
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2CampaignRuntime: failed to load campaign data for `{Info.MissionFilename}`: {ex.Message}");
				return false;
			}
		}

		static Dictionary<string, CampaignActorBinding> LoadActorBindings(World w)
		{
			var result = new Dictionary<string, CampaignActorBinding>(StringComparer.OrdinalIgnoreCase);
			if (!w.Map.Package.Contains("campaign-bindings.yaml"))
				return result;

			try
			{
				using var stream = w.Map.Package.GetStream("campaign-bindings.yaml");
				if (stream == null)
					return result;

				var nodes = MiniYaml.FromStream(stream, "campaign-bindings.yaml");
				foreach (var node in nodes)
				{
					var map = node.Value.ToDictionary();
					var tag = map.TryGetValue("Tag", out var tNode) ? tNode.Value?.Trim() : null;
					var mission = map.TryGetValue("Mission", out var mNode) ? mNode.Value?.Trim() : "Guard";
					var vet = map.TryGetValue("Veterancy", out var vNode)
						&& int.TryParse(vNode.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vi) ? vi : 0;
					var grp = map.TryGetValue("Group", out var gNode)
						&& int.TryParse(gNode.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gi) ? gi : -1;
					var sellable = !map.TryGetValue("Sellable", out var sNode) || !string.Equals(sNode.Value, "false", StringComparison.OrdinalIgnoreCase);
					var rebuild = map.TryGetValue("Rebuild", out var rNode) && string.Equals(rNode.Value, "true", StringComparison.OrdinalIgnoreCase);
					var powered = !map.TryGetValue("Powered", out var pNode) || !string.Equals(pNode.Value, "false", StringComparison.OrdinalIgnoreCase);

					result[node.Key] = new CampaignActorBinding(
						node.Key, "", "", "", CPos.Zero, tag, mission, vet, grp, sellable, rebuild, powered);
				}
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"RA2CampaignRuntime: failed to parse campaign-bindings.yaml: {ex.Message}");
			}

			return result;
		}

		void InitializeHouses()
		{
			if (Info.IsCooperative)
				return;

			foreach (var h in data.Houses)
			{
				var player = FindPlayer(h.Name);
				if (player == null)
					continue;

				var res = player.PlayerActor.TraitOrDefault<PlayerResources>();
				if (res != null && h.Credits > 0)
				{
					var diff = h.Credits - res.Cash;
					if (diff != 0)
						res.ChangeCash(diff);
				}

				if (h.IQ >= 1 && !player.Playable)
				{
					// Enable base production if IQ is high
					if (h.IQ >= 5)
						teamManager?.EnableProduction(h.Name);
				}
			}
		}

		void InitializeTriggersAndTags()
		{
			foreach (var trigDef in data.OrderedTriggers)
			{
				var ownerName = data.ResolveHouseNameByNameOrCountry(trigDef.HouseOrCountry);
				var diffMatches = MatchesDifficulty(trigDef.Easy, trigDef.Normal, trigDef.Hard);
				var enabled = !trigDef.InitiallyDisabled && diffMatches;
				var randDelay = ComputeRandomDelayTicks(trigDef);

				var state = new CampaignTriggerState(trigDef, ownerName, enabled, startTick: 0, randomDelayTicks: randDelay);
				triggers[trigDef.Id] = state;
				orderedTriggers.Add(state);
			}

			foreach (var tagDef in data.Tags.Values)
			{
				var tagState = new CampaignTagState(tagDef);
				tags[tagDef.Id] = tagState;

				if (!string.IsNullOrEmpty(tagDef.TriggerId))
				{
					if (!tagsByTriggerId.TryGetValue(tagDef.TriggerId, out var list))
					{
						list = [];
						tagsByTriggerId[tagDef.TriggerId] = list;
					}

					list.Add(tagState);
				}
			}

			foreach (var kv in data.CellTags)
			{
				foreach (var tagId in kv.Value)
				{
					if (tags.TryGetValue(tagId, out var tagState))
						tagState.AttachedCells.Add(kv.Key);
				}
			}
		}

		int ComputeRandomDelayTicks(CampaignTriggerDef def)
		{
			foreach (var ev in def.Events)
			{
				if (ev.TypeId == 47 && ev.ParamValue > 0)
				{
					var minSec = Math.Max(1, ev.ParamValue / 2);
					var maxSec = Math.Max(minSec + 1, ev.ParamValue * 3 / 2);
					return world.SharedRandom.Next(minSec, maxSec + 1) * 25;
				}
			}

			return 0;
		}

		void BindMapActors(World w)
		{
			var spawnMapActors = w.WorldActor.TraitOrDefault<SpawnMapActors>();
			if (spawnMapActors == null)
				return;

			foreach (var kv in spawnMapActors.Actors)
			{
				var actor = kv.Value;
				if (actor == null || actor.IsDead)
					continue;

				RecordActorHealthSnapshot(actor);

				if (data.ActorBindingsByKey.TryGetValue(kv.Key, out var binding))
				{
					if (!string.IsNullOrEmpty(binding.TagId))
						AttachTag(actor, binding.TagId);

					if (binding.Group >= 0)
						actorGroupMap[actor.ActorID] = binding.Group;

					if (binding.Veterancy >= 100)
					{
						var levels = binding.Veterancy >= 200 ? 2 : 1;
						actor.TraitOrDefault<GainsExperience>()?.GiveLevels(levels, silent: true);
					}

					if (binding.InitialMission.Equals("Sleep", StringComparison.OrdinalIgnoreCase)
						|| binding.InitialMission.Equals("Harmless", StringComparison.OrdinalIgnoreCase))
					{
						foreach (var at in actor.TraitsImplementing<AutoTarget>())
							at.SetStance(actor, UnitStance.HoldFire);
					}
					else if (binding.InitialMission.Equals("Harvest", StringComparison.OrdinalIgnoreCase))
					{
						if (actor.TraitOrDefault<Harvester>() != null)
							actor.QueueActivity(false, new FindAndDeliverResources(actor));
					}
					else if (binding.InitialMission.Equals("Sticky", StringComparison.OrdinalIgnoreCase))
					{
						foreach (var at in actor.TraitsImplementing<AutoTarget>())
							at.SetStance(actor, UnitStance.Defend);
					}
				}
				else if (data.SpecialFlags.InitialVeteran)
				{
					actor.TraitOrDefault<GainsExperience>()?.GiveLevels(1, silent: true);
				}
			}
		}

		void CenterInitialCamera(World w)
		{
			if (worldRenderer == null || humanPlayer == null)
				return;

			// Westwood Waypoint 98 ("HomeCell") is the standard initial camera center for campaign missions
			if (data.Waypoints.TryGetValue(98, out var homeCell) && w.Map.Contains(homeCell))
			{
				worldRenderer.Viewport.Center(w.Map.CenterOfCell(homeCell));
				return;
			}

			var firstUnit = w.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld && a.Owner == humanPlayer
				&& (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<MobileInfo>()));
			if (firstUnit != null)
				worldRenderer.Viewport.Center(firstUnit.CenterPosition);
		}

		void RecordActorHealthSnapshot(Actor a)
		{
			var health = a.TraitOrDefault<IHealth>();
			if (health != null)
			{
				actorLastHp[a.ActorID] = health.HP;
				actorMaxHp[a.ActorID] = health.MaxHP;
			}
		}

		void OnActorAdded(Actor actor)
		{
			if (!initialized || actor == null || actor.Owner == null)
				return;

			RecordActorHealthSnapshot(actor);

			// Track newly produced actors for E19/E20/E21/E22 (BuildBuilding/Unit/Infantry/Aircraft)
			if (SimulationTick > 0)
			{
				var house = actor.Owner.InternalName;
				if (!builtActorsByHouse.TryGetValue(house, out var set))
				{
					set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					builtActorsByHouse[house] = set;
				}

				set.Add(actor.Info.Name);
			}
		}

		void OnActorRemoved(Actor actor)
		{
			if (!initialized || actor == null)
				return;

			var wasDead = actor.IsDead;
			if (wasDead && actor.Owner != null)
			{
				var house = actor.Owner.InternalName;
				if (actor.Info.HasTraitInfo<BuildingInfo>())
				{
					destroyedBuildingsCount.TryGetValue(house, out var c);
					destroyedBuildingsCount[house] = c + 1;
				}
				else if (actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>())
				{
					destroyedUnitsCount.TryGetValue(house, out var c);
					destroyedUnitsCount[house] = c + 1;
				}
			}

			if (wasDead && actorTagMap.TryGetValue(actor.ActorID, out var tagId) && tags.TryGetValue(tagId, out var tagState))
				tagState.SatisfiedActorIds.Add(actor.ActorID);

			flashingActorTicks.Remove(actor.ActorID);
		}

		void IResolveOrder.ResolveOrder(Actor selfActor, Order order)
		{
			if (order.OrderString == SelectActorOrderName && order.Target.Type == TargetType.Actor)
			{
				var target = order.Target.Actor;
				if (target != null && !target.Disposed)
					actorSelectedByPlayer.Add(target.ActorID);
			}
		}

		void ITick.Tick(Actor selfActor)
		{
			if (!initialized || disposed)
				return;

			SimulationTick++;

			// Update HUD timers & presentation animations
			if (ActiveBannerTicks > 0)
				ActiveBannerTicks--;
			if (ActiveSubtitleTicks > 0)
				ActiveSubtitleTicks--;
			if (ScreenFlashTicks > 0)
				ScreenFlashTicks--;

			if (InputLocked)
			{
				if (InputLockRemainingTicks > 0)
					InputLockRemainingTicks--;
				else
					InputLocked = false;
			}

			UpdateFlashingActors();
			UpdateCameraMovement();

			// Mission countdown timer
			if (MissionTimerActive && MissionTimerTicks > 0)
			{
				MissionTimerTicks--;
				if (MissionTimerTicks == 0)
					MissionTimerActive = false;
			}

			// Cooperative mode win/loss monitoring (when co-op map has no SP win trigger)
			if (Info.IsCooperative)
			{
				TickCooperativeVictoryCheck();
			}

			// Track damage/discovery/celltag spatial events
			PollSpatialAndHealthEvents();

			// Evaluate all enabled Westwood triggers in deterministic order
			EvaluateAllTriggers();

			// Advance teams, scripts, AI triggers, and base reconstruction
			teamManager?.Tick();

			// Handle AllowWin fallback (if A16 AllowWin was executed and all enemies are destroyed)
			if (AllowWinTriggered && !MissionEnded && humanPlayer != null && SimulationTick % 25 == 0)
			{
				var anyEnemyAlive = world.Actors.Any(a => !a.IsDead && a.IsInWorld
					&& a.Owner != null && !a.Owner.NonCombatant
					&& a.Owner.RelationshipWith(humanPlayer) == PlayerRelationship.Enemy
					&& (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()));
				if (!anyEnemyAlive)
					TriggerMissionWin();
			}
		}

		void UpdateFlashingActors()
		{
			if (flashingActorTicks.Count == 0)
				return;

			List<uint> expired = null;
			foreach (var kv in flashingActorTicks.ToList())
			{
				var next = kv.Value - 1;
				if (next <= 0)
				{
					expired ??= [];
					expired.Add(kv.Key);
				}
				else
				{
					flashingActorTicks[kv.Key] = next;
				}
			}

			if (expired != null)
			{
				foreach (var id in expired)
					flashingActorTicks.Remove(id);
			}
		}

		void UpdateCameraMovement()
		{
			if (worldRenderer == null)
				return;

			if (cameraJumpPending)
			{
				cameraJumpPending = false;
				cameraPanTarget = null;
				worldRenderer.Viewport.Center(cameraJumpPos);
				return;
			}

			if (cameraPanTarget.HasValue)
			{
				var targetScreen = worldRenderer.ScreenPosition(cameraPanTarget.Value);
				var currentScreen = worldRenderer.ScreenPosition(worldRenderer.Viewport.CenterPosition);
				var delta = targetScreen - currentScreen;
				var dist = delta.Length();
				var stepPx = Math.Clamp(cameraPanSpeed * 6f, 8f, 32f);
				if (dist <= stepPx)
				{
					worldRenderer.Viewport.Center(cameraPanTarget.Value);
					cameraPanTarget = null;
				}
				else
				{
					worldRenderer.Viewport.Scroll(delta * (stepPx / dist), ignoreBorders: true);
				}
			}
		}

		void PollSpatialAndHealthEvents()
		{
			// 1. Poll HP drops for tagged actors (every tick for snappy response)
			foreach (var tagState in tags.Values)
			{
				if (tagState.Destroyed || tagState.AttachedActors.Count == 0)
					continue;

				foreach (var a in tagState.AttachedActors)
				{
					if (a == null || a.Disposed || a.IsDead || !a.IsInWorld)
						continue;

					var health = a.TraitOrDefault<IHealth>();
					if (health != null)
					{
						if (actorLastHp.TryGetValue(a.ActorID, out var prevHp) && health.HP < prevHp)
						{
							actorDamagedOnce.Add(a.ActorID);

							// Check if a human player unit is in attack range / recently attacking to attribute player attack (E44)
							if (humanPlayer != null && IsNearHostilePlayerUnit(a, humanPlayer))
								actorDamagedByPlayer.Add(a.ActorID);
						}

						actorLastHp[a.ActorID] = health.HP;
						actorMaxHp[a.ActorID] = health.MaxHP;
					}

					// Check shroud discovery (E4)
					if (humanPlayer != null && a.OccupiesSpace != null && !actorDiscovered.Contains(a.ActorID) && humanPlayer.Shroud.IsExplored(a.Location))
						actorDiscovered.Add(a.ActorID);
				}
			}

			// 2. Poll CellTags (every 4 ticks for high performance across maps with 300+ celltags)
			if (data.CellTags.Count > 0 && SimulationTick % 4 == 0)
			{
				foreach (var kv in data.CellTags)
				{
					var cell = kv.Key;
					if (humanPlayer != null && !cellTagDiscovered.Contains(cell) && humanPlayer.Shroud.IsExplored(cell))
						cellTagDiscovered.Add(cell);

					var actorsAtCell = world.ActorMap.GetActorsAt(cell);
					foreach (var a in actorsAtCell)
					{
						if (a.IsDead || a.Owner == null)
							continue;

						if (!cellTagEnteredHouses.TryGetValue(cell, out var set))
						{
							set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
							cellTagEnteredHouses[cell] = set;
						}

						set.Add(a.Owner.InternalName);
					}
				}

				// Also check airborne units directly over CellTags for E59 (EnteredOrOverflownBy)
				foreach (var a in world.Actors)
				{
					if (a.IsDead || !a.IsInWorld || a.Owner == null || !a.Info.HasTraitInfo<AircraftInfo>())
						continue;

					var cell = world.Map.CellContaining(a.CenterPosition);
					if (data.CellTags.ContainsKey(cell))
					{
						if (!cellTagEnteredHouses.TryGetValue(cell, out var set))
						{
							set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
							cellTagEnteredHouses[cell] = set;
						}

						set.Add(a.Owner.InternalName);
					}
				}
			}

			// 3. Poll House discovery (E5) every 15 ticks
			if (humanPlayer != null && SimulationTick % 15 == 0)
			{
				foreach (var a in world.Actors)
				{
					if (a.IsDead || !a.IsInWorld || a.OccupiesSpace == null || a.Owner == null || a.Owner == humanPlayer)
						continue;

					var hName = a.Owner.InternalName;
					if (!houseDiscovered.ContainsKey(hName) && humanPlayer.Shroud.IsExplored(a.Location))
						houseDiscovered[hName] = true;
				}
			}
		}

		bool IsNearHostilePlayerUnit(Actor victim, Player player)
		{
			var rangeSq = WDist.FromCells(14).LengthSquared;
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || a.Owner != player)
					continue;
				if (!a.Info.HasTraitInfo<AttackBaseInfo>())
					continue;

				if ((a.CenterPosition - victim.CenterPosition).HorizontalLengthSquared <= rangeSq)
					return true;
			}

			return false;
		}

		void EvaluateAllTriggers()
		{
			for (var i = 0; i < orderedTriggers.Count; i++)
			{
				var trig = orderedTriggers[i];
				if (!trig.Enabled || trig.Destroyed)
					continue;

				if (trig.Def.Events.IsDefaultOrEmpty)
					continue;

				tagsByTriggerId.TryGetValue(trig.Def.Id, out var linkedTags);
				var persistence = linkedTags != null && linkedTags.Count > 0 ? linkedTags[0].Def.Persistence : 0;

				var allSatisfied = true;
				for (var eIdx = 0; eIdx < trig.Def.Events.Length; eIdx++)
				{
					var bit = 1 << eIdx;
					if ((trig.OccuredEventsMask & bit) != 0)
						continue;

					var ev = trig.Def.Events[eIdx];
					if (!EvaluateEvent(trig, ev, linkedTags, persistence))
					{
						allSatisfied = false;
						break;
					}

					// Latch sticky events matching retail GetStateA && GetStateB
					if (persistence != 2 && ShouldLatchEvent(ev.TypeId))
						trig.OccuredEventsMask |= bit;
				}

				if (!allSatisfied)
					continue;

				FireTrigger(trig, linkedTags, persistence);
			}
		}

		static bool ShouldLatchEvent(int eventTypeId)
		{
			// Matches retail TEventClass::GetStateA && GetStateB (ra2-decomp tevent_class_methods.cpp)
			return eventTypeId is 2 or 4 or 7 or 19 or 20 or 21 or 22 or 25 or 26 or 29 or 33 or 39 or 40 or 41 or 42 or 43 or 48;
		}

		bool EvaluateEvent(CampaignTriggerState trig, CampaignEventDef ev, List<CampaignTagState> linkedTags, int persistence)
		{
			var ownerHouse = FindPlayer(trig.OwnerHouseName);

			switch (ev.TypeId)
			{
				case 1: // EnteredBy (house index or -1 = any)
				case 59: // EnteredOrOverflownBy
				{
					var requiredHouse = ev.ParamValue < 0 ? null : data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					if (linkedTags == null)
						return false;

					foreach (var tag in linkedTags)
					{
						foreach (var cell in tag.AttachedCells)
						{
							if (cellTagEnteredHouses.TryGetValue(cell, out var entered)
								&& (requiredHouse == null ? entered.Count > 0 : entered.Contains(requiredHouse)))
								return true;
						}

						// Also check proximity to attached building/unit
						foreach (var a in tag.AttachedActors)
						{
							if (a == null || a.Disposed || a.IsDead || !a.IsInWorld || a.OccupiesSpace == null)
								continue;

							foreach (var other in world.ActorMap.GetActorsAt(a.Location))
							{
								if (other == a || other.IsDead || other.Owner == null)
									continue;
								if (requiredHouse == null || other.Owner.InternalName.Equals(requiredHouse, StringComparison.OrdinalIgnoreCase))
									return true;
							}
						}
					}

					return false;
				}

				case 2: // SpiedBy
					return AnyAttachedActorMatches(linkedTags, a => actorInfiltrated.Contains(a.ActorID));

				case 4: // DiscoveredByPlayer
					if (linkedTags == null)
						return false;
					foreach (var tag in linkedTags)
					{
						foreach (var a in tag.AttachedActors)
							if (a != null && actorDiscovered.Contains(a.ActorID))
								return true;
						foreach (var cell in tag.AttachedCells)
							if (cellTagDiscovered.Contains(cell))
								return true;
					}

					return false;

				case 5: // HouseDiscovered
				{
					var hName = data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					return !string.IsNullOrEmpty(hName) && houseDiscovered.ContainsKey(hName);
				}

				case 6: // Attacked (by anybody)
					return AnyAttachedActorMatches(linkedTags, a => actorDamagedOnce.Contains(a.ActorID));

				case 7: // Destroyed (by combat)
				case 29: // DestroyedByAnything
				case 48: // DestroyedByAnything (including sell/world)
				{
					if (linkedTags == null || linkedTags.Count == 0)
						return false;

					foreach (var tag in linkedTags)
					{
						if (tag.AttachedActors.Count == 0)
							continue;

						if (persistence == 1)
						{
							// All attached actors must be dead
							if (tag.AttachedActors.All(a => a == null || a.IsDead || a.Disposed))
								return true;
						}
						else
						{
							// Any attached actor is dead
							if (tag.AttachedActors.Any(a => a == null || a.IsDead || a.Disposed))
								return true;
						}
					}

					return false;
				}

				case 8: // AnyEvent
					return true;

				case 9: // UnitsDestroyed (all units of house destroyed)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName));
					if (target == null)
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == target
						&& (a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()));
				}

				case 10: // BuildingsDestroyed (all buildings of house destroyed)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName));
					if (target == null)
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == target
						&& a.Info.HasTraitInfo<BuildingInfo>() && !IsInsignificantProp(a));
				}

				case 11: // AllDestroyed (all units + buildings of house destroyed)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName));
					if (target == null)
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == target
						&& (a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()
							|| (a.Info.HasTraitInfo<BuildingInfo>() && !IsInsignificantProp(a))));
				}

				case 12: // CreditsExceed
				{
					var res = ownerHouse?.PlayerActor.TraitOrDefault<PlayerResources>();
					return res != null && res.GetCashAndResources() >= ev.ParamValue;
				}

				case 13: // ElapsedTime (in seconds = param * 25 ticks)
					return SimulationTick - trig.TimerStartTick >= ev.ParamValue * 25;

				case 14: // MissionTimerExpired
					return !MissionTimerActive && MissionTimerTicks == 0 && SimulationTick > 10 && MissionTimerLabel != null;

				case 15: // DestroyedBuildingsCount
					return ownerHouse != null && destroyedBuildingsCount.TryGetValue(ownerHouse.InternalName, out var bc) && bc >= ev.ParamValue;

				case 16: // DestroyedUnitsCount
					return ownerHouse != null && destroyedUnitsCount.TryGetValue(ownerHouse.InternalName, out var uc) && uc >= ev.ParamValue;

				case 17: // NoFactoriesLeft
					if (ownerHouse == null)
						return false;
					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == ownerHouse
						&& a.Info.HasTraitInfo<ProductionInfo>());

				case 19: // BuildBuildingType
				{
					var bType = tables.ResolveBuildingType(ev.ParamValue);
					return ownerHouse != null && !string.IsNullOrEmpty(bType)
						&& builtActorsByHouse.TryGetValue(ownerHouse.InternalName, out var set) && set.Contains(bType);
				}

				case 20: // BuildUnitType
				{
					var vType = tables.ResolveVehicleType(ev.ParamValue);
					return ownerHouse != null && !string.IsNullOrEmpty(vType)
						&& builtActorsByHouse.TryGetValue(ownerHouse.InternalName, out var set) && set.Contains(vType);
				}

				case 21: // BuildInfantryType
				{
					var iType = tables.ResolveInfantryType(ev.ParamValue);
					return ownerHouse != null && !string.IsNullOrEmpty(iType)
						&& builtActorsByHouse.TryGetValue(ownerHouse.InternalName, out var set) && set.Contains(iType);
				}

				case 22: // BuildAircraftType
				{
					var aType = tables.ResolveAircraftType(ev.ParamValue);
					return ownerHouse != null && !string.IsNullOrEmpty(aType)
						&& builtActorsByHouse.TryGetValue(ownerHouse.InternalName, out var set) && set.Contains(aType);
				}

				case 25: // CrossesHorizontalLine
				case 26: // CrossesVerticalLine
				{
					var requiredHouse = ev.ParamValue <= 0 ? null : data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					if (linkedTags == null)
						return false;

					foreach (var tag in linkedTags)
					{
						foreach (var cell in tag.AttachedCells)
						{
							foreach (var a in world.Actors)
							{
								if (a.IsDead || !a.IsInWorld || a.Owner == null || !a.Info.HasTraitInfo<MobileInfo>())
									continue;
								if (requiredHouse != null && !a.Owner.InternalName.Equals(requiredHouse, StringComparison.OrdinalIgnoreCase))
									continue;

								if (ev.TypeId == 25 && a.Location.Y == cell.Y)
									return true;
								if (ev.TypeId == 26 && a.Location.X == cell.X)
									return true;
							}
						}
					}

					return false;
				}

				case 27: // GlobalIsSet
					return GetGlobalVariable(ev.ParamValue);

				case 28: // GlobalIsCleared
					return !GetGlobalVariable(ev.ParamValue);

				case 30: // LowPower
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName)) ?? ownerHouse;
					var pm = target?.PlayerActor.TraitOrDefault<PowerManager>();
					return pm != null && pm.PowerState != PowerState.Normal;
				}

				case 31: // BridgeDestroyed
				{
					if (linkedTags == null)
						return false;

					foreach (var tag in linkedTags)
					{
						foreach (var cell in tag.AttachedCells)
						{
							var anyDeadBridge = world.ActorMap.GetActorsAt(cell).Any(a =>
								a.Info.Name.EndsWith("_d", StringComparison.OrdinalIgnoreCase));
							if (anyDeadBridge)
								return true;

							var anyLiveBridge = world.ActorMap.GetActorsAt(cell).Any(a =>
								!a.IsDead && (a.Info.Name.StartsWith("bridge", StringComparison.OrdinalIgnoreCase)
									|| a.Info.Name.StartsWith("bridgb", StringComparison.OrdinalIgnoreCase)
									|| a.Info.Name.StartsWith("lobrd", StringComparison.OrdinalIgnoreCase)));
							if (!anyLiveBridge && SimulationTick > 25)
								return true;
						}
					}

					return false;
				}

				case 32: // BuildingExists (for trigger's house)
				{
					var bType = tables.ResolveBuildingType(ev.ParamValue);
					if (ownerHouse == null || string.IsNullOrEmpty(bType))
						return false;

					return world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == ownerHouse
						&& a.Info.Name.Equals(bType, StringComparison.OrdinalIgnoreCase));
				}

				case 33: // SelectedByPlayer
					return AnyAttachedActorMatches(linkedTags, a => actorSelectedByPlayer.Contains(a.ActorID));

				case 36: // LocalIsSet
					return GetLocalVariable(ev.ParamValue);

				case 37: // LocalIsCleared
					return !GetLocalVariable(ev.ParamValue);

				case 38: // FirstDamaged (combat)
				case 41: // FirstDamaged (any)
					return AnyAttachedActorMatches(linkedTags, a => actorDamagedOnce.Contains(a.ActorID));

				case 39: // HalfHealth (combat)
				case 42: // HalfHealth (any)
					return AnyAttachedActorMatches(linkedTags, a => HasHealthFractionAtMost(a, 50));

				case 40: // QuarterHealth (combat)
				case 43: // QuarterHealth (any)
					return AnyAttachedActorMatches(linkedTags, a => HasHealthFractionAtMost(a, 25));

				case 44: // AttackedByHouse
					return AnyAttachedActorMatches(linkedTags, a => actorDamagedByPlayer.Contains(a.ActorID));

				case 47: // RandomDelay
					return SimulationTick - trig.TimerStartTick >= trig.RandomDelayTicks;

				case 51: // ElapsedScenarioTime (seconds since mission start)
					return SimulationTick >= ev.ParamValue * 25;

				case 52: // CreditsBelow
				{
					var target = ownerHouse ?? humanPlayer;
					var res = target?.PlayerActor.TraitOrDefault<PlayerResources>();
					return res != null && res.GetCashAndResources() < ev.ParamValue;
				}

				case 55: // NavalUnitsDestroyed
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName));
					if (target == null)
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == target && IsNavalUnit(a));
				}

				case 56: // LandUnitsDestroyed
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName));
					if (target == null)
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == target
						&& a.Info.HasTraitInfo<MobileInfo>() && !IsNavalUnit(a));
				}

				case 57: // BuildingDoesNotExist
				{
					var bType = tables.ResolveBuildingType(ev.ParamValue);
					if (ownerHouse == null || string.IsNullOrEmpty(bType))
						return false;

					return !world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == ownerHouse
						&& a.Info.Name.Equals(bType, StringComparison.OrdinalIgnoreCase));
				}

				case 58: // PowerFull
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName)) ?? ownerHouse;
					var pm = target?.PlayerActor.TraitOrDefault<PowerManager>();
					return pm != null && pm.PowerState == PowerState.Normal;
				}

				case 60: // TechTypeExists (count, actorName)
				{
					var tName = NormalizeActorType(ev.StringParam);
					if (string.IsNullOrEmpty(tName))
						return false;

					var count = world.Actors.Count(a => !a.IsDead && a.IsInWorld
						&& a.Info.Name.Equals(tName, StringComparison.OrdinalIgnoreCase)
						&& (ownerHouse == null || a.Owner == ownerHouse || !ownerHouse.Playable));
					return count >= Math.Max(1, ev.ParamValue);
				}

				case 61: // TechTypeDoesNotExist (param = count or house, actorName)
				{
					var tName = NormalizeActorType(ev.StringParam);
					if (string.IsNullOrEmpty(tName))
						return false;

					var anyAlive = world.Actors.Any(a => !a.IsDead && a.IsInWorld
						&& a.Info.Name.Equals(tName, StringComparison.OrdinalIgnoreCase));
					return !anyAlive;
				}

				default:
					return false;
			}
		}

		void FireTrigger(CampaignTriggerState trig, List<CampaignTagState> linkedTags, int persistence)
		{
			FiredTriggerCount++;
			trig.FiredOnce = true;

			if (persistence == 2)
			{
				// Repeating trigger: reset timers and occured event mask so it can fire again
				trig.TimerStartTick = SimulationTick;
				trig.OccuredEventsMask = 0;
				trig.RandomDelayTicks = ComputeRandomDelayTicks(trig.Def);
			}
			else
			{
				// One-shot trigger: disable after firing
				trig.Enabled = false;
			}

			foreach (var action in trig.Def.Actions)
				ExecuteAction(trig, action, linkedTags);

			// Handle attached/chained trigger
			if (!string.IsNullOrEmpty(trig.Def.AttachedTriggerId)
				&& triggers.TryGetValue(trig.Def.AttachedTriggerId, out var chained)
				&& !chained.Destroyed && chained.Enabled)
			{
				tagsByTriggerId.TryGetValue(chained.Def.Id, out var chainedTags);
				var chainedPersist = chainedTags != null && chainedTags.Count > 0 ? chainedTags[0].Def.Persistence : 0;
				FireTrigger(chained, chainedTags, chainedPersist);
			}
		}

		void ExecuteAction(CampaignTriggerState trig, CampaignActionDef action, List<CampaignTagState> linkedTags)
		{
			var ownerHouse = FindPlayer(trig.OwnerHouseName);

			switch (action.TypeId)
			{
				case 0: // NoAction
					break;

				case 1: // Win
					TriggerMissionWin();
					break;

				case 2: // Lose
				case 68: // Lose / GameOver
					TriggerMissionLose();
					break;

				case 3: // BeginProduction (house index)
				{
					var hName = data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName);
					teamManager?.EnableProduction(hName);
					break;
				}

				case 4: // CreateTeam
					teamManager?.CreateOrRecruitTeam(action.StringParam);
					break;

				case 5: // DestroyTeam
					teamManager?.DestroyTeam(action.StringParam);
					break;

				case 6: // AllToHunt
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					teamManager?.AllToHunt(target);
					break;
				}

				case 7: // ReinforceTeam
					teamManager?.ReinforceTeam(action.StringParam, waypointOverride: -1, chronoWarp: false);
					break;

				case 9: // SellAll (house index)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target != null)
					{
						foreach (var a in world.Actors.ToList())
						{
							if (!a.IsDead && a.IsInWorld && a.Owner == target && a.Info.HasTraitInfo<BuildingInfo>())
								a.TraitsImplementing<Sellable>().FirstOrDefault()?.Sell(a);
						}
					}

					break;
				}

				case 10: // PlayMovie (fullscreen FMV)
				case 100: // PlayIngameMovie (in sidebar radar box)
				case 117: // PlayIngameMovieAndPause (in sidebar radar box + pause)
				{
					var movieStem = tables.ResolveMovieByIndex(action.IntParam);
					var resolvedPath = RA2CampaignCatalog.ResolveMoviePath(
						world.Map.Rules.Actors.Count > 0 ? Game.ModData?.DefaultFileSystem : null,
						movieStem,
						Info.PreferredMoviePrefix,
						Info.IsYurisRevenge);
					if (!string.IsNullOrEmpty(resolvedPath))
					{
						var fullscreen = action.TypeId == 10;
						var pauseGame = action.TypeId == 10 || action.TypeId == 117;
						movieQueue.Enqueue(new CampaignMovieRequest(resolvedPath, fullscreen, pauseGame));
					}

					break;
				}

				case 11: // DisplayText / Objective (CSF key)
				{
					var text = RA2CampaignCatalog.ResolveCsfOrLiteral(tables.Csf, action.StringParam);
					if (!string.IsNullOrWhiteSpace(text))
						ShowMissionBannerAndObjective(text);
					break;
				}

				case 12: // DestroyTrigger
					if (triggers.TryGetValue(action.StringParam, out var toDestroy))
					{
						toDestroy.Enabled = false;
						toDestroy.Destroyed = true;
					}

					break;

				case 14: // ChangeHouse (attached objects -> target house index)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target != null && linkedTags != null)
					{
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors)
							{
								if (a != null && !a.Disposed && !a.IsDead && a.IsInWorld)
									a.ChangeOwner(target);
							}
						}
					}

					break;
				}

				case 16: // AllowWin
					AllowWinTriggered = true;
					break;

				case 17: // RevealAroundWaypoint
				case 101: // RevealAroundWaypointSmall
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						RevealAroundCell(cell, action.TypeId == 101 ? 6 : 11);
					break;
				}

				case 18: // RevealZoneOfWaypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						RevealAroundCell(cell, 18);
					break;
				}

				case 19: // PlaySound
					PlaySoundByName(action.StringParam, null);
					break;

				case 20: // PlayMusic
					TryPlayMissionTheme(action.StringParam);
					break;

				case 21: // PlaySpeech (EVA dialog)
					PlayEvaDialog(action.StringParam);
					break;

				case 22: // ForceTrigger
					if (triggers.TryGetValue(action.StringParam, out var forced) && !forced.Destroyed)
					{
						tagsByTriggerId.TryGetValue(forced.Def.Id, out var fTags);
						var fPersist = fTags != null && fTags.Count > 0 ? fTags[0].Def.Persistence : 0;
						FireTrigger(forced, fTags, fPersist);
					}

					break;

				case 23: // TimerStart
					MissionTimerActive = true;
					break;

				case 24: // TimerStop
					MissionTimerActive = false;
					break;

				case 25: // TimerExtend (seconds)
					MissionTimerTicks += Math.Max(0, action.IntParam * 25);
					break;

				case 26: // TimerShorten (seconds)
					MissionTimerTicks = Math.Max(0, MissionTimerTicks - Math.Max(0, action.IntParam * 25));
					break;

				case 27: // TimerSet (seconds)
					MissionTimerTicks = Math.Max(0, action.IntParam * 25);
					break;

				case 28: // SetGlobal
					SetGlobalVariable(action.IntParam, true);
					break;

				case 29: // ClearGlobal
					SetGlobalVariable(action.IntParam, false);
					break;

				case 32: // DestroyAttachedObject
					if (linkedTags != null)
					{
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors.ToList())
							{
								if (a != null && !a.Disposed && !a.IsDead)
									a.Kill(world.WorldActor);
							}
						}
					}

					break;

				case 35: // FireSuperweapon (at waypoint if specified)
					ExecuteSuperweaponLaunch(ownerHouse, action.WaypointIndex);
					break;

				case 36: // AllChangeHouse (all objects of trigger owner -> target house)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (ownerHouse != null && target != null && ownerHouse != target)
					{
						foreach (var a in world.Actors.ToList())
						{
							if (!a.IsDead && a.IsInWorld && a.Owner == ownerHouse)
								a.ChangeOwner(target);
						}
					}

					break;
				}

				case 37: // MakeAlly
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (ownerHouse != null && target != null)
						SetDiplomacy(ownerHouse, target, allied: true);
					break;
				}

				case 38: // MakeEnemy
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (ownerHouse != null && target != null)
						SetDiplomacy(ownerHouse, target, allied: false);
					break;
				}

				case 40: // ResizePlayerView (x, y, w, h)
				{
					// Keep map coordinates valid while optionally shifting focus to new center
					if (action.ExtraParam3 > 0 && action.ExtraParam4 > 0 && worldRenderer != null)
					{
						var cx = action.ExtraParam1 + action.ExtraParam3 / 2;
						var cy = action.ExtraParam2 + action.ExtraParam4 / 2;
						var targetCell = new MPos(1 + cx, 16 + cy * 2).ToCPos(world.Map);
						if (world.Map.Contains(targetCell))
						{
							cameraJumpPos = world.Map.CenterOfCell(targetCell);
							cameraJumpPending = true;
						}
					}

					break;
				}

				case 41: // PlayAnimAt
				case 88: // PlayParticleSystemAt
				case 102: // Visual effect / psychic/weather flash at waypoint
				case 128: // Chrono/Time-Machine visual effect at waypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						SpawnEffectPingAt(cell, action.TypeId == 128 ? Color.Cyan : Color.OrangeRed);
					break;
				}

				case 42: // DoExplosionAt
				case 63: // BreakBridge / ApplyDamage at waypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						ApplyExplosionAtCell(cell, destroyBridges: action.TypeId == 63);
					break;
				}

				case 44: // SubtractMoney
				{
					var target = ownerHouse ?? humanPlayer;
					var res = target?.PlayerActor.TraitOrDefault<PlayerResources>();
					if (res != null && action.IntParam > 0)
						res.TakeCash(Math.Min(res.Cash, action.IntParam));
					break;
				}

				case 46: // LockInput (with 15s safety timeout)
					InputLocked = true;
					InputLockRemainingTicks = 375;
					break;

				case 47: // UnlockInput
					InputLocked = false;
					InputLockRemainingTicks = 0;
					break;

				case 48: // PanCameraToWaypoint (speed in IntParam, waypoint in TailParam)
					if (data.Waypoints.TryGetValue(action.WaypointIndex, out var panCell) && world.Map.Contains(panCell))
					{
						cameraPanTarget = world.Map.CenterOfCell(panCell);
						cameraPanSpeed = Math.Clamp(action.IntParam, 1, 8);
					}

					break;

				case 51: // ReshroudMap
					humanPlayer?.Shroud.ResetExploration();
					break;

				case 53: // EnableTrigger (respects difficulty flags per retail 0x6E2AF0)
					if (triggers.TryGetValue(action.StringParam, out var toEnable) && !toEnable.Destroyed
						&& MatchesDifficulty(toEnable.Def.Easy, toEnable.Def.Normal, toEnable.Def.Hard))
					{
						toEnable.Enabled = true;
						toEnable.TimerStartTick = SimulationTick;
						toEnable.OccuredEventsMask = 0;
						toEnable.RandomDelayTicks = ComputeRandomDelayTicks(toEnable.Def);
					}

					break;

				case 54: // DisableTrigger
					if (triggers.TryGetValue(action.StringParam, out var toDisable))
						toDisable.Enabled = false;
					break;

				case 55: // CreateRadarEvent (eventType in IntParam, waypoint in TailParam)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
					{
						var pingColor = action.IntParam switch
						{
							1 => Color.Yellow,
							3 => Color.Red,
							5 => Color.OrangeRed,
							_ => Color.LimeGreen
						};
						SpawnEffectPingAt(cell, pingColor);
					}

					break;
				}

				case 56: // SetLocal
					SetLocalVariable(action.IntParam, true);
					break;

				case 57: // ClearLocal
					SetLocalVariable(action.IntParam, false);
					break;

				case 60: // SellAttachedBuilding
					if (linkedTags != null)
					{
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors.ToList())
							{
								if (a != null && !a.Disposed && !a.IsDead && a.IsInWorld)
									a.TraitsImplementing<Sellable>().FirstOrDefault()?.Sell(a);
							}
						}
					}

					break;

				case 61: // TurnOffBuilding
				case 62: // TurnOnBuilding
					break;

				case 70: // DestroyTag
					if (tags.TryGetValue(action.StringParam, out var tagToDestroy))
					{
						tagToDestroy.Destroyed = true;
						if (triggers.TryGetValue(tagToDestroy.Def.TriggerId ?? "", out var t))
						{
							t.Enabled = false;
							t.Destroyed = true;
						}
					}

					break;

				case 74: // EnableAITriggers (house index)
				{
					var hName = data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName);
					teamManager?.EnableAITriggers(hName, true);
					break;
				}

				case 75: // DisableAITriggers (house index)
				{
					var hName = data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName);
					teamManager?.EnableAITriggers(hName, false);
					break;
				}

				case 80: // ReinforceTeamAtWaypoint
					teamManager?.ReinforceTeam(action.StringParam, waypointOverride: action.WaypointIndex, chronoWarp: false);
					break;

				case 81: // WakeupAttached (switch sleeping units to Defend/Guard)
					if (linkedTags != null)
					{
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors)
							{
								if (a != null && !a.Disposed && !a.IsDead)
								{
									foreach (var at in a.TraitsImplementing<AutoTarget>())
										at.SetStance(a, UnitStance.Defend);
								}
							}
						}
					}

					break;

				case 90: // LaunchLightningStormAt (waypoint)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						ApplyExplosionAtCell(cell, destroyBridges: false);
					break;
				}

				case 99: // PlaySoundAtWaypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : 0;
					WPos? pos = data.Waypoints.TryGetValue(wpIdx, out var cell) ? world.Map.CenterOfCell(cell) : null;
					PlaySoundByName(action.StringParam, pos, wpIdx);
					break;
				}

				case 103: // SetTimerText (CSF key)
					MissionTimerLabel = RA2CampaignCatalog.ResolveCsfOrLiteral(tables.Csf, action.StringParam);
					break;

				case 104: // FlashTeam
				{
					var frames = int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 70;
					teamManager?.FlashTeam(action.StringParam, frames);
					break;
				}

				case 107: // ReinforceByChrono
					teamManager?.ReinforceTeam(action.StringParam, waypointOverride: action.WaypointIndex, chronoWarp: true);
					break;

				case 108: // CreateCrate (crateType in IntParam, waypoint in TailParam)
					if (data.Waypoints.TryGetValue(action.WaypointIndex, out var crateCell)
						&& world.Map.Contains(crateCell)
						&& world.Map.Rules.Actors.ContainsKey("crate"))
					{
						world.CreateActor("crate",
						[
							new OwnerInit(world.WorldActor.Owner),
							new LocationInit(crateCell)
						]);
					}

					break;

				case 111: // EvictGarrison (evict occupants from attached garrisonable buildings)
					if (linkedTags != null)
					{
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors)
							{
								var gar = a?.TraitOrDefault<Garrisonable>();
								if (gar != null && gar.OccupantCount > 0)
									gar.Evacuate();
							}
						}
					}

					break;

				case 112: // JumpCameraToWaypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var jumpCell) && world.Map.Contains(jumpCell))
					{
						cameraJumpPos = world.Map.CenterOfCell(jumpCell);
						cameraJumpPending = true;
					}

					break;
				}

				case 113: // Cheer
					break;

				case 116: // StopSoundsAt (waypoint)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (loopingWaypointSounds.TryGetValue(wpIdx, out var snd))
					{
						Game.Sound.StopSound(snd);
						loopingWaypointSounds.Remove(wpIdx);
					}

					break;
				}

				case 118: // CleanMap (clear crates/smudges before time-shift rebuild)
					foreach (var crate in world.Actors.Where(a => !a.IsDead && a.Info.Name == "crate").ToList())
						world.AddFrameEndTask(w => { if (!crate.Disposed) w.Remove(crate); });
					break;

				case 119: // DestroyAll (house)
				case 120: // DestroyAllBuildings (house)
				case 121: // DestroyAllLandUnits (house)
				case 122: // DestroyAllNavalUnits (house)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target != null)
					{
						foreach (var a in world.Actors.ToList())
						{
							if (a.IsDead || !a.IsInWorld || a.Owner != target)
								continue;

							var kill = action.TypeId switch
							{
								119 => true,
								120 => a.Info.HasTraitInfo<BuildingInfo>(),
								121 => a.Info.HasTraitInfo<MobileInfo>() && !IsNavalUnit(a),
								122 => IsNavalUnit(a),
								_ => false
							};

							if (kill)
								a.Kill(world.WorldActor);
						}
					}

					break;
				}

				case 125: // BuildAt (buildingName in StringParam, waypoint in TailParam)
				{
					var bType = NormalizeActorType(action.StringParam);
					var wpIdx = action.WaypointIndex;
					if (ownerHouse != null && !string.IsNullOrEmpty(bType)
						&& world.Map.Rules.Actors.ContainsKey(bType)
						&& data.Waypoints.TryGetValue(wpIdx, out var cell)
						&& world.Map.Contains(cell))
					{
						world.CreateActor(bType,
						[
							new OwnerInit(ownerHouse),
							new LocationInit(cell),
							new SkipMakeAnimsInit()
						]);
					}

					break;
				}

				case 127: // ScreenFlash / ChronoWarpEffect
				case 139: // TimeTravelFade
					ScreenFlashColor = action.TypeId == 127 ? Color.FromArgb(200, 180, 235, 255) : Color.FromArgb(180, 255, 255, 255);
					ScreenFlashTicks = Math.Clamp(action.IntParam, 15, 75);
					break;

				case 129: // SetSuperweaponCharge (superweaponIndex in IntParam, percent in TailParam)
				case 132: // SetSuperweaponRechargeTime (superweaponIndex in IntParam, ticks in TailParam)
				{
					var swMgr = ownerHouse?.PlayerActor.TraitOrDefault<SupportPowerManager>();
					if (swMgr != null && int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var paramVal))
					{
						foreach (var power in swMgr.Powers.Values)
						{
							if (action.TypeId == 129)
							{
								var pct = Math.Clamp(paramVal, 0, 100);
								var remaining = power.TotalTicks * (100 - pct) / 100;
								power.SetRemainingTicks(remaining);
							}
							else
							{
								power.SetRemainingTicks(Math.Max(0, paramVal));
							}
						}
					}

					break;
				}

				case 130: // RestoreStartingBuildings (repair all buildings of house to full HP)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target != null)
					{
						foreach (var a in world.Actors)
						{
							if (a.IsDead || !a.IsInWorld || a.Owner != target || !a.Info.HasTraitInfo<BuildingInfo>())
								continue;

							var health = a.TraitOrDefault<IHealth>();
							if (health != null && health.HP < health.MaxHP)
								health.InflictDamage(a, world.WorldActor, new Damage(-(health.MaxHP - health.HP)), true);
						}
					}

					break;
				}

				case 131: // FlashBuildingsOfType (buildingName in StringParam, frames in TailParam)
				{
					var bType = NormalizeActorType(action.StringParam);
					var frames = int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 60;
					if (!string.IsNullOrEmpty(bType))
					{
						foreach (var a in world.Actors)
						{
							if (!a.IsDead && a.IsInWorld && a.Info.Name.Equals(bType, StringComparison.OrdinalIgnoreCase))
								FlashActor(a, frames);
						}
					}

					break;
				}
			}
		}

		void ShowMissionBannerAndObjective(string text)
		{
			var clean = RA2CampaignRetailTables.SanitizeWestwoodText(text).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
			var isDuplicateActive = ActiveBannerTicks > 0 && string.Equals(ActiveBannerText, clean, StringComparison.Ordinal);
			ActiveBannerText = clean;
			ActiveBannerTicks = 200; // 8 seconds

			if (!isDuplicateActive)
				TextNotificationsManager.AddMissionLine("Mission", clean, Color.Gold);

			// If the text defines a mission objective, register it in OpenRA's MissionObjectives panel
			if (humanPlayer != null && clean.Contains("Objective", StringComparison.OrdinalIgnoreCase))
			{
				var mo = humanPlayer.PlayerActor.TraitOrDefault<MissionObjectives>();
				if (mo != null && existingObjectiveTexts.Add(clean))
				{
					var isSecondary = clean.Contains("Bonus", StringComparison.OrdinalIgnoreCase)
						|| clean.Contains("Secondary", StringComparison.OrdinalIgnoreCase);
					mo.Add(humanPlayer, clean, isSecondary ? "Secondary" : "Primary", required: !isSecondary, inhibitAnnouncement: true);
				}
			}
		}

		void TriggerMissionWin()
		{
			if (MissionEnded || humanPlayer == null)
				return;

			MissionEnded = true;
			InputLocked = false;

			// Record mission completion persistently in SupportDir
			if (!string.IsNullOrWhiteSpace(Info.MissionFilename))
			{
				var progress = RA2CampaignProgress.Load();
				progress.MarkCompleted(Info.MissionFilename, Difficulty);
				progress.Save();
			}

			var mo = humanPlayer.PlayerActor.TraitOrDefault<MissionObjectives>();
			if (mo != null)
			{
				if (mo.Objectives.Count == 0)
					mo.Add(humanPlayer, "Mission Accomplished", "Primary", required: true, inhibitAnnouncement: true);

				for (var i = 0; i < mo.Objectives.Count; i++)
				{
					if (mo.Objectives[i].Required && mo.Objectives[i].State == ObjectiveState.Incomplete)
						mo.MarkCompleted(humanPlayer, i);
				}
			}
		}

		void TriggerMissionLose()
		{
			if (MissionEnded || humanPlayer == null)
				return;

			MissionEnded = true;
			InputLocked = false;

			var mo = humanPlayer.PlayerActor.TraitOrDefault<MissionObjectives>();
			if (mo != null)
			{
				if (mo.Objectives.Count == 0)
					mo.Add(humanPlayer, "Mission Failed", "Primary", required: true, inhibitAnnouncement: true);

				mo.ForceDefeat(humanPlayer);
			}
		}

		void TickCooperativeVictoryCheck()
		{
			if (MissionEnded || SimulationTick % 25 != 0 || humanPlayer == null)
				return;

			var enemiesAlive = world.Players.Any(p => !p.NonCombatant && p.RelationshipWith(humanPlayer) == PlayerRelationship.Enemy
				&& world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == p
					&& (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<MobileInfo>())));

			if (!enemiesAlive && SimulationTick > 50)
				TriggerMissionWin();
		}

		void RevealAroundCell(CPos center, int radiusCells)
		{
			if (humanPlayer == null)
				return;

			var projected = new List<PPos>();
			foreach (var cell in world.Map.FindTilesInCircle(center, radiusCells))
			{
				if (!world.Map.Contains(cell))
					continue;

				projected.AddRange(world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)));
			}

			if (projected.Count > 0)
				humanPlayer.Shroud.ExploreProjectedCells(projected);
		}

		static void SetDiplomacy(Player a, Player b, bool allied)
		{
			if (a == b)
				return;

			if (allied)
			{
				a.AlliedPlayersMask = a.AlliedPlayersMask.Union(b.PlayerMask);
				b.AlliedPlayersMask = b.AlliedPlayersMask.Union(a.PlayerMask);
				a.EnemyPlayersMask = a.EnemyPlayersMask.Except(b.PlayerMask);
				b.EnemyPlayersMask = b.EnemyPlayersMask.Except(a.PlayerMask);
			}
			else
			{
				a.AlliedPlayersMask = a.AlliedPlayersMask.Except(b.PlayerMask);
				b.AlliedPlayersMask = b.AlliedPlayersMask.Except(a.PlayerMask);
				a.EnemyPlayersMask = a.EnemyPlayersMask.Union(b.PlayerMask);
				b.EnemyPlayersMask = b.EnemyPlayersMask.Union(a.PlayerMask);
			}
		}

		void SpawnEffectPingAt(CPos cell, Color color)
		{
			if (!world.Map.Contains(cell))
				return;

			var pings = world.WorldActor.TraitOrDefault<RadarPings>();
			pings?.Add(() => true, world.Map.CenterOfCell(cell), color, 150);
		}

		void ApplyExplosionAtCell(CPos cell, bool destroyBridges)
		{
			if (!world.Map.Contains(cell))
				return;

			var pos = world.Map.CenterOfCell(cell);
			var radiusSq = WDist.FromCells(destroyBridges ? 4 : 3).LengthSquared;
			foreach (var a in world.Actors.ToList())
			{
				if (a.IsDead || !a.IsInWorld || a.OccupiesSpace == null)
					continue;
				if ((a.CenterPosition - pos).HorizontalLengthSquared > radiusSq)
					continue;

				var isBridge = a.Info.Name.StartsWith("bridge", StringComparison.OrdinalIgnoreCase)
					|| a.Info.Name.StartsWith("bridgb", StringComparison.OrdinalIgnoreCase)
					|| a.Info.Name.StartsWith("lobrd", StringComparison.OrdinalIgnoreCase);

				if (destroyBridges && isBridge)
					a.Kill(world.WorldActor);
				else if (!destroyBridges)
				{
					var h = a.TraitOrDefault<IHealth>();
					h?.InflictDamage(a, world.WorldActor, new Damage(400), true);
				}
			}
		}

		void ExecuteSuperweaponLaunch(Player owner, int waypointIndex)
		{
			if (owner == null)
				return;

			var swMgr = owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
			if (swMgr == null)
				return;

			if (!data.Waypoints.TryGetValue(waypointIndex, out var cell) || !world.Map.Contains(cell))
				return;

			var target = Target.FromCell(world, cell);
			foreach (var power in swMgr.Powers.Values)
			{
				power.SetRemainingTicks(0);
				if (power.Ready)
				{
					power.Activate(new Order(power.Key, owner.PlayerActor, target, false));
					break;
				}
			}
		}

		void PlayEvaDialog(string dialogName)
		{
			if (string.IsNullOrWhiteSpace(dialogName) || !tables.EvaDialogs.TryGetValue(dialogName.Trim(), out var eva))
				return;

			var side = humanPlayer?.Faction.Side;
			if (string.IsNullOrEmpty(side) || side == "Randoms")
			{
				side = humanPlayer != null && data.HousesByName.TryGetValue(humanPlayer.InternalName, out var h)
					? h.Side
					: "Allies";
			}

			var wavStem = side switch
			{
				"Soviets" => !string.IsNullOrEmpty(eva.RussianWav) ? eva.RussianWav : eva.AlliedWav,
				"Yuri" => !string.IsNullOrEmpty(eva.YuriWav) ? eva.YuriWav : eva.AlliedWav,
				_ => !string.IsNullOrEmpty(eva.AlliedWav) ? eva.AlliedWav : eva.RussianWav
			};

			if (!string.IsNullOrEmpty(wavStem))
				TryPlayWav(wavStem, SoundType.UI, null);

			if (!string.IsNullOrWhiteSpace(eva.SubtitleText))
			{
				ActiveSubtitleText = eva.SubtitleText;
				ActiveSubtitleTicks = 175;
			}
		}

		public void PlaySoundByName(string soundName, WPos? pos, int waypointKey = -1)
		{
			if (string.IsNullOrWhiteSpace(soundName) || !tables.Sounds.TryGetValue(soundName.Trim(), out var snd))
				return;

			if (snd.WavFiles.IsDefaultOrEmpty)
				return;

			var chosen = snd.WavFiles.Length == 1
				? snd.WavFiles[0]
				: snd.WavFiles[world.SharedRandom.Next(snd.WavFiles.Length)];

			if (snd.IsLooping && waypointKey >= 0)
			{
				if (loopingWaypointSounds.ContainsKey(waypointKey))
					return;

				var filename = EnsureWavExtension(chosen);
				if (Game.ModData?.DefaultFileSystem.Exists(filename) == true)
				{
					var handle = pos.HasValue
						? Game.Sound.PlayLooped(SoundType.World, filename, pos.Value)
						: Game.Sound.PlayLooped(SoundType.World, filename);
					if (handle != null)
						loopingWaypointSounds[waypointKey] = handle;
				}

				return;
			}

			TryPlayWav(chosen, pos.HasValue ? SoundType.World : SoundType.UI, pos);
		}

		public void PlaySoundByIndex(int index, WPos? pos)
		{
			if (index < 0 || index >= tables.Sounds.Count)
				return;

			var entry = tables.Sounds.Values.ElementAtOrDefault(index);
			if (entry != null)
				PlaySoundByName(entry.Name, pos);
		}

		static void TryPlayWav(string wavStem, SoundType soundType, WPos? pos)
		{
			if (string.IsNullOrWhiteSpace(wavStem))
				return;

			var filename = EnsureWavExtension(wavStem);
			if (Game.ModData?.DefaultFileSystem.Exists(filename) != true)
				return;

			if (pos.HasValue)
				Game.Sound.Play(soundType, filename, pos.Value);
			else
				Game.Sound.Play(soundType, filename);
		}

		static string EnsureWavExtension(string stem)
		{
			var s = stem.Trim().ToLowerInvariant();
			return s.EndsWith(".wav", StringComparison.Ordinal) ? s : s + ".wav";
		}

		public void TryPlayMissionTheme(string themeName)
		{
			if (string.IsNullOrWhiteSpace(themeName))
				return;

			// Never blast music over an active campaign FMV or radar transmission; defer until the video finishes
			if (IsVideoPlaying)
			{
				pendingThemeDuringVideo = themeName;
				return;
			}

			var playlist = world.WorldActor.TraitOrDefault<MusicPlaylist>();
			if (playlist == null || tables == null)
				return;

			if (!tables.TryResolveMusicTrack(themeName, world.Map.Rules.Music, out _, out var match, out var stopRequested, out var pickAnother))
				return;

			if (stopRequested)
			{
				Game.Sound.StopMusic();
				return;
			}

			if (pickAnother)
			{
				var next = playlist.GetNextSong();
				if (next != null)
					playlist.Play(next);
				return;
			}

			if (match != null)
				playlist.Play(match);
		}

		static bool AnyAttachedActorMatches(List<CampaignTagState> linkedTags, Func<Actor, bool> predicate)
		{
			if (linkedTags == null)
				return false;

			foreach (var tag in linkedTags)
			{
				foreach (var a in tag.AttachedActors)
				{
					if (a != null && !a.Disposed && predicate(a))
						return true;
				}
			}

			return false;
		}

		static bool HasHealthFractionAtMost(Actor a, int maxPercent)
		{
			if (a.IsDead)
				return true;

			var health = a.TraitOrDefault<IHealth>();
			if (health == null || health.MaxHP <= 0)
				return false;

			return (long)health.HP * 100 <= (long)health.MaxHP * maxPercent;
		}

		static bool IsNavalUnit(Actor a)
		{
			var mobile = a.Info.TraitInfoOrDefault<MobileInfo>();
			if (mobile == null)
				return false;

			return mobile.Locomotor.Equals("naval", StringComparison.OrdinalIgnoreCase)
				|| mobile.Locomotor.Equals("lcraft", StringComparison.OrdinalIgnoreCase)
				|| mobile.Locomotor.Equals("lcraft-crusher", StringComparison.OrdinalIgnoreCase);
		}

		static bool IsInsignificantProp(Actor a)
		{
			var name = a.Info.Name;
			return name.StartsWith("ca", StringComparison.OrdinalIgnoreCase)
				&& !name.StartsWith("capowr", StringComparison.OrdinalIgnoreCase)
				&& !name.StartsWith("catime", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("calab", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("caoild", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("caairp", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("cathosp", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("camach", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("caslab", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("caoutp", StringComparison.OrdinalIgnoreCase);
		}

		static string NormalizeActorType(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
				return null;

			var lower = raw.Trim().ToLowerInvariant();
			return RA2MapConverter.ReplaceActors.TryGetValue(lower, out var mapped) ? mapped : lower;
		}

		void INotifyActorDisposing.Disposing(Actor selfActor)
		{
			if (disposed)
				return;

			disposed = true;
			world.ActorAdded -= OnActorAdded;
			world.ActorRemoved -= OnActorRemoved;

			foreach (var snd in loopingWaypointSounds.Values)
				Game.Sound.StopSound(snd);
			loopingWaypointSounds.Clear();
		}
	}
}

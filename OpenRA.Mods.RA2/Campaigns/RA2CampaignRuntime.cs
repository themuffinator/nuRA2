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
using System.Numerics;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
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
		public readonly HashSet<CPos> SatisfiedCells = [];
		public bool Destroyed;

		public CampaignTagState(CampaignTagDef def)
		{
			Def = def;
		}
	}

	public readonly record struct CampaignMovieRequest(string MoviePath, bool Fullscreen, bool PauseGame);

	public readonly record struct RA2CampaignMessage(string Text, Color Color, int DurationMs, bool IsSilent, bool IsTyping);

	public sealed class RA2CampaignRuntime
		: ITick, IWorldLoaded, IResolveOrder, INotifyInfiltrated, INotifyCapture,
		ISync, INotifyActorDisposing, IUserInputLock, ISuperweaponTimerStyleOverride,
		IProductionIconFlashProvider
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
		readonly HashSet<uint> actorDamagedCombat = [];
		readonly HashSet<uint> actorDestroyedByCombat = [];
		readonly Dictionary<uint, HashSet<string>> actorAttackedByHouses = [];
		readonly Dictionary<uint, HashSet<string>> actorEnteredByHouses = [];
		readonly HashSet<uint> actorDiscovered = [];
		readonly HashSet<uint> actorSelectedByPlayer = [];
		readonly HashSet<uint> actorInfiltrated = [];
		readonly Dictionary<uint, HashSet<string>> actorInfiltratedByHouses = [];
		readonly HashSet<uint> scriptSpawnedActorIds = [];
		readonly Dictionary<uint, (int LowPowerToken, int PowerOutageToken)> poweredDownBuildingTokens = [];
		readonly Dictionary<CPos, HashSet<uint>> initialBridgeActorsByCellTag = [];
		readonly HashSet<CPos> cellTagDiscovered = [];
		readonly Dictionary<CPos, HashSet<string>> cellTagEnteredHouses = [];
		readonly Dictionary<int, bool> localVars = [];
		readonly Dictionary<int, bool> globalVars = [];
		readonly Dictionary<string, HashSet<string>> builtActorsByHouse = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> destroyedBuildingsCount = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> destroyedUnitsCount = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, bool> houseDiscovered = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, CPos> houseBaseCenters = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, CPos> housePreferredTargetCells = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> housePreferredTargetTypes = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, List<(string ActorType, CPos Cell)>> extraRebuildNodesByHouse = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> defeatedHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> existingObjectiveTexts = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> consumedAllowWinTriggers = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<int, ISound> loopingWaypointSounds = [];
		readonly Dictionary<int, IEffect> activeParticleEffects = [];
		readonly Dictionary<uint, int> flashingActorTicks = [];
		readonly Dictionary<string, int> flashingCameoTicks = new(StringComparer.OrdinalIgnoreCase);
		CampaignActorFlashEffect flashEffect;
		static readonly Vector3 FlashWhiteTint = Color.White.ToVector3();
		readonly Queue<CampaignMovieRequest> movieQueue = new();
		readonly Queue<RA2CampaignMessage> pendingCampaignMessages = new();
		string pendingThemeDuringVideo;

		// Presentation & HUD state (read by RA2CampaignHudLogic, RA2MessageListWidget, and RA2RadarDisplayLogic)
		public bool IsLoaded => data != null;
		public bool ForceClassicSuperweaponTimers => IsLoaded;
		public RA2CampaignDifficulty Difficulty { get; private set; } = RA2CampaignDifficulty.Normal;
		public bool HasFreeRadar { get; private set; }
		public bool MissionTimerActive { get; private set; }
		public int MissionTimerTicks { get; private set; }
		public string MissionTimerLabel { get; private set; } = "";
		public string ActiveBannerText { get; private set; } = "";
		public int ActiveBannerTicks { get; private set; }
		public bool InputLocked { get; private set; }
		public bool VideoPauseInputLocked { get; private set; }
		public bool IsUserInputLocked => !MissionEnded && !disposed && (InputLocked || VideoPauseInputLocked);
		public int InputLockGeneration { get; private set; }
		public bool DisableBeacons => IsLoaded && !Info.IsCooperative;
		public int ScreenFlashTicks { get; private set; }
		public Color ScreenFlashColor { get; private set; } = Color.White;
		public int RadarBlackoutTicks { get; private set; }
		public string FlashingCameoActor { get; private set; }
		public int FlashingCameoTicks { get; private set; }
		public Rectangle? ActiveLocalBounds { get; private set; }
		public bool MissionEnded { get; private set; }
		public bool AllowWinTriggered { get; private set; }
		public int AllowWinBlocksRemaining { get; private set; }
		public bool IsVideoPlaying { get; private set; }
		public bool IsEvaSpeaking => activeEvaSound != null && !activeEvaSound.Complete;
		internal Player GetHumanPlayer() => humanPlayer;
		public int ActiveTriggerCount => orderedTriggers.Count(t => t.Enabled && !t.Destroyed);
		public int TotalTriggerCount => orderedTriggers.Count;
		public int FiredTriggerCount { get; private set; }

		[VerifySync]
		public int SimulationTick { get; private set; }

		[VerifySync]
		public int SyncStateHash => localVars.Count ^ (MissionTimerTicks << 4) ^ (FiredTriggerCount << 12) ^ (InputLocked ? 1 << 20 : 0) ^ (RadarBlackoutTicks << 21);

		bool initialized;
		bool disposed;
		bool missionTimerStarted;
		int discoverySuppressTicks;
		int scriptSpawnDepth;
		string pendingProductionGroup;
		readonly Queue<(string WavStem, float Volume, string SubtitleText)> pendingEvaQueue = [];
		ISound activeEvaSound;
		bool videoDuckingFullscreen;
		bool videoDuckingRadar;
		bool audioDuckingActive;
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

		public bool TryDequeueCampaignMessage(out RA2CampaignMessage message)
		{
			if (pendingCampaignMessages.Count > 0)
			{
				message = pendingCampaignMessages.Dequeue();
				return true;
			}

			message = default;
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

		public void SetCampaignVideoAudioState(bool fullscreen, bool radar)
		{
			videoDuckingFullscreen = fullscreen;
			videoDuckingRadar = radar;
			RefreshCampaignAudioDucking();
		}

		public bool NotifyVideoFinishedAndConsumePendingTheme(out string themeName)
		{
			IsVideoPlaying = false;
			videoDuckingFullscreen = false;
			videoDuckingRadar = false;
			RefreshCampaignAudioDucking();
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

		public bool IsProductionIconFlashing(string actorType)
		{
			return !string.IsNullOrEmpty(actorType)
				&& flashingCameoTicks.TryGetValue(actorType, out var remaining)
				&& remaining > 0;
		}

		public void FlashCameo(string actorType, int ticks)
		{
			var normalized = NormalizeActorType(actorType);
			if (string.IsNullOrEmpty(normalized))
				return;

			var duration = Math.Clamp(ticks, 15, 750);
			if (!flashingCameoTicks.TryGetValue(normalized, out var cur) || duration > cur)
				flashingCameoTicks[normalized] = duration;

			FlashingCameoActor = normalized;
			FlashingCameoTicks = Math.Max(FlashingCameoTicks, duration);
		}

		public int ScaleRetailFlashFrames(int retailFrames, int defaultFrames = 60)
		{
			var frames = retailFrames > 0 ? retailFrames : defaultFrames;
			return Math.Clamp(frames * 25 / 15, 15, 750);
		}

		void SetInputLocked(bool locked)
		{
			var wasLocked = IsUserInputLocked;
			InputLocked = locked;
			if (IsUserInputLocked != wasLocked)
				InputLockGeneration++;
		}

		public void SetVideoPauseInputLocked(bool locked)
		{
			var wasLocked = IsUserInputLocked;
			VideoPauseInputLocked = locked;
			if (IsUserInputLocked != wasLocked)
				InputLockGeneration++;
		}

		public bool TryConsumeRequestedProductionGroup(out string productionGroup)
		{
			if (!string.IsNullOrEmpty(pendingProductionGroup))
			{
				productionGroup = pendingProductionGroup;
				pendingProductionGroup = null;
				return true;
			}

			productionGroup = null;
			return false;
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
			var changed = !localVars.TryGetValue(index, out var prev) || prev != value;
			localVars[index] = value;
			if (changed && initialized)
				ResetTimersForVariableChange(index, isGlobal: false);
		}

		public bool GetLocalVariable(int index)
		{
			return localVars.TryGetValue(index, out var v) && v;
		}

		public void SetGlobalVariable(int index, bool value)
		{
			var changed = !globalVars.TryGetValue(index, out var prev) || prev != value;
			globalVars[index] = value;
			if (changed && initialized)
				ResetTimersForVariableChange(index, isGlobal: true);
		}

		void ResetTimersForVariableChange(int variableIndex, bool isGlobal)
		{
			// Matches retail TriggerClass::NotifyGlobalChanged (0x7263A0) / NotifyLocalChanged (0x7263D0)
			for (var i = 0; i < orderedTriggers.Count; i++)
			{
				var trig = orderedTriggers[i];
				if (trig.Destroyed || trig.Def.Events.IsDefaultOrEmpty)
					continue;

				var referencesVar = false;
				foreach (var ev in trig.Def.Events)
				{
					if (isGlobal && (ev.TypeId == 27 || ev.TypeId == 28) && ev.ParamValue == variableIndex)
					{
						referencesVar = true;
						break;
					}

					if (!isGlobal && (ev.TypeId == 36 || ev.TypeId == 37) && ev.ParamValue == variableIndex)
					{
						referencesVar = true;
						break;
					}
				}

				if (referencesVar)
				{
					trig.TimerStartTick = SimulationTick;
					trig.RandomDelayTicks = ComputeRandomDelayTicks(trig.Def);

					// Matches retail TriggerClass::ResetTimers (0x726400): clear latched E13/E51 bits too
					for (var eIdx = 0; eIdx < trig.Def.Events.Length; eIdx++)
					{
						var evType = trig.Def.Events[eIdx].TypeId;
						if (evType is 13 or 51)
							trig.OccuredEventsMask &= ~(1 << eIdx);
					}
				}
			}
		}

		public bool GetGlobalVariable(int index)
		{
			return globalVars.TryGetValue(index, out var v) && v;
		}

		public bool IsActorTagged(Actor actor)
		{
			return actor != null && actorTagMap.ContainsKey(actor.ActorID);
		}

		public void MarkScriptSpawnedActor(Actor actor)
		{
			if (actor == null)
				return;

			scriptSpawnedActorIds.Add(actor.ActorID);
		}

		public void BeginScriptSpawn()
		{
			scriptSpawnDepth++;
		}

		public void EndScriptSpawn()
		{
			if (scriptSpawnDepth > 0)
				scriptSpawnDepth--;
		}

		public void NotifyActorDamaged(Actor victim, Actor attacker)
		{
			if (victim == null || victim.Disposed)
				return;

			actorDamagedOnce.Add(victim.ActorID);

			var isCombat = attacker != null && !attacker.Disposed && attacker != world.WorldActor && attacker != victim;
			if (isCombat)
			{
				actorDamagedCombat.Add(victim.ActorID);
				if (attacker.Owner != null)
					NotifyActorAttackedBy(victim, attacker.Owner);
			}
		}

		public void NotifyActorKilled(Actor victim, Actor attacker)
		{
			if (victim == null)
				return;

			actorDamagedOnce.Add(victim.ActorID);

			var isCombat = attacker != null && !attacker.Disposed && attacker != world.WorldActor && attacker != victim;
			if (isCombat)
			{
				actorDamagedCombat.Add(victim.ActorID);
				actorDestroyedByCombat.Add(victim.ActorID);
				if (attacker.Owner != null)
					NotifyActorAttackedBy(victim, attacker.Owner);
			}
		}

		public void NotifyActorAttackedBy(Actor victim, Player attackerOwner)
		{
			if (victim == null || attackerOwner == null)
				return;

			if (!actorAttackedByHouses.TryGetValue(victim.ActorID, out var houses))
			{
				houses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				actorAttackedByHouses[victim.ActorID] = houses;
			}

			houses.Add(attackerOwner.InternalName);
		}

		public void NotifyActorEntered(Actor target, Actor enterer)
		{
			if (target == null || enterer == null || enterer.Owner == null)
				return;

			if (!actorEnteredByHouses.TryGetValue(target.ActorID, out var houses))
			{
				houses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				actorEnteredByHouses[target.ActorID] = houses;
			}

			houses.Add(enterer.Owner.InternalName);
		}

		public void NotifyActorInfiltrated(Actor target, Player infiltratorOwner = null)
		{
			if (target == null || target.Disposed)
				return;

			actorInfiltrated.Add(target.ActorID);
			if (infiltratorOwner != null)
			{
				if (!actorInfiltratedByHouses.TryGetValue(target.ActorID, out var houses))
				{
					houses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					actorInfiltratedByHouses[target.ActorID] = houses;
				}

				houses.Add(infiltratorOwner.InternalName);
			}
		}

		void INotifyInfiltrated.Infiltrated(Actor selfActor, Actor infiltrator, BitSet<TargetableType> types)
		{
			NotifyActorInfiltrated(selfActor, infiltrator?.Owner);
		}

		void INotifyCapture.OnCapture(Actor selfActor, Actor captor, Player oldOwner, Player newOwner, BitSet<CaptureType> captureTypes)
		{
			NotifyActorEntered(selfActor, captor);
		}

		internal IEnumerable<IRenderable> RenderFlashingActors(WorldRenderer wr)
		{
			// Retail FlasherClass::Update (0x4CC770) toggles bright-white highlight every 15-FPS frame (~7.5 Hz);
			// toggling every 2 OpenRA 25-TPS ticks yields 6.25 Hz on both SHP sprites and VXL voxels.
			if (flashingActorTicks.Count == 0 || SimulationTick / 2 % 2 != 0)
				yield break;

			var viewer = wr.World.RenderPlayer ?? humanPlayer;
			foreach (var kv in flashingActorTicks)
			{
				if (kv.Value <= 0)
					continue;

				var actor = world.GetActorById(kv.Key);
				if (actor == null || actor.Disposed || actor.IsDead || !actor.IsInWorld)
					continue;

				if (viewer != null && !actor.CanBeViewedByPlayer(viewer))
					continue;

				foreach (var r in actor.Render(wr))
				{
					if (r.IsDecoration || r is not IModifyableRenderable mr)
						continue;

					yield return mr.WithTint(FlashWhiteTint, mr.TintModifiers | TintModifiers.ReplaceColor).WithAlpha(0.55f);
				}
			}
		}

		sealed class CampaignActorFlashEffect : IEffect
		{
			readonly RA2CampaignRuntime runtime;

			public CampaignActorFlashEffect(RA2CampaignRuntime runtime)
			{
				this.runtime = runtime;
			}

			public void Tick(World world) { }

			public IEnumerable<IRenderable> Render(WorldRenderer wr)
			{
				return runtime.RenderFlashingActors(wr);
			}
		}

		public CPos? GetHouseBaseCenter(string houseName)
		{
			if (string.IsNullOrEmpty(houseName))
				return null;

			return houseBaseCenters.TryGetValue(houseName, out var cell) ? cell : null;
		}

		public CPos? GetHousePreferredTargetCell(string houseName)
		{
			if (string.IsNullOrEmpty(houseName))
				return null;

			return housePreferredTargetCells.TryGetValue(houseName, out var cell) ? cell : null;
		}

		public int? GetHousePreferredTargetType(string houseName)
		{
			if (string.IsNullOrEmpty(houseName))
				return null;

			return housePreferredTargetTypes.TryGetValue(houseName, out var targetType) ? targetType : null;
		}

		public IReadOnlyList<(string ActorType, CPos Cell)> GetExtraRebuildNodes(string houseName)
		{
			if (string.IsNullOrEmpty(houseName))
				return [];

			return extraRebuildNodesByHouse.TryGetValue(houseName, out var list) ? list : [];
		}

		public bool IsHouseDefeated(string houseName)
		{
			return !string.IsNullOrEmpty(houseName) && defeatedHouses.Contains(houseName);
		}

		public void FlashActor(Actor actor, int ticks)
		{
			if (actor == null || actor.Disposed || actor.IsDead)
				return;

			var duration = Math.Clamp(ticks, 15, 750);
			if (!flashingActorTicks.TryGetValue(actor.ActorID, out var cur) || duration > cur)
				flashingActorTicks[actor.ActorID] = duration;

			if (flashEffect == null)
			{
				var eff = new CampaignActorFlashEffect(this);
				flashEffect = eff;
				world.AddFrameEndTask(w =>
				{
					if (!w.Disposing && flashEffect == eff)
						w.Add(eff);
				});
			}
		}

		void SetBuildingPowered(Actor building, bool powered)
		{
			if (building == null || building.Disposed || building.IsDead)
				return;

			if (!powered)
			{
				if (poweredDownBuildingTokens.ContainsKey(building.ActorID))
					return;

				var lowPowerToken = building.GrantCondition("lowpower");
				var outageToken = building.GrantCondition("power-outage");
				poweredDownBuildingTokens[building.ActorID] = (lowPowerToken, outageToken);
			}
			else if (poweredDownBuildingTokens.TryGetValue(building.ActorID, out var tokens))
			{
				if (tokens.LowPowerToken != Actor.InvalidConditionToken)
					building.RevokeCondition(tokens.LowPowerToken);
				if (tokens.PowerOutageToken != Actor.InvalidConditionToken)
					building.RevokeCondition(tokens.PowerOutageToken);
				poweredDownBuildingTokens.Remove(building.ActorID);
			}
		}

		string GetCampaignGlobalScopeKey()
		{
			if (Info.IsCooperative || string.IsNullOrWhiteSpace(Info.MissionFilename))
				return null;

			var entry = RA2CampaignCatalog.FindByMapFilename(Info.MissionFilename);
			if (entry == null)
				return null;

			var era = entry.IsYurisRevenge ? "yr" : "ra2";
			return $"{era}-{entry.Track.ToString().ToLowerInvariant()}";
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

			// Load persistent cross-mission campaign globals for the current campaign track
			var globalScopeKey = GetCampaignGlobalScopeKey();
			if (!string.IsNullOrEmpty(globalScopeKey))
			{
				var progress = RA2CampaignProgress.Load();
				foreach (var gIdx in progress.GetGlobalVariables(globalScopeKey))
					globalVars[gIdx] = true;
			}

			// Create Team/Script/AI Trigger manager before initializing houses so high-IQ production can register
			teamManager = new RA2CampaignTeamManager(this, w, data, tables);

			// Initialize starting credits, tech levels, and AI houses
			InitializeHouses();

			// Build tag & trigger state machines
			InitializeTriggersAndTags();

			// Bind spawned map actors (tags, veterancy, initial missions, groups, power state)
			BindMapActors(w);

			// Snapshot live bridge segments near CellTags so E31 (BridgeDestroyed) never false-fires on empty cells
			SnapshotInitialBridgeActors(w);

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
			AllowWinBlocksRemaining = 0;
			consumedAllowWinTriggers.Clear();

			foreach (var trigDef in data.OrderedTriggers)
			{
				var ownerName = data.ResolveHouseNameByNameOrCountry(trigDef.HouseOrCountry);
				var diffMatches = MatchesDifficulty(trigDef.Easy, trigDef.Normal, trigDef.Hard);
				var enabled = !trigDef.InitiallyDisabled && diffMatches;
				var randDelay = ComputeRandomDelayTicks(trigDef);

				var state = new CampaignTriggerState(trigDef, ownerName, enabled, startTick: 0, randomDelayTicks: randDelay);
				triggers[trigDef.Id] = state;
				orderedTriggers.Add(state);

				// Retail AllowWinBlocks counter: count every trigger matching difficulty that executes Action 16 (AllowWin)
				if (diffMatches && trigDef.Actions.Any(a => a.TypeId == 16))
					AllowWinBlocksRemaining++;
			}

			foreach (var tagDef in data.Tags.Values)
			{
				var tagState = new CampaignTagState(tagDef);
				tags[tagDef.Id] = tagState;

				// Retail TagClass::Spring (0x6E53A0): walk FirstTrigger -> AttachedTriggerId linked list.
				// Every trigger in the chain shares this Tag's attached objects/cells and persistence,
				// and evaluates its own events independently.
				var currentTrigId = tagDef.TriggerId;
				var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				while (!string.IsNullOrEmpty(currentTrigId) && visited.Add(currentTrigId))
				{
					if (!tagsByTriggerId.TryGetValue(currentTrigId, out var list))
					{
						list = [];
						tagsByTriggerId[currentTrigId] = list;
					}

					if (!list.Contains(tagState))
						list.Add(tagState);

					if (!triggers.TryGetValue(currentTrigId, out var curTrig))
						break;

					currentTrigId = curTrig.Def.AttachedTriggerId;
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

		void ConsumeAllowWinBlock(CampaignTriggerState trig)
		{
			if (trig == null || !consumedAllowWinTriggers.Add(trig.Def.Id))
				return;

			if (trig.Def.Actions.Any(a => a.TypeId == 16) && AllowWinBlocksRemaining > 0)
				AllowWinBlocksRemaining--;
		}

		void SnapshotInitialBridgeActors(World w)
		{
			initialBridgeActorsByCellTag.Clear();
			if (data.CellTags.Count == 0)
				return;

			var bridgeActors = w.Actors
				.Where(a => !a.IsDead && a.IsInWorld && a.OccupiesSpace != null && IsBridgeActor(a))
				.ToList();

			if (bridgeActors.Count == 0)
				return;

			var maxDistSq = WDist.FromCells(3).LengthSquared;
			foreach (var cell in data.CellTags.Keys)
			{
				var cellPos = w.Map.CenterOfCell(cell);
				HashSet<uint> ids = null;
				foreach (var bridge in bridgeActors)
				{
					if ((bridge.CenterPosition - cellPos).HorizontalLengthSquared <= maxDistSq)
					{
						ids ??= [];
						ids.Add(bridge.ActorID);
					}
				}

				if (ids != null)
					initialBridgeActorsByCellTag[cell] = ids;
			}
		}

		static bool IsBridgeActor(Actor a)
		{
			var name = a.Info.Name;
			return name.StartsWith("bridge", StringComparison.OrdinalIgnoreCase)
				|| name.StartsWith("bridgb", StringComparison.OrdinalIgnoreCase)
				|| name.StartsWith("lobrd", StringComparison.OrdinalIgnoreCase);
		}

		int ComputeRandomDelayTicks(CampaignTriggerDef def)
		{
			// Matches retail TriggerClass::ResetTimers (0x726400): Event 51 = value / 2 + RandomRanged(0, value)
			foreach (var ev in def.Events)
			{
				if (ev.TypeId == 51 && ev.ParamValue > 0)
				{
					var totalSec = ev.ParamValue / 2 + world.SharedRandom.Next(0, ev.ParamValue + 1);
					return totalSec * 25;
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
					else if (binding.InitialMission.Equals("Hunt", StringComparison.OrdinalIgnoreCase)
						|| binding.InitialMission.Equals("Attack", StringComparison.OrdinalIgnoreCase))
					{
						foreach (var at in actor.TraitsImplementing<AutoTarget>())
							at.SetStance(actor, UnitStance.AttackAnything);

						if (actor.Info.HasTraitInfo<MobileInfo>() && actor.Info.HasTraitInfo<AttackBaseInfo>())
							actor.QueueActivity(false, new Hunt(actor));
					}
					else if (binding.InitialMission.Equals("Area Guard", StringComparison.OrdinalIgnoreCase))
					{
						foreach (var at in actor.TraitsImplementing<AutoTarget>())
							at.SetStance(actor, UnitStance.AttackAnything);
					}
					else if (binding.InitialMission.Equals("Enter", StringComparison.OrdinalIgnoreCase)
						&& actor.TraitOrDefault<Garrisoner>() != null)
					{
						var nearGarrison = w.Actors
							.Where(b => !b.IsDead && b.IsInWorld && b != actor && b.TraitOrDefault<Garrisonable>() != null
								&& (b.CenterPosition - actor.CenterPosition).HorizontalLengthSquared <= WDist.FromCells(4).LengthSquared)
							.OrderBy(b => (b.CenterPosition - actor.CenterPosition).HorizontalLengthSquared)
							.FirstOrDefault();
						if (nearGarrison != null)
							actor.QueueActivity(false, new EnterGarrison(actor, Target.FromActor(nearGarrison), Color.Yellow));
					}

					if (!binding.Powered && actor.Info.HasTraitInfo<BuildingInfo>())
						SetBuildingPowered(actor, powered: false);

					if (binding.Rebuild && actor.Info.HasTraitInfo<BuildingInfo>() && actor.Owner != null)
					{
						if (!extraRebuildNodesByHouse.TryGetValue(actor.Owner.InternalName, out var nodes))
						{
							nodes = [];
							extraRebuildNodesByHouse[actor.Owner.InternalName] = nodes;
						}

						nodes.Add((actor.Info.Name, actor.Location));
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

			// Westwood [Basic] HomeCell (default 98), fallback AltHomeCell, fallback Waypoint 98
			if (data.Basic.HomeCell >= 0 && data.Waypoints.TryGetValue(data.Basic.HomeCell, out var homeCell) && w.Map.Contains(homeCell))
			{
				CenterCampaignCamera(w.Map.CenterOfCell(homeCell));
				return;
			}

			if (data.Basic.AltHomeCell >= 0 && data.Waypoints.TryGetValue(data.Basic.AltHomeCell, out var altCell) && w.Map.Contains(altCell))
			{
				CenterCampaignCamera(w.Map.CenterOfCell(altCell));
				return;
			}

			if (data.Waypoints.TryGetValue(98, out var defaultHomeCell) && w.Map.Contains(defaultHomeCell))
			{
				CenterCampaignCamera(w.Map.CenterOfCell(defaultHomeCell));
				return;
			}

			var firstUnit = w.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld && a.Owner == humanPlayer
				&& (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<MobileInfo>()));
			if (firstUnit != null)
				CenterCampaignCamera(firstUnit.CenterPosition);
		}

		Vector2 ClampCampaignCameraScreenTarget(WPos targetPos)
		{
			var vp = worldRenderer.Viewport;
			var targetScreen = worldRenderer.ScreenPosition(targetPos);
			var vpSize = vp.ViewportSize;
			if (vpSize.Width <= 0 || vpSize.Height <= 0)
				return targetScreen;

			// Retail TacticalClass::SetTacticalPosition centers within the playable area (excluding the 234px sidebar)
			// and clamps viewport edges inside LocalSize so scripted pans never leave half the screen in off-map void.
			const float SidebarWidthPx = 234f;
			var zoom = Math.Max(0.25f, vp.Zoom);
			var sidebarWorldPx = SidebarWidthPx / zoom;
			var halfW = vpSize.Width * 0.5f;
			var halfH = vpSize.Height * 0.5f;

			var tl = worldRenderer.ScreenPxPosition(world.Map.ProjectedTopLeft);
			var br = worldRenderer.ScreenPxPosition(world.Map.ProjectedBottomRight);

			var desiredX = targetScreen.X + sidebarWorldPx * 0.5f;
			var desiredY = targetScreen.Y;

			var minX = tl.X + halfW;
			var maxX = br.X - halfW + sidebarWorldPx;
			var clampedX = minX <= maxX ? Math.Clamp(desiredX, minX, maxX) : (tl.X + br.X + sidebarWorldPx) * 0.5f;

			var minY = tl.Y + halfH;
			var maxY = br.Y - halfH;
			var clampedY = minY <= maxY ? Math.Clamp(desiredY, minY, maxY) : (tl.Y + br.Y) * 0.5f;

			return new Vector2(clampedX, clampedY);
		}

		void CenterCampaignCamera(WPos targetPos)
		{
			var clamped = ClampCampaignCameraScreenTarget(targetPos);
			worldRenderer.Viewport.Center(worldRenderer.ProjectedPosition(int2.FromVector(clamped)));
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

			// Track newly produced actors for E19/E20/E21/E22 (BuildBuilding/Unit/Infantry/Aircraft),
			// excluding script-spawned reinforcements so they never false-fire player build events
			if (SimulationTick > 0 && scriptSpawnDepth == 0 && !scriptSpawnedActorIds.Contains(actor.ActorID))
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
			poweredDownBuildingTokens.Remove(actor.ActorID);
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
			if (ScreenFlashTicks > 0)
				ScreenFlashTicks--;
			if (RadarBlackoutTicks > 0)
				RadarBlackoutTicks--;
			UpdateFlashingCameos();
			UpdateFlashingActors();
			UpdateCameraMovement();
			UpdateEvaSpeechQueue();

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

			// Handle AllowWin fallback (if all A16 AllowWin blocks have been cleared and all enemies are destroyed)
			if (AllowWinTriggered && AllowWinBlocksRemaining <= 0 && !MissionEnded && humanPlayer != null && SimulationTick % 25 == 0)
			{
				var anyEnemyAlive = world.Actors.Any(a => !a.IsDead && a.IsInWorld
					&& a.Owner != null && !a.Owner.NonCombatant
					&& a.Owner.RelationshipWith(humanPlayer) == PlayerRelationship.Enemy
					&& (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()));
				if (!anyEnemyAlive)
					TriggerMissionWin();
			}
		}

		void UpdateFlashingCameos()
		{
			if (flashingCameoTicks.Count == 0)
			{
				FlashingCameoTicks = 0;
				FlashingCameoActor = null;
				return;
			}

			List<string> expired = null;
			string topActor = null;
			var topTicks = 0;
			foreach (var kv in flashingCameoTicks.ToList())
			{
				var next = kv.Value - 1;
				if (next <= 0)
				{
					expired ??= [];
					expired.Add(kv.Key);
				}
				else
				{
					flashingCameoTicks[kv.Key] = next;
					if (next > topTicks)
					{
						topTicks = next;
						topActor = kv.Key;
					}
				}
			}

			if (expired != null)
			{
				foreach (var key in expired)
					flashingCameoTicks.Remove(key);
			}

			FlashingCameoActor = topActor;
			FlashingCameoTicks = topTicks;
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
				CenterCampaignCamera(cameraJumpPos);
				return;
			}

			if (cameraPanTarget.HasValue)
			{
				var targetScreen = ClampCampaignCameraScreenTarget(cameraPanTarget.Value);
				var currentScreen = worldRenderer.Viewport.CenterLocation;
				var delta = targetScreen - currentScreen;
				var dist = delta.Length();
				var stepPx = Math.Clamp(cameraPanSpeed * 2.5f, 2.5f, 24f);
				if (dist <= stepPx)
				{
					worldRenderer.Viewport.Center(worldRenderer.ProjectedPosition(int2.FromVector(targetScreen)));
					cameraPanTarget = null;
				}
				else
				{
					worldRenderer.Viewport.Scroll(delta * (stepPx / dist) * worldRenderer.Viewport.Zoom, ignoreBorders: true);
				}
			}
		}

		void PollSpatialAndHealthEvents()
		{
			// WorldActor ticks before PlayerActor (Shroud), so after A051/A101 reshrouding wait for
			// Shroud.Tick() to resolve newly un-explored cells before recording fresh discovery events.
			var suppressDiscovery = discoverySuppressTicks > 0;
			if (discoverySuppressTicks > 0)
			{
				discoverySuppressTicks--;
				if (discoverySuppressTicks == 0)
					ResetDiscoveryForUnexploredCells();
			}

			// 1. Poll HP drops and shroud discovery for tagged actors (every tick for snappy response)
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
							actorDamagedOnce.Add(a.ActorID);

						actorLastHp[a.ActorID] = health.HP;
						actorMaxHp[a.ActorID] = health.MaxHP;
					}

					// Check shroud discovery (E4)
					if (!suppressDiscovery && humanPlayer != null && a.OccupiesSpace != null
						&& !actorDiscovered.Contains(a.ActorID) && humanPlayer.Shroud.IsExplored(a.Location))
					{
						actorDiscovered.Add(a.ActorID);
					}
				}
			}

			// 2. Poll CellTags (every 4 ticks for high performance across maps with 300+ celltags)
			if (data.CellTags.Count > 0 && SimulationTick % 4 == 0)
			{
				// Clear transient cell occupancy so repeating CellTag triggers stop firing once units leave
				cellTagEnteredHouses.Clear();

				foreach (var kv in data.CellTags)
				{
					var cell = kv.Key;
					if (!suppressDiscovery && humanPlayer != null && !cellTagDiscovered.Contains(cell) && humanPlayer.Shroud.IsExplored(cell))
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

				// Retail TriggerClass::Spring (0x7264C0): evaluate ALL events (no early break)
				// so sticky events latch even while sibling events are still pending.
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
						continue;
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
			return eventTypeId is 2 or 4 or 7 or 19 or 20 or 21 or 22 or 25 or 26 or 29 or 33 or 38 or 39 or 40 or 41 or 42 or 43 or 48;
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
						if (persistence == 1)
						{
							if (tag.AttachedCells.Count > 0)
							{
								foreach (var cell in tag.AttachedCells)
								{
									if (cellTagEnteredHouses.TryGetValue(cell, out var entered)
										&& (requiredHouse == null ? entered.Count > 0 : entered.Contains(requiredHouse)))
										tag.SatisfiedCells.Add(cell);
								}

								if (tag.SatisfiedCells.Count >= tag.AttachedCells.Count)
									return true;
							}

							if (tag.AttachedActors.Count > 0)
							{
								foreach (var a in tag.AttachedActors)
								{
									if (a != null && !a.Disposed && ActorEnteredBy(a, requiredHouse))
										tag.SatisfiedActorIds.Add(a.ActorID);
								}

								if (tag.AttachedActors.All(a => a == null || a.Disposed || tag.SatisfiedActorIds.Contains(a.ActorID)))
									return true;
							}

							continue;
						}

						foreach (var cell in tag.AttachedCells)
						{
							if (cellTagEnteredHouses.TryGetValue(cell, out var entered)
								&& (requiredHouse == null ? entered.Count > 0 : entered.Contains(requiredHouse)))
								return true;
						}

						foreach (var a in tag.AttachedActors)
						{
							if (a != null && !a.Disposed && ActorEnteredBy(a, requiredHouse))
								return true;
						}
					}

					return false;
				}

				case 2: // SpiedBy (house index or -1 = any)
				{
					var requiredHouse = ev.ParamValue < 0 ? null : data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					return AttachedActorsMatch(linkedTags, persistence, a =>
						requiredHouse == null
							? actorInfiltrated.Contains(a.ActorID)
							: (actorInfiltratedByHouses.TryGetValue(a.ActorID, out var houses) && houses.Contains(requiredHouse))
								|| (actorInfiltrated.Contains(a.ActorID) && !actorInfiltratedByHouses.ContainsKey(a.ActorID)));
				}

				case 4: // DiscoveredByPlayer
				{
					if (linkedTags == null)
						return false;

					foreach (var tag in linkedTags)
					{
						if (persistence == 1)
						{
							if (tag.AttachedActors.Count > 0
								&& tag.AttachedActors.All(a => a == null || a.Disposed || actorDiscovered.Contains(a.ActorID)))
								return true;
							if (tag.AttachedCells.Count > 0
								&& tag.AttachedCells.All(cellTagDiscovered.Contains))
								return true;
							continue;
						}

						foreach (var a in tag.AttachedActors)
							if (a != null && actorDiscovered.Contains(a.ActorID))
								return true;
						foreach (var cell in tag.AttachedCells)
							if (cellTagDiscovered.Contains(cell))
								return true;
					}

					return false;
				}

				case 5: // HouseDiscovered
				{
					var hName = data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					return !string.IsNullOrEmpty(hName) && houseDiscovered.ContainsKey(hName);
				}

				case 6: // Attacked (by anybody)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedOnce.Contains(a.ActorID));

				case 7: // Destroyed (by combat)
				{
					if (linkedTags == null || linkedTags.Count == 0)
						return false;

					foreach (var tag in linkedTags)
					{
						if (tag.AttachedActors.Count == 0)
							continue;

						if (persistence == 1)
						{
							if (tag.AttachedActors.All(a => a == null || ((a.IsDead || a.Disposed) && actorDestroyedByCombat.Contains(a.ActorID))))
								return true;
						}
						else
						{
							if (tag.AttachedActors.Any(a => a != null && (a.IsDead || a.Disposed) && actorDestroyedByCombat.Contains(a.ActorID)))
								return true;
						}
					}

					return false;
				}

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
							if (tag.AttachedActors.All(a => a == null || a.IsDead || a.Disposed))
								return true;
						}
						else
						{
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
					return missionTimerStarted && !MissionTimerActive && MissionTimerTicks == 0;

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

				case 25: // CrossesHorizontalLine (Westwood ry == cell ry; ParamValue < 0 = any house, 0 = house 0)
				case 26: // CrossesVerticalLine (Westwood rx == cell rx; ParamValue < 0 = any house, 0 = house 0)
				{
					var requiredHouse = ev.ParamValue < 0 ? null : data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					if (linkedTags == null)
						return false;

					var mapWidth = data.FullSize.X;
					var gridType = world.Map.Grid.Type;

					foreach (var tag in linkedTags)
					{
						foreach (var cell in tag.AttachedCells)
						{
							var hasRawCell = data.RawCellTagCoords.TryGetValue(cell, out var rawCell);
							foreach (var a in world.Actors)
							{
								if (a.IsDead || !a.IsInWorld || a.Owner == null || !a.Info.HasTraitInfo<MobileInfo>())
									continue;
								if (requiredHouse != null && !a.Owner.InternalName.Equals(requiredHouse, StringComparison.OrdinalIgnoreCase))
									continue;

								if (hasRawCell && mapWidth > 0)
								{
									var rawActor = CampaignMissionData.EncodeWestwoodCell(a.Location, mapWidth, gridType);
									if (ev.TypeId == 25 && rawActor.Y == rawCell.Y)
										return true;
									if (ev.TypeId == 26 && rawActor.X == rawCell.X)
										return true;
								}
								else
								{
									if (ev.TypeId == 25 && a.Location.Y == cell.Y)
										return true;
									if (ev.TypeId == 26 && a.Location.X == cell.X)
										return true;
								}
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
							if (world.ActorMap.GetActorsAt(cell).Any(a =>
								a.Info.Name.EndsWith("_d", StringComparison.OrdinalIgnoreCase)))
								return true;

							if (initialBridgeActorsByCellTag.TryGetValue(cell, out var bridgeIds))
							{
								foreach (var bridgeId in bridgeIds)
								{
									var bridge = world.GetActorById(bridgeId);
									if (bridge == null || bridge.Disposed || bridge.IsDead || !bridge.IsInWorld)
										return true;
								}
							}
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
					return AttachedActorsMatch(linkedTags, persistence, a => actorSelectedByPlayer.Contains(a.ActorID));

				case 36: // LocalIsSet
					return GetLocalVariable(ev.ParamValue);

				case 37: // LocalIsCleared
					return !GetLocalVariable(ev.ParamValue);

				case 38: // FirstDamaged (combat)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedCombat.Contains(a.ActorID));

				case 39: // HalfHealth (combat)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedCombat.Contains(a.ActorID) && HasHealthFractionAtMost(a, 50));

				case 40: // QuarterHealth (combat)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedCombat.Contains(a.ActorID) && HasHealthFractionAtMost(a, 25));

				case 41: // FirstDamaged (any)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedOnce.Contains(a.ActorID));

				case 42: // HalfHealth (any)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedOnce.Contains(a.ActorID) && HasHealthFractionAtMost(a, 50));

				case 43: // QuarterHealth (any)
					return AttachedActorsMatch(linkedTags, persistence, a => actorDamagedOnce.Contains(a.ActorID) && HasHealthFractionAtMost(a, 25));

				case 44: // AttackedByHouse (house index or -1 = any; includes combat damage and mind control)
				{
					var requiredHouse = ev.ParamValue < 0 ? null : data.ResolveHouseNameByIndex(ev.ParamValue, trig.OwnerHouseName);
					return AttachedActorsMatch(linkedTags, persistence, a =>
						actorAttackedByHouses.TryGetValue(a.ActorID, out var houses)
						&& (requiredHouse == null ? houses.Count > 0 : houses.Contains(requiredHouse)));
				}

				case 47: // ElapsedScenarioTime (seconds since mission start)
					return SimulationTick >= ev.ParamValue * 25;

				case 51: // RandomDelay (seconds since trigger enabled/reset, retail 0x726400)
					return SimulationTick - trig.TimerStartTick >= trig.RandomDelayTicks;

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

				case 60: // TechTypeExists (global count across all houses, retail TEventClass::Occurred)
				{
					var tName = NormalizeActorType(ev.StringParam);
					if (string.IsNullOrEmpty(tName))
						return false;

					var count = world.Actors.Count(a => !a.IsDead && a.IsInWorld
						&& a.Info.Name.Equals(tName, StringComparison.OrdinalIgnoreCase));
					return count >= Math.Max(1, ev.ParamValue);
				}

				case 61: // TechTypeDoesNotExist (global check across all houses)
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

		bool ActorEnteredBy(Actor a, string requiredHouse)
		{
			if (actorEnteredByHouses.TryGetValue(a.ActorID, out var enteredHouses)
				&& (requiredHouse == null ? enteredHouses.Count > 0 : enteredHouses.Contains(requiredHouse)))
				return true;

			if (a.IsDead || !a.IsInWorld || a.OccupiesSpace == null)
				return false;

			foreach (var other in world.ActorMap.GetActorsAt(a.Location))
			{
				if (other == a || other.IsDead || other.Owner == null)
					continue;
				if (requiredHouse == null || other.Owner.InternalName.Equals(requiredHouse, StringComparison.OrdinalIgnoreCase))
					return true;
			}

			return false;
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

				// Clear discrete per-actor entry events for attached actors so repeating E01 fires once per entry
				if (linkedTags != null)
				{
					foreach (var tag in linkedTags)
					{
						foreach (var a in tag.AttachedActors)
						{
							if (a != null)
								actorEnteredByHouses.Remove(a.ActorID);
						}
					}
				}
			}
			else
			{
				// One-shot trigger: disable after firing
				trig.Enabled = false;
			}

			// Retail TagClass::Spring (0x6E53A0): firing a trigger NEVER force-fires AttachedTriggerId.
			// AttachedTriggerId is simply the next trigger sharing the same Tag, evaluated independently.
			foreach (var action in trig.Def.Actions)
				ExecuteAction(trig, action, linkedTags);
		}

		void ExecuteAction(CampaignTriggerState trig, CampaignActionDef action, List<CampaignTagState> linkedTags)
		{
			var ownerHouse = FindPlayer(trig.OwnerHouseName);

			switch (action.TypeId)
			{
				case 0: // NoAction
					break;

				case 1: // Win (target house index)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target == null || humanPlayer == null || target == humanPlayer || target.IsAlliedWith(humanPlayer))
						TriggerMissionWin();
					else
						TriggerMissionLose();
					break;
				}

				case 2: // Lose (target house index)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName));
					if (target == null || humanPlayer == null || target == humanPlayer)
						TriggerMissionLose();
					else
						defeatedHouses.Add(target.InternalName);
					break;
				}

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
						ConsumeAllowWinBlock(toDestroy);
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

				case 16: // AllowWin (retail AllowWinBlocks counter)
					AllowWinTriggered = true;
					ConsumeAllowWinBlock(trig);
					break;

				case 17: // RevealAroundWaypoint (retail RevealTriggerRadius, default 9)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						RevealAroundCell(cell, data.RevealTriggerRadius);
					break;
				}

				case 101: // ShroudAroundWaypoint (retail TAction 101 hides/reshrouds around waypoint with RevealTriggerRadius)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						ShroudAroundCell(cell, data.RevealTriggerRadius);
					break;
				}

				case 18: // RevealZoneOfWaypoint (retail MapClass::RevealZone 0x57B790: connected passable zone flood-fill)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						RevealZoneOfCell(cell);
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
					missionTimerStarted = true;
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
					if (MissionTimerTicks > 0)
						missionTimerStarted = true;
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

				case 35: // SetPreferredTarget (retail house+0x54EC QuarryType for AI targeting)
					if (ownerHouse != null)
						housePreferredTargetTypes[ownerHouse.InternalName] = action.IntParam;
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
					if (action.ExtraParam3 > 0 && action.ExtraParam4 > 0)
						ActiveLocalBounds = new Rectangle(action.ExtraParam1, action.ExtraParam2, action.ExtraParam3, action.ExtraParam4);
					break;
				}

				case 41: // PlayAnimAt (animIndex in IntParam, waypoint in TailParam)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
					{
						var animName = tables.ResolveAnimationName(action.IntParam);
						if (!TrySpawnAnimAtCell(cell, animName))
							SpawnEffectPingAt(cell, Color.OrangeRed);
					}

					break;
				}

				case 42: // DoExplosionAt (weaponIndex in IntParam, waypoint in TailParam)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
					{
						var weapon = tables.ResolveWeaponByIndex(action.IntParam);
						var damage = weapon != null && weapon.Damage > 0 ? weapon.Damage : 400;
						ApplyExplosionAtCell(cell, destroyBridges: false, damage: damage);
						if (!TrySpawnAnimAtCell(cell, "twlt070"))
							SpawnEffectPingAt(cell, Color.OrangeRed);
						PlaySoundByName("expnew09", world.Map.CenterOfCell(cell));
					}

					break;
				}

				case 63: // BreakBridge / ApplyDamage at waypoint
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						ApplyExplosionAtCell(cell, destroyBridges: true, damage: 400);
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

				case 46: // LockInput / DisableUserInput (retail 0x684240: locks indefinitely until Action 47 or mission end)
					SetInputLocked(true);
					break;

				case 47: // UnlockInput / EnableUserInput (retail 0x684290)
					SetInputLocked(false);
					break;

				case 48: // PanCameraToWaypoint (speed in IntParam, waypoint in TailParam)
					if (data.Waypoints.TryGetValue(action.WaypointIndex, out var panCell) && world.Map.Contains(panCell))
					{
						cameraPanTarget = world.Map.CenterOfCell(panCell);
						cameraPanSpeed = Math.Clamp(action.IntParam, 1, 8);
					}

					break;

				case 51: // ReshroudMap (retail MapClass::Reshroud 0x577AB0)
					ReshroudHumanPlayerMap();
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
					if (linkedTags != null)
					{
						var powerOn = action.TypeId == 62;
						foreach (var tag in linkedTags)
						{
							foreach (var a in tag.AttachedActors)
								SetBuildingPowered(a, powerOn);
						}
					}

					break;

				case 70: // DestroyTag (destroys tag and all chained triggers on it)
					if (tags.TryGetValue(action.StringParam, out var tagToDestroy))
					{
						tagToDestroy.Destroyed = true;
						var curId = tagToDestroy.Def.TriggerId;
						var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
						while (!string.IsNullOrEmpty(curId) && visited.Add(curId) && triggers.TryGetValue(curId, out var t))
						{
							t.Enabled = false;
							t.Destroyed = true;
							ConsumeAllowWinBlock(t);
							curId = t.Def.AttachedTriggerId;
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

				case 76: // RatioAITriggerTeam
				case 77: // RatioTeamAircraft
				case 78: // RatioTeamInfantry
				case 79: // RatioTeamBuildings
					teamManager?.SetHouseTeamRatio(trig.OwnerHouseName, action.TypeId, action.IntParam);
					break;

				case 80: // ReinforceTeamAtWaypoint
					teamManager?.ReinforceTeam(action.StringParam, waypointOverride: action.WaypointIndex, chronoWarp: false);
					break;

				case 81: // WakeupGroup (retail 0x6E03B0: wakes all units assigned to group IntParam)
				{
					var wokeAny = false;
					if (action.IntParam >= 0)
					{
						foreach (var a in world.Actors)
						{
							if (a.IsDead || !a.IsInWorld || GetActorGroup(a) != action.IntParam)
								continue;

							foreach (var at in a.TraitsImplementing<AutoTarget>())
								at.SetStance(a, UnitStance.Defend);
							wokeAny = true;
						}
					}

					if (!wokeAny && linkedTags != null)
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
				}

				case 88: // PlayParticleSystemAt (waypoint or attached actor)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
						StartParticleEffect(wpIdx, cell);
					break;
				}

				case 89: // StopParticleSystem
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (activeParticleEffects.TryGetValue(wpIdx, out var eff))
					{
						world.AddFrameEndTask(w => w.Remove(eff));
						activeParticleEffects.Remove(wpIdx);
					}
					else if (activeParticleEffects.Count > 0)
					{
						foreach (var kv in activeParticleEffects)
						{
							var e = kv.Value;
							world.AddFrameEndTask(w => w.Remove(e));
						}

						activeParticleEffects.Clear();
					}

					break;
				}

				case 90: // LightningStrikeAt (waypoint)
				case 102: // WeatherStrike / LightningStormAt (waypoint)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (data.Waypoints.TryGetValue(wpIdx, out var cell))
					{
						ApplyExplosionAtCell(cell, destroyBridges: false, damage: 400);
						if (!TrySpawnAnimAtCell(cell, "wethrbolt1") && !TrySpawnAnimAtCell(cell, "ionbeam"))
							SpawnEffectPingAt(cell, Color.DeepSkyBlue);
						PlaySoundByName("sweastor", world.Map.CenterOfCell(cell));
					}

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

				case 104: // FlashTeam (retail frames in TailParam, 15 FPS -> 25 TPS)
				{
					var frames = int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 70;
					teamManager?.FlashTeam(action.StringParam, ScaleRetailFlashFrames(frames, 70));
					break;
				}

				case 106: // SetTechLevel (building/unit type in StringParam, new tech level in TailParam)
				{
					var actorType = NormalizeActorType(action.StringParam);
					if (!string.IsNullOrEmpty(actorType)
						&& int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var newTechLevel))
					{
						var enable = newTechLevel <= 10;
						var targetPlayer = ownerHouse ?? humanPlayer;
						targetPlayer?.PlayerActor.TraitOrDefault<TechTree>()?.SetItemOverride(actorType, enable);
						if (humanPlayer != null && humanPlayer != targetPlayer && (ownerHouse == null || ownerHouse.IsAlliedWith(humanPlayer)))
							humanPlayer.PlayerActor.TraitOrDefault<TechTree>()?.SetItemOverride(actorType, enable);
					}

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
						BeginScriptSpawn();
						try
						{
							world.CreateActor("crate",
							[
								new OwnerInit(world.WorldActor.Owner),
								new LocationInit(crateCell)
							]);
						}
						finally
						{
							EndScriptSpawn();
						}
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

				case 113: // Cheer (retail HouseClass::Cheer 0x50C8C0: animate all eligible infantry + CheerSound)
				{
					var target = FindPlayer(data.ResolveHouseNameByIndex(action.IntParam, trig.OwnerHouseName)) ?? humanPlayer;
					if (target != null)
						TriggerHouseCheer(target, audibleToAll: true);

					break;
				}

				case 114: // SetSidebarTab (retail 0x6E4100: 0=Building, 1=Support, 2=Infantry, 3=Vehicle)
					pendingProductionGroup = action.IntParam switch
					{
						0 => "Building",
						1 => "Support",
						2 => "Infantry",
						3 => "Vehicle",
						_ => null
					};
					break;

				case 115: // FlashCameo (Base RA2 numeric TechnoTypeClass::Array index OR YR INI string ID; retail 15-FPS frames in TailParam)
				{
					var resolvedType = tables?.ResolveTechnoType(action.StringParam) ?? action.StringParam;
					var cameoType = NormalizeActorType(resolvedType);
					if (!string.IsNullOrEmpty(cameoType))
					{
						var frames = int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 75;
						FlashCameo(cameoType, ScaleRetailFlashFrames(frames, 75));
					}

					break;
				}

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
						BeginScriptSpawn();
						try
						{
							world.CreateActor(bType,
							[
								new OwnerInit(ownerHouse),
								new LocationInit(cell),
								new SkipMakeAnimsInit()
							]);
						}
						finally
						{
							EndScriptSpawn();
						}
					}

					break;
				}

				case 127: // ScreenFlash / ChronoWarpEffect
					ScreenFlashColor = Color.FromArgb(200, 180, 235, 255);
					ScreenFlashTicks = Math.Clamp(action.IntParam, 15, 75);
					break;

				case 128: // TeleportAllUnitsToWaypoint (retail 0x50D4F0: chrono-warp all mobile units of house to waypoint)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					var targetOwner = ownerHouse ?? humanPlayer;
					if (targetOwner != null && data.Waypoints.TryGetValue(wpIdx, out var destCell) && world.Map.Contains(destCell))
					{
						var units = world.Actors
							.Where(a => !a.IsDead && a.IsInWorld && a.Owner == targetOwner
								&& a.Info.HasTraitInfo<MobileInfo>() && !a.Info.HasTraitInfo<BuildingInfo>())
							.ToList();

						var ringRadius = 0;
						var candidates = world.Map.FindTilesInCircle(destCell, Math.Max(4, (int)Math.Ceiling(Math.Sqrt(units.Count)) + 3))
							.Where(world.Map.Contains)
							.ToList();
						var usedCells = new HashSet<CPos>();

						foreach (var unit in units)
						{
							var mobile = unit.TraitOrDefault<Mobile>();
							if (mobile == null)
								continue;

							var chosen = destCell;
							var found = false;
							foreach (var c in candidates)
							{
								if (usedCells.Contains(c))
									continue;

								if (mobile.CanEnterCell(c))
								{
									chosen = c;
									found = true;
									break;
								}
							}

							if (!found)
								chosen = candidates.FirstOrDefault(c => mobile.CanEnterCell(c, ignoreActor: null, BlockedByActor.None));

							usedCells.Add(chosen);
							TryTeleportActorToCell(unit, chosen, playChronoEffects: ringRadius < 3);
							ringRadius++;
						}

						PlaySoundByName("schrwar1", world.Map.CenterOfCell(destCell));
						ScreenFlashColor = Color.FromArgb(160, 180, 235, 255);
						ScreenFlashTicks = Math.Max(ScreenFlashTicks, 20);
					}

					break;
				}

				case 129: // SetSuperweaponCharge (superweaponIndex in IntParam, percent in TailParam)
				case 132: // SetSuperweaponRechargeTime (superweaponIndex in IntParam, retail 15-FPS ticks in TailParam)
				{
					var swMgr = ownerHouse?.PlayerActor.TraitOrDefault<SupportPowerManager>();
					if (swMgr != null && int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var paramVal))
					{
						var retailSwName = tables.ResolveSuperWeaponName(action.IntParam);
						var matching = swMgr.Powers.Values
							.Where(p => MatchesSuperWeaponKey(retailSwName, p.Key))
							.ToList();

						if (matching.Count == 0 && string.IsNullOrEmpty(retailSwName))
							matching.AddRange(swMgr.Powers.Values);

						foreach (var power in matching)
						{
							if (action.TypeId == 129)
							{
								var pct = Math.Clamp(paramVal, 0, 100);
								var remaining = power.TotalTicks * (100 - pct) / 100;
								power.SetRemainingTicks(remaining);
							}
							else
							{
								var openRaTicks = Math.Max(0, paramVal * 25 / 15);
								power.SetRemainingTicks(openRaTicks);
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

				case 131: // FlashBuildingsOfType (buildingName in StringParam, retail 15-FPS frames in TailParam)
				{
					var bType = NormalizeActorType(action.StringParam);
					var frames = int.TryParse(action.TailParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 60;
					var durationTicks = ScaleRetailFlashFrames(frames, 60);
					if (!string.IsNullOrEmpty(bType))
					{
						foreach (var a in world.Actors)
						{
							if (!a.IsDead && a.IsInWorld && a.Info.Name.Equals(bType, StringComparison.OrdinalIgnoreCase))
								FlashActor(a, durationTicks);
						}
					}

					break;
				}

				case 135: // SetPreferredTargetCell (retail house+0x54F0)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (ownerHouse != null && data.Waypoints.TryGetValue(wpIdx, out var targetCell) && world.Map.Contains(targetCell))
						housePreferredTargetCells[ownerHouse.InternalName] = targetCell;
					break;
				}

				case 136: // ClearPreferredTargetCell
					if (ownerHouse != null)
						housePreferredTargetCells.Remove(ownerHouse.InternalName);
					break;

				case 137: // SetBaseCenter (retail house+0x5494)
				{
					var wpIdx = action.WaypointIndex >= 0 ? action.WaypointIndex : action.IntParam;
					if (ownerHouse != null && data.Waypoints.TryGetValue(wpIdx, out var baseCell) && world.Map.Contains(baseCell))
						houseBaseCenters[ownerHouse.InternalName] = baseCell;
					break;
				}

				case 139: // CreateRadarOutage (retail 0x50BCD0: IntParam is duration in 15-FPS frames)
				{
					var durationTicks = Math.Max(25, action.IntParam * 25 / 15);
					RadarBlackoutTicks = Math.Max(RadarBlackoutTicks, durationTicks);
					ScreenFlashColor = Color.FromArgb(90, 220, 235, 255);
					ScreenFlashTicks = Math.Max(ScreenFlashTicks, 15);
					break;
				}
			}
		}

		void ShowMissionBannerAndObjective(string text)
		{
			var clean = RA2CampaignRetailTables.SanitizeWestwoodText(text).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
			if (string.IsNullOrEmpty(clean))
				return;

			var isDuplicateActive = ActiveBannerTicks > 0 && string.Equals(ActiveBannerText, clean, StringComparison.Ordinal);
			ActiveBannerText = clean;
			ActiveBannerTicks = 216; // Retail MessageDelay (0.6) * 900 * 16 ms = 8640 ms (~216 ticks at 25 Hz)

			if (!isDuplicateActive)
			{
				var side = humanPlayer?.Faction.Side ?? "";
				var color = Widgets.RA2MessageListWidget.ResolveCampaignMessageColor(side);
				pendingCampaignMessages.Enqueue(new RA2CampaignMessage(
					clean,
					color,
					Widgets.RA2MessageListWidget.DefaultDurationMs,
					IsSilent: false,
					IsTyping: true));
			}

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
			SetInputLocked(false);
			SetVideoPauseInputLocked(false);

			// Record mission completion and campaign global variables persistently in SupportDir
			if (!string.IsNullOrWhiteSpace(Info.MissionFilename))
			{
				var progress = RA2CampaignProgress.Load();
				progress.MarkCompleted(Info.MissionFilename, Difficulty);
				var scopeKey = GetCampaignGlobalScopeKey();
				if (!string.IsNullOrEmpty(scopeKey))
				{
					var activeGlobals = globalVars.Where(kv => kv.Value).Select(kv => kv.Key);
					progress.SetGlobalVariables(scopeKey, activeGlobals);
				}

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

			// Retail victory celebration: trigger human player cheer if A113 didn't just fire
			var cheerMgr = humanPlayer.PlayerActor.TraitOrDefault<CheerManager>();
			if (cheerMgr == null || world.WorldTick - cheerMgr.LastCheerTick > 75)
				TriggerHouseCheer(humanPlayer, audibleToAll: false);
		}

		public int TriggerHouseCheer(Player target, bool playSound = true, bool audibleToAll = false)
		{
			if (target == null)
				return 0;

			var cheerMgr = target.PlayerActor.TraitOrDefault<CheerManager>();
			if (cheerMgr != null)
				return cheerMgr.TriggerCheer(playSound, ignoreCooldown: true, audibleToAll: audibleToAll);

			return CheerManager.CheerPlayer(target, playSound, audibleToAll);
		}

		void TriggerMissionLose()
		{
			if (MissionEnded || humanPlayer == null)
				return;

			MissionEnded = true;
			SetInputLocked(false);
			SetVideoPauseInputLocked(false);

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

		enum ShroudZoneDomain
		{
			Impassable,
			Land,
			Water
		}

		public void RevealAroundCell(CPos center, int radiusCells)
		{
			RevealCircleForPlayer(world, humanPlayer, center, radiusCells);
		}

		public void RevealZoneOfCell(CPos startCell)
		{
			RevealZoneForPlayer(world, humanPlayer, startCell);
		}

		public void ShroudAroundCell(CPos center, int radiusCells)
		{
			ShroudCircleForPlayer(world, humanPlayer, center, radiusCells);
			if (humanPlayer != null && radiusCells >= 0)
			{
				var shrouded = new HashSet<CPos>(world.Map.FindTilesInCircle(center, radiusCells));
				cellTagDiscovered.RemoveWhere(shrouded.Contains);
				actorDiscovered.RemoveWhere(actorId =>
				{
					var actor = world.GetActorById(actorId);
					return actor == null || actor.Disposed || actor.IsDead || !actor.IsInWorld
						|| (actor.OccupiesSpace != null && shrouded.Contains(actor.Location));
				});
			}

			discoverySuppressTicks = 2;
		}

		public void ReshroudHumanPlayerMap()
		{
			if (humanPlayer == null)
				return;

			humanPlayer.Shroud.ResetExploration();
			cellTagDiscovered.Clear();
			actorDiscovered.Clear();
			houseDiscovered.Clear();
			discoverySuppressTicks = 2;
		}

		public void ResetDiscoveryForUnexploredCells()
		{
			if (humanPlayer == null)
				return;

			cellTagDiscovered.RemoveWhere(cell => !humanPlayer.Shroud.IsExplored(cell));

			actorDiscovered.RemoveWhere(actorId =>
			{
				var actor = world.GetActorById(actorId);
				return actor == null || actor.Disposed || actor.IsDead || !actor.IsInWorld
					|| (actor.OccupiesSpace != null && !humanPlayer.Shroud.IsExplored(actor.Location));
			});

			if (houseDiscovered.Count > 0)
			{
				foreach (var houseName in houseDiscovered.Keys.ToList())
				{
					var player = FindPlayer(houseName);
					if (player == null)
					{
						houseDiscovered.Remove(houseName);
						continue;
					}

					var anyExplored = world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == player
						&& a.OccupiesSpace != null && humanPlayer.Shroud.IsExplored(a.Location));
					if (!anyExplored)
						houseDiscovered.Remove(houseName);
				}
			}
		}

		public static void RevealCircleForPlayer(World world, Player player, CPos center, int radiusCells)
		{
			if (world == null || player == null || radiusCells < 0)
				return;

			var projected = new List<PPos>();
			foreach (var cell in world.Map.FindTilesInCircle(center, radiusCells))
			{
				if (!world.Map.Contains(cell))
					continue;

				projected.AddRange(world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)));
			}

			if (projected.Count > 0)
				player.Shroud.ExploreProjectedCells(projected);
		}

		public static void ShroudCircleForPlayer(World world, Player player, CPos center, int radiusCells)
		{
			if (world == null || player == null || radiusCells < 0)
				return;

			var projected = new List<PPos>();
			foreach (var cell in world.Map.FindTilesInCircle(center, radiusCells))
			{
				if (!world.Map.Contains(cell))
					continue;

				projected.AddRange(world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)));
			}

			if (projected.Count > 0)
				player.Shroud.UnexploreProjectedCells(projected);
		}

		/// <summary>
		/// Reveals the entire connected passable terrain zone containing <paramref name="startCell"/>
		/// (matching retail MapClass::RevealZone 0x57B790 so island waypoints such as Alcatraz or Pearl Harbor
		/// reveal the whole island and its 2-cell cliff/shoreline halo without leaking across water).
		/// </summary>
		public static int RevealZoneForPlayer(World world, Player player, CPos startCell)
		{
			if (world == null || player == null || !world.Map.Contains(startCell))
				return 0;

			var map = world.Map;
			var seedCell = startCell;
			var seedDomain = ClassifyShroudZoneDomain(map, seedCell);

			// If the waypoint sits on an impassable cliff/rock edge, pick the nearest passable neighbor within 3 cells
			if (seedDomain == ShroudZoneDomain.Impassable)
			{
				var found = false;
				foreach (var candidate in map.FindTilesInCircle(startCell, 3))
				{
					if (!map.Contains(candidate))
						continue;

					var d = ClassifyShroudZoneDomain(map, candidate);
					if (d != ShroudZoneDomain.Impassable)
					{
						seedCell = candidate;
						seedDomain = d;
						found = true;
						break;
					}
				}

				if (!found)
				{
					RevealCircleForPlayer(world, player, startCell, 9);
					return 0;
				}
			}

			var visited = new HashSet<CPos> { seedCell };
			var boundary = new List<CPos>();
			var queue = new Queue<CPos>();
			queue.Enqueue(seedCell);

			ReadOnlySpan<CVec> cardinalOffsets =
			[
				new CVec(1, 0),
				new CVec(-1, 0),
				new CVec(0, 1),
				new CVec(0, -1)
			];

			while (queue.Count > 0)
			{
				var cur = queue.Dequeue();
				var curHeight = map.Height[cur];
				var isBoundary = false;

				for (var i = 0; i < cardinalOffsets.Length; i++)
				{
					var next = cur + cardinalOffsets[i];
					if (!map.Contains(next))
					{
						isBoundary = true;
						continue;
					}

					if (visited.Contains(next))
						continue;

					var nextDomain = ClassifyShroudZoneDomain(map, next);
					if (nextDomain != seedDomain)
					{
						isBoundary = true;
						continue;
					}

					// On land, prevent flood-fill from jumping sheer cliff height steps (ramps change by <= 1 per cell)
					if (seedDomain == ShroudZoneDomain.Land && Math.Abs(map.Height[next] - curHeight) > 1)
					{
						isBoundary = true;
						continue;
					}

					visited.Add(next);
					queue.Enqueue(next);
				}

				if (isBoundary)
					boundary.Add(cur);
			}

			// Add a clean 2-cell halo around zone perimeter cells so cliffs and shorelines reveal cleanly
			var allCells = new HashSet<CPos>(visited);
			foreach (var edge in boundary)
			{
				foreach (var haloCell in map.FindTilesInCircle(edge, 2))
				{
					if (map.Contains(haloCell))
						allCells.Add(haloCell);
				}
			}

			var projected = new HashSet<PPos>();
			foreach (var cell in allCells)
			{
				foreach (var p in map.ProjectedCellsCovering(cell.ToMPos(map)))
					projected.Add(p);
			}

			if (projected.Count > 0)
				player.Shroud.ExploreProjectedCells(projected);

			return visited.Count;
		}

		static ShroudZoneDomain ClassifyShroudZoneDomain(Map map, CPos cell)
		{
			var terrainType = map.GetTerrainInfo(cell).Type;
			if (string.IsNullOrEmpty(terrainType))
				return ShroudZoneDomain.Impassable;

			if (terrainType.Equals("Water", StringComparison.OrdinalIgnoreCase))
				return ShroudZoneDomain.Water;

			if (terrainType.Equals("Clear", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Rough", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Rail", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Road", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Bridge", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("DirtRoad", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Beach", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Ore", StringComparison.OrdinalIgnoreCase)
				|| terrainType.Equals("Gems", StringComparison.OrdinalIgnoreCase))
			{
				return ShroudZoneDomain.Land;
			}

			return ShroudZoneDomain.Impassable;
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

		void ApplyExplosionAtCell(CPos cell, bool destroyBridges, int damage = 400)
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

				if (destroyBridges && IsBridgeActor(a))
					a.Kill(world.WorldActor);
				else if (!destroyBridges)
				{
					var h = a.TraitOrDefault<IHealth>();
					h?.InflictDamage(a, world.WorldActor, new Damage(damage), true);
				}
			}
		}

		bool TrySpawnAnimAtCell(CPos cell, string animName)
		{
			if (Game.Renderer == null || string.IsNullOrWhiteSpace(animName) || !world.Map.Contains(cell))
				return false;

			var seqName = animName.Trim().ToLowerInvariant();
			if (!world.Map.Sequences.HasImage("explosion") || !world.Map.Sequences.HasSequence("explosion", seqName))
				return false;

			var pos = world.Map.CenterOfCell(cell);
			world.AddFrameEndTask(w => w.Add(new SpriteEffect(pos, w, "explosion", seqName, "effect")));
			return true;
		}

		void StartParticleEffect(int key, CPos cell)
		{
			if (!world.Map.Contains(cell))
				return;

			if (activeParticleEffects.TryGetValue(key, out var existing))
			{
				world.AddFrameEndTask(w => w.Remove(existing));
				activeParticleEffects.Remove(key);
			}

			var pos = world.Map.CenterOfCell(cell);
			if (Game.Renderer != null && world.Map.Sequences.HasImage("smoke_m") && world.Map.Sequences.HasSequence("smoke_m", "idle"))
			{
				var eff = new SpriteEffect(pos, world, "smoke_m", "idle", "effect");
				activeParticleEffects[key] = eff;
				world.AddFrameEndTask(w => w.Add(eff));
			}
			else
			{
				SpawnEffectPingAt(cell, Color.OrangeRed);
			}
		}

		public bool TryTeleportActorToCell(Actor actor, CPos destCell, bool playChronoEffects)
		{
			if (actor == null || actor.Disposed || actor.IsDead || !actor.IsInWorld || !world.Map.Contains(destCell))
				return false;

			var mobile = actor.TraitOrDefault<Mobile>();
			if (mobile == null)
				return false;

			var sourcePos = actor.CenterPosition;
			actor.CancelActivity();
			mobile.SetPosition(actor, destCell);

			if (playChronoEffects && Game.Renderer != null
				&& world.Map.Sequences.HasImage("explosion") && world.Map.Sequences.HasSequence("explosion", "chrwarp"))
			{
				var destPos = world.Map.CenterOfCell(destCell);
				world.AddFrameEndTask(w =>
				{
					w.Add(new SpriteEffect(sourcePos, w, "explosion", "chrwarp", "effect"));
					w.Add(new SpriteEffect(destPos, w, "explosion", "chrwarp", "effect"));
				});
			}

			return true;
		}

		public static bool MatchesSuperWeaponKey(string retailSwName, string powerKey)
		{
			if (string.IsNullOrWhiteSpace(retailSwName) || string.IsNullOrWhiteSpace(powerKey))
				return false;

			var sw = retailSwName.Trim().ToLowerInvariant();
			var key = powerKey.Trim().ToLowerInvariant();

			if (sw.Contains("nuke", StringComparison.Ordinal))
				return key.Contains("nuke", StringComparison.Ordinal) && !key.Contains("crate", StringComparison.Ordinal);
			if (sw.Contains("ironcurtain", StringComparison.Ordinal))
				return key.Contains("ironcurtain", StringComparison.Ordinal);
			if (sw.Contains("lightning", StringComparison.Ordinal) || sw.Contains("weather", StringComparison.Ordinal))
				return key.Contains("weather", StringComparison.Ordinal) || key.Contains("lightning", StringComparison.Ordinal);
			if (sw.Contains("chrono", StringComparison.Ordinal))
				return key.Contains("chrono", StringComparison.Ordinal);
			if (sw.Contains("para", StringComparison.Ordinal))
				return key.Contains("para", StringComparison.Ordinal);
			if (sw.Contains("spyplane", StringComparison.Ordinal))
				return key.Contains("spyplane", StringComparison.Ordinal);
			if (sw.Contains("dominator", StringComparison.Ordinal))
				return key.Contains("dominator", StringComparison.Ordinal);
			if (sw.Contains("genetic", StringComparison.Ordinal) || sw.Contains("mutator", StringComparison.Ordinal))
				return key.Contains("genetic", StringComparison.Ordinal) || key.Contains("mutator", StringComparison.Ordinal);
			if (sw.Contains("forceshield", StringComparison.Ordinal))
				return key.Contains("forceshield", StringComparison.Ordinal);
			if (sw.Contains("psychicreveal", StringComparison.Ordinal))
				return key.Contains("reveal", StringComparison.Ordinal);

			return key.Contains(sw, StringComparison.Ordinal);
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

			// Retail VoxClass::PlayIndex (0x752480): CRITICAL lines interrupt and flush pending speech;
			// lower-priority lines queue sequentially so consecutive EVA voiceovers never talk over each other.
			if (eva.Priority >= 2)
			{
				pendingEvaQueue.Clear();
				if (activeEvaSound != null)
				{
					Game.Sound?.StopSound(activeEvaSound);
					activeEvaSound = null;
				}

				StartEvaVoiceover(wavStem, eva.Volume, eva.SubtitleText);
				return;
			}

			if ((activeEvaSound != null && !activeEvaSound.Complete) || IsVideoPlaying)
			{
				if (string.IsNullOrEmpty(wavStem) || !pendingEvaQueue.Any(q => string.Equals(q.WavStem, wavStem, StringComparison.OrdinalIgnoreCase)))
					pendingEvaQueue.Enqueue((wavStem, eva.Volume, eva.SubtitleText));
				return;
			}

			StartEvaVoiceover(wavStem, eva.Volume, eva.SubtitleText);
		}

		void StartEvaVoiceover(string wavStem, float volume, string subtitleText)
		{
			_ = subtitleText;
			if (!string.IsNullOrEmpty(wavStem) && Game.Sound != null)
			{
				var filename = EnsureWavExtension(wavStem);
				if (Game.ModData?.DefaultFileSystem.Exists(filename) == true)
					activeEvaSound = Game.Sound.PlaySpeech(filename, volume);
			}

			RefreshCampaignAudioDucking();
		}

		void UpdateEvaSpeechQueue()
		{
			if (activeEvaSound != null && activeEvaSound.Complete)
			{
				activeEvaSound = null;
				RefreshCampaignAudioDucking();
			}

			if (activeEvaSound == null && !IsVideoPlaying && pendingEvaQueue.Count > 0)
			{
				var (wavStem, volume, subtitleText) = pendingEvaQueue.Dequeue();
				StartEvaVoiceover(wavStem, volume, subtitleText);
			}
		}

		void RefreshCampaignAudioDucking()
		{
			if (Game.Sound == null)
				return;

			var evaSpeaking = activeEvaSound != null && !activeEvaSound.Complete;
			var shouldDuck = videoDuckingFullscreen || videoDuckingRadar || evaSpeaking;
			if (!shouldDuck && !audioDuckingActive)
				return;

			// Retail RA2/YR uses a logarithmic DirectSound curve (0x816380): 0x2000/0x4000 radar ducking is ~-12 dB (0.25 linear).
			// Duck game SFX & music cleanly while Intel Officer radar videos or EVA voiceovers speak; PlaySpeech stays unattenuated.
			var targetSoundMod = videoDuckingFullscreen ? 0f
				: videoDuckingRadar ? 0.25f
				: evaSpeaking ? 0.30f
				: 1.0f;
			var targetMusicMod = evaSpeaking ? 0.45f : 1.0f;

			Game.Sound.SoundVolumeModifier = targetSoundMod;
			Game.Sound.MusicVolumeModifier = targetMusicMod;
			audioDuckingActive = shouldDuck;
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
						? Game.Sound.PlayLooped(SoundType.World, filename, pos.Value, snd.Volume)
						: Game.Sound.PlayLooped(SoundType.World, filename, snd.Volume);
					if (handle != null)
						loopingWaypointSounds[waypointKey] = handle;
				}

				return;
			}

			TryPlayWav(chosen, pos.HasValue ? SoundType.World : SoundType.UI, pos, snd.Volume);
		}

		public void PlaySoundByIndex(int index, WPos? pos)
		{
			var name = tables.ResolveSoundByIndex(index);
			if (!string.IsNullOrEmpty(name))
				PlaySoundByName(name, pos);
		}

		static void TryPlayWav(string wavStem, SoundType soundType, WPos? pos, float volumeModifier = 1f)
		{
			if (string.IsNullOrWhiteSpace(wavStem))
				return;

			var filename = EnsureWavExtension(wavStem);
			if (Game.ModData?.DefaultFileSystem.Exists(filename) != true)
				return;

			if (pos.HasValue)
				Game.Sound.Play(soundType, filename, pos.Value, volumeModifier);
			else
				Game.Sound.Play(soundType, filename, volumeModifier);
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

		static bool AttachedActorsMatch(List<CampaignTagState> linkedTags, int persistence, Func<Actor, bool> predicate)
		{
			if (linkedTags == null)
				return false;

			foreach (var tag in linkedTags)
			{
				if (tag.AttachedActors.Count == 0)
					continue;

				if (persistence == 1)
				{
					if (tag.AttachedActors.All(a => a == null || a.Disposed || predicate(a)))
						return true;
				}
				else
				{
					foreach (var a in tag.AttachedActors)
					{
						if (a != null && !a.Disposed && predicate(a))
							return true;
					}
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
			SetInputLocked(false);
			SetVideoPauseInputLocked(false);
			pendingEvaQueue.Clear();
			if (activeEvaSound != null)
			{
				Game.Sound?.StopSound(activeEvaSound);
				activeEvaSound = null;
			}

			videoDuckingFullscreen = false;
			videoDuckingRadar = false;
			RefreshCampaignAudioDucking();
			world.ActorAdded -= OnActorAdded;
			world.ActorRemoved -= OnActorRemoved;

			foreach (var snd in loopingWaypointSounds.Values)
				Game.Sound.StopSound(snd);
			loopingWaypointSounds.Clear();
			activeParticleEffects.Clear();
			flashingActorTicks.Clear();
			flashingCameoTicks.Clear();
			if (flashEffect != null)
			{
				var eff = flashEffect;
				flashEffect = null;
				world.AddFrameEndTask(w => w.Remove(eff));
			}
		}
	}
}

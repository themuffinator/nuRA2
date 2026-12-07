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
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Maps;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Campaigns
{
	sealed class CampaignTeamInstance
	{
		public CampaignTeamTypeDef Def;
		public CampaignScriptDef Script;
		public readonly Player Owner;
		public readonly List<Actor> Members = [];
		public int StepIndex;
		public int WaitTicks;
		public int StepTicks;
		public bool StepIssued;
		public bool Completed;
		public bool Panicked;
		public string SourceAITriggerId;

		public CampaignTeamInstance(CampaignTeamTypeDef def, CampaignScriptDef script, Player owner, string sourceAiTriggerId = null)
		{
			Def = def;
			Script = script;
			Owner = owner;
			SourceAITriggerId = sourceAiTriggerId;
		}
	}

	sealed class CampaignAITriggerState
	{
		public readonly CampaignAITriggerDef Def;
		public bool Enabled;
		public double CurrentWeight;
		public int CooldownTicks;

		public CampaignAITriggerState(CampaignAITriggerDef def)
		{
			Def = def;
			Enabled = def.InitiallyEnabled;
			CurrentWeight = def.Weight;
		}
	}

	/// <summary>
	/// Executes Westwood Red Alert 2 / Yuri's Revenge TeamTypes, TaskForces, ScriptTypes,
	/// AITriggerTypes, reinforcements, transports, paradrops, Chrono warps, and AI base rebuilding
	/// deterministically inside the OpenRA simulation loop.
	/// </summary>
	sealed class RA2CampaignTeamManager
	{
		readonly RA2CampaignRuntime runtime;
		readonly World world;
		readonly CampaignMissionData data;
		readonly RA2CampaignRetailTables tables;
		readonly List<CampaignTeamInstance> activeTeams = [];
		readonly Dictionary<string, List<Actor>> teamMembersByTeamId = new(StringComparer.OrdinalIgnoreCase);
		readonly List<(Actor Transport, int Ticks)> returningTransports = [];
		readonly Dictionary<string, CampaignAITriggerState> aiTriggers = new(StringComparer.OrdinalIgnoreCase);
		readonly List<CampaignAITriggerState> orderedAiTriggers = [];
		readonly HashSet<string> productionHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> aiTriggersEnabledHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> baseRebuildCooldown = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> aiTriggerTickCooldown = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, Dictionary<int, int>> houseTeamRatios = new(StringComparer.OrdinalIgnoreCase);

		int teamStepTick;

		public IReadOnlyList<CampaignTeamInstance> ActiveTeams => activeTeams;

		public RA2CampaignTeamManager(RA2CampaignRuntime runtime, World world, CampaignMissionData data, RA2CampaignRetailTables tables)
		{
			this.runtime = runtime;
			this.world = world;
			this.data = data;
			this.tables = tables;

			foreach (var aiTrig in data.AITriggers)
			{
				if (!runtime.MatchesDifficulty(aiTrig.Easy, aiTrig.Normal, aiTrig.Hard))
					continue;

				var state = new CampaignAITriggerState(aiTrig);
				aiTriggers[aiTrig.Id] = state;
				orderedAiTriggers.Add(state);
			}
		}

		public void EnableProduction(string houseName)
		{
			if (!string.IsNullOrEmpty(houseName))
				productionHouses.Add(houseName);
		}

		public void EnableAITriggers(string houseName, bool enabled)
		{
			if (string.IsNullOrEmpty(houseName))
				return;

			if (enabled)
				aiTriggersEnabledHouses.Add(houseName);
			else
				aiTriggersEnabledHouses.Remove(houseName);
		}

		public void SetHouseTeamRatio(string houseName, int actionTypeId, int value)
		{
			if (string.IsNullOrEmpty(houseName))
				return;

			if (!houseTeamRatios.TryGetValue(houseName, out var map))
			{
				map = [];
				houseTeamRatios[houseName] = map;
			}

			map[actionTypeId] = Math.Clamp(value, 0, 100);
		}

		public CampaignTeamInstance CreateOrRecruitTeam(string teamId, string sourceAiTriggerId = null)
		{
			if (string.IsNullOrEmpty(teamId) || !data.TeamTypes.TryGetValue(teamId, out var teamDef))
				return null;

			var owner = ResolveTeamOwner(teamDef);
			if (owner == null)
				return null;

			if (teamDef.Max > 0 && CountActiveTeams(teamId) >= teamDef.Max)
				return null;

			if (!data.TaskForces.TryGetValue(teamDef.TaskForceId, out var tf) || tf.Entries.IsDefaultOrEmpty)
				return null;

			data.Scripts.TryGetValue(teamDef.ScriptId ?? "", out var script);
			var team = new CampaignTeamInstance(teamDef, script, owner, sourceAiTriggerId);

			// First try recruiting existing idle/recruitable actors belonging to owner if Recruiter/Prebuild/LooseRecruit
			var recruited = new HashSet<Actor>();
			var missingEntries = new List<(int Count, string ActorType)>();

			foreach (var (count, rawType) in tf.Entries)
			{
				var actorType = NormalizeActorType(rawType);
				if (string.IsNullOrEmpty(actorType) || !world.Map.Rules.Actors.ContainsKey(actorType))
					continue;

				var needed = count;
				if (teamDef.Recruiter || teamDef.LooseRecruit || !teamDef.Reinforce)
				{
					foreach (var candidate in world.Actors)
					{
						if (needed <= 0)
							break;

						if (candidate.IsDead || !candidate.IsInWorld || candidate.Disposed)
							continue;
						if (candidate.Owner != owner || !candidate.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase))
							continue;
						if (recruited.Contains(candidate))
							continue;

						// Retail TeamClass::Recruit: allow recruiting idle actors OR stealing from lower-priority recruitable teams
						var existingTeam = FindActiveTeamContaining(candidate);
						if (existingTeam != null)
						{
							if (!existingTeam.Def.AreTeamMembersRecruitable || existingTeam.Def.Priority >= teamDef.Priority)
								continue;

							existingTeam.Members.Remove(candidate);
						}

						if (teamDef.Group >= 0 && runtime.GetActorGroup(candidate) != teamDef.Group)
							continue;

						recruited.Add(candidate);
						team.Members.Add(candidate);
						if (!string.IsNullOrEmpty(teamDef.TagId))
							runtime.AttachTag(candidate, teamDef.TagId);
						needed--;
					}
				}

				if (needed > 0 && (teamDef.Reinforce || teamDef.Autocreate || teamDef.Prebuild || sourceAiTriggerId != null || team.Members.Count == 0))
					missingEntries.Add((needed, actorType));
			}

			// Spawn missing units at waypoint, house factory, or map edge
			if (missingEntries.Count > 0)
			{
				var spawnCell = ResolveTeamSpawnCell(teamDef, owner, waypointOverride: -1, preferFactory: !teamDef.Reinforce);
				SpawnMembersIntoTeam(team, missingEntries, spawnCell, chronoWarp: false);
			}

			if (team.Members.Count == 0)
				return null;

			activeTeams.Add(team);
			TrackTeamMembers(team.Def.Id, team.Members);
			return team;
		}

		public CampaignTeamInstance ReinforceTeam(string teamId, int waypointOverride = -1, bool chronoWarp = false)
		{
			if (string.IsNullOrEmpty(teamId) || !data.TeamTypes.TryGetValue(teamId, out var teamDef))
				return null;

			var owner = ResolveTeamOwner(teamDef);
			if (owner == null)
				return null;

			if (!data.TaskForces.TryGetValue(teamDef.TaskForceId, out var tf) || tf.Entries.IsDefaultOrEmpty)
				return null;

			data.Scripts.TryGetValue(teamDef.ScriptId ?? "", out var script);
			var team = new CampaignTeamInstance(teamDef, script, owner);

			var entries = new List<(int Count, string ActorType)>();
			foreach (var (count, rawType) in tf.Entries)
			{
				var actorType = NormalizeActorType(rawType);
				if (!string.IsNullOrEmpty(actorType) && world.Map.Rules.Actors.ContainsKey(actorType))
					entries.Add((count, actorType));
			}

			if (entries.Count == 0)
				return null;

			var spawnCell = ResolveTeamSpawnCell(teamDef, owner, waypointOverride, preferFactory: false);
			SpawnMembersIntoTeam(team, entries, spawnCell, chronoWarp);

			if (team.Members.Count == 0)
				return null;

			activeTeams.Add(team);
			TrackTeamMembers(team.Def.Id, team.Members);
			return team;
		}

		public void DestroyTeam(string teamId)
		{
			if (string.IsNullOrEmpty(teamId))
				return;

			for (var i = activeTeams.Count - 1; i >= 0; i--)
			{
				if (activeTeams[i].Def.Id.Equals(teamId, StringComparison.OrdinalIgnoreCase))
					activeTeams.RemoveAt(i);
			}

			teamMembersByTeamId.Remove(teamId);
		}

		void TrackTeamMembers(string teamId, IEnumerable<Actor> members)
		{
			if (string.IsNullOrEmpty(teamId) || members == null)
				return;

			if (!teamMembersByTeamId.TryGetValue(teamId, out var list))
			{
				list = [];
				teamMembersByTeamId[teamId] = list;
			}

			foreach (var m in members)
			{
				if (m != null && !m.Disposed && !m.IsDead && !list.Contains(m))
					list.Add(m);
			}
		}

		public void FlashTeam(string teamId, int durationTicks)
		{
			if (string.IsNullOrEmpty(teamId))
				return;

			foreach (var team in activeTeams)
			{
				if (!team.Def.Id.Equals(teamId, StringComparison.OrdinalIgnoreCase))
					continue;

				foreach (var m in team.Members)
				{
					if (!m.IsDead && m.IsInWorld)
						runtime.FlashActor(m, durationTicks);
				}
			}

			// Retail TeamClass instances stay alive even after their movement script finishes, so Action 104
			// can highlight reinforcement teams that already arrived at their destination.
			if (teamMembersByTeamId.TryGetValue(teamId, out var tracked))
			{
				for (var i = tracked.Count - 1; i >= 0; i--)
				{
					var m = tracked[i];
					if (m == null || m.Disposed || m.IsDead)
					{
						tracked.RemoveAt(i);
						continue;
					}

					if (m.IsInWorld)
						runtime.FlashActor(m, durationTicks);
				}

				if (tracked.Count == 0)
					teamMembersByTeamId.Remove(teamId);
			}
		}

		public void AllToHunt(Player house)
		{
			if (house == null)
				return;

			foreach (var actor in world.Actors)
			{
				if (actor.IsDead || !actor.IsInWorld || actor.Owner != house)
					continue;

				if (actor.Info.HasTraitInfo<BuildingInfo>() || actor.TraitOrDefault<Mobile>() == null)
					continue;

				if (!actor.Info.HasTraitInfo<AttackBaseInfo>())
					continue;

				IssueAttackNearest(actor, categoryFilter: 0);
			}
		}

		public void Tick()
		{
			teamStepTick++;

			// Advance active team scripts
			for (var i = activeTeams.Count - 1; i >= 0; i--)
			{
				var team = activeTeams[i];
				PruneDeadMembers(team);

				if (team.Members.Count == 0 || team.Completed)
				{
					activeTeams.RemoveAt(i);
					continue;
				}

				TickTeam(team);
			}

			// Advance returning empty transports and despawn them once they reach the map edge
			TickReturningTransports();

			// Evaluate AI Triggers, Base Reconstruction, and AI Superweapons periodically (every 50 ticks = 2s)
			// Advance teams, AI triggers, guard infantry auto-deploy, and base reconstruction
			if (teamStepTick == 1 || teamStepTick % 25 == 0)
				TickGuardInfantryAutoDeploy();

			if (teamStepTick % 50 == 0)
			{
				TickAITriggers();
				TickBaseReconstruction();
				TickAISuperweapons();
			}
		}

		void TickGuardInfantryAutoDeploy()
		{
			var humanPlayer = runtime.GetHumanPlayer();
			foreach (var actor in world.Actors)
			{
				if (actor.IsDead || !actor.IsInWorld || actor.Disposed || !actor.IsIdle)
					continue;

				var owner = actor.Owner;
				if (owner == null || owner.NonCombatant || owner.IsBot || owner == humanPlayer)
					continue;

				if (actor.Info.Name is not ("e1" or "ggi"))
					continue;

				if (FindActiveTeamContaining(actor) != null)
					continue;

				var grantDeploy = actor.TraitOrDefault<GrantConditionOnDeploy>();
				if (grantDeploy == null || grantDeploy.IsTraitDisabled || grantDeploy.IsTraitPaused)
					continue;

				if (grantDeploy.DeployState != DeployState.Undeployed || !grantDeploy.IsValidTerrain(actor.Location))
					continue;

				actor.QueueActivity(false, new DeployForGrantedCondition(actor, grantDeploy));
			}
		}

		void TickReturningTransports()
		{
			if (returningTransports.Count == 0)
				return;

			var bounds = world.Map.Bounds;
			for (var i = returningTransports.Count - 1; i >= 0; i--)
			{
				var (transport, ticks) = returningTransports[i];
				if (transport == null || transport.Disposed || transport.IsDead || !transport.IsInWorld)
				{
					returningTransports.RemoveAt(i);
					continue;
				}

				ticks++;
				var uv = transport.Location.ToMPos(world.Map);
				var nearEdge = uv.U <= bounds.Left + 3 || uv.U >= bounds.Right - 4
					|| uv.V <= bounds.Top + 3 || uv.V >= bounds.Bottom - 4;
				if (nearEdge || ticks >= 500 || (ticks > 40 && transport.IsIdle))
				{
					var toRemove = transport;
					world.AddFrameEndTask(w =>
					{
						if (!toRemove.Disposed)
							w.Remove(toRemove);
					});
					returningTransports.RemoveAt(i);
				}
				else
				{
					returningTransports[i] = (transport, ticks);
				}
			}
		}

		void TickTeam(CampaignTeamInstance team)
		{
			if (team.Script == null || team.Script.Steps.IsDefaultOrEmpty)
			{
				if (team.Def.Aggressive || team.Def.Suicide)
				{
					if (teamStepTick % 35 == 0)
					{
						foreach (var m in team.Members)
						{
							if (m.IsIdle)
								IssueAttackNearest(m, 0);
						}
					}
				}
				else
				{
					team.Completed = true;
				}

				return;
			}

			if (team.WaitTicks > 0)
			{
				team.WaitTicks--;
				return;
			}

			if (team.StepIndex < 0 || team.StepIndex >= team.Script.Steps.Length)
			{
				team.Completed = true;
				return;
			}

			var step = team.Script.Steps[team.StepIndex];
			if (!team.StepIssued)
			{
				team.StepIssued = true;
				team.StepTicks = 0;
				var advanceImmediately = ExecuteScriptStep(team, step);
				if (advanceImmediately)
				{
					team.StepIndex++;
					team.StepIssued = false;
				}

				return;
			}

			team.StepTicks++;
			if (IsScriptStepComplete(team, step))
			{
				team.StepIndex++;
				team.StepIssued = false;
			}
		}

		bool ExecuteScriptStep(CampaignTeamInstance team, CampaignScriptStep step)
		{
			switch (step.OpCode)
			{
				case 0: // Attack nearest enemy (by retail QuarryType category, or house PreferredTargetType)
				{
					var category = step.Param != 0 ? step.Param : (runtime.GetHousePreferredTargetType(team.Owner.InternalName) ?? 0);
					foreach (var m in team.Members)
						IssueAttackNearest(m, category);
					return false;
				}

				case 1: // Attack waypoint
					if (data.Waypoints.TryGetValue(step.Param, out var atkWp))
					{
						foreach (var m in team.Members)
							IssueAttackCellOrMove(m, atkWp);
					}

					return false;

				case 3: // Move to waypoint
				case 16: // Patrol to waypoint
				case 59: // Attack-move to waypoint
					if (data.Waypoints.TryGetValue(step.Param, out var moveWp))
					{
						var attackMove = step.OpCode is 16 or 59 || team.Def.Aggressive;
						foreach (var m in team.Members)
							IssueMove(m, moveWp, attackMove);
					}

					return false;

				case 5: // Guard area (retail 0x6E8D3E: param * 15 retail ticks = param seconds = param * 25 OpenRA ticks)
					team.WaitTicks = Math.Max(0, step.Param * 25);
					foreach (var m in team.Members)
					{
						foreach (var autoTarget in m.TraitsImplementing<AutoTarget>())
						{
							if (autoTarget.Stance == UnitStance.HoldFire)
								autoTarget.SetStance(m, UnitStance.Defend);
						}
					}

					return true;

				case 6: // Jump to script line (1-based line number)
				{
					var targetLine = Math.Clamp(step.Param - 1, 0, Math.Max(0, team.Script.Steps.Length - 1));
					team.StepIndex = targetLine - 1; // caller increments by 1
					return true;
				}

				case 8: // Unload transports (0=keep both, 1=keep transport only, 2=keep units only, 3=disband both)
					foreach (var m in team.Members.ToList())
					{
						var cargo = m.TraitOrDefault<Cargo>();
						if (cargo != null && !cargo.IsEmpty())
							m.QueueActivity(false, new UnloadCargo(m, WDist.FromCells(3)));
					}

					return false;

				case 9: // Deploy (GI, MCV, Siege Chopper, Desolator)
					foreach (var m in team.Members.ToList())
					{
						var transforms = m.TraitsImplementing<Transforms>().FirstOrDefault();
						if (transforms != null)
						{
							transforms.DeployTransform(false);
							continue;
						}

						foreach (var grantDeploy in m.TraitsImplementing<GrantConditionOnDeploy>())
							grantDeploy.Deploy();
					}

					team.WaitTicks = 25;
					return true;

				case 10: // FollowFriendlies (escort nearest friendly combat unit outside this team)
				{
					var origin = team.Members[0].CenterPosition;
					Actor friendlyUnit = null;
					var bestDist = long.MaxValue;
					foreach (var a in world.Actors)
					{
						if (a.IsDead || !a.IsInWorld || a.Owner != team.Owner || team.Members.Contains(a))
							continue;
						if (a.Info.HasTraitInfo<BuildingInfo>() || !a.Info.HasTraitInfo<AttackBaseInfo>())
							continue;

						var d = (a.CenterPosition - origin).HorizontalLengthSquared;
						if (d < bestDist)
						{
							bestDist = d;
							friendlyUnit = a;
						}
					}

					if (friendlyUnit != null)
					{
						foreach (var m in team.Members)
							IssueMove(m, friendlyUnit.Location, attackMove: true);
						return false;
					}

					team.WaitTicks = 25;
					return true;
				}

				case 11: // DoMission (retail Mission enum from gamemd.exe 0x415E10)
					ApplyWestwoodMissionToTeam(team, step.Param);
					return true;

				case 13: // PlayAnim / DoType (retail SequenceType: 0=DO_READY, 4=DO_UNDEPLOY, 21=DO_CHEER)
					if (step.Param == 4)
					{
						foreach (var m in team.Members.ToList())
						{
							foreach (var grantDeploy in m.TraitsImplementing<GrantConditionOnDeploy>())
								grantDeploy.Undeploy();
						}
					}
					else if (step.Param == 21)
					{
						foreach (var m in team.Members)
							CheerManager.TryCheerActor(m);
					}
					else if (step.Param == 0)
					{
						foreach (var m in team.Members)
						{
							foreach (var body in m.TraitsImplementing<WithInfantryBody>())
							{
								if (!body.IsTraitDisabled)
									body.PlayStandAnimation(m);
							}
						}
					}

					team.WaitTicks = 10;
					return true;

				case 14: // Load onto Transport (fallback to Engineer capture if team has no transports)
					ExecuteLoadOntoTransportOrCapture(team);
					return false;

				case 17: // ChangeScript(index) (retail 0x6E8C9C: combined global ai.ini + map scripts list)
				{
					var nextScript = data.ResolveScriptByIndex(step.Param);
					if (nextScript != null)
					{
						team.Script = nextScript;
						team.StepIndex = -1; // caller increments to 0
					}

					return true;
				}

				case 18: // ChangeTeam(index) (retail 0x6E8C2D: combined global ai.ini + map teams list)
				{
					var nextTeamDef = data.ResolveTeamByIndex(step.Param);
					if (nextTeamDef != null)
					{
						team.Def = nextTeamDef;
						TrackTeamMembers(nextTeamDef.Id, team.Members);
						if (!string.IsNullOrEmpty(nextTeamDef.ScriptId) && data.Scripts.TryGetValue(nextTeamDef.ScriptId, out var nextScript))
							team.Script = nextScript;
						team.StepIndex = -1; // caller increments to 0
					}

					return true;
				}

				case 19: // Panic (scatter randomly & mark panicked until S41 Unpanic)
					team.Panicked = true;
					ScatterTeamMembers(team);
					return true;

				case 20: // Change house to country index
				{
					var targetHouseName = data.ResolveHouseNameByIndex(step.Param, team.Owner.InternalName);
					var targetPlayer = runtime.FindPlayer(targetHouseName);
					if (targetPlayer != null)
					{
						foreach (var m in team.Members)
						{
							if (!m.IsDead && m.IsInWorld)
								m.ChangeOwner(targetPlayer);
						}
					}

					return true;
				}

				case 21: // Scatter (retail 0x6E8BC0)
					ScatterTeamMembers(team);
					return true;

				case 24: // NoOp (retail 0x6E8A2A)
					return true;

				case 25: // PlaySound (ordered [SoundList] index)
					runtime.PlaySoundByIndex(step.Param, team.Members[0].CenterPosition);
					return true;

				case 34: // RevealAroundTeam (retail 0x6E903F: radius in cells around every living team member)
				{
					var radius = Math.Clamp(step.Param, 2, 20);
					foreach (var m in team.Members)
					{
						if (!m.IsDead && m.IsInWorld)
							runtime.RevealAroundCell(m.Location, radius);
					}

					return true;
				}

				case 37: // Leave map (despawn at edge)
				{
					var exitCell = FindNearestEdgeCell(team.Members[0].Location);
					foreach (var m in team.Members)
						IssueMove(m, exitCell, false);
					return false;
				}

				case 39: // Set Local variable
					runtime.SetLocalVariable(step.Param, true);
					return true;

				case 40: // Clear Local variable
					runtime.SetLocalVariable(step.Param, false);
					return true;

				case 41: // Unpanic (retail: clears panic state set by S19)
					team.Panicked = false;
					return true;

				case 42: // ChangeFacing (retail: dir 0..7 * 32)
				{
					var facing = WAngle.FromFacing((step.Param & 7) * 32);
					foreach (var m in team.Members)
					{
						if (m.TraitOrDefault<IFacing>() != null)
							m.QueueActivity(false, new Turn(m, facing));
					}

					return true;
				}

				case 43: // WaitUntilFullyLoaded (wait for passengers boarding from S14)
					return false;

				case 45: // LoadTruck / Form convoy
				case 48: // Scout
					team.WaitTicks = 15;
					return true;

				case 46: // AttackBuilding (low16 = BuildingTypes index, high16 = target selection mode 0..3)
				case 47: // MoveToEnemyBuilding (low16 = BuildingTypes index, high16 = target selection mode 0..3)
				{
					var bldIdx = step.Param & 0xFFFF;
					var mode = (step.Param >> 16) & 0xFFFF;
					var bldType = tables.ResolveBuildingType(bldIdx);
					var target = FindTargetBuilding(team.Owner, bldType, friendly: false, origin: team.Members[0].CenterPosition, mode: mode, allowNeutralFallback: true);
					if (target != null)
						IssueBuildingScriptTargetOrder(team, target, isAttack: step.OpCode == 46);
					return false;
				}

				case 49: // AI Trigger Success (boost weight)
					if (!string.IsNullOrEmpty(team.SourceAITriggerId) && aiTriggers.TryGetValue(team.SourceAITriggerId, out var ait))
						ait.CurrentWeight = Math.Min(ait.Def.MaxWeight, ait.CurrentWeight + 10.0);
					return true;

				case 50: // Flash team (retail 15-FPS frames -> 25 TPS)
				{
					var durationTicks = runtime.ScaleRetailFlashFrames(step.Param, 60);
					foreach (var m in team.Members)
						runtime.FlashActor(m, durationTicks);
					return true;
				}

				case 53: // Gather outside enemy base
				{
					var enemyBase = FindBaseCenter(team.Owner, friendly: false);
					if (enemyBase.HasValue)
					{
						foreach (var m in team.Members)
							IssueMove(m, enemyBase.Value, true);
					}

					return false;
				}

				case 54: // Gather outside own base
				{
					var ownBase = FindBaseCenter(team.Owner, friendly: true);
					if (ownBase.HasValue)
					{
						foreach (var m in team.Members)
							IssueMove(m, ownBase.Value, false);
					}

					return false;
				}

				case 55: // IronCurtainMe (activate owner's ready Iron Curtain on team centroid)
				{
					var swMgr = team.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
					var icPower = swMgr?.Powers.Values.FirstOrDefault(p =>
						p.Ready && RA2CampaignRuntime.MatchesSuperWeaponKey("IronCurtainSpecial", p.Key));
					if (icPower != null)
					{
						var sumX = 0L;
						var sumY = 0L;
						foreach (var m in team.Members)
						{
							sumX += m.Location.X;
							sumY += m.Location.Y;
						}

						var centerCell = new CPos((int)(sumX / team.Members.Count), (int)(sumY / team.Members.Count));
						icPower.Activate(new Order(icPower.Key, team.Owner.PlayerActor, Target.FromCell(world, centerCell), false));
					}

					return true;
				}

				case 56: // ChronoPrepForABwP (Chronosphere team adjacent to target enemy building & attack it)
				{
					var bldIdx = step.Param & 0xFFFF;
					var mode = (step.Param >> 16) & 0xFFFF;
					var bldType = tables.ResolveBuildingType(bldIdx);
					var target = FindTargetBuilding(team.Owner, bldType, friendly: false, origin: team.Members[0].CenterPosition, mode: mode, allowNeutralFallback: true);
					if (target != null)
					{
						var swMgr = team.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
						var chronoPower = swMgr?.Powers.Values.FirstOrDefault(p =>
							p.Ready && RA2CampaignRuntime.MatchesSuperWeaponKey("ChronoSphereSpecial", p.Key));
						if (chronoPower != null)
						{
							var ring = BuildSpawnSpiral(target.Location, 5);
							var used = new HashSet<CPos>();
							foreach (var m in team.Members)
							{
								var mobile = m.TraitOrDefault<Mobile>();
								if (mobile == null)
									continue;

								var dest = ring.FirstOrDefault(c => !used.Contains(c) && mobile.CanEnterCell(c));
								if (dest != CPos.Zero)
								{
									used.Add(dest);
									runtime.TryTeleportActorToCell(m, dest, playChronoEffects: true);
								}
							}

							chronoPower.SetRemainingTicks(chronoPower.TotalTicks);
							runtime.PlaySoundByName("schrwar1", target.CenterPosition);
						}

						IssueBuildingScriptTargetOrder(team, target, isAttack: true);
					}

					return false;
				}

				case 58: // Move to friendly building type (low16 = BuildingTypes index, high16 = mode)
				{
					var bldIdx = step.Param & 0xFFFF;
					var mode = (step.Param >> 16) & 0xFFFF;
					var bldType = tables.ResolveBuildingType(bldIdx);
					var target = FindTargetBuilding(team.Owner, bldType, friendly: true, origin: team.Members[0].CenterPosition, mode: mode, allowNeutralFallback: false);
					if (target != null)
					{
						foreach (var m in team.Members)
							IssueMove(m, target.Location, false);
					}

					return false;
				}

				case 60: // Enter Grinder
					ExecuteEnterGrinder(team);
					return false;

				case 61: // Enter Tank Bunker
					ExecuteEnterFriendlyBuildingType(team, "nabnkr");
					return false;

				case 62: // Enter Bio Reactor
					ExecuteEnterFriendlyBuildingType(team, "yabrck");
					return false;

				case 64: // Garrison nearest neutral civilian building
					ExecuteGarrisonNearest(team);
					return false;

				default:
					return true;
			}
		}

		bool IsScriptStepComplete(CampaignTeamInstance team, CampaignScriptStep step)
		{
			// Safety timeout so no team ever stalls permanently on an unreachable cell or dead target
			var timeout = step.OpCode switch
			{
				0 or 1 or 46 or 56 => 750,
				8 or 14 or 43 => 250,
				37 => 500,
				_ => 450
			};

			if (team.StepTicks >= timeout)
			{
				if (step.OpCode == 37)
					RemoveTeamMembersFromMap(team);
				return true;
			}

			if (step.OpCode == 43)
			{
				var transports = team.Members.Where(m => m.TraitOrDefault<Cargo>() != null).ToList();
				if (transports.Count == 0)
					return true;

				var anyUnboardedPassenger = team.Members.Any(m =>
					m.TraitOrDefault<Cargo>() == null && m.TraitOrDefault<Passenger>() != null && m.IsInWorld && !m.IsDead);
				var anyTransportHasSpace = transports.Any(t =>
				{
					var cargo = t.TraitOrDefault<Cargo>();
					return cargo != null && cargo.Info.MaxWeight > cargo.PassengerCount;
				});
				return !anyUnboardedPassenger || !anyTransportHasSpace;
			}

			if (step.OpCode == 37)
			{
				var allAtEdge = true;
				var bounds = world.Map.Bounds;
				foreach (var m in team.Members)
				{
					var uv = m.Location.ToMPos(world.Map);
					var nearEdge = uv.U <= bounds.Left + 3 || uv.U >= bounds.Right - 4
						|| uv.V <= bounds.Top + 3 || uv.V >= bounds.Bottom - 4;
					if (nearEdge || m.IsIdle)
					{
						world.AddFrameEndTask(w =>
						{
							if (!m.Disposed)
								w.Remove(m);
						});
					}
					else
						allAtEdge = false;
				}

				return allAtEdge;
			}

			if (step.OpCode == 8)
			{
				var anyLoaded = false;
				foreach (var m in team.Members)
				{
					var cargo = m.TraitOrDefault<Cargo>();
					if (cargo != null && !cargo.IsEmpty())
					{
						anyLoaded = true;
						break;
					}
				}

				if (!anyLoaded)
				{
					// S08 modes: 0=keep both, 1=keep transport only, 2=keep units only, 3=disband both
					if (step.Param is 0 or 2)
					{
						var transportPositions = team.Members.ConvertAll(m => m.CenterPosition);
						foreach (var a in world.Actors)
						{
							if (a.IsDead || !a.IsInWorld || a.Owner != team.Owner || team.Members.Contains(a))
								continue;
							if (a.TraitOrDefault<Mobile>() == null)
								continue;
							if (transportPositions.Any(pos => (a.CenterPosition - pos).HorizontalLengthSquared < WDist.FromCells(5).LengthSquared))
							{
								team.Members.Add(a);
								TrackTeamMembers(team.Def.Id, [a]);
							}
						}
					}

					// Send empty transports back to map edge & despawn on modes 2, 3, or TransportsReturnOnUnload
					if (team.Def.TransportsReturnOnUnload || step.Param is 2 or 3)
					{
						foreach (var m in team.Members.ToList())
						{
							if (m.TraitOrDefault<Cargo>() != null)
							{
								team.Members.Remove(m);
								var edge = FindNearestEdgeCell(m.Location);
								IssueMove(m, edge, false);
								returningTransports.Add((m, 0));
							}
						}
					}

					if (step.Param == 3)
						team.Completed = true;

					return true;
				}

				return false;
			}

			// Complete once at least half of living members are idle (or all idle after 20 ticks)
			if (team.StepTicks < 20)
				return false;

			var idleCount = 0;
			foreach (var m in team.Members)
			{
				if (m.IsIdle)
					idleCount++;
			}

			return idleCount == team.Members.Count || (team.StepTicks > 150 && idleCount * 2 >= team.Members.Count);
		}

		void RemoveTeamMembersFromMap(CampaignTeamInstance team)
		{
			foreach (var m in team.Members.ToList())
			{
				world.AddFrameEndTask(w =>
				{
					if (!m.Disposed)
						w.Remove(m);
				});
			}

			team.Members.Clear();
		}

		void SpawnMembersIntoTeam(
			CampaignTeamInstance team,
			List<(int Count, string ActorType)> entries,
			CPos originCell,
			bool chronoWarp)
		{
			var transports = new List<Actor>();
			var passengers = new List<Actor>();
			var spawnedAll = new List<Actor>();

			var totalUnits = entries.Sum(e => e.Count);
			var spawnCandidates = BuildSpawnSpiral(originCell, Math.Max(8, totalUnits * 3));
			var cursor = 0;

			foreach (var (count, actorType) in entries)
			{
				if (!world.Map.Rules.Actors.TryGetValue(actorType, out var actorInfo))
					continue;

				var posInfo = actorInfo.TraitInfoOrDefault<IPositionableInfo>();
				var isTransport = actorInfo.HasTraitInfo<CargoInfo>();
				var isPassenger = actorInfo.HasTraitInfo<PassengerInfo>();
				var isAircraft = actorInfo.HasTraitInfo<AircraftInfo>();

				for (var i = 0; i < count; i++)
				{
					var cell = PickValidSpawnCell(spawnCandidates, ref cursor, originCell, posInfo, isAircraft);
					var subCell = posInfo != null && posInfo.SharesCell ? world.ActorMap.FreeSubCell(cell) : SubCell.FullCell;

					var inits = new TypeDictionary
					{
						new OwnerInit(team.Owner),
						new LocationInit(cell),
						new FacingInit(WAngle.FromFacing(128))
					};
					if (subCell != SubCell.FullCell && subCell != SubCell.Invalid)
						inits.Add(new SubCellInit(subCell));
					if (actorInfo.HasTraitInfo<BuildingInfo>())
						inits.Add(new SkipMakeAnimsInit());

					Actor actor;
					runtime.BeginScriptSpawn();
					try
					{
						actor = world.CreateActor(actorType, inits);
						runtime.MarkScriptSpawnedActor(actor);
					}
					finally
					{
						runtime.EndScriptSpawn();
					}

					// Apply team veterancy (1=Rookie, 2=Veteran, 3=Elite)
					if (team.Def.VeteranLevel >= 2)
					{
						var levels = Math.Min(2, team.Def.VeteranLevel - 1);
						actor.TraitOrDefault<GainsExperience>()?.GiveLevels(levels, silent: true);
					}

					if (!string.IsNullOrEmpty(team.Def.TagId))
						runtime.AttachTag(actor, team.Def.TagId);

					if (chronoWarp && Game.Renderer != null)
					{
						var pos = actor.CenterPosition;
						world.AddFrameEndTask(w =>
						{
							if (!w.Disposing && w.Map.Sequences.HasImage("explosion") && w.Map.Sequences.HasSequence("explosion", "chronosk"))
								w.Add(new SpriteEffect(pos, w, "explosion", "chronosk", "effect"));
						});
					}

					spawnedAll.Add(actor);
					if (isTransport)
						transports.Add(actor);
					else if (isPassenger)
						passengers.Add(actor);
				}
			}

			// If Full/Loadable/OnTransOnly and team has both transports and passengers, load passengers into transports immediately
			if ((team.Def.Full || team.Def.Loadable || team.Def.OnTransOnly) && transports.Count > 0 && passengers.Count > 0)
			{
				foreach (var pax in passengers)
				{
					foreach (var trans in transports)
					{
						var cargo = trans.TraitOrDefault<Cargo>();
						if (cargo != null && cargo.CanLoad(pax))
						{
							world.Remove(pax);
							cargo.Load(trans, pax);
							spawnedAll.Remove(pax);
							break;
						}
					}
				}
			}

			if (chronoWarp && spawnedAll.Count > 0)
				runtime.PlaySoundByName("ChronosphereActivate", world.Map.CenterOfCell(originCell));

			team.Members.AddRange(spawnedAll);
		}

		void TickAITriggers()
		{
			if (orderedAiTriggers.Count == 0)
				return;

			foreach (var houseName in aiTriggersEnabledHouses)
			{
				if (aiTriggerTickCooldown.TryGetValue(houseName, out var cd) && cd > 0)
				{
					aiTriggerTickCooldown[houseName] = cd - 50;
					continue;
				}

				var house = runtime.FindPlayer(houseName);
				if (house == null || house.WinState != WinState.Undefined)
					continue;

				// Cap concurrent AI-trigger teams per house so performance and difficulty stay balanced
				var houseTeamCount = activeTeams.Count(t => t.Owner == house && t.SourceAITriggerId != null);
				var maxConcurrent = runtime.Difficulty switch
				{
					RA2CampaignDifficulty.Easy => 2,
					RA2CampaignDifficulty.Hard => 5,
					_ => 3
				};
				if (houseTeamCount >= maxConcurrent)
					continue;

				// Pick highest-weight eligible AI trigger for this house
				CampaignAITriggerState best = null;
				var bestScore = double.NegativeInfinity;
				foreach (var state in orderedAiTriggers)
				{
					if (!state.Enabled || state.CooldownTicks > 0)
						continue;

					var resolvedOwner = data.ResolveHouseNameByNameOrCountry(state.Def.OwnerHouse);
					if (!string.Equals(resolvedOwner, houseName, StringComparison.OrdinalIgnoreCase)
						&& !state.Def.OwnerHouse.Equals("<all>", StringComparison.OrdinalIgnoreCase))
						continue;

					// Retail Side & TechLevel filter on AI Triggers (Side: 0=any, 1=Allies, 2=Soviets, 3=Yuri)
					if (!MatchesAITriggerSideAndTech(state.Def, house, houseName))
						continue;

					if (!EvaluateAITriggerCondition(state.Def, house))
						continue;

					var jitter = world.SharedRandom.Next(0, 20);
					var score = state.CurrentWeight + jitter;
					if (score > bestScore)
					{
						bestScore = score;
						best = state;
					}
				}

				if (best != null)
				{
					var spawned = CreateOrRecruitTeam(best.Def.Team1Id, best.Def.Id);
					if (!string.IsNullOrEmpty(best.Def.Team2Id)
						&& !best.Def.Team2Id.Equals("<none>", StringComparison.OrdinalIgnoreCase))
					{
						var spawned2 = CreateOrRecruitTeam(best.Def.Team2Id, best.Def.Id);
						spawned ??= spawned2;
					}

					if (spawned != null)
					{
						best.CooldownTicks = runtime.Difficulty switch
						{
							RA2CampaignDifficulty.Easy => 1500,
							RA2CampaignDifficulty.Hard => 600,
							_ => 950
						};
						aiTriggerTickCooldown[houseName] = runtime.Difficulty switch
						{
							RA2CampaignDifficulty.Easy => 450,
							RA2CampaignDifficulty.Hard => 150,
							_ => 275
						};
					}
				}
			}

			foreach (var state in orderedAiTriggers)
			{
				if (state.CooldownTicks > 0)
					state.CooldownTicks = Math.Max(0, state.CooldownTicks - 50);
			}
		}

		bool MatchesAITriggerSideAndTech(CampaignAITriggerDef def, Player house, string houseName)
		{
			if (def.Side > 0)
			{
				var houseSide = house.Faction.Side;
				if (string.IsNullOrEmpty(houseSide) || houseSide == "Randoms")
				{
					if (data.HousesByName.TryGetValue(houseName, out var hDef))
						houseSide = hDef.Side;
				}

				var expectedSide = def.Side switch
				{
					1 => "Allies",
					2 => "Soviets",
					3 => "Yuri",
					_ => null
				};
				if (expectedSide != null && !string.Equals(houseSide, expectedSide, StringComparison.OrdinalIgnoreCase))
					return false;
			}

			if (def.TechLevel > 0 && data.HousesByName.TryGetValue(houseName, out var hd) && hd.TechLevel > 0 && def.TechLevel > hd.TechLevel)
				return false;

			return true;
		}

		bool EvaluateAITriggerCondition(CampaignAITriggerDef def, Player aiHouse)
		{
			// ConditionType: -1 = Pool (always true), 0 = Enemy owns, 1 = Owner owns, 2 = Enemy low/red power,
			// 3 = Enemy yellow/low power, 4 = Owner credits, 5 = Iron Curtain >= 75% ready, 6 = Chrono >= 75% ready, 7 = Neutral owns
			if (def.ConditionType < 0)
				return true;

			var targetType = NormalizeActorType(def.ComparisonObject);
			int actual;
			switch (def.ConditionType)
			{
				case 0: // Enemy owns count of ComparisonObject
					actual = CountActorsMatching(a => a.Owner.RelationshipWith(aiHouse) == PlayerRelationship.Enemy, targetType);
					return Compare(actual, def.Comparator, def.Threshold);

				case 1: // Owner owns count of ComparisonObject
					actual = CountActorsMatching(a => a.Owner == aiHouse, targetType);
					return Compare(actual, def.Comparator, def.Threshold);

				case 2: // Enemy low/red power
				case 3: // Enemy yellow/low power
					return world.Players.Any(p => p.RelationshipWith(aiHouse) == PlayerRelationship.Enemy
						&& p.PlayerActor.TraitOrDefault<PowerManager>()?.PowerState != PowerState.Normal);

				case 4: // Owner credits
				{
					var res = aiHouse.PlayerActor.TraitOrDefault<PlayerResources>();
					actual = res != null ? res.GetCashAndResources() : 0;
					return Compare(actual, def.Comparator, def.Threshold);
				}

				case 5: // Owner Iron Curtain >= 75% ready (retail AITriggerTypeClass::Condition_Met)
					return IsSuperweaponAtLeastPercentReady(aiHouse, "IronCurtainSpecial", 75);

				case 6: // Owner Chronosphere >= 75% ready
					return IsSuperweaponAtLeastPercentReady(aiHouse, "ChronoSphereSpecial", 75);

				case 7: // Neutral owns
					actual = CountActorsMatching(a => a.Owner.NonCombatant, targetType);
					return Compare(actual, def.Comparator, def.Threshold);

				default:
					return true;
			}
		}

		static bool IsSuperweaponAtLeastPercentReady(Player house, string retailSwName, int minPercent)
		{
			var swMgr = house?.PlayerActor.TraitOrDefault<SupportPowerManager>();
			if (swMgr == null)
				return false;

			foreach (var power in swMgr.Powers.Values)
			{
				if (!RA2CampaignRuntime.MatchesSuperWeaponKey(retailSwName, power.Key))
					continue;
				if (power.TotalTicks <= 0 || power.Ready)
					return true;

				var chargedPct = (power.TotalTicks - power.RemainingTicks) * 100 / power.TotalTicks;
				if (chargedPct >= minPercent)
					return true;
			}

			return false;
		}

		void TickAISuperweapons()
		{
			foreach (var houseName in aiTriggersEnabledHouses.Union(productionHouses))
			{
				var house = runtime.FindPlayer(houseName);
				if (house == null || house.Playable || house.NonCombatant || house.WinState != WinState.Undefined)
					continue;

				var swMgr = house.PlayerActor.TraitOrDefault<SupportPowerManager>();
				if (swMgr == null)
					continue;

				foreach (var power in swMgr.Powers.Values)
				{
					if (!power.Ready)
						continue;

					var isOffensive = RA2CampaignRuntime.MatchesSuperWeaponKey("NukeSpecial", power.Key)
						|| RA2CampaignRuntime.MatchesSuperWeaponKey("LightningStormSpecial", power.Key)
						|| RA2CampaignRuntime.MatchesSuperWeaponKey("PsychicDominatorSpecial", power.Key)
						|| RA2CampaignRuntime.MatchesSuperWeaponKey("GeneticMutatorSpecial", power.Key);
					if (!isOffensive)
						continue;

					var targetCell = runtime.GetHousePreferredTargetCell(houseName);
					if (!targetCell.HasValue)
					{
						var prefCat = runtime.GetHousePreferredTargetType(houseName) ?? 2;
						var targetActor = world.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld
								&& a.Owner.RelationshipWith(house) == PlayerRelationship.Enemy
								&& a.Info.HasTraitInfo<IHealthInfo>() && MatchesTargetCategory(a, prefCat))
							?? world.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld
								&& a.Owner.RelationshipWith(house) == PlayerRelationship.Enemy && a.Info.HasTraitInfo<BuildingInfo>());
						targetCell = targetActor?.Location;
					}

					if (targetCell.HasValue && world.Map.Contains(targetCell.Value))
					{
						power.Activate(new Order(power.Key, house.PlayerActor, Target.FromCell(world, targetCell.Value), false));
						break;
					}
				}
			}
		}

		int CountActorsMatching(Func<Actor, bool> ownerPred, string actorType)
		{
			var count = 0;
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || !ownerPred(a))
					continue;

				if (string.IsNullOrEmpty(actorType) || a.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase))
					count++;
			}

			return count;
		}

		static bool Compare(int actual, int comparator, int threshold)
		{
			return comparator switch
			{
				0 => actual < threshold,
				1 => actual <= threshold,
				2 => actual == threshold,
				3 => actual >= threshold,
				4 => actual > threshold,
				5 => actual != threshold,
				_ => true
			};
		}

		void TickBaseReconstruction()
		{
			foreach (var houseName in productionHouses)
			{
				if (baseRebuildCooldown.TryGetValue(houseName, out var cd) && cd > 0)
				{
					baseRebuildCooldown[houseName] = cd - 50;
					continue;
				}

				var extraNodes = runtime.GetExtraRebuildNodes(houseName);
				var hasBaseNodes = data.HousesByName.TryGetValue(houseName, out var hDef) && !hDef.BaseNodes.IsDefaultOrEmpty;
				if (!hasBaseNodes && extraNodes.Count == 0)
					continue;

				var house = runtime.FindPlayer(houseName);
				if (house == null || house.WinState != WinState.Undefined)
					continue;

				// Only rebuild if house still has a Construction Yard
				var hasConYard = world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == house
					&& (a.Info.Name == "gacnst" || a.Info.Name == "nacnst" || a.Info.Name == "yacnst"));
				if (!hasConYard)
					continue;

				IEnumerable<(string ActorType, CPos Cell)> allNodes = hasBaseNodes ? hDef.BaseNodes : [];
				if (extraNodes.Count > 0)
					allNodes = allNodes.Concat(extraNodes);

				foreach (var (rawType, cell) in allNodes)
				{
					var bType = NormalizeActorType(rawType);
					if (string.IsNullOrEmpty(bType) || !world.Map.Rules.Actors.TryGetValue(bType, out var ai))
						continue;

					var bi = ai.TraitInfoOrDefault<BuildingInfo>();
					if (bi == null || !world.Map.Contains(cell))
						continue;

					// Skip if a building of this type already stands at cell
					var alreadyExists = world.ActorMap.GetActorsAt(cell).Any(a => !a.IsDead && a.Owner == house);
					if (alreadyExists)
						continue;

					if (!world.CanPlaceBuilding(cell, ai, bi, null))
						continue;

					runtime.BeginScriptSpawn();
					try
					{
						var rebuilt = world.CreateActor(bType,
						[
							new OwnerInit(house),
							new LocationInit(cell)
						]);
						runtime.MarkScriptSpawnedActor(rebuilt);
					}
					finally
					{
						runtime.EndScriptSpawn();
					}

					baseRebuildCooldown[houseName] = runtime.Difficulty switch
					{
						RA2CampaignDifficulty.Easy => 1200,
						RA2CampaignDifficulty.Hard => 450,
						_ => 750
					};
					break;
				}
			}
		}

		void ApplyWestwoodMissionToTeam(CampaignTeamInstance team, int missionId)
		{
			// Exact retail Mission enum (verified from gamemd.exe string table at 0x415E10):
			// 0=Sleep, 1=Attack, 2=Move, 5=Guard, 6=Sticky, 7=Enter, 8=Capture, 9=Eaten, 10=Harvest,
			// 11=AreaGuard, 12=Return, 13=Stop, 14=Ambush, 15=Hunt, 16=Unload, 23=Harmless, 25=Patrol, 29=AttackMove
			foreach (var m in team.Members)
			{
				switch (missionId)
				{
					case 0: // Sleep
					case 23: // Harmless
						m.CancelActivity();
						SetActorStance(m, UnitStance.HoldFire);
						break;
					case 1: // Attack
					case 15: // Hunt
					case 29: // AttackMove
						SetActorStance(m, UnitStance.AttackAnything);
						IssueAttackNearest(m, 0);
						break;
					case 5: // Guard
					case 6: // Sticky
					case 14: // Ambush
						SetActorStance(m, UnitStance.Defend);
						break;
					case 8: // Capture
						if (m.Info.HasTraitInfo<CapturesInfo>())
						{
							var target = FindTargetBuilding(team.Owner, null, friendly: false, origin: m.CenterPosition, requireCapturable: true);
							if (target != null)
								m.QueueActivity(false, new CaptureActor(m, Target.FromActor(target), null));
						}

						break;
					case 10: // Harvest
					{
						var harv = m.TraitOrDefault<Harvester>();
						if (harv != null)
							m.QueueActivity(false, new FindAndDeliverResources(m));
						break;
					}

					case 11: // AreaGuard
						SetActorStance(m, UnitStance.AttackAnything);
						break;
					case 13: // Stop
						m.CancelActivity();
						break;
					case 16: // Unload
					{
						var cargo = m.TraitOrDefault<Cargo>();
						if (cargo != null && !cargo.IsEmpty())
							m.QueueActivity(false, new UnloadCargo(m, WDist.FromCells(3)));
						break;
					}
				}
			}
		}

		void ScatterTeamMembers(CampaignTeamInstance team)
		{
			foreach (var m in team.Members)
			{
				if (m.TraitOrDefault<Mobile>() == null)
					continue;

				var dx = world.SharedRandom.Next(-3, 4);
				var dy = world.SharedRandom.Next(-3, 4);
				if (dx == 0 && dy == 0)
					dx = 2;
				var target = m.Location + new CVec(dx, dy);
				if (world.Map.Contains(target))
					IssueMove(m, target, false);
			}
		}

		static void IssueBuildingScriptTargetOrder(CampaignTeamInstance team, Actor target, bool isAttack)
		{
			var isRepairHut = target.Info.Name.Equals("cabhut", StringComparison.OrdinalIgnoreCase);
			foreach (var m in team.Members)
			{
				var repairInfo = m.Info.TraitInfoOrDefault<InstantlyRepairsInfo>();
				if (repairInfo != null && (isRepairHut || (!isAttack && target.Owner.IsAlliedWith(m.Owner))))
				{
					m.QueueActivity(false, new InstantRepair(m, Target.FromActor(target), repairInfo, Color.Yellow));
					continue;
				}

				if (!isAttack && m.Info.HasTraitInfo<CapturesInfo>() && target.Info.HasTraitInfo<CapturableInfo>())
				{
					m.QueueActivity(false, new CaptureActor(m, Target.FromActor(target), null));
					continue;
				}

				if (isAttack)
					IssueAttackActor(m, target);
				else
					IssueMove(m, target.Location, true);
			}
		}

		static void SetActorStance(Actor actor, UnitStance stance)
		{
			foreach (var at in actor.TraitsImplementing<AutoTarget>())
				at.SetStance(actor, stance);
		}

		void ExecuteLoadOntoTransportOrCapture(CampaignTeamInstance team)
		{
			// Retail S14: board team's Passenger members onto team's Cargo transports
			var transports = team.Members.Where(m => !m.IsDead && m.IsInWorld && m.TraitOrDefault<Cargo>() != null).ToList();
			if (transports.Count > 0)
			{
				var tIdx = 0;
				foreach (var m in team.Members)
				{
					if (m.IsDead || !m.IsInWorld || m.TraitOrDefault<Cargo>() != null)
						continue;

					var pax = m.TraitOrDefault<Passenger>();
					if (pax == null)
						continue;

					for (var tries = 0; tries < transports.Count; tries++)
					{
						var trans = transports[(tIdx + tries) % transports.Count];
						var cargo = trans.TraitOrDefault<Cargo>();
						if (cargo != null && cargo.CanLoad(m))
						{
							((IResolveOrder)pax).ResolveOrder(m, new Order("EnterTransport", m, Target.FromActor(trans), false));
							tIdx = (tIdx + tries + 1) % transports.Count;
							break;
						}
					}
				}

				return;
			}

			// Fallback: if no transports exist in team, send engineers to capture nearest capturable building
			foreach (var m in team.Members)
			{
				if (m.Info.HasTraitInfo<CapturesInfo>())
				{
					var target = FindTargetBuilding(team.Owner, null, friendly: false, origin: m.CenterPosition, requireCapturable: true);
					if (target != null)
						m.QueueActivity(false, new CaptureActor(m, Target.FromActor(target), null));
				}
			}
		}

		void ExecuteEnterFriendlyBuildingType(CampaignTeamInstance team, string buildingType)
		{
			var target = FindTargetBuilding(team.Owner, buildingType, friendly: true, origin: team.Members[0].CenterPosition);
			if (target == null)
				return;

			foreach (var m in team.Members)
			{
				if (m.TraitOrDefault<Garrisoner>() != null && target.TraitOrDefault<Garrisonable>() != null)
					m.QueueActivity(false, new EnterGarrison(m, Target.FromActor(target), Color.Green));
				else
					IssueMove(m, target.Location, false);
			}
		}

		void ExecuteEnterGrinder(CampaignTeamInstance team)
		{
			var grinderActor = FindTargetBuilding(team.Owner, "yagrnd", friendly: true, origin: team.Members[0].CenterPosition);
			var grinder = grinderActor?.TraitOrDefault<Grinder>();
			if (grinder == null)
				return;

			foreach (var m in team.Members)
			{
				if (m.TraitOrDefault<Grindable>() != null)
					m.QueueActivity(false, new EnterGrinder(m, Target.FromActor(grinderActor)));
				else
					IssueMove(m, grinderActor.Location, false);
			}
		}

		void ExecuteGarrisonNearest(CampaignTeamInstance team)
		{
			foreach (var m in team.Members)
			{
				if (m.TraitOrDefault<Garrisoner>() == null)
					continue;

				Actor bestBld = null;
				var bestDist = long.MaxValue;
				foreach (var a in world.Actors)
				{
					if (a.IsDead || !a.IsInWorld)
						continue;
					var gar = a.TraitOrDefault<Garrisonable>();
					if (gar == null || !gar.CanEnter(m))
						continue;
					if (a.Owner != m.Owner && !a.Owner.NonCombatant)
						continue;

					var d = (a.CenterPosition - m.CenterPosition).HorizontalLengthSquared;
					if (d < bestDist)
					{
						bestDist = d;
						bestBld = a;
					}
				}

				if (bestBld != null)
					m.QueueActivity(false, new EnterGarrison(m, Target.FromActor(bestBld), Color.Green));
			}
		}

		static void IssueMove(Actor actor, CPos dest, bool attackMove)
		{
			if (actor.IsDead || !actor.IsInWorld)
				return;

			var move = actor.TraitOrDefault<IMove>();
			if (move == null)
				return;

			var queued = false;
			var grantDeploy = actor.TraitOrDefault<GrantConditionOnDeploy>();
			if (grantDeploy != null && !grantDeploy.IsTraitDisabled && !grantDeploy.IsTraitPaused
				&& grantDeploy.DeployState is DeployState.Deployed or DeployState.Deploying)
			{
				actor.QueueActivity(false, new DeployForGrantedCondition(actor, grantDeploy));
				queued = true;
			}

			if (attackMove && actor.Info.HasTraitInfo<AttackBaseInfo>())
				actor.QueueActivity(queued, new AttackMoveActivity(actor, () => move.MoveTo(dest, 2)));
			else
				actor.QueueActivity(queued, move.MoveTo(dest, 2));
		}

		void IssueAttackCellOrMove(Actor actor, CPos cell)
		{
			if (actor.IsDead || !actor.IsInWorld)
				return;

			// Find any enemy actor near the waypoint first
			Actor nearest = null;
			var bestDist = WDist.FromCells(8).LengthSquared;
			var wpPos = world.Map.CenterOfCell(cell);
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || a.Owner.RelationshipWith(actor.Owner) != PlayerRelationship.Enemy)
					continue;
				if (!a.Info.HasTraitInfo<IHealthInfo>())
					continue;

				var d = (a.CenterPosition - wpPos).HorizontalLengthSquared;
				if (d < bestDist)
				{
					bestDist = d;
					nearest = a;
				}
			}

			if (nearest != null)
				IssueAttackActor(actor, nearest);
			else
				IssueMove(actor, cell, attackMove: true);
		}

		static void IssueAttackActor(Actor actor, Actor target)
		{
			if (actor.IsDead || !actor.IsInWorld || target == null || target.IsDead)
				return;

			var attack = actor.TraitsImplementing<AttackBase>().FirstOrDefault(a => !a.IsTraitDisabled)
				?? actor.TraitsImplementing<AttackBase>().FirstOrDefault();
			if (attack != null)
			{
				var activity = attack.GetAttackActivity(actor, AttackSource.Default, Target.FromActor(target), allowMove: true, forceAttack: false);
				if (activity != null)
				{
					actor.QueueActivity(false, activity);
					return;
				}
			}

			IssueMove(actor, target.Location, attackMove: true);
		}

		void IssueAttackNearest(Actor actor, int categoryFilter)
		{
			if (actor.IsDead || !actor.IsInWorld)
				return;

			Actor best = null;
			var bestDist = long.MaxValue;

			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;
				if (a.Owner.RelationshipWith(actor.Owner) != PlayerRelationship.Enemy)
					continue;
				if (!a.Info.HasTraitInfo<IHealthInfo>() || !a.Info.HasTraitInfo<ITargetableInfo>())
					continue;

				if (!MatchesTargetCategory(a, categoryFilter))
					continue;

				var d = (a.CenterPosition - actor.CenterPosition).HorizontalLengthSquared;
				if (d < bestDist)
				{
					bestDist = d;
					best = a;
				}
			}

			// Fallback to any enemy if filtered category had no matches
			if (best == null && categoryFilter != 0 && categoryFilter != 1)
			{
				IssueAttackNearest(actor, 0);
				return;
			}

			if (best != null)
				IssueAttackActor(actor, best);
		}

		static bool MatchesTargetCategory(Actor target, int categoryFilter)
		{
			// Retail QuarryType enum (0/1=Any, 2=Buildings, 3=Harvesters, 4=Infantry, 5=Vehicles,
			// 6=Factories, 7=Defenses, 8=Threats/Combat, 9=Power, 10=GarrisonedBuildings, 11=TechBuildings)
			return categoryFilter switch
			{
				2 => target.Info.HasTraitInfo<BuildingInfo>(),
				3 => target.Info.HasTraitInfo<HarvesterInfo>(),
				4 => target.Info.HasTraitInfo<GarrisonerInfo>() || target.Info.HasTraitInfo<PassengerInfo>(),
				5 => target.Info.HasTraitInfo<MobileInfo>() && !target.Info.HasTraitInfo<PassengerInfo>(),
				6 => target.Info.HasTraitInfo<ProductionInfo>(),
				7 => target.Info.HasTraitInfo<BuildingInfo>() && target.Info.HasTraitInfo<AttackBaseInfo>(),
				8 => target.Info.HasTraitInfo<AttackBaseInfo>(),
				9 => target.Info.HasTraitInfo<PowerInfo>() && target.Info.TraitInfo<PowerInfo>().Amount > 0,
				10 => target.TraitOrDefault<Garrisonable>() is { OccupantCount: > 0 },
				11 => target.Info.HasTraitInfo<BuildingInfo>() && target.Info.HasTraitInfo<CapturableInfo>()
					&& target.Info.Name.StartsWith("ca", StringComparison.OrdinalIgnoreCase),
				_ => true
			};
		}

		Actor FindTargetBuilding(
			Player house,
			string buildingType,
			bool friendly,
			WPos origin,
			bool requireCapturable = false,
			int mode = 2,
			bool allowNeutralFallback = false)
		{
			var primary = new List<Actor>();
			var neutralFallback = new List<Actor>();
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || !a.Info.HasTraitInfo<BuildingInfo>())
					continue;

				if (!string.IsNullOrEmpty(buildingType) && !a.Info.Name.Equals(buildingType, StringComparison.OrdinalIgnoreCase))
					continue;

				if (requireCapturable && !a.Info.HasTraitInfo<CapturableInfo>())
					continue;

				var relOk = friendly
					? a.Owner == house
					: a.Owner.RelationshipWith(house) == PlayerRelationship.Enemy;
				if (relOk)
					primary.Add(a);
				else if (!friendly && allowNeutralFallback && a.Owner.NonCombatant)
					neutralFallback.Add(a);
			}

			var candidates = primary.Count > 0 ? primary : neutralFallback;
			if (candidates.Count == 0)
				return null;

			// High-16 target selection mode: 0=least threat, 1=most threat, 2=nearest, 3=farthest
			return mode switch
			{
				0 => candidates.OrderBy(ComputeBuildingThreatScore).ThenBy(a => (a.CenterPosition - origin).HorizontalLengthSquared).First(),
				1 => candidates.OrderByDescending(ComputeBuildingThreatScore).ThenBy(a => (a.CenterPosition - origin).HorizontalLengthSquared).First(),
				3 => candidates.OrderByDescending(a => (a.CenterPosition - origin).HorizontalLengthSquared).First(),
				_ => candidates.OrderBy(a => (a.CenterPosition - origin).HorizontalLengthSquared).First()
			};
		}

		int ComputeBuildingThreatScore(Actor building)
		{
			var score = building.Info.HasTraitInfo<AttackBaseInfo>() ? 50 : 10;
			var rangeSq = WDist.FromCells(8).LengthSquared;
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || a == building || a.Owner != building.Owner)
					continue;
				if (!a.Info.HasTraitInfo<AttackBaseInfo>())
					continue;
				if ((a.CenterPosition - building.CenterPosition).HorizontalLengthSquared <= rangeSq)
					score += 20;
			}

			return score;
		}

		CPos? FindBaseCenter(Player house, bool friendly)
		{
			if (friendly)
			{
				var explicitCenter = runtime.GetHouseBaseCenter(house.InternalName);
				if (explicitCenter.HasValue)
					return explicitCenter.Value;
			}

			var sumX = 0L;
			var sumY = 0L;
			var count = 0;
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || !a.Info.HasTraitInfo<BuildingInfo>())
					continue;

				var relOk = friendly
					? a.Owner == house
					: a.Owner.RelationshipWith(house) == PlayerRelationship.Enemy;
				if (!relOk)
					continue;

				sumX += a.Location.X;
				sumY += a.Location.Y;
				count++;
			}

			if (count == 0)
				return null;

			return new CPos((int)(sumX / count), (int)(sumY / count));
		}

		Player ResolveTeamOwner(CampaignTeamTypeDef teamDef)
		{
			var houseName = data.ResolveHouseNameByNameOrCountry(teamDef.House);
			return runtime.FindPlayer(houseName);
		}

		CPos ResolveTeamSpawnCell(CampaignTeamTypeDef teamDef, Player owner, int waypointOverride, bool preferFactory)
		{
			if (waypointOverride >= 0 && data.Waypoints.TryGetValue(waypointOverride, out var overrideCell) && world.Map.Contains(overrideCell))
				return overrideCell;

			if (teamDef.UseTransportOrigin && teamDef.TransportWaypoint >= 0
				&& data.Waypoints.TryGetValue(teamDef.TransportWaypoint, out var transCell) && world.Map.Contains(transCell))
				return transCell;

			if (teamDef.Waypoint >= 0 && data.Waypoints.TryGetValue(teamDef.Waypoint, out var wpCell) && world.Map.Contains(wpCell))
				return wpCell;

			if (preferFactory)
			{
				var factory = world.Actors.FirstOrDefault(a => !a.IsDead && a.IsInWorld && a.Owner == owner && a.Info.HasTraitInfo<ProductionInfo>());
				if (factory != null)
					return factory.Location;
			}

			var edge = data.HousesByName.TryGetValue(owner.InternalName, out var hDef) ? hDef.Edge : "North";
			return PickMapEdgeCell(edge);
		}

		CPos PickMapEdgeCell(string edge)
		{
			var bounds = world.Map.Bounds;
			var midU = (bounds.Left + bounds.Right) / 2;
			var midV = (bounds.Top + bounds.Bottom) / 2;

			var mpos = (edge ?? "North").Trim().ToLowerInvariant() switch
			{
				"south" => new MPos(midU, Math.Max(bounds.Top, bounds.Bottom - 3)),
				"east" => new MPos(Math.Max(bounds.Left, bounds.Right - 3), midV),
				"west" => new MPos(Math.Min(bounds.Right - 1, bounds.Left + 2), midV),
				_ => new MPos(midU, Math.Min(bounds.Bottom - 1, bounds.Top + 2))
			};

			return mpos.ToCPos(world.Map);
		}

		CPos FindNearestEdgeCell(CPos from)
		{
			var bounds = world.Map.Bounds;
			var uv = from.ToMPos(world.Map);
			var dLeft = Math.Abs(uv.U - bounds.Left);
			var dRight = Math.Abs(bounds.Right - 1 - uv.U);
			var dTop = Math.Abs(uv.V - bounds.Top);
			var dBottom = Math.Abs(bounds.Bottom - 1 - uv.V);

			var min = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));
			MPos edge;
			if (min == dLeft)
				edge = new MPos(bounds.Left + 1, uv.V);
			else if (min == dRight)
				edge = new MPos(bounds.Right - 2, uv.V);
			else if (min == dTop)
				edge = new MPos(uv.U, bounds.Top + 1);
			else
				edge = new MPos(uv.U, bounds.Bottom - 2);

			return edge.ToCPos(world.Map);
		}

		List<CPos> BuildSpawnSpiral(CPos origin, int maxRadius)
		{
			var cells = new List<CPos> { origin };
			var rMax = Math.Clamp(maxRadius, 3, 12);
			for (var r = 1; r <= rMax; r++)
			{
				for (var dx = -r; dx <= r; dx++)
				{
					for (var dy = -r; dy <= r; dy++)
					{
						if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
							continue;

						var c = origin + new CVec(dx, dy);
						if (world.Map.Contains(c))
							cells.Add(c);
					}
				}
			}

			return cells;
		}

		CPos PickValidSpawnCell(List<CPos> spiral, ref int cursor, CPos fallback, IPositionableInfo posInfo, bool isAircraft)
		{
			if (isAircraft || posInfo == null)
			{
				var cell = spiral[cursor % spiral.Count];
				cursor++;
				return cell;
			}

			for (var tries = 0; tries < spiral.Count; tries++)
			{
				var candidate = spiral[(cursor + tries) % spiral.Count];
				if (posInfo.CanEnterCell(world, null, candidate))
				{
					cursor = (cursor + tries + 1) % spiral.Count;
					return candidate;
				}
			}

			return fallback;
		}

		static string NormalizeActorType(string raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
				return null;

			var lower = raw.Trim().ToLowerInvariant();
			return RA2MapConverter.ReplaceActors.TryGetValue(lower, out var mapped) ? mapped : lower;
		}

		int CountActiveTeams(string teamId)
		{
			var count = 0;
			foreach (var t in activeTeams)
			{
				if (t.Def.Id.Equals(teamId, StringComparison.OrdinalIgnoreCase))
					count++;
			}

			return count;
		}

		CampaignTeamInstance FindActiveTeamContaining(Actor actor)
		{
			foreach (var t in activeTeams)
			{
				if (t.Members.Contains(actor))
					return t;
			}

			return null;
		}

		static void PruneDeadMembers(CampaignTeamInstance team)
		{
			for (var i = team.Members.Count - 1; i >= 0; i--)
			{
				var m = team.Members[i];
				if (m == null || m.IsDead || m.Disposed || !m.IsInWorld)
					team.Members.RemoveAt(i);
			}
		}
	}
}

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
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Maps;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Campaigns
{
	sealed class CampaignTeamInstance
	{
		public readonly CampaignTeamTypeDef Def;
		public readonly CampaignScriptDef Script;
		public readonly Player Owner;
		public readonly List<Actor> Members = [];
		public int StepIndex;
		public int WaitTicks;
		public int StepTicks;
		public bool StepIssued;
		public bool Completed;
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
		readonly Dictionary<string, CampaignAITriggerState> aiTriggers = new(StringComparer.OrdinalIgnoreCase);
		readonly List<CampaignAITriggerState> orderedAiTriggers = [];
		readonly HashSet<string> productionHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> aiTriggersEnabledHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> baseRebuildCooldown = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, int> aiTriggerTickCooldown = new(StringComparer.OrdinalIgnoreCase);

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
						if (recruited.Contains(candidate) || IsActorInActiveTeam(candidate))
							continue;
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

			// Evaluate AI Triggers and Base Reconstruction periodically (every 50 ticks = 2s)
			if (teamStepTick % 50 == 0)
			{
				TickAITriggers();
				TickBaseReconstruction();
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
				case 0: // Attack nearest enemy (by category)
				case 55: // Attack nearest threat
					foreach (var m in team.Members)
						IssueAttackNearest(m, step.Param);
					return false;

				case 1: // Attack waypoint
					if (data.Waypoints.TryGetValue(step.Param, out var atkWp))
					{
						foreach (var m in team.Members)
							IssueAttackCellOrMove(m, atkWp);
					}

					return false;

				case 3: // Move to waypoint
				case 16: // Patrol to waypoint
				case 17: // Move/Attack-move to waypoint
				case 59: // Attack-move to waypoint
					if (data.Waypoints.TryGetValue(step.Param, out var moveWp))
					{
						var attackMove = step.OpCode is 16 or 17 or 59 || team.Def.Aggressive;
						foreach (var m in team.Members)
							IssueMove(m, moveWp, attackMove);
					}

					return false;

				case 5: // Guard area for param seconds (or brief guard if 0)
				case 10: // Guard / follow friendlies
				case 21: // Guard until attacked
					team.WaitTicks = Math.Max(25, step.Param * 25);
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

				case 8: // Unload transports (0=keep both, 1=keep transport, 2=keep units, 3=destroy both)
					foreach (var m in team.Members.ToList())
					{
						var cargo = m.TraitOrDefault<Cargo>();
						if (cargo != null && !cargo.IsEmpty())
						{
							m.QueueActivity(false, new UnloadCargo(m, WDist.FromCells(3)));
						}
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

				case 11: // Set Mission (0=Sleep, 1=Attack, 5=Guard, 8=Capture, 9=Harvest, 10=AreaGuard)
					ApplyWestwoodMissionToTeam(team, step.Param);
					return true;

				case 13: // Do nothing / gather
				case 45: // Form convoy
				case 48: // Scout
					team.WaitTicks = 15;
					return true;

				case 14: // Load onto transport / Engineer capture nearest enemy building
					ExecuteLoadOrCapture(team);
					return false;

				case 18: // Play speech/sound/anim
				case 24: // Play animation
				case 25: // Play sound
					if (step.OpCode == 25 && step.Param >= 0 && step.Param < tables.Sounds.Count)
						runtime.PlaySoundByIndex(step.Param, team.Members[0].CenterPosition);
					return true;

				case 19: // Scatter / Move randomly
					foreach (var m in team.Members)
					{
						var mobile = m.TraitOrDefault<Mobile>();
						if (mobile != null)
						{
							var offset = new CVec(world.SharedRandom.Next(-3, 4), world.SharedRandom.Next(-3, 4));
							var target = m.Location + offset;
							if (world.Map.Contains(target))
								IssueMove(m, target, false);
						}
					}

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

				case 34: // Attack specific target class / scatter
					foreach (var m in team.Members)
						IssueAttackNearest(m, step.Param);
					return false;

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

				case 41: // Enter Bio Reactor
				case 62: // Enter Bio Reactor
					ExecuteEnterFriendlyBuildingType(team, "yabrck");
					return false;

				case 42: // Wait until unloaded or wait param seconds
					team.WaitTicks = Math.Max(25, step.Param * 25);
					return true;

				case 43: // Move to / Capture enemy building
				case 46: // Attack specific enemy building type (low 16 bits = BuildingTypes index)
				case 47: // Move to specific enemy building type (low 16 bits = BuildingTypes index)
				case 56: // Attack specific building type
				{
					var bldIdx = step.Param & 0xFFFF;
					var bldType = tables.ResolveBuildingType(bldIdx);
					var target = FindTargetBuilding(team.Owner, bldType, friendly: false, origin: team.Members[0].CenterPosition);
					if (target != null)
					{
						foreach (var m in team.Members)
						{
							if (step.OpCode is 43 or 47 && m.Info.HasTraitInfo<CapturesInfo>())
								m.QueueActivity(false, new CaptureActor(m, Target.FromActor(target), null));
							else if (step.OpCode is 46 or 56)
								IssueAttackActor(m, target);
							else
								IssueMove(m, target.Location, true);
						}
					}

					return false;
				}

				case 49: // AI Trigger Success (boost weight)
					if (!string.IsNullOrEmpty(team.SourceAITriggerId) && aiTriggers.TryGetValue(team.SourceAITriggerId, out var ait))
						ait.CurrentWeight = Math.Min(ait.Def.MaxWeight, ait.CurrentWeight + 10.0);
					return true;

				case 50: // Flash team
					foreach (var m in team.Members)
						runtime.FlashActor(m, Math.Max(25, step.Param));
					return true;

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

				case 58: // Move to friendly building type
				{
					var bldIdx = step.Param & 0xFFFF;
					var bldType = tables.ResolveBuildingType(bldIdx);
					var target = FindTargetBuilding(team.Owner, bldType, friendly: true, origin: team.Members[0].CenterPosition);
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
				0 or 1 or 34 or 46 or 55 or 56 => 750,
				8 => 250,
				37 => 500,
				_ => 450
			};

			if (team.StepTicks >= timeout)
			{
				if (step.OpCode == 37)
					RemoveTeamMembersFromMap(team);
				return true;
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
					// Collect newly unloaded nearby friendly actors into team if keeping units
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
								team.Members.Add(a);
						}
					}

					// Remove empty transports if TransportsReturnOnUnload or param == 2 (keep units only)
					if (team.Def.TransportsReturnOnUnload || step.Param == 2)
					{
						foreach (var m in team.Members.ToList())
						{
							if (m.TraitOrDefault<Cargo>() != null)
							{
								team.Members.Remove(m);
								var edge = FindNearestEdgeCell(m.Location);
								IssueMove(m, edge, false);
							}
						}
					}

					return true;
				}

				return false;
			}

			// Complete once at least half of living members are idle (or all idle after 25 ticks)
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

					var actor = world.CreateActor(actorType, inits);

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

		bool EvaluateAITriggerCondition(CampaignAITriggerDef def, Player aiHouse)
		{
			// ConditionType: -1 = Pool (always true), 0 = Enemy owns, 1 = Owner owns, 2 = Enemy low power, 3 = Enemy has yellow power,
			// 4 = Owner credits >= threshold, 5 = Iron Curtain ready, 6 = Chrono ready, 7 = Neutral owns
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

				case 2: // Enemy low power
					return world.Players.Any(p => p.RelationshipWith(aiHouse) == PlayerRelationship.Enemy
						&& p.PlayerActor.TraitOrDefault<PowerManager>()?.PowerState != PowerState.Normal);

				case 4: // Owner credits
				{
					var res = aiHouse.PlayerActor.TraitOrDefault<PlayerResources>();
					actual = res != null ? res.GetCashAndResources() : 0;
					return Compare(actual, def.Comparator, def.Threshold);
				}

				case 7: // Neutral owns
					actual = CountActorsMatching(a => a.Owner.NonCombatant, targetType);
					return Compare(actual, def.Comparator, def.Threshold);

				default:
					return true;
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

				if (!data.HousesByName.TryGetValue(houseName, out var hDef) || hDef.BaseNodes.IsDefaultOrEmpty)
					continue;

				var house = runtime.FindPlayer(houseName);
				if (house == null || house.WinState != WinState.Undefined)
					continue;

				// Only rebuild if house still has a Construction Yard
				var hasConYard = world.Actors.Any(a => !a.IsDead && a.IsInWorld && a.Owner == house
					&& (a.Info.Name == "gacnst" || a.Info.Name == "nacnst" || a.Info.Name == "yacnst"));
				if (!hasConYard)
					continue;

				foreach (var (rawType, cell) in hDef.BaseNodes)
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

					world.CreateActor(bType,
					[
						new OwnerInit(house),
						new LocationInit(cell)
					]);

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
			foreach (var m in team.Members)
			{
				switch (missionId)
				{
					case 0: // Sleep
						m.CancelActivity();
						SetActorStance(m, UnitStance.HoldFire);
						break;
					case 1: // Attack / Hunt
					case 12: // Hunt
						SetActorStance(m, UnitStance.AttackAnything);
						IssueAttackNearest(m, 0);
						break;
					case 5: // Guard
					case 10: // Area Guard
						SetActorStance(m, UnitStance.Defend);
						break;
					case 9: // Harvest
					{
						var harv = m.TraitOrDefault<Harvester>();
						if (harv != null)
							m.QueueActivity(false, new FindAndDeliverResources(m));
						break;
					}
				}
			}
		}

		static void SetActorStance(Actor actor, UnitStance stance)
		{
			foreach (var at in actor.TraitsImplementing<AutoTarget>())
				at.SetStance(actor, stance);
		}

		void ExecuteLoadOrCapture(CampaignTeamInstance team)
		{
			// If engineers are present, send them to capture nearest capturable enemy/neutral building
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

			if (attackMove && actor.Info.HasTraitInfo<AttackBaseInfo>())
				actor.QueueActivity(false, new AttackMoveActivity(actor, () => move.MoveTo(dest, 2)));
			else
				actor.QueueActivity(false, move.MoveTo(dest, 2));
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
			return categoryFilter switch
			{
				2 => target.Info.HasTraitInfo<BuildingInfo>(),
				3 => target.Info.HasTraitInfo<HarvesterInfo>(),
				4 => target.Info.HasTraitInfo<GarrisonerInfo>() || target.Info.HasTraitInfo<PassengerInfo>(),
				5 => target.Info.HasTraitInfo<MobileInfo>() && !target.Info.HasTraitInfo<PassengerInfo>(),
				6 => target.Info.HasTraitInfo<ProductionInfo>(),
				7 => target.Info.HasTraitInfo<BuildingInfo>() && target.Info.HasTraitInfo<AttackBaseInfo>(),
				9 => target.Info.HasTraitInfo<PowerInfo>() && target.Info.TraitInfo<PowerInfo>().Amount > 0,
				_ => true
			};
		}

		Actor FindTargetBuilding(Player house, string buildingType, bool friendly, WPos origin, bool requireCapturable = false)
		{
			Actor best = null;
			var bestDist = long.MaxValue;
			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || !a.Info.HasTraitInfo<BuildingInfo>())
					continue;

				var relOk = friendly
					? a.Owner == house
					: a.Owner.RelationshipWith(house) == PlayerRelationship.Enemy;
				if (!relOk)
					continue;

				if (!string.IsNullOrEmpty(buildingType) && !a.Info.Name.Equals(buildingType, StringComparison.OrdinalIgnoreCase))
					continue;

				if (requireCapturable && !a.Info.HasTraitInfo<CapturableInfo>())
					continue;

				var d = (a.CenterPosition - origin).HorizontalLengthSquared;
				if (d < bestDist)
				{
					bestDist = d;
					best = a;
				}
			}

			return best;
		}

		CPos? FindBaseCenter(Player house, bool friendly)
		{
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

		bool IsActorInActiveTeam(Actor actor)
		{
			foreach (var t in activeTeams)
			{
				if (t.Members.Contains(actor))
					return true;
			}

			return false;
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

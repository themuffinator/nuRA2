# Campaigns and missions

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `CAMP-01` through `CAMP-05`.

## CAMP completion checkpoints

**Estimate: 0%; 0/5 tasks closed.** OpenRA's mission browser, briefing UI, and Lua scripting API exist in-tree; retail Westwood mission trigger support and all 38 single-player + co-op missions remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| CAMP-01 — Not started | `ImportRA2MapCommand` builds in-tree for basic map geometry/actors. | Settle [decision D2](version-1.md#open-decisions-before-the-10-gate-is-final) (native trigger runtime vs. verified Lua compiler) and implement triggers, events, actions, teams, taskforces, scripts, tags, AI triggers, and speech/EVA cues. |
| CAMP-02 — Not started | None yet. | Qualify all 12 Red Alert 2 Allied missions (Operation: Lone Guardian through Operation: Chrono Storm) across Easy/Normal/Hard with saves and briefings. |
| CAMP-03 — Not started | None yet. | Qualify all 12 Red Alert 2 Soviet missions (Operation: Red Dawn through Operation: Polar Storm) across Easy/Normal/Hard with saves and briefings. |
| CAMP-04 — Not started | None yet. | Qualify all 7 Yuri's Revenge Allied missions and all 7 Soviet missions with time-travel/lunar/Hollywood/Transylvania set pieces and saves. |
| CAMP-05 — Not started | None yet. | Qualify the Yuri's Revenge 2-player cooperative campaign missions in online/LAN multiplayer and with AI partner support. |

## CAMP task evidence and acceptance

- [ ] **CAMP-01 — P1, decision and implementation: retail Westwood mission trigger, team, and script pipeline.**
  Design and implement the mission execution layer capable of reading retail campaign `.map` definitions directly from the player's legally owned `.mix` archives (never committing copyrighted retail maps to Git). Cover Westwood `Triggers`, `Events`, `Actions`, `Tags`, `TeamTypes`, `TaskForces`, `ScriptTypes`, `AITriggerTypes`, `CellTags`, `Waypoints`, EVA speech triggers, radar movies, timer displays, win/lose conditions, and difficulty-tier scaling. Close when representative multi-trigger RA2 and YR missions run end-to-end from retail archives.
- [ ] **CAMP-02 — P1, qualification: Red Alert 2 Allied campaign (all 12 missions).**
  Play and qualify every Allied campaign mission from *Operation: Lone Guardian* (NYC) to *Operation: Chrono Storm* (Moscow), verifying intro/victory/defeat FMVs (`AV-02`), mission briefing text, EVA cues, primary/secondary objectives, map reveals, reinforcement drops, mid-mission saves/loads, and progression unlocks in both Classic and 3D presentation modes.
- [ ] **CAMP-03 — P1, qualification: Red Alert 2 Soviet campaign (all 12 missions).**
  Play and qualify every Soviet campaign mission from *Operation: Red Dawn* (Washington) to *Operation: Polar Storm* (Point Hope), verifying all scripted set pieces (Eiffel Tower Tesla charge, Psychic Beacon defense, Pearl Harbor, Kremlin defense, Chronosphere destruction), saves/loads, and difficulty scaling in both Classic and 3D modes.
- [ ] **CAMP-04 — P1, qualification: Yuri's Revenge Allied and Soviet campaigns (all 14 missions).**
  Play and qualify all 7 Yuri's Revenge Allied missions (*Time Shift* through *Brain Dead*) and all 7 Soviet missions (*Time Lapse* through *Head Games*), including Alcatraz, Hollywood celebrity heroes, Einstein's lab, the Moon mission, London, and Transylvania, with full saves/loads and FMV continuity.
- [ ] **CAMP-05 — P2, implementation and qualification: Yuri's Revenge 2-player cooperative campaign missions.**
  Support all official Yuri's Revenge 2-player cooperative campaigns (Allied, Soviet, and Yuri co-op sets) through the multiplayer lobby and with an optional AI teammate, verifying shared objectives and lockstep stability.

# User interface and quality of life

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `UI-01` through `UI-03`.

## UI completion checkpoints

**Estimate: 5%; 0/3 tasks closed.** OpenRA's chrome framework and initial `mods/ra2/chrome/` layouts are present; authentic faction-themed RA2/YR chrome, the complete modern QoL suite across Classic and 3D modes, and Fluent localization migration remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| UI-01 — Not started | Initial `ingame-player.yaml` and `PowerMeterWidget` imported from `OpenRA/ra2`. | Build authentic Allied, Soviet, and Yuri faction-themed sidebars, radar minimaps, superweapon countdowns, main menus, campaign selection, diplomacy, and score screens scaling cleanly to widescreen, ultrawide, and high-DPI displays. |
| UI-02 — Not started | OpenRA's baseline modern RTS input/production queue exists. | Unify and polish all modern RTS QoL features seamlessly across Classic and 3D modes (modern/classic mouse, Shift-queue x5, multi-factory queues, attack-move, guard/patrol, stances, waypoint mode, rally points, range/reload/veterancy indicators, idle harvester/unit cycling, observer HUD). |
| UI-03 — Not started | `ra2 --check-yaml` audited `795` inherited hardcoded English strings awaiting Fluent keys (1 December 2026). | Migrate all user-facing mod strings to Fluent `.ftl` bundles (`0` Fluent warnings in `--check-yaml`), add UI/font scale controls, and add colorblind-safe team palette options. |

## UI task evidence and acceptance

- [ ] **UI-01 — P1, implementation and qualification: authentic Red Alert 2 and Yuri's Revenge sidebars, HUD, and menu chrome.**
  Deliver cohesive, responsive UI inspired by retail *Red Alert 2* and *Yuri's Revenge* (distinct Allied blue/steel, Soviet red/industrial, and Yuri purple/bio-tech sidebar themes, animated power bar, four build tabs — Structures, Defenses, Infantry, Vehicles/Naval/Air — radar minimap with beacon/alert pings, superweapon timers, repair/sell/waypoint buttons, mission briefing/campaign map screens, and end-of-match statistics) that scales crisply from 1080p to 4K and ultrawide displays in both Classic and 3D modes.
- [ ] **UI-02 — P1, implementation and qualification: modern RTS quality-of-life controls, queuing, indicators, and spectator HUD.**
  Ensure modern RTS quality-of-life improvements work seamlessly everywhere — Classic mode, 3D mode, campaign, skirmish, and multiplayer — without compromising original gameplay rules:
  - Selectable Modern (left-click select, right-click order) or Classic (left-click select & order) mouse schemes, plus full hotkey remapping.
  - Shift-click batch production (+5), drag-formation move, attack-move, force-fire, force-move, guard, patrol, scatter, waypoint chains, unit stances, smart rally points, and selectable control groups (0–9).
  - Optional tactical overlays: weapon/radar/beacon ranges, reload/ammo/garrison pips, repair/buff indicators, harvester idle warnings, and live observer economy/production panels.
- [ ] **UI-03 — P1, implementation and qualification: Fluent localization migration and accessibility controls.**
  Replace all ~795 inherited hardcoded English display strings across `mods/ra2/rules/`, `mods/ra2/chrome/`, and `mods/ra2/hotkeys.yaml` with structured Fluent `.ftl` keys (`mods/ra2/fluent/`), bringing `OpenRA.Utility ra2 --check-yaml` to zero Fluent warnings. Add UI scaling, readable font-size tiers, subtitle support for briefings/EVA, and colorblind-accessible faction/minimap palettes.

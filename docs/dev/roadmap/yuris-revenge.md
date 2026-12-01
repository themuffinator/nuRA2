# Yuri's Revenge expansion

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `YR-01` through `YR-04`.

## YR completion checkpoints

**Estimate: 0%; 0/4 tasks closed.** Retail Yuri's Revenge archives (`ra2md.mix`, `langmd.mix`, `thememd.mix`, `multimd.mix`, `movmd03.mix`, `expandmd06.mix`) are confirmed in the local reference install (`E:\Games\RA2`); expansion integration has not started yet.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| YR-01 — Not started | Expansion `.mix` placeholders added to `mods/ra2/mod.yaml`. | Implement clean unified RA2 / Yuri's Revenge mode switching, expansion asset mounting (`ra2md.mix`, `langmd.mix`, `audiomd.bag`, `expandmd*.mix`), and graceful degradation when only base RA2 is installed. |
| YR-02 — Not started | None yet. | Implement the complete Yuri faction: every infantry, vehicle, naval, aircraft, base structure, superweapon, and unique psychic/genetic/grinder/slave-miner mechanic. |
| YR-03 — Not started | None yet. | Implement all Allied, Soviet, and Tech Building Yuri's Revenge additions and v1.001 balance rules. |
| YR-04 — Not started | None yet. | Implement Lunar, Desert, and New Urban theaters (including low-gravity lunar physics/rules) and official YR map compatibility. |

## YR task evidence and acceptance

- [ ] **YR-01 — P1, implementation and qualification: unified Yuri's Revenge content mounting and mode selection.**
  Support switching seamlessly between **Red Alert 2** rules/campaigns and **Yuri's Revenge** rules/campaigns inside nuRA2 without separate executables or duplicate user profiles. Mount `ra2md.mix`, `langmd.mix`, `multimd.mix`, `thememd.mix`, `movmd03.mix`, `audiomd.bag`/`audiomd.idx`, and `expandmd*.mix` cleanly when present, while keeping base Red Alert 2 playable when a user owns only the base game. Close when switching modes in-app loads exact RA2 vs. YR rulesets with zero cross-contamination.
- [ ] **YR-02 — P1, implementation and qualification: complete Yuri faction roster, structures, and psychic/genetic mechanics.**
  Implement every unit, structure, and mechanic introduced for Yuri's Army in *Yuri's Revenge* v1.001:
  - **Infantry:** Initiate, Brute, Virus (poison cloud spawning on kill), Yuri Clone (single mind control & psi-wave), Yuri Prime (long-range mind control & building capture).
  - **Vehicles & Naval:** Slave Miner (deployable refinery + autonomous mining Slaves, freeing/recapturing slaves), Lasher Light Tank, Gatling Tank (ramping fire rate), Chaos Drone (berserk gas), Magnetron (telekinetic lift/crush/throw), Mastermind (multi-unit mind control with overload damage), Floating Disc (power drain, cash drain, defense disable), Boomer Submarine (torpedoes + cruise missiles).
  - **Structures & Superweapons:** Bio Reactor (garrisonable infantry power boost), Barracks, War Factory, Grinder (unit recycling for cash refund), Psychic Radar, Battle Lab, Cloning Vats, Gatling Cannon, Psychic Tower (area mind control), Tank Bunker (Yuri/Soviet), Genetic Mutator (turns infantry into Brutes), Psychic Dominator (damage + permanent mind control), and Force Shield support power.
  Close with automated tests and verified skirmish/AI play using all Yuri units and superweapons.
- [ ] **YR-03 — P1, implementation and qualification: Allied, Soviet, and Tech Building Yuri's Revenge additions and balance parity.**
  Implement all non-Yuri expansion additions and v1.001 rule adjustments:
  - **Allies:** Guardian GI (deployable anti-armor/AA rockets), Robot Tank & Robot Control Center (mind-control immunity, hover, power dependency), Battle Fortress (crush heavy vehicles + 5 firing-port infantry slots), Spy/Infiltration updates (Chrono Commando, Psi-Commando, Chrono Ivan), Tanya anti-vehicle C4.
  - **Soviets:** Boris (anti-infantry AKM + laser-designated MiG airstrike), Siege Chopper (deployable artillery), Industrial Plant (vehicle cost reduction), Spy Plane support power, Battle Bunker (garrisonable defense).
  - **Tech & Neutral:** Tech Secret Lab (random bonus unit unlock), Tech Machine Shop (global vehicle auto-repair), Tech Power Plant, Tech Oil Derrick, Tech Airport, Tech Hospital, Tech Outpost, and Yuri's Revenge Spy Satellite/radar/crate updates.
- [ ] **YR-04 — P1, implementation and qualification: Yuri's Revenge theaters (Lunar, Desert, New Urban) and official map compatibility.**
  Implement full tileset, palette, prop, civilian, and terrain-rule support for **Lunar** (including Lunar Infantry/physics where applicable), **Desert**, and **New Urban** theaters, and verify official Yuri's Revenge `.yrm` / `multimd.mix` skirmish and multiplayer maps import and play cleanly.

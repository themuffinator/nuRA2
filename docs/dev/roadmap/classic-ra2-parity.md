# Classic Red Alert 2 parity

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `RA2-01` through `RA2-04`.

## RA2 completion checkpoints

**Estimate: 30%; 1/4 tasks closed.** Retail v1.006 `rules.ini` + `art.ini` automated parity auditing (`tools/ra2_parity_audit.py`) and the full [RA2 parity ledger](../ra2-parity-ledger.md) are complete (`RA2-01` closed). Classic RA2 shroud/fog defaults (`FogCheckboxEnabled: false`), full playable sight-range parity, isolated/crushable wall mechanics, and urban building garrisoning across all 120 retail `CanBeOccupied` civilian structures are implemented and verified. Remaining unit stat/weapon adjustments, special abilities, theaters/bridges, and skirmish modes/AI continue under `RA2-02`–`RA2-04`.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| RA2-01 — Closed | Automated retail audit (`tools/ra2_parity_audit.py`) and [RA2 parity ledger](../ra2-parity-ledger.md) completed against local retail `rules.ini` + `art.ini`; all P0 sight/shroud, wall, and garrison discrepancies resolved; remaining 11 actor and 20 weapon stat discrepancies tracked under `RA2-02`–`RA2-03`. | Closed on 1 December 2026. |
| RA2-02 — Partial | Urban building garrisoning (`Garrisonable`, `Garrisoner`, `EnterGarrison`, `AttackGarrison`, `WithGarrisonPipsDecoration`, `AlliedOccupyW`/`SovietOccupyW`, `ucflash`, all 120 retail `CanBeOccupied` civilian structures), wall isolation/crushing/line-build safety, classic RA2 no-fog default, and 100% playable sight-range parity landed and covered by `RA2ParityRulesTest`. | Resolve remaining 11 actor and 20 weapon stat mismatches from the parity ledger, alias/verify `SENGINEER`/`ADOG`/`V3`/`DRED`, and complete remaining RA2 unit/sub-faction/superweapon mechanics (Chrono Legionnaire erase, Prism chaining, Spy infiltration effects, Crazy Ivan, Terror Drones, veterancy/elite weapons). |
| RA2-03 — Partial | All 120 retail garrisonable civilian structures and fence/wall crushing (`tracked`/`heavytracked`) wired across Temperate, Snow, and Urban theaters. | Complete bridge repair mechanics, ambient/map lighting tints, full RA2 crate pool, radiation decay, remaining non-playable sight/prop discrepancies, and water/naval transitions. |
| RA2-04 — Not started | Basic OpenRA skirmish lobby and bot modules exist. | Implement all original RA2 skirmish modes (Battle, Free-for-All, Meat Grinder, Naval War, Megawealth, Unholy Alliance, Land Rush) and authentic RA2 skirmish AI personalities/difficulty tiers. |

## RA2 task evidence and acceptance

- [x] **RA2-01 — P0, investigation and qualification: retail Red Alert 2 (v1.006) parity ledger and rules audit.**
  Closed on 1 December 2026. Added [`tools/ra2_parity_audit.py`](../../../tools/ra2_parity_audit.py) and published [`docs/dev/ra2-parity-ledger.md`](../ra2-parity-ledger.md) auditing 100% of the retail RA2 roster (`InfantryTypes`, `VehicleTypes`, `AircraftTypes`, `BuildingTypes`, and weapons) against `mods/ra2/rules/` and `mods/ra2/weapons/`. Resolved all P0 sight/shroud, wall, and garrisoning defects and classified all remaining discrepancies under `RA2-02`–`RA2-03`.
- [ ] **RA2-02 — P1, implementation and qualification: core RA2 unit, sub-faction, garrison, veterancy, and superweapon mechanics.**
  Achieve full functional parity for all base *Red Alert 2* units, structures, and special abilities:
  - **Allies & Sub-factions:** USA (Paratroopers), Korea (Black Eagle), France (Grand Cannon), Germany (Tank Destroyer), Great Britain (Sniper); GI deploy, Tanya C4/swimming, Chrono Legionnaire time-erase, Spy disguise & per-building infiltration rewards (radar reset, power outage, cash theft, veterancy, stolen tech units like Chrono Commando / Chrono Ivan / Psi-Commando), Prism Tank & Prism Tower beam chaining, Mirage Tank tree disguise, IFV passenger weapon variants, Chrono Miner, Aircraft Carrier & Hornet drones, Dolphin sonic attack, Chronosphere & Weather Control Device.
  - **Soviets & Sub-factions:** Russia (Tesla Tank), Iraq (Desolator radiation deployment), Libya (Demolition Truck), Cuba (Terrorist); Flak Trooper, Crazy Ivan timed bombs, Yuri (base RA2 mind control & psi-wave), Terror Drone vehicle infection & repair removal, Apocalypse Tank, V3 Launcher, Kirov Airship, Dreadnought, Giant Squid grappling, Cloning Vats, Nuclear Missile Silo & Iron Curtain.
  - **Shared mechanics:** Urban building garrisoning (damage absorption, firing ports, clearing with radiation/flames/C4/dogs), 3-tier veterancy with elite weapons/self-heal/speed bonuses, MCV unpack/repack, engineer capture/repair, and tech building bonuses (Oil Derrick, Airport, Hospital, Outpost).
  Close when every unit/ability passes automated tests and verified in-game playtesting.
- [ ] **RA2-03 — P1, implementation and qualification: RA2 theaters, palettes, ambient lighting, bridges, crates, and environmental effects.**
  Verify complete visual and mechanical fidelity for Temperate, Snow, and Urban theaters: destructible/repairable high and low bridges (including Bridge Repair Huts), elevation cliffs and ramps, civilian traffic/animals/landmarks, ambient map lighting tints (day, dusk, night, storm darkening), full RA2 mystery crate table (money, unit, veterancy, heal, armor/firepower/speed, reveal/shroud, ICBM/nuke, etc.), and radiation/smoke/fire overlays.
- [ ] **RA2-04 — P1, implementation and qualification: classic RA2 skirmish game modes and skirmish AI parity.**
  Implement all original *Red Alert 2* skirmish game modes and lobby options (Starting Units, Short Game, MCV Repacks, Crates, Superweapons, Multi-Engineer, Build Off Ally ConYard, Destroyable Bridges, Tech Level, Game Speed) plus RA2-faithful Easy/Medium/Brutal AI opponents that use naval, air, superweapons, garrisons, and sub-faction uniques credibly.

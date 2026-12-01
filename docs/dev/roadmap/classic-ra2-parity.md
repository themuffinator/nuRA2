# Classic Red Alert 2 parity

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `RA2-01` through `RA2-04`.

## RA2 completion checkpoints

**Estimate: 10%; 0/4 tasks closed.** Upstream `OpenRA/ra2` provides an initial skirmish subset of Allied and Soviet actors, weapons, sequences, and palettes. Full retail v1.006 fidelity across all units, sub-factions, mechanics, theaters, and skirmish modes remains to be audited and completed.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| RA2-01 — Not started | Retail RA2 install available locally at `E:\Games\RA2`; initial `mods/ra2/rules/` imported. | Audit every unit, structure, weapon, warhead, armor multiplier, cost, build time, sight/range, and tech prerequisite against retail `rules.ini` v1.006; publish the parity ledger. |
| RA2-02 — Not started | Initial `OpenRA.Mods.RA2` traits present (`ChronoResourceDelivery`, `Mirage`, `MindController`, `CarrierParent`, `TintedCellsLayer`, `WeatherControlSupportPower`). | Complete and verify all iconic RA2 mechanics (Chrono Legionnaire erase, Prism chaining, Spy infiltration effects, Crazy Ivan bombs, Terror Drones, Demolition Truck, garrisonable buildings, veterancy/elite weapons, all 9 sub-faction uniques, Iron Curtain, Chronosphere, Weather Storm, Nuclear Missile). |
| RA2-03 — Not started | Initial Temperate, Snow, and Urban tilesets imported. | Complete tileset/bridge repair mechanics, civilian structures & garrison slots, animated props, ambient/map lighting tints, full RA2 crate pool, radiation decay, and water/naval transitions. |
| RA2-04 — Not started | Basic OpenRA skirmish lobby and bot modules exist. | Implement all original RA2 skirmish modes (Battle, Free-for-All, Meat Grinder, Naval War, Megawealth, Unholy Alliance, Land Rush) and authentic RA2 skirmish AI personalities/difficulty tiers. |

## RA2 task evidence and acceptance

- [ ] **RA2-01 — P0, investigation and qualification: retail Red Alert 2 (v1.006) parity ledger and rules audit.**
  Perform a systematic comparison of `mods/ra2/rules/` and `mods/ra2/weapons/` against retail *Red Alert 2* v1.006 behavior across all Allied and Soviet infantry, vehicles, ships, aircraft, structures, tech buildings, and civilian entities. Classify every difference as a parity defect to fix, an intentional modern QoL improvement, or deferred. Close when the ledger covers 100% of the retail RA2 roster and every P0/P1 discrepancy is tracked under `RA2-02`–`RA2-04`.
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

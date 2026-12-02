# Classic Red Alert 2 (v1.006) Parity Ledger (`RA2-01`)

This ledger tracks the systematic comparison of `mods/ra2/rules/` and `mods/ra2/weapons/` against retail *Command & Conquer: Red Alert 2* (`rules.ini` and `art.ini`), generated and maintained via [`tools/ra2_parity_audit.py`](../../tools/ra2_parity_audit.py).

## Running the Audit Locally

Extract the retail rule definitions read-only into gitignored `.tmp/retail/` and run the audit script:

```powershell
New-Item -ItemType Directory -Force -Path .tmp/retail | Out-Null
$env:ENGINE_DIR = ".."
$env:NURA2_RETAIL_DIR = (Resolve-Path ".home/Content/ra2").Path
Push-Location .tmp/retail
dotnet ../../bin/OpenRA.Utility.dll ra2 --extract rules.ini art.ini ai.ini
Pop-Location
python tools/ra2_parity_audit.py --retail-dir .tmp/retail --markdown .tmp/retail/parity-report.md
```

> Never commit `.tmp/retail/` or any extracted retail files.

## Roster Coverage Snapshot (1 December 2026)

| Category | Playable Present / Retail | All Present / Retail | Notes |
| --- | ---: | ---: | --- |
| Infantry | 19 / 21 | 41 / 45 | `SENGINEER` and `ADOG` are currently merged via faction images on `engineer` and `dog` (verify faction parity under `RA2-02`) |
| Vehicles | 26 / 28 | 45 / 55 | `V3` and `DRED` use distinct internal IDs (`v3`/`dred` vs `v3rl`/`dred` — verify under `RA2-02`) |
| Aircraft | 2 / 2 | 5 / 8 | Harrier & Black Eagle present; spawned/support aircraft to verify |
| Buildings | 36 / 36 | 250 / 296 | All playable Allied/Soviet structures present; 120/120 retail garrisonable civilian buildings now wired |

## Resolved P0 Discrepancies (1 December 2026)

### Shroud, Fog of War, and Sight Ranges (`RevealsShroud` vs `Sight=`)
- **Classic RA2 Shroud default:** Changed `Player.Shroud.FogCheckboxEnabled` in `mods/ra2/rules/player.yaml` from engine default `true` to `false` to match retail `[General] FogOfWar=no` (explored terrain stays permanently revealed unless obscured by a Gap Generator; Fog of War remains selectable as a lobby option).
- **Playable sight coverage:** **0 missing** and **0 mismatched** playable actors remaining after aligning `GAWALL`/`NAWALL` (`1c0`), `AMCV`/`SMCV` (`6c0`), `GAAIRC`/`AMRADR` (`5c0`), `NASAM` (`10c0`), `SPY` (`9c0`), `TANY` (`8c0`), `CIVAN` (`8c0`), `TERROR` (`9c0`), `DTRUCK` (`5c0`), `SUB` (`4c0`), `HORNET` (`2c0`), and `^CivVehicle` (`8c0`).

### Walls and Fences (`^Wall`, `^Fence`, `LineBuild`, Crushing)
- **Line-build safety and ownership isolation:** Fixed `BuildingUtils.GetLineBuildCells` to stop at unexplored shroud (instead of skipping over shrouded cells) and restrict connector matching to the placing player's own matching `LineBuildNode` actors. Added server-side `CanPlaceBuilding` and `IsCloseEnoughToBase` validation to `PlaceBuilding` `LineBuild` handling.
- **Wall type isolation:** Separated `LineBuild`, `LineBuildNode`, and `WithWallSpriteBody` types per wall/fence family (`gawall`, `nawall`, `gasand`, `cafncb`, `cafncw`, `cafncp`, `cakrmw`) and removed `LineBuild` from map-prop fences (`^Fence`, `cakrmw`) so player walls no longer fuse into neutral fences or enemy walls.
- **Crushing and placement:** Added `Crushable: wall` to `^Wall` (removed on `cakrmw`), added `fence` to `tracked` and `heavytracked` locomotors in `mods/ra2/rules/world.yaml`, updated `LineBuild.Range` to `6` (matching RA2's 5-cell wall bridge), and enabled `ActorPreviewPlaceBuildingPreview` on `^Wall`.
- **Adjacency convention verified:** OpenRA `RequiresBuildableArea.Adjacent` uses `<=` cell distance (`1` = touching), so OpenRA `Adjacent: 3` matches retail `Adjacent=2` and OpenRA `Adjacent: 9` matches retail `Adjacent=8`.

### Urban Building Garrisoning (`CanBeOccupied` & `Occupier`)
- Implemented first-party RA2 garrison traits in `OpenRA.Mods.RA2`: `Garrisonable`, `Garrisoner`, `EnterGarrison`, `AttackGarrison`, and `WithGarrisonPipsDecoration`.
- Added retail `AlliedOccupyW` (`Damage: 30`, `ReloadDelay: 15`, `Range: 7c0`, `Blockable: false`) and `SovietOccupyW` (`Damage: 20`, `ReloadDelay: 20`, `Range: 7c0`, `Blockable: false`) with retail `baocatta/b/c.wav` fire reports, `ugarris.wav` enter/exit audio, and `ucflash.shp` window muzzle flashes.
- Wired `e1` (GI) and `e2` (Conscript) as `Garrisoner` actors and updated all **120 / 120** retail `CanBeOccupied=yes` civilian structures in `mods/ra2/rules/civilian-structures.yaml` and `mods/ra2/rules/civilian-props.yaml` with their exact retail `MaxOccupants`, critical-health auto-evacuation, radiation clearing, and neutral ownership reversion.

## Remaining Tracked Parity Backlog

### Playable Actor Stat Mismatches (`RA2-02`) — 11 Actors

| Actor | Discrepancy vs Retail `rules.ini` | Classification |
| --- | --- | --- |
| `E2` (Conscript) | Armor `none` vs retail `flak` | Parity defect (`RA2-02`) |
| `SPY` (Spy) | HP `25` vs `100`; Armor `none` vs `flak` | Parity defect (`RA2-02`) |
| `CCOMAND` (Chrono Commando) | Armor `flak` vs `none` | Parity defect (`RA2-02`) |
| `PTROOP` (Psi-Corp Trooper) | Armor `flak` vs `none` | Parity defect (`RA2-02`) |
| `TERROR` (Terrorist) | HP `75` vs `50` | Parity defect (`RA2-02`) |
| `DRON` (Terror Drone) | Armor `drone` vs `special_1` | Mapping check (`RA2-02`) |
| `SREF` (Prism Tank) | Armor `heavy` vs `light` | Parity defect (`RA2-02`) |
| `HYD` (Sea Scorpion) | Cost `900` vs `600`; HP `300` vs `400` | Parity defect (`RA2-02`) |
| `NAPSIS` (Psychic Sensor) | Power `-100` vs `-50` | Parity defect (`RA2-02`) |
| `GAYARD` (Allied Shipyard) | Power `-20` vs `-25` | Parity defect (`RA2-02`) |
| `NADEPT` (Soviet Service Depot) | Power `-25` vs `-20` | Parity defect (`RA2-02`) |

### Weapon Stat Mismatches (`RA2-02`) — 20 Weapons

| Weapon | Discrepancy vs Retail `rules.ini` | Classification |
| --- | --- | --- |
| `M60` | Damage `20` vs `15` | Parity defect (`RA2-02`) |
| `BlackHawkCannon` | Damage `25` vs `35` | Parity defect (`RA2-02`) |
| `MammothTusk` | Damage `80` vs `50` | Parity defect (`RA2-02`) |
| `HornetBomb` / `HornetBombE` | Damage `80`/`140` vs `40`/`80` | Parity defect (`RA2-02`) |
| `CoilBolt` / `OPCoilBolt` | Range `8.0c`/`8.5c` vs `7.0c`/`8.0c` | Parity defect (`RA2-02`) |
| `CRNeutronRifle` | Damage `8` vs `5` | Parity defect (`RA2-02`) |
| `IvanBomber` / `IvanBomberE` | Range `1.83c` vs `1.50c`; Elite Damage `400` vs `600` | Parity defect (`RA2-02`) |
| `CRNuke` | Range `1.83c` vs `1.00c`; Damage `200` vs `600` | Parity defect (`RA2-02`) |
| `TerrorBomb` / `CRTerrorBomb` | Range `4.00c` vs `1.50c`; Damage `400`/`425` vs `225`/`250` | Parity defect (`RA2-02`) |
| `demobomb` | Damage `150` vs `400` | Parity defect (`RA2-02`) |
| `DroneJump` | Range `3.00c` vs `1.83c`; Damage `200` vs `50` | Parity defect (`RA2-02`) |
| `BlimpBomb` / `BlimpBombE` | Range `0.25c` vs `1.50c` | Mechanics check (`RA2-02`) |
| `MindControl` / `SuperMindControl` | Damage `0` vs `10` (OpenRA uses dedicated MindControl warhead) | Engine mapping (`RA2-02`) |
| `ASWLauncher` | Range `8.00c` vs `-2.00c` (retail uses special negative-range marker) | Engine mapping (`RA2-02`) |

### Non-Playable Minor Discrepancies (`RA2-03`)
- `CAKRMW` (Kremlin Walls): Cost `100` vs retail `25`; Armor `concrete` vs retail `wood` (verify map balance before changing).
- Two non-playable actors still have minor `Sight=` discrepancies (tracked under `RA2-03`).
- `SENGINEER`, `ADOG`, `V3`, and `DRED` ID aliasing vs retail map/trigger compatibility (`RA2-02`, `CAMP-01`).

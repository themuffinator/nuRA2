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

## Roster Coverage Snapshot (2 December 2026)

| Category | Playable Present / Retail | All Present / Retail | Notes |
| --- | ---: | ---: | --- |
| Infantry | 19 / 21 | 41 / 45 | `SENGINEER` and `ADOG` share `engineer` and `dog` with faction images/voices (`CAMP-01` map alias tracking) |
| Vehicles | 28 / 28 | 47 / 55 | All playable Allied/Soviet land and naval vehicles wired, including `v3` (`v3rocket`) and `dred` (`dmisl`) |
| Aircraft | 2 / 2 | 7 / 8 | Harrier, Black Eagle, Hornet, ASW Osprey, Nighthawk, Kirov, V3 Rocket, and Dreadnought Missile wired |
| Buildings | 36 / 36 | 264 / 296 | All playable Allied/Soviet structures, 120/120 garrisonable civilian buildings, and all retail theater lamps wired |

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

## Resolved Unit, Ability, & Weapon Parity (`RA2-02` — Closed 2 December 2026)

### Resolved Playable Actor Stat Mismatches (`10 / 10` Defects Closed)
- Aligned `E2` (Armor `flak`), `SPY` (HP `100`, Armor `flak`), `CCOMAND` (Armor `none`), `PTROOP` (Armor `none`), `TERROR` (HP `50`), `SREF` (Armor `light`), `HYD` (Cost `600`, HP `400`), `NAPSIS` (Power `-50`), `GAYARD` (Power `-25`), and `NADEPT` (Power `-20`) to retail `rules.ini`.
- Wired `V3` (`v3` -> `v3rocket`, `Sight: 1c0`) and `DRED` (`dred` -> `dmisl`) as interceptable ballistic missile spawners (`28 / 28` playable vehicle parity).

### Resolved Weapon Stat Mismatches (`20 / 20` Real Defects Closed)
- Aligned `M60`, `CRM60`, `BlackHawkCannon`, `MammothTusk`, `HornetBomb`/`HornetBombE`, `CoilBolt`/`OPCoilBolt`, `CRNeutronRifle`, `IvanBomber`/`IvanBomberE`, `CRNuke`, `TerrorBomb`/`CRTerrorBomb`, `demobomb`, `BlimpBomb`/`BlimpBombE`, `FlakGuyAAGunE`, `FlakTrackAAGunE`, `FlakWeaponE`, `MaverickE`, `Maverick2E`, and `CRMindControl` (retail `PsiPulse`) to retail `rules.ini`.

### Remaining Intentional Engine Mappings
| Entry | OpenRA Representation vs Retail `rules.ini` | Rationale |
| --- | --- | --- |
| `DRON` (Terror Drone) | Armor `drone` vs retail `special_1` | Dedicated `drone` armor class preserves retail anti-drone warhead multipliers (`Versus.Drone`) cleanly |
| `DroneJump` | `AttachParasiteWarhead` trigger weapon | Drives `Parasiteable` internal damage (`50` per cycle) and `50%` slowdown |
| `MindControl` / `SuperMindControl` | Damage `0` vs `10` | Dedicated OpenRA mind-control warhead (`Captures`) without dealing spurious HP damage |
| `ASWLauncher`, `V3Launcher`, `DredLauncher` | OpenRA spawner trigger wrappers | Retail uses negative/marker ranges; actual warheads live on `asw`, `v3rocket`, and `dmisl` |

### Resolved Non-Playable & Environmental Discrepancies (`RA2-03` — Closed 1 December 2026)
- `CAKRMW` (Kremlin Walls): aligned to retail `Cost: 25` and `Armor: Wood` (`0` wall discrepancies remaining).
- `TRUCKA` and `TRUCKB`: aligned to retail `Sight: 5c0`, `Cost: 500`, `HP: 200`, and `TRUCKB` crate drop (`CarriesCrate=yes`) (`0` total sight mismatches remaining).
- Added all 14 missing retail light posts and time-of-day theater lamps (`redlamp`, `negred`, `grenlamp`, `bluelamp`, `yelwlamp`, `purplamp`, `TEM*LAMP`, `SNO*LAMP`) plus `galite` `TerrainLightSource`.
- `SENGINEER` and `ADOG` retail map/trigger ID aliasing continues under `CAMP-01`.

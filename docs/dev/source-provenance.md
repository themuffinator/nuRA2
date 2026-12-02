# Source Provenance Inventory

This document records the exact upstream repositories, revisions, licences, and adaptations incorporated into **nuRA2**.

## Upstream imports

| Component | Upstream repository | Imported revision | Upstream licence | nuRA2 location |
| --- | --- | --- | --- | --- |
| Core OpenRA engine, shared mods, C&C loaders, shaders, tests | [OpenRA/OpenRA](https://github.com/OpenRA/OpenRA) (`bleed`) | `b70cab2` ("Fix the RenameMapGeneratorParameters update rule name", imported 1 December 2026) | GNU GPL v3.0 | `OpenRA.Game/`, `OpenRA.Launcher/`, `OpenRA.WindowsLauncher/`, `OpenRA.Server/`, `OpenRA.Utility/`, `OpenRA.Platforms.Default/`, `OpenRA.Mods.Common/`, `OpenRA.Mods.Cnc/`, `OpenRA.Test/`, `glsl/`, `mods/common/`, `mods/common-content/`, `mods/all/`, `global mix database.dat`, `Directory.Build.props`, `.editorconfig` |
| Red Alert 2 mod code and YAML definitions | [OpenRA/ra2](https://github.com/OpenRA/ra2) (`master`) | `61e24e3` ("Fix to stop IFV + engineer targeting enemies in aggressive stances (#822)", imported 1 December 2026) | GNU GPL v3.0 | `OpenRA.Mods.RA2/`, `mods/ra2/` |
| Bink 1 video & audio codec specification and lookup tables (C# adaptation) | [FFmpeg/FFmpeg](https://github.com/FFmpeg/FFmpeg) (`libavformat/bink.c`, `libavcodec/bink.c`, `binkdata.h`, `binkdsp.c`, `binkaudio.c`, `wma_freqs.c`, `libavutil/tx_template.c`) | Reference adapted 2 December 2026 | GNU LGPL v2.1+ (compatible with GPL v3.0) | `OpenRA.Mods.Cnc/FileFormats/Bink*.cs`, `OpenRA.Mods.Cnc/VideoLoaders/BinkLoader.cs` |

Upstream author and contributor records are preserved verbatim in:
- [LICENSES/OpenRA-AUTHORS.txt](../../LICENSES/OpenRA-AUTHORS.txt) (also copied to root `AUTHORS` for in-game credits)
- [LICENSES/OpenRA-RA2-CREDITS.txt](../../LICENSES/OpenRA-RA2-CREDITS.txt)

## Exclusions from OpenRA upstream

To keep nuRA2 focused on *Red Alert 2* and *Yuri's Revenge*, unrelated OpenRA built-in mods and assemblies were excluded during import:
- Excluded assemblies: `OpenRA.Mods.D2k/`
- Excluded mod trees: `mods/cnc/`, `mods/cnc-content/`, `mods/ra/`, `mods/ra-content/`, `mods/d2k/`, `mods/d2k-content/`, `mods/ts/`, `mods/ts-content/`

## Initial adaptations applied during bootstrap (1 December 2026)

Upstream `OpenRA/ra2` pinned `ENGINE_VERSION="release-20231010"` (`.NET 6`). During bootstrap onto OpenRA `bleed` (`.NET 10`, C# 13), the following minimal adaptations were applied to `OpenRA.Mods.RA2` and `mods/ra2`:

1. Unified into `nuRA2.slnx` and updated `OpenRA.Mods.RA2/OpenRA.Mods.RA2.csproj` to reference in-tree engine projects directly.
2. Updated `[Sync]` attributes to `[VerifySync]` (`ArcLaserZap.cs`, `ElectricBolt.cs`, `DamagedByTintedCells.cs`, `GrantTimedConditionOnDeploy.cs`, `Mirage.cs`).
3. Updated `float3` / `int2` graphics calls to `System.Numerics.Vector3` / `Vector2` (`TintedCell.cs`, `ArcRenderable.cs`, `WithCarrierParentPipsDecoration.cs`, `WithMindControllerPipsDecoration.cs`).
4. Updated `ChronoResourceDelivery.cs` from removed `INotifyHarvesterAction` / `DeliverResources` to `INotifyHarvestAction` + `INotifyDockClientMoving` + `MoveToDock`.
5. Updated `WithVoxelHelicopterBody.cs` to OpenRA `bleed`'s `IModelCache` signature and `rv.Renderer.ModelCache`.
6. Updated `BagFile.cs` from `WriteArray` to `Stream.Write`, `ArcLaserZap.cs` from `PositionClosestTo` to `ClosestToIgnoringPath`, `SpawnSurvivors.cs` from `mobile.Nudge(unit)` to `new Nudge(unit)`, `CreateTintedCellsWarhead.cs` to `ImmutableArray<WDist>`, and `ImportRA2MapCommand.cs` to `new Map(Game.ModData, terrainInfo, size)` and immutable `ActorDefinitions` updates.
7. Updated `mods/ra2/mod.yaml` to OpenRA `bleed`'s `Manifest` schema (`FileSystem`, `Assemblies`, `FluentMessages`, `SubCellOffsets`), ran `OpenRA.Utility ra2 --update-mod release-20231010 --apply --yes`, and removed deprecated `Refinery` fields (`TickLifetime`, `TickVelocity`) in `allied-structures.yaml` and `soviet-structures.yaml`.

## Retail and reverse-engineering boundary

- No retail *Red Alert 2* or *Yuri's Revenge* assets or binaries are included in this repository.
- Any future parity checks against retail behavior or public community documentation must be implemented cleanly as original GPL v3.0 code in nuRA2 without copying proprietary or incompatible-licence code.

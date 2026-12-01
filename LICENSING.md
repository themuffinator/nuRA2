# Licensing

nuRA2's engine, game logic, mod definitions, shaders, and tooling are free software licensed under the [GNU General Public License v3.0](LICENSE).

| Component | Terms |
| --- | --- |
| Core engine (`OpenRA.Game`, `OpenRA.Launcher`, `OpenRA.Server`, `OpenRA.Utility`, `OpenRA.Platforms.Default`, `OpenRA.Test`, `glsl/`) | [GNU GPL version 3](LICENSE), derived from [OpenRA](https://github.com/OpenRA/OpenRA); upstream notices and [OpenRA AUTHORS](LICENSES/OpenRA-AUTHORS.txt) retained |
| Shared and C&C game modules (`OpenRA.Mods.Common`, `OpenRA.Mods.Cnc`, `mods/common/`, `mods/common-content/`) | [GNU GPL version 3](LICENSE), derived from [OpenRA](https://github.com/OpenRA/OpenRA) |
| Red Alert 2 & Yuri's Revenge module and definitions (`OpenRA.Mods.RA2`, `mods/ra2/`) | [GNU GPL version 3](LICENSE), derived from [OpenRA/ra2](https://github.com/OpenRA/ra2) and extended for nuRA2; [RA2 mod credits](LICENSES/OpenRA-RA2-CREDITS.txt) retained |
| Build, validation, and developer tooling (`tools/`, root scripts, documentation) | [GNU GPL version 3](LICENSE) |
| Third-party NuGet and native runtime dependencies | Their own licences; see NuGet package metadata and `LICENSES/` |
| Retail *Command & Conquer: Red Alert 2* and *Yuri's Revenge* assets | **Not included or relicensed.** Users supply their own legally owned copy of the game |

## Original game content

nuRA2 does **not** ship, distribute, or relicense any copyrighted artwork, audio, music, video, maps, or binaries from *Command & Conquer: Red Alert 2* or *Command & Conquer: Red Alert 2 — Yuri's Revenge*. All retail game data remains the property of Electronic Arts Inc. / Westwood Studios.

Contributions must never include extracted retail assets (`.mix`, `.shp`, `.vxl`, `.hva`, `.bag`, `.idx`, `.bik`, `.wav`, `.aud`, original campaign `.map` files, or proprietary binaries) or decompiled/leaked proprietary code. See [source provenance](docs/dev/source-provenance.md) for the exact upstream import revisions and provenance rules.

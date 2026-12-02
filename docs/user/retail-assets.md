# Retail Red Alert 2 and Yuri's Revenge Assets

nuRA2 is an open-source engine and game-logic project. It does **not** include copyrighted artwork, audio, music, movies, or maps from *Command & Conquer: Red Alert 2* or *Yuri's Revenge*. You must supply your own legally owned retail installation.

## Supported editions

- **Steam:** *Command & Conquer: Red Alert 2 and Yuri's Revenge* (part of *The Ultimate Collection* on Steam)
- **EA App / Origin:** *Command & Conquer: The Ultimate Collection*
- **Retail discs / *The First Decade*:** Original *Red Alert 2* (patched to v1.006) and *Yuri's Revenge* (v1.001)

## Retail files used by nuRA2

### Red Alert 2 (base game)

| File | Contents | Required? |
| --- | --- | --- |
| `ra2.mix` | Core sprites, voxels, tilesets, palettes, rules references, and nested `.mix` archives | Required |
| `language.mix` | Cameos, fonts, localized strings, and `audio.mix` / `audio.bag` sound banks | Required (or `langmd.mix`) |
| `multi.mix` | Official multiplayer/skirmish map data and shared assets | Recommended |
| `theme.mix` | Original Red Alert 2 soundtrack | Optional (for music) |
| `movies01.mix`, `movies02.mix` | Allied and Soviet Bink (`.bik`) FMV cinematics | Optional (for RA2 FMV briefings, cinematics, and radar cameos) |

### Yuri's Revenge (expansion)

| File | Contents | Required? |
| --- | --- | --- |
| `ra2md.mix` | Expansion sprites, voxels, Yuri faction assets, and Lunar/Desert/New Urban tilesets | Required for Yuri's Revenge |
| `langmd.mix` | Expansion cameos, strings, and audio banks (`audiomd.bag`/`audiomd.idx`) | Required for Yuri's Revenge |
| `multimd.mix` | Expansion multiplayer and skirmish maps | Recommended |
| `thememd.mix` | Yuri's Revenge soundtrack | Optional (for music) |
| `movmd03.mix` | Yuri's Revenge Bink (`.bik`) FMV cinematics | Optional (for Yuri's Revenge FMV briefings, cinematics, and radar cameos) |
| `expandmd*.mix` | Official expansion patch archives | Used when present |

## Automatic discovery and manual override

nuRA2 mounts your retail directory **read-only** directly from its installed location without modifying or copying your files. At startup, `RA2FileSystemLoader` searches:

1. `NURA2_RETAIL_DIR` or `RA2_PATH` environment variable
2. `^SupportDir|Content/ra2` (`.home/Content/ra2` when running from the repository)
3. Steam libraries for AppID `2229850` (Windows, Linux, macOS)
4. Windows Registry paths for EA App / Origin, *The First Decade*, and Westwood RA2/YR
5. Common local directories (`C:\Games\RA2`, `D:\Games\RA2`, `E:\Games\RA2`, `~/Games/RA2`)

Each candidate directory is checked for a valid non-zero MIX header on `ra2.mix` and either `language.mix` or `langmd.mix`. Corrupted or zeroed archives are rejected with a diagnostic entry in `.home/Logs/debug.log`. If you keep your game in a custom folder, point nuRA2 at it with:

```powershell
$env:NURA2_RETAIL_DIR = "E:\Games\RA2"
.\launch-game.cmd
```

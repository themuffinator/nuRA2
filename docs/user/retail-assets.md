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
| `movies01.mix`, `movies02.mix` | Allied and Soviet Bink (`.bik`) FMV cinematics | Optional (for campaign FMVs, `AV-02`) |

### Yuri's Revenge (expansion)

| File | Contents | Required? |
| --- | --- | --- |
| `ra2md.mix` | Expansion sprites, voxels, Yuri faction assets, and Lunar/Desert/New Urban tilesets | Required for Yuri's Revenge |
| `langmd.mix` | Expansion cameos, strings, and audio banks (`audiomd.bag`/`audiomd.idx`) | Required for Yuri's Revenge |
| `multimd.mix` | Expansion multiplayer and skirmish maps | Recommended |
| `thememd.mix` | Yuri's Revenge soundtrack | Optional (for music) |
| `movmd03.mix` | Yuri's Revenge Bink (`.bik`) FMV cinematics | Optional (for expansion FMVs, `AV-02`) |
| `expandmd*.mix` | Official expansion patch archives | Used when present |

## Linking a local installation for development

Until automatic install discovery (`GOV-02`) is implemented, point `.home/Content/ra2` at your retail install folder (for example `E:\Games\RA2`) using a read-only copy or Windows directory junction:

```powershell
# PowerShell (creates .home\Content\ra2 pointing to E:\Games\RA2 without copying files)
New-Item -ItemType Directory -Force .home\Content | Out-Null
New-Item -ItemType Junction -Path .home\Content\ra2 -Target "E:\Games\RA2"
```

nuRA2 only reads retail `.mix` archives and never modifies files inside your retail installation directory.

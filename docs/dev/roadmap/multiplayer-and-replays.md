# Multiplayer and replays

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `MP-01` through `MP-03`.

## MP completion checkpoints

**Estimate: 5%; 0/3 tasks closed.** OpenRA's deterministic lockstep networking, `OpenRA.Server`, lobby chrome, and replay recording are in-tree; cross-presentation Classic-vs-3D verification, observer/replay polish, and server hosting hardening remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| MP-01 — Not started | OpenRA lockstep engine and `OpenRA.Server` build cleanly on `.NET 10`. | Verify zero-desync LAN and Internet play across Windows/Linux/macOS, specifically qualifying mixed Classic 2D and full 3D clients in the same RA2 and Yuri's Revenge matches. |
| MP-02 — Not started | OpenRA replay recorder and browser exist in-tree. | Qualify full-match replay saving/playback in both Classic and 3D views, add fast seeking/speed controls, rich RA2/YR observer economy/production/army panels, and post-game graphs. |
| MP-03 — Not started | `launch-dedicated.cmd` / `.sh` added. | Harden dedicated server configuration, custom map transfer, kick/ban moderation, server discovery policy, and long-running soak stability. |

## MP task evidence and acceptance

- [ ] **MP-01 — P1, qualification: cross-presentation Classic and 3D lockstep multiplayer verification.**
  Qualify multiplayer lobbies, map sync, observers, team alliances, chat, and full match completion across LAN and Internet (IPv4/IPv6) for both *Red Alert 2* and *Yuri's Revenge* rulesets. Explicitly prove that a player running **Classic 2D/isometric mode** and a player running **full 3D mode** (including mid-match presentation toggling) remain 100% lockstep-synchronized through heavy late-game superweapon combat with zero desyncs.
- [ ] **MP-02 — P1, implementation and qualification: replay library, fast-seeking observer tools, and match statistics.**
  Polish the replay browser and live/recorded observer experience: filterable replay library (mode, map, players, date), smooth playback speed and seeking, per-player vision/fog toggles, production queue bars, resource/power/army-value graphs, and seamless switching between Classic and 3D camera views while watching any replay.
- [ ] **MP-03 — P2, implementation and qualification: dedicated server hosting, map transfer, moderation, and server discovery.**
  Document and verify headless `OpenRA.Server` hosting on Linux and Windows, automatic custom-map distribution to joining clients, admin/moderation commands (kick, ban, flood control, ready timers), and a clear server-discovery/master-server policy independent of upstream OpenRA's built-in mods.

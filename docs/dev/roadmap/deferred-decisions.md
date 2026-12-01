# Deferred design decisions

> **Development status:** Design parking lot (`0.1.0-dev`). Items here are not promised features and carry no implementation schedule until explicitly promoted into a scoped roadmap task.

Part of the [nuRA2 development roadmap](../roadmap.md).

| ID | Topic | Rationale for deferral & promotion prerequisite |
| --- | --- | --- |
| **OPT-01** | VR / Stereoscopic 3D tabletop mode | Exciting natural extension once the full 3D renderer (`R3D-01`–`04`) and modern GPU pipeline (`ENG-03`) are mature. Requires explicit headset/comfort/input scope before starting. |
| **OPT-02** | Steam / Storefront integration (Rich Presence, invites, cloud saves) | Requires storefront identity, licensing, and distribution decisions first; standalone offline/LAN/Internet play must always remain independent. |
| **OPT-03** | Handheld (Steam Deck) & controller / touch layouts | Desktop keyboard + mouse RTS ergonomics (`UI-02`) come first. Requires dedicated radial/cursor control design and hardware validation before promotion. |
| **OPT-04** | Optional competitive rebalance ruleset alongside vanilla RA2/YR parity | Vanilla retail parity (`RA2-01`–`04`, `YR-01`–`04`) is the primary mission. Any optional community balance mode must stay strictly opt-in so vanilla rules are never muddied. |
| **OPT-05** | In-game mod & 3D asset-pack browser | Depends on `TOOL-02` stabilizing the mod and 3D PBR pack format, plus hosting/moderation decisions. |

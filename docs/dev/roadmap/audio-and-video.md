# Audio and FMV playback

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `AV-01` and `AV-02`.

## AV completion checkpoints

**Estimate: 20%; 0/2 tasks closed.** OpenAL Soft audio output, `AudioBagLoader` (`.bag`/`.idx`), `WavReader` partial-block IMA ADPCM decoding, and base RA2 `voices.yaml`/`notifications.yaml` are verified against retail `audio.bag` and `theme.mix`; Yuri's Revenge audio banks and native Bink (`.bik`) FMV playback remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| AV-01 — Partial | Fixed 64-bit `byteRate` WAV header overflow, clamped chunks, and case-insensitive lookup in `BagFile.cs`; fixed `IdxEntry` 16-char filename decoding, `WavReader` partial trailing IMA ADPCM blocks, `OpenAlSoundEngine` volume scaling, `MergedStream`/`SegmentStream` seeks, and 20 missing `.wav` refs plus `DogVoice` death sounds in `voices.yaml`; verified all `2,285 / 2,285` retail `audio.bag` entries, `14` `theme.mix` music tracks, live `south-pacific` skirmish audio with `0`-byte `sound.log`, and unit tests (`AudioBagLoaderTest`, `MergedStreamTest`, `RA2EngineAndFormatRegressionTest`) (1–2 December 2026). | Complete Yuri's Revenge `audiomd.bag` / `thememd.mix` wiring, faction-specific EVA/Sofia/Yuri announcer coverage, full in-game music jukebox controls, and positional audio panning/distance mix for 3D camera mode. |
| AV-02 — Not started | OpenRA provides `.vqa` video playback only; RA2 and Yuri's Revenge ship Bink (`.bik`) movies in `movies01.mix`, `movies02.mix`, and `movmd03.mix`. | Integrate an open-source GPL-compatible Bink decoder (e.g., FFmpeg/libavcodec or clean managed/native decoder) into `VideoFormats` for intro movies, campaign briefings, win/loss cinematics, and radar cameos. |

## AV task evidence and acceptance

- [ ] **AV-01 — P1, implementation and qualification: complete retail Red Alert 2 and Yuri's Revenge audio, EVA, and jukebox music pipeline.**
  Verify clean decoding and playback of all retail PCM and IMA ADPCM audio streams from `audio.bag`/`audio.idx` and Yuri's Revenge `audiomd.bag`/`audiomd.idx`, full faction-specific announcers (Allied EVA, Soviet Lt. Sofia, Yuri's psychic announcer), unit selection/move/attack/death voice sets, ambient theater sounds, and the full *Red Alert 2* + *Yuri's Revenge* soundtrack (`theme.mix` / `thememd.mix`) in the in-game music jukebox with shuffle/playlist controls. Ensure positional audio attenuation and stereo panning behave cleanly in both Classic and 3D camera views.
- [ ] **AV-02 — P1, implementation and qualification: native Bink (`.bik`) FMV playback for briefings, cinematics, and radar cameos.**
  Add a GPL v3.0-compatible Bink Video (`.bik`) decoder (`IVideo` / `IVideoLoader`) supporting retail `movies01.mix`, `movies02.mix`, and `movmd03.mix` archives across Windows, Linux, and macOS. Support synchronized audio, crisp aspect-ratio-preserving scaling (with optional integer/sharp-bilinear filtering), skippable playback, optional subtitles, and in-sidebar radar cameo video feeds during campaign missions. Close with verified playback of Allied, Soviet, and Yuri's Revenge intro/briefing/ending movies from retail `.mix` archives.

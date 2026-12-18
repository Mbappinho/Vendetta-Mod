# Changelog

## Unreleased

### Added
- Experimental VISE adapter (`src/Vendetta.Adapter.Vise`, `src/Vendetta.Loader`): an alternative GTA 6 bridge that loads the managed core in game through the VISE plugin loader. First slice only (spawning, ped tracking, simple combat orders, gameplay gate); see `src/Vendetta.Adapter.Vise/README.md` for status and limitations.

## 0.2.0 (pre-release, 2026-12-17)

The GTA 6 adapter is published: Vendetta is playable on GTA 6 version 1.0.2.1 (build 1794606036) with ScriptHook VI v0.8.1. Install guide: [docs/INSTALL.md](docs/INSTALL.md).

### Added
- `adapters/gta6`: the ScriptHook VI plugin `vendetta.asi` (C++). It reads the world in the game's fibers (player, context, clock, scripts, equipped kits, peds in combat or hurt by the player), runs commands (spawn out of sight behind the camera, attack, flee, send away, remove a living ped only out of sight), shows the mod's messages in the game's help bubble, and runs the core in its own thread.
- `src/Vendetta.Adapter.Gta6`: `IGameBridge` for GTA 6 (fights and their end, deaths, arrests, wanted level and escape, mask, character, story context, clock, save slots, loads inferred from a loading screen). Settings in `data/gta6.json`: preset, game saves folder, protagonists' models, mask kits, mission scripts, police groups, fallback faction, distances, `language`, `taunts`, `statusKey`, `recordTrace`.
- `src/Vendetta.Native`: the core and the adapter compiled to one native DLL with NativeAOT (no .NET to install), C interface `vd_run` / `vd_selftest`, ABI 4.
- A rival keeps his face: he keeps the very ped he was born from, hidden out of sight between his returns (`keepRivalPeds`, `maxKeptPeds`). After a restart of the game, he comes back with the model he was born with.
- Rivals talk (`Vendetta.Core.Dialogue`, `data/taunts.json`): 45 lines in French and English, one per situation and tone. A returning rival speaks about his heaviest memory of you (you wounded him, he fled, he killed you, he was left for dead, or a plain fight), and he speaks again when badly hurt, when he flees, when he kills you and when he dies. The tone comes from his traits (boastful, brutal, cold, grudging or plain). The line shows in the game's own subtitles ("Name: line"), or in the help bubble when they cannot be reached. A line that cannot be said (unknown street name) or was said too recently gives way to a plain one.
- Automatic in-game test: an empty `test.on` in `plugins\vendetta\` makes the mod play a whole rival story by itself on a separate story (12 steps: fight, rival born and kept, return as the same ped, line in the subtitles, death, save), report in `rapport-test.txt`.
- Session recording (`recordTrace`, off by default) and `src/Vendetta.Replay`, which replays a recorded scene through today's adapter and core.
- `tools/shvi_log_summary.py`: sums up a play session from `shvi.log`.
- `third_party/scripthook-vi`: the ScriptHook VI v0.8.1 SDK (GPL-3.0) used to build and test the plugin, with its out-of-game simulator.
- CI: `gta6-linux` (plugin in the ScriptHook VI simulator and a whole playthrough in the native core) and `gta6-windows` (the mod, artifact `vendetta-gta6`). The `Release` workflow attaches the built mod to a release.
- `test` preset in `balance.json`, to see a rival come back within minutes.

### Changed
- `gta6.json` now defaults to the `normal` preset and `recordTrace` off. The automatic in-game test and the self-test always play with the `test` preset (`RuntimeOptions.Preset`), whatever the player chose.
- Core: a memory remembers the street of the fight when the game gives it, the RNG has a `Dialogue` stream, the director keeps the ids of the last lines said, and `EngineOptions` gains `Language` and `Taunts`.
- Core: genesis gives the ped a rival was born from (`GenesisResult.SourcePed`), so that the adapter can keep that very ped and its face.

## 0.1.0 (2026-12-15)

### Added
- First public version: the core (`Vendetta.Core`), the simulator (`Vendetta.Sim`), the tests and the data.
- Core: rival genesis (opening bosses, survivors, the player's killer, the cop born from an escape), memory and scars, hate per protagonist and for the masked player, 3-rank hierarchy, offscreen simulation with bounded catch-up, encounter director with its pacing gates, resolutions, per-slot saves (atomic writes, backups, migrations).
- Simulator: 3 player profiles, 16 pacing and robustness invariants, readable chronicles, report published by CI.
- Data: 2 fictional gangs and a fictional police force, 12 traits, names, balancing presets `normal`, `intense`, `light` and `test`.

### Changed
- The repository (docs, simulator output, templates, CI) is now in English.

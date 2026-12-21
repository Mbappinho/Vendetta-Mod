# Changelog

## Unreleased

### Fixed
- GTA 6 adapter (`Gta6Runtime`, `EventTracker`, `Gta6Bridge`, `ClockReader`, `Gta6Config`): wait until `Loading` ends before applying the first snapshot, starting the story or learning protagonist models (prevents bogus `DayOffset` and wrong P1/P2 mapping); ignore clock-back load heuristics during missions or when snapshots lack dates; reset in-progress fights on `GameLoaded`; stop opening phantom fights while the player is dead/arrested and respect the current mask on one-shot kills; clamp wanted levels before comparing; disable police rival genesis when `law.spawnModels` is empty; include `DayOffset` in startup logs and the status overlay; prevent keeping the same ped for two rivals, avoid mutating `_kept` inside `TendKept`, send `Delete` on failed `Hide`/`Bring` so mission entities do not leak, and label kept/rival peds as `"already a rival"` in `no rival:` logs; hold the last valid day across transient snapshots without a date; default `Gta6Config.RecordTrace` to `false`, null-check config lists, trim trailing separators on `dataDirectory`, and return `-1` when exiting after repeated runtime errors.
- Native core (`Vendetta.Native`): guard the exception-logging path in `vd_selftest` so a managed exception can never escape an `[UnmanagedCallersOnly]` entry point.
- GTA 6 plugin (`adapters/gta6/src/plugin.cpp`): lock `g_jobMutex` around `g_stop` before `notify_all` on unload and pin the module on Windows before detaching on timeout; queue core-thread logs and flush them on the fibers (avoiding concurrent writes to `shvi_sim`'s log vector); route core-thread missing/incompatible notifications through `HostNotify`; end an active test camera if the core stops; check memory region bounds and exclude `PAGE_GUARD`/`PAGE_NOACCESS` in `CodeMatches`; check `IS_ENTITY_A_PED` on the player's killer; implement `IS_SPHERE_VISIBLE` checks in `VD_CMD_IS_SAFE`; sequence-tag subtitles so queue overflows never drop an unshown line; skip hiding dead kept peds; validate `out->size` and `maxPeds` in `HostSnapshot` before consuming keys; guard `PluginFolder` truncation/empty fallback; clean up orphaned `VD_CMD_SPAWN_AMBIENT` commands.
- Tooling (`tools/shvi_log_summary.py`): recognize multi-subject verdicts (`faces to compare`), report errors independently of earlier section matches, search errors case-insensitively (including `exception` and `faulted`), and keep untimestamped continuation lines after `--since`.
- Core (`balance.json`, `light` preset): lowered `desireThreshold` from 45 to 35 so newly born rivals (starting at `initialHate` 40) can actually return after their cooldown instead of decaying silently to retirement.
- Core (`EncounterResolver`): defeating a gang lieutenant (killed or put to flight) now adds initial hate and a memory to the gang's living boss, so opening and replacement bosses no longer stay permanently inert at 0 hate. An unscathed surviving rival stays `Active` with his rank cooldown instead of being marked `Wounded`.
- Core (`VendettaHost`, `SaveStore`, `SaveSerializer`, `WorldState`, `RngSet`): flush pending background saves before `Load` to prevent save/load races; stage the replaced file into `.bak0` before shifting `.bak1..3` so a transient `File.Replace` error never destroys backups; enforce `StringComparer.Ordinal` on sorted dictionaries so INV-10 holds under non-invariant OS cultures (such as `fr-FR`); reject null world/rival fields and huge `schemaVersion` values as `Corrupt` (and return `null` from `PeekVersion`); guard `RngSet.Restore` against null stream entries and undefined enum names; prefix Windows reserved device slot names (`CON`, `NUL`, ...); stamp `Load` notices with the newly computed `DayOffset`.
- Core (`VendettaEngine`, `EncounterDirector`, `GenesisService`, `OffscreenSimulation`, `RivalCardBuilder`, `DataValidator`): stop updating the old engine immediately when `GameLoaded` arrives; defer the daily tick while an encounter is active; remember a newly born rival's source ped in `EncounterDirector` so it cannot become a second rival before its first encounter; mark contact on player-down resolution and suppress end-of-encounter taunts during story content; prevent mutual-kill dead enemies from becoming living rivals, skip scars for unharmed player killers, check rank availability before rolling genesis RNG, and avoid promoting a killer directly to boss in a 2-rank gang; enforce rank slots and daily cap in `PolicePromotions` and clamp `MaxCatchUpDays >= 1` in `AdvanceTo`; match trait language codes case-insensitively in `RivalCardBuilder`; validate every preset against factions/traits and reject `NaN`/`Infinity` and undefined `allowedKinds` enum values in `DataValidator`.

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

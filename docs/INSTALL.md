# Installing Vendetta

This guide has two parts: **[for players](#for-players)** (no programming needed) and **[for programmers and AI assistants](#for-programmers-and-ai-assistants)** (building from source, reading logs, fixing things).

> **Read first.** Vendetta is in development and unstable. Story mode only, stay offline. You need your own lawfully obtained copy of the game. Back up your game saves before you start.

## What you need

- **GTA 6, version 1.0.2.1 (build `1794606036`)**. Vendetta only works on this exact build. **Do not update the game**: on another build, Vendetta stays inert.
- **[VISE](https://github.com/letilav0/VISE) v0.9.7 or newer** (official active script hook, ABI 1.4+; recommended for all new installs and future updates).
- Windows 10 or 11, 64-bit. Nothing else to install: Vendetta needs no .NET runtime.

> **Legacy ScriptHook VI v0.8.1:** The old ScriptHook VI plugin (`vendetta.asi`) is frozen at ABI 4 because its upstream repository is no longer available. See [Legacy: ScriptHook VI v0.8.1](#legacy-scripthook-vi-v081) below if you still use it. Never load `vendetta.asi` and `vendetta_vise.asi` at the same time.

## For players

### 1. Download

From the [Releases page](https://github.com/Mbappinho/Vendetta-Mod/releases) (or the latest `vendetta-vise-gta6` CI artifact), take:

| File | What it is |
| --- | --- |
| `Vendetta-<version>-vise-gta6.zip` | The official mod: `vendetta_vise.asi` and its `vendetta\` folder (`Vendetta.Native.dll` and `data\`). |
| [VISE v0.9.7+](https://github.com/letilav0/VISE/releases) | The official script hook bundle (`vise_core.dll`, installer and docs). Skip if VISE v0.9.7+ already runs in your game. |

### 2. Install VISE (skip if you already have v0.9.7+)

Follow the official [VISE installation instructions](https://github.com/letilav0/VISE/releases). Start the game once, then close it. A `vise.log` file must have appeared in your VISE folder confirming `version=0.9.7` (or newer) and `game_scarlett_master.exe` build `1.0.2.1`.

### 3. Install Vendetta

Unzip `Vendetta-<version>-vise-gta6.zip` **directly into VISE's `plugins\` folder**, without creating an extra wrapper folder:

```
<vise>\plugins\
  vendetta_vise.asi
  vendetta\
    Vendetta.Native.dll
    data\        balance.json, factions.json, gta6.json, names.json, taunts.json, traits.json
```

Common mistake: placing `vendetta_vise.asi` inside `plugins\Vendetta-vise-gta6\` or inside `plugins\vendetta\`. `vendetta_vise.asi` must sit directly in `plugins\`.

### 4. Settings (optional but recommended)

Open `plugins\vendetta\data\gta6.json` with Notepad:

- `"savesFolder"`: the game's save folder, the one that holds folders named `SARC0000`, `SARC0001`… With it, Vendetta keeps **one story per save slot**. Write the path with `/` or double backslashes, for example `"D:/Games/GTA6/saves"`. Left empty, there is one single story for all your saves.
- `"language"`: `"fr"` or `"en"` for all in-game texts (notifications, intro cards, status, traits, ranks, nicknames and rivals' lines).
- `"preset"`: `"normal"` to play. `"test"` makes rivals come back within minutes, to check that everything works.
- `"modules"`: optional toggles (`genesis`, `simulation`, `encounters`, `policeRival`, `notifications`, `journal`, all `true` by default) to disable individual subsystems without losing saved state.
- `"statusKey"`: the key that shows the mod's status, `F7` by default.

See [adapters/vise-gta6/README.md](../adapters/vise-gta6/README.md#configuration-vendettadatagta6json) and [the full list of settings](../adapters/gta6/README.md#settings-vendettadatagta6json).

### 5. Play

1. Start the game in story mode. In `vise.log` you should see `vendetta: loaded (VISE host ABI 1.10, build 1.0.2.1)`, `vendetta: natives: all present`, then `vendetta: ready`, and in game the notice "Vendetta prêt" once you have control.
2. Fight a gang without a wanted level. Wound an enemy badly (under 60% health) and let them survive: they may become a **named rival** (a notice tells you).
3. Keep playing. Some time later (minutes with the `test` preset, longer with `normal`), the rival comes back with an escort, behind you. A card introduces them, and they talk in the game's subtitles (`VISE::_SHOW_SUBTITLE`).
4. **Save the game** to keep Vendetta's story: it is saved at the same time, in `plugins\vendetta\saves\`.

Press **F7** at any time to see the number of rivals and when the next encounter can happen.

### Updating

Game closed: replace `vendetta_vise.asi`, `vendetta\Vendetta.Native.dll` and the files in `vendetta\data\`, **except your own `gta6.json`** (copy into it only the new settings listed in the [changelog](../CHANGELOG.md)). Always update `vendetta_vise.asi` and `vendetta\Vendetta.Native.dll` together (matching ABI). Your `vendetta\saves\` folder stays.

### Uninstalling

Delete `vendetta_vise.asi` and the `vendetta\` folder from `plugins\`. Vendetta never writes to the game's own saves. To pause the mod without uninstalling, move `vendetta_vise.asi` into `plugins\.disabled\` (or rename it to `vendetta_vise.asi.off`).

### Something is wrong?

| `vise.log` says | What to do |
| --- | --- |
| no `vise.log` at all | VISE is not loaded into the game: check your VISE installation. |
| `VISE_ERR_ABI_MISMATCH` / plugin not loaded | Update VISE to **v0.9.7+** (needs host ABI 1.4 or newer). |
| `unexpected build (expected 1.0.2.1)` | Your game is not version 1.0.2.1. |
| `vendetta: core not found` | `vendetta\Vendetta.Native.dll` is missing or in the wrong folder. |
| `vendetta: natives missing: …` | Report it in an issue with your full `vise.log`. |

To report a bug, open an [issue](https://github.com/Mbappinho/Vendetta-Mod/issues) with your `vise.log`. Even better: set `"recordTrace": true` in `gta6.json`, reproduce the problem, and attach the newest file of `plugins\vendetta\traces\` (it records what the mod saw, so the scene can be replayed without the game).

### Checking that everything works (automatic test)

Create a file named `test.on` in `plugins\vendetta\` and start the game. Once you have control, stand still outdoors on foot and touch nothing for 3 to 5 minutes: the mod plays a whole rival story by itself (an enemy appears, is wounded, becomes a rival, comes back at full health without fleeing, talks, dies, notifications are verified and the save is read back), on a separate story that never touches yours. The result is in `plugins\vendetta\rapport-test.txt` (in French; `14/14 étapes OK` when all is well). Write `then: stop` inside `test.on` if you want the mod to stay off after the test.

### Legacy: ScriptHook VI v0.8.1

If you still run ScriptHook VI v0.8.1, use the frozen legacy package (`Vendetta-<version>-gta6.zip` containing `vendetta.asi`) placed directly in `shvi\plugins\` alongside `vendetta\Vendetta.Native.dll` and `vendetta\data\`, with the full native table (`shvi\natives\1794606036.json`). ScriptHook VI's upstream repository is unavailable, so future roadmap features targeting ABI 5+ will only be added to `vendetta_vise.asi`.

## For programmers and AI assistants

### Layout

| Path | What it is |
| --- | --- |
| `src/Vendetta.Core` | The game-agnostic core (C#, netstandard2.0): rivals, memory, simulation, encounter director, taunts, saves. Only talks to a game through `IGameBridge`. |
| `src/Vendetta.Adapter.Gta6` | `IGameBridge` for GTA 6: reads world snapshots, sends commands through `IGta6Host`. No direct game call. |
| `src/Vendetta.Native` | Core + adapter compiled to one native DLL with NativeAOT; C interface (`vd_run`, `vd_selftest`, ABI in `adapters/gta6/include/vendetta_abi.h`). |
| `adapters/vise-gta6` | **Official** native C++20 VISE plugin (`vendetta_vise.asi`): cooperative script fibers, `VISE::_CREATE_PED`, `VISE::_SHOW_SUBTITLE`, `vise_gameui_api_v1`, offline `vise_sim`. |
| `adapters/gta6` | Legacy C++ ScriptHook VI plugin (`vendetta.asi`, frozen at ABI 4). |
| `src/Vendetta.Sim` | Simulator: 200 days × 3 player profiles against the real core, 16 pacing invariants. |
| `src/Vendetta.Replay` | Replays a trace recorded in game (`recordTrace`) through today's adapter and core. |
| `tests/` | xUnit tests for the core and the adapter. |
| `third_party/vise-sdk` | Minimal vendored VISE v0.9.7 headers (MIT). |
| `third_party/scripthook-vi` | Legacy ScriptHook VI v0.8.1 SDK (GPL-3.0). |
| `data/` | Factions, traits, names, balancing, taunts and GTA 6 settings, in JSON. |
| `tools/shvi_log_summary.py` | Sums up a `vise.log` or `shvi.log`: start, in-game test, rivals, encounters, fights, errors and automatic anomalies. |

[`docs/ARCHITECTURE.md`](ARCHITECTURE.md) says what each module actually does; [`adapters/vise-gta6/README.md`](../adapters/vise-gta6/README.md) describes the official VISE plugin, and [`adapters/gta6/README.md`](../adapters/gta6/README.md) documents the settings and in-game test.

### Building

Needs the .NET 8 SDK; for the plugin on Windows, Visual Studio 2022 with C++ and CMake.

```
dotnet test Vendetta.sln
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out

dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native
cmake -S adapters/vise-gta6 -B build/vise -A x64 -DVENDETTA_NATIVE_DIR=<absolute path>/build/native
cmake --build build/vise --config Release
ctest --test-dir build/vise -C Release --output-on-failure
```

The built official VISE mod is in `build/vise/vise/plugins/`. To build the frozen legacy ScriptHook VI plugin instead, configure `-S adapters/gta6 -B build/gta6`. On Linux (`-r linux-x64`, no `-A x64`, plus `clang` and `zlib1g-dev`), both plugins run inside their offline simulators via `ctest`. CI runs all of this on every pull request; the `vendetta-vise-gta6` artifact of the `vise-gta6-windows` job is the official mod.

### Debugging a problem

1. `python tools/shvi_log_summary.py vise.log` (or `shvi.log`) for the short story of a session (`--since HH:MM`, `--all`). Exits with code 1 when the in-game test fails or an automatic anomaly is detected (missing natives, post-`Bring` flee).
2. Every Vendetta line in the log starts with `vendetta:`. The end of each fight explains each fighter's outcome, and `no rival:` says why nobody became a rival.
3. With a trace: `dotnet run --project src/Vendetta.Replay -- <trace.jsonl> --original` replays the scene through your changed code, without the game.
4. The automatic in-game test (`test.on`) writes `rapport-test.txt`, step by step (14 checks).

### Working with an AI assistant

Give it this repository, `docs/ARCHITECTURE.md`, `adapters/vise-gta6/README.md` and your `vise.log` (or a trace). Useful rules to pass on, from [CONTRIBUTING.md](../CONTRIBUTING.md): the core never references game types; no `System.Random` (use the core's PCG32 streams); every behaviour change comes with tests and updates `docs/ARCHITECTURE.md` and `CHANGELOG.md`; natives are only called from the plugin's fibers, never from the core's thread; GTA 6's angle natives work in radians, the ABI in degrees; a living ped is only removed out of sight.

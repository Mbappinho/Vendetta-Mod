# Installing Vendetta

This guide has two parts: **[for players](#for-players)** (no programming needed) and **[for programmers and AI assistants](#for-programmers-and-ai-assistants)** (building from source, reading logs, fixing things).

> **Read first.** Vendetta is in development and unstable. Story mode only, stay offline. You need your own lawfully obtained copy of the game. Back up your game saves before you start.

## What you need

- **GTA 6, version 1.0.2.1 (build `1794606036`)**. Vendetta and ScriptHook VI only work on this exact build. **Do not update the game**: on another build, ScriptHook VI stays inert and Vendetta does nothing.
- A setup that can load **ScriptHook VI v0.8.1** into the game. ScriptHook VI is the script hook that runs mods like Vendetta. How your setup loads it depends on how you run the game: most setups have a **mods folder** that they load at startup. If you do not know where yours is, read the "Run it" section of ScriptHook VI's `README.md` (in the source archive attached to each Vendetta release).
- Windows 10 or 11, 64-bit. Nothing else to install: Vendetta needs no .NET runtime.

## For players

### 1. Download

From the [Releases page](https://github.com/Mbappinho/Vendetta-Mod/releases), take from the latest version:

| File | What it is |
| --- | --- |
| `Vendetta-<version>-gta6.zip` | The mod: `vendetta.asi` and its `vendetta\` folder. |
| `ScriptHookVI-0.8.1-mods-folder.zip` | ScriptHook VI v0.8.1 (`ScriptHookVI.dll`) and the full native table (`shvi\natives\1794606036.json`), laid out for a mods folder. Skip it if ScriptHook VI v0.8.1 already runs in your game. |
| `scripthook-vi-v0.8.1-source.tar.gz` | ScriptHook VI's source code (GPL-3.0), for reference. Players do not need it. |

### 2. Install ScriptHook VI (skip if you already have it)

Unzip `ScriptHookVI-0.8.1-mods-folder.zip` into the **mods folder your setup loads ScriptHook VI from**. You should end up with:

```
<mods>\
  ScriptHookVI.dll
  shvi\
    natives\1794606036.json
    plugins\
```

If you already had ScriptHook VI v0.8.1, still replace `shvi\natives\1794606036.json` with the one from this zip: Vendetta needs the **full** native table (the default one leaves out natives the mod uses). It is the same file as `extras\native_table_full.json` in ScriptHook VI's official zip.

Start the game once, then close it. A `shvi\shvi.log` file must have appeared: ScriptHook VI works.

### 3. Install Vendetta

Unzip `Vendetta-<version>-gta6.zip` **directly into `shvi\plugins\`**, without creating an extra folder:

```
<mods>\shvi\plugins\
  vendetta.asi
  vendetta\
    Vendetta.Native.dll
    data\        balance.json, factions.json, gta6.json, names.json, taunts.json, traits.json
```

Common mistake: `shvi\plugins\Vendetta-0.2.0-gta6\vendetta.asi`, or `vendetta.asi` inside `plugins\vendetta\`. Then `shvi.log` says `no plugins` and nothing happens. `vendetta.asi` must sit directly in `plugins\`.

### 4. Settings (optional but recommended)

Open `shvi\plugins\vendetta\data\gta6.json` with Notepad:

- `"savesFolder"`: the game's save folder, the one that holds folders named `SARC0000`, `SARC0001`… With it, Vendetta keeps **one story per save slot**. Write the path with `/` or double backslashes, for example `"D:/Games/GTA6/saves"`. Left empty, there is one single story for all your saves.
- `"language"`: `"fr"` or `"en"` for what rivals say. (The mod's other messages are in French for now.)
- `"preset"`: `"normal"` to play. `"test"` makes rivals come back within minutes, to check that everything works.
- `"statusKey"`: the key that shows the mod's status, `F7` by default.

See [the full list of settings](../adapters/gta6/README.md#settings-vendettadatagta6json).

### 5. Play

1. Start the game in story mode. In `shvi\shvi.log` you should see `vendetta: data loaded` then `vendetta: ready`, and in game the message "Vendetta prêt" (top left) once you have control.
2. Fight a gang without a wanted level. Wound an enemy badly (under 60% health) and let them survive: they may become a **named rival** (a message tells you).
3. Keep playing. Some time later (minutes with the `test` preset, longer with `normal`), the rival comes back with an escort, behind you. A card introduces them, and they talk in the game's subtitles.
4. **Save the game** to keep Vendetta's story: it is saved at the same time, in `shvi\plugins\vendetta\saves\`.

Press **F7** at any time to see the number of rivals and when the next encounter can happen.

### Updating

Game closed: replace `vendetta.asi`, `vendetta\Vendetta.Native.dll` and the files in `vendetta\data\`, **except your own `gta6.json`** (copy into it only the new settings listed in the [changelog](../CHANGELOG.md)). Your `vendetta\saves\` folder stays.

### Uninstalling

Delete `vendetta.asi` and the `vendetta\` folder from `shvi\plugins\`. Vendetta never writes to the game's own saves. To pause the mod without uninstalling, rename `vendetta.asi` to `vendetta.asi.off`.

### Something is wrong?

| `shvi.log` says | What to do |
| --- | --- |
| no `shvi.log` at all | ScriptHook VI is not loaded: check that `ScriptHookVI.dll` is in the folder your setup loads mods from. |
| `required signatures missing … staying inert` | Your game is not version 1.0.2.1. |
| `no plugins` | `vendetta.asi` is not directly in `shvi\plugins\` (see step 3). |
| `vendetta: core not found` | `vendetta\Vendetta.Native.dll` is missing or in the wrong folder. |
| `vendetta: natives missing: …` | Usually harmless: the mod does without them. If many are listed, use the full native table (step 2). |

To report a bug, open an [issue](https://github.com/Mbappinho/Vendetta-Mod/issues) with your `shvi.log`. Even better: set `"recordTrace": true` in `gta6.json`, reproduce the problem, and attach the newest file of `shvi\plugins\vendetta\traces\` (it records what the mod saw, so the scene can be replayed without the game).

### Checking that everything works (automatic test)

Create an empty file named `test.on` in `shvi\plugins\vendetta\` and start the game. Once you have control, stand still outdoors on foot and touch nothing for 3 to 5 minutes: the mod plays a whole rival story by itself (an enemy appears, is wounded, becomes a rival, comes back, talks and dies), on a separate story that never touches yours. The result is in `shvi\plugins\vendetta\rapport-test.txt` (in French; `12/12 étapes OK` when all is well). Write `then: stop` inside `test.on` if you want the mod to stay off after the test.

## For programmers and AI assistants

### Layout

| Path | What it is |
| --- | --- |
| `src/Vendetta.Core` | The game-agnostic core (C#, netstandard2.0): rivals, memory, simulation, encounter director, taunts, saves. Only talks to a game through `IGameBridge`. |
| `src/Vendetta.Adapter.Gta6` | `IGameBridge` for GTA 6: reads world snapshots, sends commands through `IGta6Host`. No direct game call. |
| `src/Vendetta.Adapter.Vise` + `src/Vendetta.Loader` | Experimental alternative GTA 6 adapter and VISE loader (`VendettaLoader.asi`); see its README for install, build and limitations. |
| `tests/Vendetta.Adapter.Vise.Tests` | Offline unit tests for the VISE adapter helpers. |
| `src/Vendetta.Native` | Core + adapter compiled to one native DLL with NativeAOT; C interface (`vd_run`, `vd_selftest`, ABI in `adapters/gta6/include/vendetta_abi.h`). |
| `adapters/gta6` | The C++ ScriptHook VI plugin `vendetta.asi`: calls natives in the game's fibers, runs the core in its own thread. |
| `src/Vendetta.Sim` | Simulator: 200 days × 3 player profiles against the real core, 16 pacing invariants. |
| `src/Vendetta.Replay` | Replays a trace recorded in game (`recordTrace`) through today's adapter and core. |
| `tests/` | xUnit tests for the core and the adapter. |
| `third_party/scripthook-vi` | The ScriptHook VI v0.8.1 SDK (headers, native table, simulator) used to build the plugin. |
| `data/` | Factions, traits, names, balancing, taunts and GTA 6 settings, in JSON. |
| `tools/shvi_log_summary.py` | Sums up a `shvi.log`: start, in-game test, rivals, encounters, fights, errors. |

[`docs/ARCHITECTURE.md`](ARCHITECTURE.md) says what each module actually does; [`adapters/gta6/README.md`](../adapters/gta6/README.md) explains the plugin, its settings and its in-game test.

### Building

Needs the .NET 8 SDK; for the plugin on Windows, Visual Studio 2022 with C++ and CMake.

```
dotnet test Vendetta.sln
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out

dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native
cmake -S adapters/gta6 -B build/gta6 -A x64 -DVENDETTA_NATIVE_DIR=<absolute path>/build/native
cmake --build build/gta6 --config Release
ctest --test-dir build/gta6 -C Release --output-on-failure
```

The result is in `build/gta6/shvi/plugins/` with the same layout as the release zip. On Linux (`-r linux-x64`, no `-A x64`, plus `clang` and `zlib1g-dev`), the plugin is built for ScriptHook VI's simulator and `ctest` plays a whole rival story in the native core. CI does all of this on every pull request; the `vendetta-gta6` artifact of the `gta6-windows` job is the mod.

### Debugging a problem

1. `python tools/shvi_log_summary.py shvi.log` for the short story of a session (`--since HH:MM`, `--all`).
2. Every Vendetta line in `shvi.log` starts with `vendetta:`. The end of each fight explains each fighter's outcome, and `no rival:` says why nobody became a rival.
3. With a trace: `dotnet run --project src/Vendetta.Replay -- <trace.jsonl> --original` replays the scene through your changed code, without the game.
4. The automatic in-game test (`test.on`) writes `rapport-test.txt`, step by step.

### Working with an AI assistant

Give it this repository, `docs/ARCHITECTURE.md`, `adapters/gta6/README.md` and your `shvi.log` (or a trace). Useful rules to pass on, from [CONTRIBUTING.md](../CONTRIBUTING.md): the core never references game types; no `System.Random` (use the core's PCG32 streams); every behaviour change comes with tests and updates `docs/ARCHITECTURE.md` and `CHANGELOG.md`; natives are only called from the plugin's fibers, never from the core's thread; GTA 6's angle natives work in radians, the ABI in degrees; a living ped is only removed out of sight.

# Vendetta for GTA 6 (VISE plugin)

`vendetta_vise.asi` is a thin native C++20 plugin for [VISE](https://github.com/letilav0/VISE) (ABI 1.4+, tested against v0.9.7 headers, MIT) that loads the **exact same** NativeAOT core (`vendetta/Vendetta.Native.dll`, ABI 4) used by the ScriptHook VI plugin (`adapters/gta6`).

No Vendetta gameplay rule is duplicated: all rival logic, pacing, saves, face preservation and taunts live in `Vendetta.Core`, `Vendetta.Adapter.Gta6` and `Vendetta.Native`.

## Features

- Two cooperative VISE script fibers (`WatchFiber` 250 ms, `CommandFiber` every frame) and a dedicated core thread (`.NET` never runs on script fibers).
- Full ABI 4 command support: spawn-point search, async spawn via `VISE::_CREATE_PED`, attack/flee/release/delete, kept peds for face preservation (`VD_CMD_KEEP`, `VD_CMD_HIDE`, `VD_CMD_BRING`) and the automatic `test.on` in-game test (`VD_CMD_FILM`, `VD_CMD_SET_HEALTH`, `VD_CMD_INVINCIBLE`, `VD_CMD_SPAWN_AMBIENT`).
- Rivals' lines go through `VISE::_SHOW_SUBTITLE`; mod notices use VISE's native Game UI `tip` notice (`vise_gameui_api_v1`) with `VISE::_SHOW_HINT` fallback.
- Mission detection combines script tracking with `VISE::_IS_MISSION_ACTIVE`.
- Portable offline simulator (`tools/vise_sim.cpp`) run on Linux and Windows in CI.

## Build & test

```bash
dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native   # or linux-x64
cmake -S adapters/vise-gta6 -B build/vise -A x64 -DVENDETTA_NATIVE_DIR=build/native
cmake --build build/vise --config Release
ctest --test-dir build/vise -C Release --output-on-failure
```

## Layout when installed

```
plugins/
  vendetta_vise.asi
  vendetta/
    Vendetta.Native.dll
    data/
      balance.json
      factions.json
      gta6.json
      names.json
      taunts.json
      traits.json
    saves/
```

Do not load `vendetta.asi` and `vendetta_vise.asi` at the same time. Install `vendetta_vise.asi` and `vendetta/Vendetta.Native.dll` together (matching ABI 4).

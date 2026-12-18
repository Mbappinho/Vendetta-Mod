# Vendetta VISE adapter (experimental)

An alternative GTA 6 bridge that loads Vendetta through the **VISE** plugin loader instead of
ScriptHook VI. It is a first slice: the core runs unchanged behind `IGameBridge`, but the adapter
only covers spawning, tracking, simple combat orders and the basic gameplay gate.

## Layout

- `src/Vendetta.Loader/VendettaLoader.cpp` - native `VendettaLoader.asi`. Loads the managed
  `Vendetta.Adapter.dll` through an app-local `hostfxr.dll`, registers the VISE tick and forwards
  `Start` / `Tick` / `Shutdown` to `Bootstrap`.
- `src/Vendetta.Adapter/` - `Bootstrap.cs` (VendettaHost startup and tick loop),
  `ViseGameBridge.cs` (`IGameBridge` implementation) and `ViseNative.cs` (VISE native invocation).
- `src/Vendetta.Loader/vise.h` - copy of the VISE plugin SDK header.

## Install layout

In the game's `plugins` folder:

```
plugins/VendettaLoader.asi
plugins/Vendetta/
  Vendetta.Adapter.dll
  Vendetta.Core.dll
  Newtonsoft.Json.dll
  hostfxr.dll                 (plus the .NET 8 runtime files)
  data/
  saves/
```

`adapter.json` is optional: `balancePreset`, `spawnModel`, `testSpawnAfterSeconds` (debug only).

## Build

```
dotnet build src/Vendetta.Adapter/Vendetta.Adapter.csproj -c Release
x86_64-w64-mingw32-g++ -shared -O2 -std=c++17 -o VendettaLoader.asi \
  src/Vendetta.Loader/VendettaLoader.cpp -static-libgcc -static-libstdc++
```

The managed runtime is framework-dependent (`Microsoft.NETCore.App` 8.0.x) and needs the .NET 8
runtime files and `hostfxr.dll` alongside `Vendetta.Adapter.dll`.

## Status and limitations

- Verified in game only up to reaching gameplay and opening the gameplay gate; ped spawning was
  still being debugged when this slice was paused.
- No story/character/mask detection beyond camera and player checks; `IsStoryContentActive` is
  effectively "player unavailable".
- Flee orders are not implemented; no vehicle, zone or weapon classification.
- No recording, replay, automatic in-game test, subtitles or in-game help messages.
- Uses VISE native hashes for GTA 6 build 1.0.2.1 (Xbox); another game build needs a new hash table.

# Vendetta VISE adapter (experimental)

An alternative GTA 6 bridge that loads Vendetta through the **VISE** plugin loader instead of
ScriptHook VI. The core runs unchanged behind `IGameBridge`; see "Status and limitations" below for
what this slice covers.

## Layout

- `src/Vendetta.Loader/VendettaLoader.cpp` - native `VendettaLoader.asi`. Loads the managed
  `Vendetta.Adapter.Vise.dll` through an app-local `hostfxr.dll`, registers the VISE tick and runs
  `Start` / `Tick` / `Shutdown` on a dedicated worker thread. Native calls made by the core are queued
  to the loader and executed inside the VISE tick callback on the game's script thread.
- `src/Vendetta.Adapter.Vise/` - `Bootstrap.cs` (VendettaHost startup and tick loop),
  `ViseGameBridge.cs` (`IGameBridge` implementation), `ViseNative.cs` (VISE native invocation) and
  `ViseMemory.cs` (safe self-process read for the nearby-ped array).
- `src/Vendetta.Loader/vise.h` - copy of the VISE plugin SDK header (VISE 0.6.0, ABI 1.7; MIT
  licence notice in the header). VISE project: https://github.com/letilav0/VISE
- `tests/Vendetta.Adapter.Vise.Tests/` - offline unit tests for the adapter's pure helpers.

## Install layout

In the game's `plugins` folder:

```
plugins/VendettaLoader.asi
plugins/Vendetta/
  Vendetta.Adapter.Vise.dll
  Vendetta.Adapter.Vise.runtimeconfig.json
  Vendetta.Core.dll
  Newtonsoft.Json.dll
  hostfxr.dll                 (plus the .NET 8 runtime files)
  data/
  saves/
```

`adapter.json` is optional: `balancePreset` (default `normal`), `spawnModel`, `gameId`,
`testSpawnAfterSeconds` (debug spawn only). `gta6.json` supplies `storyScripts` (JOAAT32 hashes as
hex, e.g. `EF4199F8`), `despawnDistance` (metres, default 80) and `savesFolder` (the game's save
folder, holding `SARC00NN~...` directories; empty uses a single `default` slot).

## Build and test

```
dotnet build src/Vendetta.Adapter.Vise/Vendetta.Adapter.Vise.csproj -c Release
dotnet test tests/Vendetta.Adapter.Vise.Tests/Vendetta.Adapter.Vise.Tests.csproj -c Release
x86_64-w64-mingw32-g++ -shared -O2 -std=c++17 -o VendettaLoader.asi \
  src/Vendetta.Loader/VendettaLoader.cpp -static-libgcc -static-libstdc++
```

The managed runtime is framework-dependent (`Microsoft.NETCore.App` 8.0.x) and needs the .NET 8
runtime files and `hostfxr.dll` alongside `Vendetta.Adapter.Vise.dll`. The loader version is `0.2.0`.

Natives are resolved by name through the VISE host only; a native the host does not know stays
unresolved and the feature using it is skipped (no guessed hash fallback from another game build).

## Status and limitations

- All game-facing calls go through VISE natives named in `ViseGameBridge` and the loader. The
  gameplay gate waits for playable, faded-in, non-cinematic, non-script-camera state plus movement
  input, and calls no entity natives while closed. Fade/cutscene flags are resolved through the
  `CAMERA::` namespace (`IS_SCREEN_FADED_IN`, `IS_CINEMATIC_CAM_RENDERING`,
  `IS_INTERPOLATING_TO_SCRIPT_CAMS`, `IS_INTERPOLATING_FROM_SCRIPT_CAMS`).
- The managed core runs on a worker thread, never on the script thread; only VISE native calls are
  dispatched back into the registered tick callback.
- Saves reuse the GTA 6 adapter's `SaveSlotWatcher`: the story starts in the newest save slot (or
  `default`), save changes emit `GameSaved` for their slot, and a return from a `not playing` screen
  that moved the player at least 300 m or set the clock back (outside the 90 s respawn grace) is
  reported as `GameLoaded` in the newest slot. Once the gate opens, a ready notice (`Texts.Ready`)
  is shown through `_SHOW_HINT` like the supported adapter.
- Spawning requests models asynchronously, waits for `HAS_MODEL_LOADED` before `VISE::_CREATE_PED`,
  resolves via `GET_CLOSEST_PED` only when the model matches and the handle was not already nearby,
  and releases the model refcount when done. Escorts use the faction's `spawnModels`. Accuracy uses
  the same power/bonus curve as the ScriptHook VI adapter.
- Only the police weapon collection is verified on 1.0.2.1. Police factions get it; other factions
  keep the game's default loadout and log that no verified collection is mapped (their
  `WeaponCategories` are not silently replaced with police weapons).
- Story content: while the gate is closed, or `SCRIPT::GET_NAME_OF_SCRIPT_WITH_THIS_ID` reports one
  of the configured `storyScripts` running on an active script thread, the adapter treats story
  content as active. Mission entities (`ENTITY::IS_ENTITY_A_MISSION_ENTITY`) are excluded from
  ambient ped scans only while that flag is set, because open-world activity peds also carry the
  mission flag. `IsStoryEntity` reflects that check.
- `Despawn(..., onlyWhenOffscreen: true)` defers until the ped is dead, or both offscreen
  (`ENTITY::IS_ENTITY_ON_SCREEN`) and at least `despawnDistance` metres from the player; immediate
  despawns delete at once.
- Clock day comes from the game date (minutes since 1900-01-01 divided by `gameMinutesPerSimDay`),
  falling back to session minutes when the game date is implausible. Wanted level, player death,
  tracked-ped deaths and fight ends (`CombatResolved`) are emitted to the core.
- Fights cover the mod's own peds and nearby ambient peds read through `GET_PED_NEARBY_PEDS`
  (unknown ambient factions are not mapped, so only recognised factions can feed Genesis).
  `GET_PED_NEARBY_PEDS` output is a game-owned temporary array (see `ViseMemory.cs`); the adapter
  copies handles immediately and never allocates or frees it. When a fight resolves, surviving
  participants have their last-damage relation cleared (`CLEAR_ENTITY_LAST_DAMAGE_ENTITY`) and are
  ignored until `HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY` no longer reports the player, unless the game
  reports them in combat with the player again (which lets them rejoin immediately even with a stale
  damage flag), so a stale flag cannot restart the same fight on its own. Flee orders are not implemented (`BehaviorKind.Flee` leaves the
  ped passive in game and reports it as fled in a resolved fight); no vehicle, zone,
  character/mask detection beyond the gate, recording, replay, automatic in-game test, subtitles via
  native, or status key yet.
- `Notify`, `Subtitle` and `ShowIntroCard` use `VISE::_SHOW_HINT` when the host resolves it and
  otherwise fall back to the log.

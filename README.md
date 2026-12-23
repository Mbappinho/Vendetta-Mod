# Vendetta

A free, single-player mod for **GTA 6**: generic enemies who survive a fight become **named rivals**. They remember you, keep their scars, climb the ranks and come back for revenge.

> **Status: in development, unstable (`0.2.1` pre-release — development & testing build, not ready for normal gameplay yet).** Playable for testing on GTA 6 version 1.0.2.1 with **[VISE](https://github.com/letilav0/VISE) v0.9.7+ (official active target)**. ScriptHook VI v0.8.1 remains frozen as a legacy target (ABI 4). Published primarily to help developers and testers verify compatibility and gather logs/traces. Feedback, issues and pull requests are welcome. See **[docs/ROADMAP.md](docs/ROADMAP.md)** for what is implemented and what is still missing.

**To play, read [docs/INSTALL.md](docs/INSTALL.md)** and download the latest [release](https://github.com/Mbappinho/Vendetta-Mod/releases).

## Principles

- **Enemies who remember**: each rival knows where, when and against which protagonist they fought you.
- **Controlled pacing**: no endless army, no harassment, no empty stretches. Pacing is checked by simulation on every build.
- **Readable**: you always know who is coming back and why.
- **Invisible when it should be**: nothing during missions and cutscenes, clean uninstall.

The full design is in [docs/DESIGN.md](docs/DESIGN.md), what the code actually does is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), and planned milestones are in [docs/ROADMAP.md](docs/ROADMAP.md).

## What this repository contains

| Folder | Contents |
| --- | --- |
| `src/Vendetta.Core` | The mod's core (C#, netstandard2.0). It knows no game: everything goes through the `IGameBridge` interface. |
| `src/Vendetta.Adapter.Gta6` | The GTA 6 adapter: implements `IGameBridge` from world snapshots and commands. |
| `src/Vendetta.Native` | Core and adapter compiled to a native DLL (NativeAOT): no .NET to install. |
| `adapters/vise-gta6` | **Official** native [VISE](https://github.com/letilav0/VISE) plugin `vendetta_vise.asi` (C++20), which loads `Vendetta.Native.dll` (ABI 4). See its [README](adapters/vise-gta6/README.md). |
| `adapters/gta6` | Legacy ScriptHook VI plugin `vendetta.asi` (C++, frozen at ABI 4). |
| `src/Vendetta.Sim` | Command-line simulator: plays 200 days with 3 player profiles against the real core and checks the 16 pacing invariants. |
| `src/Vendetta.Replay` | Replays a session recorded in game through the adapter and core. |
| `tests/` | Unit tests for the core and the adapter (xUnit, .NET 8). |
| `third_party/vise-sdk` | Minimal vendored VISE v0.9.7 headers (MIT), used to build the official plugin. |
| `third_party/scripthook-vi` | Legacy ScriptHook VI v0.8.1 SDK (GPL-3.0), used to build the frozen legacy plugin. |
| `data/` | Factions, traits, names, balancing, rivals' lines and GTA 6 settings in JSON, editable without recompiling. |
| `docs/` | Install guide, design, architecture, progress and roadmap. |

## What the mod does in game (0.2.1)

- A gang enemy who survives a fight badly wounded can become a named rival, and keeps their own face: the rival who comes back is the same person.
- Rivals come back for revenge with an escort, introduced by a card (name, rank, scars, what they hold against you).
- They talk, in the game's own subtitles, about what you did to them last time, in a tone that matches their traits (French or English).
- One Vendetta story per game save slot, identified by clock and player position when reloading a save.
- Complete French (`fr`) and English (`en`) localization for notifications, intro cards, status, traits, ranks, nicknames and taunts.
- Modular runtime subsystem toggles (`modules` in `gta6.json`) so features can be paused without losing saved state.
- Nothing happens during missions, cutscenes or loading screens.
- An automatic in-game test checks the whole loop on your own setup (14 checks).

## Roadmap

Vendetta is built incrementally while keeping all pacing invariants green in `Vendetta.Sim`:

| Phase | Target | Highlights | Progress | Status |
| --- | --- | --- | --- | --- |
| **Phase 0** | `v0.2.x` | Reliability, official VISE plugin, save matching, crash log, full FR/EN data, modular config | `██████████` 100% | ✅ Done |
| **Phase 1** | `v0.3` | Map icons (blips), real street gang groups, weapons, zones, vehicles, rival cop | `░░░░░░░░░░` 0% | 🟢 Next |
| **Phase 2** | `v0.4` | Anatomical wound zones, decisive kills, dynamic survival weight, unmasking | `░░░░░░░░░░` 0% | 🟣 Planned |
| **Phase 3** | `v0.5` | In-game rival journal, faction hierarchy view, hunt board | `░░░░░░░░░░` 0% | 🟣 Planned |
| **Phase 4** | `v0.6` | Rival links (kin, bodyguards, feuds), delayed news, adaptation, interrogation | `░░░░░░░░░░` 0% | 🟣 Planned |
| **Phase 5** | `v1.0+` | JSON encounter cards, live rival clashes, global tension meter | `░░░░░░░░░░` 0% | 🟡 1.0 Target |

> See **[docs/ROADMAP.md](docs/ROADMAP.md)** for the color-coded timeline, architecture layer map, full checklists, non-goals and guidelines for contributors and AI assistants.

## Build, test, simulate

You need the .NET 8 SDK (and, for the plugin, Visual Studio 2022 with C++ and CMake).

```
dotnet test Vendetta.sln
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out
```

The simulator writes a report, a summary and readable chronicles to `sim-out/` ("D34: Ricky "Deux-Doigts" Vasquez becomes Lieutenant…"). Building the plugin is explained in [docs/INSTALL.md](docs/INSTALL.md#for-programmers-and-ai-assistants). CI runs the tests, the simulation and the plugin's tests (Linux simulator and Windows build) on every push and every pull request.

## Contributing

Issues and pull requests are welcome: bugs (attach your `vise.log`, or `shvi.log` on legacy ScriptHook VI), balancing (`data/balance.json` and the simulator), traits, names, rivals' lines (`data/taunts.json`), translations, design ideas. Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## Disclaimer

This repository contains no game files, no code or assets owned by Rockstar Games or Take-Two Interactive, no encryption keys and no DRM circumvention tools. The core is game-agnostic C# code; the official plugin (`vendetta_vise.asi`) uses VISE's public MIT SDK (and the legacy plugin uses ScriptHook VI's public SDK and calls two of the game's own subtitle functions in memory); it ships no game code. You need your own lawfully obtained copy of the game to play. Vendetta is an independent, non-commercial fan project and is not affiliated with, endorsed by or sponsored by Rockstar Games, Take-Two Interactive or any platform holder. Grand Theft Auto and all related trademarks belong to their respective owners. Vendetta follows Rockstar's modding rules: single-player only, no changes to the official story or characters, free of charge.

## Credits

- [VISE](https://github.com/letilav0/VISE) v0.9.7+ (MIT): the official script hook and plugin SDK used by `vendetta_vise.asi`.
- ScriptHook VI v0.8.1 (GPL-3.0, upstream repository no longer available): legacy script hook, SDK and simulator kept frozen at ABI 4.
- [leonida-voices](https://github.com/ssyst3mfr/leonida-voices) (MIT): the addresses and byte patterns of the game's own subtitle functions for build 1794606036, used by the legacy ScriptHook VI plugin.

## License

[GPL-3.0](LICENSE). Any modified version that is distributed must stay open source under the same license.

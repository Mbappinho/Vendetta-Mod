# Vendetta

A free, single-player mod for **GTA 6**: generic enemies who survive a fight become **named rivals**. They remember you, keep their scars, climb the ranks and come back for revenge.

> **Status: in development, unstable.** This repository is open early to collect feedback, issues and pull requests. Nothing is playable from this repository alone yet.

## Principles

- **Enemies who remember**: each rival knows where, when and against which protagonist they fought you.
- **Controlled pacing**: no endless army, no harassment, no empty stretches. Pacing is checked by simulation on every build.
- **Readable**: you always know who is coming back and why.
- **Invisible when it should be**: nothing during missions and cutscenes, clean uninstall.

The full design is in [docs/DESIGN.md](docs/DESIGN.md), and what the code actually does is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## What this repository contains

| Folder | Contents |
| --- | --- |
| `src/Vendetta.Core` | The mod's core (C#, netstandard2.0). It knows no game: everything goes through the `IGameBridge` interface. |
| `src/Vendetta.Sim` | Command-line simulator: plays 200 days with 3 player profiles against the real core and checks the 16 pacing invariants. |
| `tests/Vendetta.Core.Tests` | Unit tests (xUnit, .NET 8). |
| `data/` | Factions, traits, names and balancing in JSON, editable without recompiling. |
| `docs/` | Design, architecture and progress. |

The GTA 6 adapter (the bridge between the core and the game) is developed separately and is not published here for now.

## Build, test, simulate

You need the .NET 8 SDK.

```
dotnet test Vendetta.sln
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out
```

The simulator writes a report, a summary and readable chronicles to `sim-out/` ("D34: Ricky "Deux-Doigts" Vasquez becomes Lieutenant…"). CI runs the tests and the simulation on every push and every pull request.

## Contributing

Issues and pull requests are welcome: core bugs, balancing (`data/balance.json` and the simulator), traits, names, translations, design ideas. Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## Disclaimer

This repository contains no game files, no code or assets owned by Rockstar Games or Take-Two Interactive, no encryption keys and no DRM circumvention tools. The core is game-agnostic C# code. You need your own lawfully obtained copy of the game to play. Vendetta is an independent, non-commercial fan project and is not affiliated with, endorsed by or sponsored by Rockstar Games, Take-Two Interactive or any platform holder. Grand Theft Auto and all related trademarks belong to their respective owners. Vendetta follows Rockstar's modding rules: single-player only, no changes to the official story or characters, free of charge.

## License

[GPL-3.0](LICENSE). Any modified version that is distributed must stay open source under the same license.

# Contributing to Vendetta

Thanks for your interest. The project is young: feedback matters as much as code.

## Before you code

- Open an issue first for any design or balancing change, so we can talk about it before you spend time on it.
- The reference design is [docs/DESIGN.md](docs/DESIGN.md). What is not in it is not in the MVP.

## Rules

- **The core knows no game.** `Vendetta.Core` references no type from a game or a script hook: everything goes through `IGameBridge`.
- **Deterministic randomness.** No `System.Random`: use the core's PCG32 streams, so that a run replays exactly.
- **Tests.** Every behaviour change comes with its tests. `dotnet test Vendetta.sln` must pass with no warnings (they are treated as errors).
- **Pacing.** A change to `data/balance.json` or to the director must keep the 16 invariants green in the simulator (`dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200`).
- **Docs up to date.** Every pull request that changes behaviour updates `docs/ARCHITECTURE.md` and `CHANGELOG.md`.
- **Nothing from the game.** No files, decompiled code, text, images or sounds from a game. Code or findings from another mod only under a GPL-3.0-compatible license, credited in the README.
- **Natives in the plugin only.** Game natives are called from the plugin's fibers (`adapters/gta6`), never from the core's thread. GTA 6's angle natives work in radians; the ABI works in degrees.
- **Rockstar's rules.** Single-player only, no official characters, no changes to the story, nothing paid.

## Language

The repository (code, comments, docs, commits) is in English. Issues and pull request discussions can be in English or French. In-game texts are in French and English.

## License

By contributing, you agree that your contribution is published under [GPL-3.0](LICENSE).

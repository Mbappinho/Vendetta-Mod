# Architecture and progress

Last updated: 2026-12-15 (first public version: the core and the simulator, translated to English).

## Overview

```
Vendetta.Core (netstandard2.0)      no game type, everything goes through IGameBridge
  Randomness   Deterministic PCG32 RNG, one stream per subsystem
  Model        Rival, memory, scars, hate per protagonist
  Data         Loading and validation of the JSON files (factions, traits, names, balancing)
  Bridge       IGameBridge contract, events and exchange types
  World        State of a playthrough (WorldState) and rival registry (caps, power)
  Genesis      Rival births: opening bosses, G1, G2, G3, names and traits
  Simulation   Offscreen daily tick, partial tick, desire for revenge
  Encounters   Encounter director, resolutions, intro card
  Engine       VendettaEngine (one playthrough) and VendettaHost (what an adapter starts: engine + saves)
  Persistence  One JSON file per save slot, atomic background writes, .bak, migrations
  (to come)    Dialogue (texts, taunts, notifications)
Vendetta.Core.Tests (net8.0, xUnit)
Vendetta.Sim (net8.0)               CLI that simulates N days against the real core and checks the 16 invariants
```

## Module status

| Module | Status | Notes |
| --- | --- | --- |
| `Randomness` | Done | PCG32 checked against the reference values. `System.Random` is forbidden (its algorithm differs between .NET versions). Separate streams: Genesis, Names, DailyTick, Director, Resolution, Simulation. |
| `Model` | Done | `Rival`, `MemoryEntry` (at most 12, compaction keeps the first contact and the heaviest memory), `Scar`, `HateTable` (P1, P2, Masked, bounded 0-100). |
| `Data` | Done | Loading with Newtonsoft.Json, unknown properties rejected, full validation (ids, ranks, increasing thresholds, caps, names in fr/en, presets). |
| `Bridge` | Contract set | `IGameBridge`, events pulled by the core (`DrainEvents`), `IsPlayerMasked` for D3, `PlayerTravel` (on foot, land vehicle, plane, boat) for the "Location" gate. Implementations: the tests' fake bridge, `SimGameBridge` and `Gta6Bridge`. Rules for the GTA 6 adapter (validated 2026-12-15): `GameClock.Day` is a mod day, that is `gameMinutesPerSimDay` game minutes (480 = 8 game hours, about 48 real minutes), counted from the start of the playthrough; when the stars turn red ("Alert"), the game reports a wanted level of 0; an escape (G3, rival cop) is counted at that change from a level ≥ 3 to 0; `Despawn` only removes a living ped out of sight and far from the player, even if `onlyWhenOffscreen` is false, because a living ped removed in front of the player stays on screen and keeps acting until a pause (decision of 2026-12-15); a body can be removed at any time. |
| `World` | Done | `WorldState` (what the mod saves), `RivalRegistry`: living rivals, free slots per rank, per faction and in total, sequential ids, `PowerOf` (rank base + traits + 1 per scar, bounded 1-20). |
| `Genesis` | Done | Opening bosses (H3). G1: a gang enemy under 60% health who survives, 60% × free slot (× 1.5 for an empty gang, × 0.3 with a single slot). G2: the player's killer, 100%, Lieutenant if a post is free. G3: escape from a level ≥ 3, 60%, at most 1 rival cop. 1 genesis per fight, 3 per day, 6 per sliding 20-day window (so at most 60 in 200 days), never during the story nor on a story entity. Mask → hate towards "Masked". Scar depending on the wound, and a 50% chance of a fear trait (fire, cars). Unique names, no two traits from the same group. |
| `Simulation` | Done | `OffscreenSimulation`: one tick per day, bounded catch-up (`MaxCatchUpDays`). Recovery, forgetting (0.5 point per day × trait), retirement after 45 days without an encounter (not bosses, not in a faction less than half full; a cop chasing the player for less than 7 days stays), promotions from the top down (gangs by renown, police by escapes), boss replaced after a vacancy, power struggles (the loser dies 30% of the time or is demoted), at most 2 narrative events per day, rumours only for rivals who know the player. `RevengeDesire`: queue of rivals ready to come back (rank cooldown, gradual build-up, preset threshold, `vindictive` can target the other protagonist). |
| `Encounters` | Done | `EncounterDirector`: one encounter at a time. Gates in order (subsystem, busy, story, 15 min warm-up, 20 min cooldown, 2 per hour, location, delay after a spawn failure). Selection weighted by desire, without the previous rival if there is another candidate, a penalty for recently seen rivals, and a rival present in 7 of the last 20 encounters waits its turn (INV-12). No gang ambush from 3 stars; the rival cop only during a search of 2 stars or more. A Boss only comes after the defeat (death or flight) of one of their Lieutenants. Escort from the rank + Paranoid, capped at 8 peds. Tracking: contact at 100 m, intro card at 60 m (150 m for a Braggart), abandoned on story, player more than 500 m away, 5 min without contact, lost ped or chase over. Flee threshold passed to the adapter: that of the most fearful trait, otherwise 30% health (Hothead: never). `EncounterResolver`: resolution table (death, possible return once at 50% except fire or explosion, Unkillable at 80% whatever the cause, survival or flight, player death or arrest, escape, player flight, abandon at half cooldown), one trait revealed per encounter with contact. Every encounter end hands all peds back to the adapter (0 orphans). |
| `Engine` | Done | `VendettaEngine.Update(bridge)`: drains the events, genesis then resolution on `CombatResolved` (the rival's ped is hidden at genesis), daily tick when the day changes, partial tick and "While you were away" recap after a death or an arrest, director every 30 s. `DrainOutbox()` publishes `RivalCreated`, `WorldNews`, `EncounterStarted`, `EncounterEnded`, `AbsenceRecap`. Subsystems can be turned off (genesis, simulation, encounters, rival cop). |
| `Dialogue` | To do | FR/EN texts for the cards, taunts (`taunts.json`), notifications limited to 1 per minute. |
| `Persistence` | Done | `SaveFile` (format, schemaVersion, modVersion, gameId, slot, clock, day offset, world). `SaveSerializer`: stable JSON (save, load, save gives the same text, INV-10), step-by-step vN → vN+1 migrations, damaged files and files from a future version detected. `SaveStore`: `saves/<slot>.vendetta.json`, sanitised slot key, temporary file then replace, 3 backups `.bak1` to `.bak3`, unreadable file set aside as `.corrupt` and recovery from the most recent valid `.bak`. `BackgroundSaveWriter`: serial writes off the script thread, never over a file from a newer version. |
| `Host` | Done | `VendettaHost`: writes the state on `GameSaved`, switches world on `GameLoaded`, new story if the slot has no save. If the player loads an older game save, the mod keeps its most recent state, warns once and shifts the calendar (`DayOffset`) so that it never goes back. Conversely, if the game day jumped by more than `maxCatchUpDays` since the save (long absence, game calendar that changes), the offset brings the jump back to `maxCatchUpDays`, so that the mod's dates ("wounded 30 days ago") stay those of its story. `PersistenceNotice` for the player and the log. Subsystem options kept from one world to the next. |
| `Vendetta.Sim` | Done | Runs the real `VendettaEngine` against a fake game (`SimGameBridge`: clock, peds reduced to a distance, 5% spawn point failures) and a simulated player (`PlayerSimulator`) with 3 profiles (Aggressive, Balanced, Runner: street fights, share of kills, deaths, wanted levels, escapes, missions, P1/P2, mask, flight from a rival). 10 s steps, 50 seeds × 3 profiles × 200 days in parallel. `InvariantMonitor` checks INV-01 to INV-15 during the run, the program checks the INV-02 median, INV-09 (5 seeds replayed, same SHA-256 fingerprint of the state) and INV-16 (tick and director with 30 rivals). Outputs in `sim-out/`: `report.json`, `summary.md`, `chronicle-<profile>-<seed>.md`, in English. Exit code 0 if everything holds, 1 otherwise. CI runs it after the tests, shows the summary in the log and publishes `sim-out` as the `sim-report` artifact. Result on 2026-12-15: 16 invariants out of 16, 150 runs in 15 s, balanced profile at a median of 11 rivals at D200 and one encounter every 52 min of free play. |

## Adapters

The core knows no game: an adapter implements `IGameBridge` for a given game and starts `VendettaHost`. The GTA 6 adapter (a plugin for a script hook, with the core compiled to native code) is developed separately and is not published in this repository for now. `Vendetta.Sim` contains a complete fake game (`SimGameBridge`) that serves as an example adapter.

## Data

In-game texts (trait names, rank names, nicknames, faction flavour) are game content and stay as they are; trait names are in French and English, rank names, nicknames and flavour are in French for now.

| File | Contents |
| --- | --- |
| `data/factions.json` | Saltwater Kings and Gator Hollow Boys (fictional gangs, 6 soldiers, 3 lieutenants, 1 boss), law enforcement (1 rival cop, Officer to Captain). Each rank carries its return cooldown, its escort and its base power. `adapterKeys.gta6` keys: groups, models and models to spawn (`ie_gange_m_00` for both gangs, none for the police). |
| `data/traits.json` | 12 traits in 8 exclusive groups, including 2 fear traits only given by scars (weight 0). |
| `data/names.json` | Fictional names per faction, plus a default pool. |
| `data/balance.json` | Full `normal` preset; `intense`, `light` and `test` only list their differences. Time: a GTA 6 day lasts 144 real minutes, a mod day 480 game minutes (about 48 real minutes). `test` (in-game trials): mod day of 10 game minutes, 1 min warm-up, 2 min break, 10 encounters per hour, director every 10 s, survival always kept, desire threshold 20 (at the normal threshold of 30, a Forgetful survivor forgets before the end of their delay and never comes back), forgetting 0.05 point per day (at 0.5, a rival dropped below the threshold after about an hour of play). |

## Running the simulator

```
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out
```

Options: `--profiles aggressive,balanced,fleeing`, `--preset normal|intense|light`, `--chronicles N` (chronicles of the first N seeds), `--data <folder>`.

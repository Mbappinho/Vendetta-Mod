# Roadmap

This document tracks where **Vendetta** is going from the `0.2.x` pre-release to `1.0`. It is structured for both **players/contributors** (visual overview and checkboxes) and **AI assistants** (explicit layer tags, scope boundaries and verification rules).

> [!NOTE]
> Every core gameplay change must remain deterministic (PCG32, never `System.Random`), data-driven (JSON, no hardcoded feature switches), and pass all pacing invariants in `Vendetta.Sim` before shipping.

## Visual overview

```mermaid
flowchart LR
    P0["Phase 0 (v0.2.x)<br/>Foundation & Bilingual"] --> P1["Phase 1 (v0.3)<br/>World Presence"]
    P1 --> P2["Phase 2 (v0.4)<br/>Wounds & Memory"]
    P2 --> P3["Phase 3 (v0.5)<br/>Rival Journal UI"]
    P3 --> P4["Phase 4 (v0.6)<br/>Social Web & Tactics"]
    P4 --> P5["Phase 5 (v1.0+)<br/>Living World"]
```

| Phase | Target | Focus | Layers | Status |
| --- | --- | --- | --- | --- |
| **Phase 0** | `v0.2.x` | Reliability, save matching, crash log, FR/EN data, modular config | `[Core]` `[Adapter]` `[Plugin]` `[Data]` | In progress |
| **Phase 1** | `v0.3` | Map blips, real gang groups, weapons, zones, vehicles, rival cop | `[Plugin]` `[Adapter]` `[Data]` `[Core]` | Next |
| **Phase 2** | `v0.4` | Anatomical wound zones, decisive kills, dynamic survival weight, unmasking | `[Core]` `[Sim]` `[Adapter]` `[Plugin]` | Planned |
| **Phase 3** | `v0.5` | In-game rival journal, hierarchy view, hunt board | `[UI]` `[Adapter]` `[Core]` | Planned |
| **Phase 4** | `v0.6` | Rival links, delayed news, tactical adaptation, interrogation | `[Core]` `[Sim]` `[Adapter]` `[Plugin]` | Planned |
| **Phase 5** | `v1.0+` | JSON encounter cards, live rival clashes, tension meter, extensions | `[Core]` `[Sim]` `[Data]` `[Plugin]` | Planned |

---

## Phase 0 — Foundation & Reliability (`v0.2.x`)

*Goal: lock down stability, save correctness, bilingual data and runtime toggles before adding new world mechanics.*

- [x] Core, GTA 6 adapter, NativeAOT, C++ plugin and tooling reliability audit (`Vendetta-Mod` PR #3, 2026-12-21).
- [x] Opening and replacement gang bosses gain initial hate and a memory when one of their lieutenants falls; `light` preset `desireThreshold` fixed (`45` → `35`).
- [ ] **Alternative script hook integration** `[Adapter]` `[Plugin]` — wait for community PR #2 updates or decide on a thin C++ plugin backed by `Vendetta.Native.dll` (ABI 4) to avoid duplicating adapter logic.
- [ ] **Save identification by clock + position** `[Core]` `[Adapter]` — store player coordinates alongside each save slot so loading an older game save selects the matching Vendetta world instead of assuming the most recently written slot.
- [ ] **Memory-mapped crash log** `[Plugin]` — keep a small ring buffer of recent native calls that survives hard crashes or freezes and reports the last activity on next launch.
- [ ] **Full startup native check & runtime self-checks** `[Plugin]` `[Adapter]` — separate required vs optional natives at startup and disable only dependent features when an optional native is missing.
- [ ] **Online session guard (H12)** `[Plugin]` — refuse to start outside single-player once verified in game.
- [ ] **Complete FR/EN localization** `[Adapter]` `[Data]` — translate adapter UI texts (`Texts`), ranks, nicknames and faction flavor into English alongside French.
- [ ] **Modular configuration (`vendetta.ini` / config toggles)** `[Adapter]` `[Core]` — runtime switches for genesis, simulation, encounters, rival cop, notifications and journal.

## Phase 1 — World Presence (`v0.3`)

*Goal: give rivals a clear physical footprint on the map, on the roads and inside authentic street factions.*

- [ ] **Map icons (blips) & rival markers** `[Plugin]` `[Adapter]` — display active rivals on the radar/map (`BLIP_ADD_FOR_ENTITY`, `SET_BLIP_SPRITE`, `REMOVE_BLIP`), with optional smoothed overhead nameplates.
- [ ] **Real street gang relationship groups** `[Data]` `[Adapter]` — map actual open-world street gang relationship hashes in `factions.json` so survivors remain part of their original gang (never official story characters).
- [ ] **Real weapons & district zones** `[Plugin]` `[Adapter]` — read weapon/death cause natives for accurate `DamageType`, map coordinate regions in `ZoneAt`, and investigate street hash resolution for `{rue}`/`{zone}` lines.
- [ ] **Rival vehicles & motorized chases** `[Plugin]` `[Adapter]` — spawn vehicles for hunts, ambushes and boss escorts (`VI_CREATE_VEHICLE_ASYNC`, `TASK_VEHICLE_CHASE`, `TASK_DRIVE_BY`).
- [ ] **Active rival cop (G3) & fallen partner (Q2)** `[Data]` `[Adapter]` `[Core]` — configure law enforcement groups/spawn models and implement the vengeful partner rule (7-day delay, already parameterized in `balance.json`).

## Phase 2 — Wounds, Memory & Narrative Depth (`v0.4`)

*Goal: make every fight leave lasting physical and narrative scars.*

- [ ] **Anatomical wound zones** `[Plugin]` `[Core]` — capture the last hit bone (`GET_PED_LAST_DAMAGE_BONE`: head, arm, hand, torso, leg, knee, foot) during downs and injuries; test damage decals/wounds (`APPLY_PED_DAMAGE_PACK`, `_SET_PED_ACTIVATE_WOUND_EFFECT`).
- [ ] **Decisive lethal kills** `[Core]` `[Sim]` `[Adapter]` — lethal headshots, executions, fire and explosions prevent (or sharply reduce) a rival's chance to cheat death, rewarding clean finishes.
- [ ] **Dynamic survival weight & diminishing returns** `[Core]` `[Sim]` — replace the flat 50% return chance with an attachment score built from real encounter history (meetings, player defeats, scars), with diminishing odds per playthrough.
- [ ] **Richer return cards & taunts v2** `[Core]` `[Data]` `[Plugin]` — reference how the rival was injured, why they hold a grudge and what happened since; add conversational facial/body gestures (`PLAY_FACIAL_ANIM`).
- [ ] **Witness unmasking (D3+)** `[Core]` `[Adapter]` — if a rival who only hates the masked intruder (`Hate[Masked]`) later sees `P1` or `P2` unmasked, transfer that grudge to the identified protagonist.

## Phase 3 — Rival Journal & Readability (`v0.5`)

*Goal: make the entire hierarchy and history visible at a glance inside the game.*

- [ ] **In-game rival journal** `[UI]` `[Adapter]` `[Core]` — faction tree view (Boss → Lieutenants → Soldiers + rival cop).
- [ ] **Detailed rival dossier** `[UI]` — name, nickname, rank, scars and injured zone, timeline of memories, revealed traits vs hidden (`???`), separate hate meters (`P1` / `P2` / `Masked`), and social links.
- [ ] **Hunt board & rumors feed** `[UI]` — archive of dead/retired rivals and recent offscreen world news.

## Phase 4 — Social Web & Emergent Tactics (`v0.6`)

*Goal: turn isolated rivals into a compact, bounded social network that reacts to the player.*

- [ ] **Rival relationship graph (`RivalLink`)** `[Core]` `[Sim]` — bounded links between rivals: `Kin` (blood/family ties), `Bodyguard` (mentor/protector), `Feud` (internal rivalry), `Debt` (ally owed a favor).
- [ ] **Delayed news propagation** `[Core]` `[Sim]` — nearby rivals react immediately; teammates learn within hours; distant factions hear about a death or injury 1–3 mod days later.
- [ ] **Rescues, blood feuds & humiliation** `[Core]` `[Adapter]` — attacking a rival's kin triggers prioritized retaliation or mid-fight reinforcement; knocking out or chasing off the player earns arrogance, renown and dedicated lines.
- [ ] **Tactical adaptation** `[Core]` `[Sim]` `[Adapter]` — rivals who repeatedly face the same tactic (vehicles, long-range shots, melee) adapt their escort, gear or counter-ambush traits.
- [ ] **Interrogation & intel** `[Plugin]` `[Adapter]` `[Core]` — isolated or wounded gang members can surrender (`TASK_HANDS_UP`, `TASK_COWER`); interrogating them reveals a hidden trait, a social link or a higher-rank lead (with a risk of false intel or ambush).

## Phase 5 — Controlled Living World (`v1.0+`)

*Goal: expand emergent encounters through data without sacrificing pacing stability.*

- [ ] **Data-driven encounter cards (`data/encounters.json`)** `[Data]` `[Core]` — define Ambush, Hunt, Trap, Kin Rescue and Hideout Attack scenarios in JSON instead of hardcoding behaviors.
- [ ] **Visible rival clashes & funerals** `[Core]` `[Adapter]` `[Plugin]` — turn selected power struggles and lieutenant/boss funerals into live map events where two rival squads fight (`ADD_RELATIONSHIP_GROUP`, `SET_RELATIONSHIP_BETWEEN_GROUPS`) and the player can intervene.
- [ ] **Global tension meter** `[Core]` `[Sim]` `[Adapter]` — cool down the encounter director after intense *non-mod* gunfights so rival ambushes never stack onto long story-free firefights; gated by new invariants in `Vendetta.Sim`.
- [ ] **Optional post-1.0 extensions** — bounty hunters (Q2), in-game SMS taunts (if supported by the engine), optional offline voices only if strict text-only policy is relaxed and determinism holds.

---

## Explicit non-goals

To keep Vendetta focused, stable and compliant with Rockstar's modding guidelines:

- **Single-player only**: no multiplayer/online support; mod refuses to run outside story mode once detected.
- **No story edits**: official missions, cutscenes and named story characters are never altered or turned into rivals.
- **No army domination, fortresses or online vendettas**: Vendetta is about personal criminal vendettas, pacing and a rival cop — not recruiting armies or running castle sieges.
- **No bloated world-economy simulation**: no sprawling multi-currency camp economies or dozens of unsimulated background factions that undermine pacing or performance.
- **No copyrighted assets or incompatible code**: GPL-3.0 clean-room implementation; zero game files, zero third-party incompatible code/values/text.

---

## Guide for contributors & AI assistants

When implementing any item from this roadmap, keep these boundaries intact:

| Rule | Why / How to check |
| --- | --- |
| **Keep `Vendetta.Core` game-agnostic** | `src/Vendetta.Core` (`netstandard2.0`) only talks through `IGameBridge`. Never reference game types or natives there. |
| **Deterministic RNG only** | Use `RngSet` (PCG32). Never use `System.Random`. |
| **Keep runtime toggles in JSON** | Never hide features behind compile-time constants. Add new settings to `data/*.json` and validate them in `DataValidator`. |
| **Single-threaded engine, ABI boundary** | Native game calls stay on plugin fibers. Core runs on its own thread via `adapters/gta6/include/vendetta_abi.h`. Update ABI version whenever structs/commands change, and install `vendetta.asi` + `Vendetta.Native.dll` together. |
| **Keep docs in sync** | Update `docs/ARCHITECTURE.md` and `CHANGELOG.md` in every PR that changes behavior. |
| **Always verify via tests & simulator** | Run `dotnet test Vendetta.sln` and `dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out` (CI must pass all checks). |
| **Do not invent names for launchers/layers** | Keep public documentation and code generic and platform-clean. |

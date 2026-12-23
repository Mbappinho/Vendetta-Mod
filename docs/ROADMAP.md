# Vendetta — Roadmap

![Release](https://img.shields.io/badge/release-v0.2.1_pre--release-0ea5e9?style=flat-square)
![Active Phase](https://img.shields.io/badge/active-Phase_1_World_Presence-2563eb?style=flat-square)
![Simulator](https://img.shields.io/badge/simulator-16%2F16_invariants-16a34a?style=flat-square)
![Game Build](https://img.shields.io/badge/GTA_6-1.0.2.1_(1794606036)-64748b?style=flat-square)
![License](https://img.shields.io/badge/license-GPL--3.0-f59e0b?style=flat-square)

This document tracks where **Vendetta** is going from `v0.2.x` to `v1.0+`. It is designed to be **visual and scannable for humans** on GitHub and **explicit and unambiguous for AI assistants**.

> [!NOTE]
> Every core gameplay change must remain deterministic (`PCG32`, never `System.Random`), data-driven (JSON, no compile-time feature switches), and pass all pacing invariants in `Vendetta.Sim` before shipping.

---

## Visual timeline

```mermaid
flowchart LR
    P0["Phase 0 (v0.2.x)\nFoundation & Bilingual\nSaves · Crash Log · FR/EN"]
    P1["Phase 1 (v0.3)\nWorld Presence\nBlips · Gangs · Vehicles · Cop"]
    P2["Phase 2 (v0.4)\nWounds & Memory\nHit Bones · Kills · Unmasking"]
    P3["Phase 3 (v0.5)\nRival Journal UI\nHierarchy · Dossier · Board"]
    P4["Phase 4 (v0.6)\nSocial Web & Tactics\nLinks · Adaptation · Intel"]
    P5["Phase 5 (v1.0+)\nLiving World\nCards · Clashes · Tension"]

    P0 --> P1 --> P2 --> P3 --> P4 --> P5

    classDef active fill:#166534,stroke:#4ade80,stroke-width:2px,color:#f0fdf4
    classDef next fill:#1e40af,stroke:#60a5fa,stroke-width:2px,color:#eff6ff
    classDef planned fill:#4c1d95,stroke:#a78bfa,stroke-width:2px,color:#f5f3ff
    classDef target fill:#92400e,stroke:#fbbf24,stroke-width:2px,color:#fefce8

    class P0 active
    class P1 next
    class P2,P3,P4 planned
    class P5 target
```

---

## Progress at a glance

| Phase | Target | Focus | Progress | Layers | Status |
| --- | --- | --- | --- | --- | --- |
| **Phase 0** | `v0.2.x` | Reliability, official VISE plugin, save matching, crash log, FR/EN data, modular config | `██████████` 100% (9/9) | `Core` `Adapter` `Plugin` `Data` | ✅ Done |
| **Phase 1** | `v0.3` | Map blips, real gang groups, weapons, zones, vehicles, rival cop | `░░░░░░░░░░` 0% (0/5) | `Plugin` `Adapter` `Data` `Core` | 🟢 Next |
| **Phase 2** | `v0.4` | Anatomical wound zones, decisive kills, survival weight, unmasking | `░░░░░░░░░░` 0% (0/5) | `Core` `Sim` `Adapter` `Plugin` | 🟣 Planned |
| **Phase 3** | `v0.5` | In-game rival journal, hierarchy view, hunt board | `░░░░░░░░░░` 0% (0/3) | `UI` `Adapter` `Core` | 🟣 Planned |
| **Phase 4** | `v0.6` | Rival links, delayed news, tactical adaptation, interrogation | `░░░░░░░░░░` 0% (0/5) | `Core` `Sim` `Adapter` `Plugin` | 🟣 Planned |
| **Phase 5** | `v1.0+` | JSON encounter cards, live rival clashes, tension meter, extensions | `░░░░░░░░░░` 0% (0/4) | `Core` `Sim` `Data` `Plugin` | 🟡 1.0 Target |

---

## Architecture & layer map

```mermaid
flowchart TB
    DATA["data/*.json\nPhases 0, 1, 2, 5\nFactions · Traits · Taunts · Encounters"]
    CORE["Vendetta.Core (netstandard2.0)\nPhases 0–5\nRules · Memory · Links · Director"]
    SIM["Vendetta.Sim (net8.0)\nPhases 2, 4, 5\n50 seeds x 3 profiles x 200 days"]
    ADAPTER["Vendetta.Adapter.Gta6 (netstandard2.0)\nPhases 0–5\nSnapshots · EventTracker · Saves"]
    NATIVE["Vendetta.Native (NativeAOT, ABI 4)\nPhase 0+\nC boundary vd_run / vd_host"]
    PLUGIN["C++ Plugin & In-Game UI\nPhases 0, 1, 2, 3, 4, 5\nFibers · Blips · Vehicles · Journal"]

    DATA --> CORE
    CORE --> SIM
    CORE --> ADAPTER
    ADAPTER --> NATIVE
    NATIVE <--> PLUGIN

    classDef data fill:#713f12,stroke:#facc15,stroke-width:1.5px,color:#fefce8
    classDef core fill:#14532d,stroke:#4ade80,stroke-width:1.5px,color:#f0fdf4
    classDef adapter fill:#1e3a8a,stroke:#60a5fa,stroke-width:1.5px,color:#eff6ff
    classDef native fill:#3b0764,stroke:#c084fc,stroke-width:1.5px,color:#faf5ff
    classDef plugin fill:#7f1d1d,stroke:#f87171,stroke-width:1.5px,color:#fef2f2

    class DATA data
    class CORE,SIM core
    class ADAPTER adapter
    class NATIVE native
    class PLUGIN plugin
```

---

## Phase 0 — Foundation & Reliability (`v0.2.x`)

**Status:** ✅ Done · `██████████` 100% (9/9)

> Lock down stability, save correctness, bilingual data and runtime toggles before adding new world mechanics.

- [x] **Reliability audit** `Core` `Adapter` `Plugin` `Data` — Core, GTA 6 adapter, NativeAOT, C++ plugin and tooling fixes (`Vendetta-Mod` PR #3, 2026-12-21).
- [x] **Boss grudge & `light` preset fix** `Core` `Data` — Opening and replacement gang bosses gain initial hate and a memory when a lieutenant falls; `light` preset `desireThreshold` lowered (`45` → `35`).
- [x] **Official VISE plugin (`adapters/vise-gta6`)** `Adapter` `Plugin` — Thin C++20 VISE plugin (`vendetta_vise.asi`, ABI 1.4+, MIT v0.9.7 headers) backed by the exact same `Vendetta.Native.dll` (ABI 4), verified 12/12 in game on VISE v0.9.7 (2026-12-22). Legacy ScriptHook VI plugin (`adapters/gta6`) is frozen at ABI 4.
- [x] **Save identification by clock + position** `Core` `Adapter` — `SaveFile` records finite player coordinates (`playerX`/`playerY`/`playerZ`), `SaveStore.ListFingerprints` scans valid saves without throwing, and `VendettaHost.IdentifySlot` + `Gta6Runtime` pick the matching slot at startup and after loading screens (positioned match ≤ 100 m / ≤ 20 min, legacy clock-only fallback ≤ 5 min, newest save fallback).
- [x] **Memory-mapped crash log** `Plugin` — 4 KB memory-mapped ring buffer (`adapters/vise-gta6/src/crash_ring.hpp`, `vendetta/crash-ring.bin`) recording recent native calls, commands and lifecycle markers; reports unclean shutdowns on next launch in `vise.log`.
- [x] **Full startup native check & runtime self-checks** `Plugin` `Adapter` — Separates 12 required natives (gates core startup) from optional ones (disables only dependent features), verified by automated CTest runs in `vise_sim`.
- [x] **Online session guard (H12)** `Plugin` — Refuses to start (and stops within ~2 s mid-session) when `NETWORK_GET_ENTITY_IS_NETWORKED`, `NETWORK_IS_IN_TUTORIAL_SESSION` or another active `NETWORK_IS_PLAYER_ACTIVE` slot is detected.
- [x] **Complete FR/EN localization** `Adapter` `Data` — Bilingual FR/EN `Texts` (cards, notifications, status, gates, error alerts without hardcoded hook log names), `data/factions.json` (`displayNames`, `flavors`, rank `names`), and `data/names.json` (`nicknamesByLanguage`), wired through `EngineOptions.Language` to `GenesisService`, `RivalCardBuilder`, `TauntDirector`, `Gta6Bridge`, and `Gta6Runtime`.
- [x] **Modular configuration (`gta6.json` `modules` toggles)** `Adapter` `Core` — Runtime switches under `modules` (`genesis`, `simulation`, `encounters`, `policeRival`, `notifications`, `journal`, all defaulting to `true` and preserving saved state). Critical save/startup errors and manual `F7` status stay visible when `notifications` is off; `RuntimeOptions.ForceAllModules` keeps `SelfTest` and `InGameTest` deterministic.

## Phase 1 — World Presence (`v0.3`)

**Status:** 🟢 Next · `░░░░░░░░░░` 0% (0/5)

> Give rivals a clear physical footprint on the map, on the roads and inside authentic street factions.

- [ ] **Map icons (blips) & rival markers** `Plugin` `Adapter` — Display active rivals on the radar/map (`BLIP_ADD_FOR_ENTITY`, `SET_BLIP_SPRITE`, `REMOVE_BLIP`), with optional smoothed overhead nameplates.
- [ ] **Real street gang relationship groups** `Data` `Adapter` — Map actual open-world street gang relationship hashes in `factions.json` so survivors remain part of their original gang (never official story characters).
- [ ] **Real weapons & district zones** `Plugin` `Adapter` — Read weapon/death cause natives for accurate `DamageType`, map coordinate regions in `ZoneAt`, and investigate street hash resolution for `{rue}`/`{zone}` lines.
- [ ] **Rival vehicles & motorized chases** `Plugin` `Adapter` — Spawn vehicles for hunts, ambushes and boss escorts (`VI_CREATE_VEHICLE_ASYNC`, `TASK_VEHICLE_CHASE`, `TASK_DRIVE_BY`).
- [ ] **Active rival cop (G3) & fallen partner (Q2)** `Data` `Adapter` `Core` — Configure law enforcement groups/spawn models and implement the vengeful partner rule (7-day delay, already parameterized in `balance.json`).

## Phase 2 — Wounds, Memory & Narrative Depth (`v0.4`)

**Status:** 🟣 Planned · `░░░░░░░░░░` 0% (0/5)

> Make every fight leave lasting physical and narrative scars.

- [ ] **Anatomical wound zones** `Plugin` `Core` — Capture the last hit bone (`GET_PED_LAST_DAMAGE_BONE`: head, arm, hand, torso, leg, knee, foot) during downs and injuries; test damage decals/wounds (`APPLY_PED_DAMAGE_PACK`, `_SET_PED_ACTIVATE_WOUND_EFFECT`).
- [ ] **Decisive lethal kills** `Core` `Sim` `Adapter` — Lethal headshots, executions, fire and explosions prevent (or sharply reduce) a rival's chance to cheat death, rewarding clean finishes.
- [ ] **Dynamic survival weight & diminishing returns** `Core` `Sim` — Replace the flat 50% return chance with an attachment score built from real encounter history (meetings, player defeats, scars), with diminishing odds per playthrough.
- [ ] **Richer return cards & taunts v2** `Core` `Data` `Plugin` — Reference how the rival was injured, why they hold a grudge and what happened since; add conversational facial/body gestures (`PLAY_FACIAL_ANIM`).
- [ ] **Witness unmasking (D3+)** `Core` `Adapter` — If a rival who only hates the masked intruder (`Hate[Masked]`) later sees `P1` or `P2` unmasked, transfer that grudge to the identified protagonist.

## Phase 3 — Rival Journal & Readability (`v0.5`)

**Status:** 🟣 Planned · `░░░░░░░░░░` 0% (0/3)

> Make the entire hierarchy and history visible at a glance inside the game.

- [ ] **In-game rival journal** `UI` `Adapter` `Core` — Faction tree view (Boss → Lieutenants → Soldiers + rival cop).
- [ ] **Detailed rival dossier** `UI` — Name, nickname, rank, scars and injured zone, timeline of memories, revealed traits vs hidden (`???`), separate hate meters (`P1` / `P2` / `Masked`), and social links.
- [ ] **Hunt board & rumors feed** `UI` — Archive of dead/retired rivals and recent offscreen world news.

## Phase 4 — Social Web & Emergent Tactics (`v0.6`)

**Status:** 🟣 Planned · `░░░░░░░░░░` 0% (0/5)

> Turn isolated rivals into a compact, bounded social network that reacts to the player.

- [ ] **Rival relationship graph (`RivalLink`)** `Core` `Sim` — Bounded links between rivals: `Kin` (blood/family ties), `Bodyguard` (mentor/protector), `Feud` (internal rivalry), `Debt` (ally owed a favor).
- [ ] **Delayed news propagation** `Core` `Sim` — Nearby rivals react immediately; teammates learn within hours; distant factions hear about a death or injury 1–3 mod days later.
- [ ] **Rescues, blood feuds & humiliation** `Core` `Adapter` — Attacking a rival's kin triggers prioritized retaliation or mid-fight reinforcement; knocking out or chasing off the player earns arrogance, renown and dedicated lines.
- [ ] **Tactical adaptation** `Core` `Sim` `Adapter` — Rivals who repeatedly face the same tactic (vehicles, long-range shots, melee) adapt their escort, gear or counter-ambush traits.
- [ ] **Interrogation & intel** `Plugin` `Adapter` `Core` — Isolated or wounded gang members can surrender (`TASK_HANDS_UP`, `TASK_COWER`); interrogating them reveals a hidden trait, a social link or a higher-rank lead (with a risk of false intel or ambush).

## Phase 5 — Controlled Living World (`v1.0+`)

**Status:** 🟡 1.0 Target · `░░░░░░░░░░` 0% (0/4)

> Expand emergent encounters through data without sacrificing pacing stability.

- [ ] **Data-driven encounter cards (`data/encounters.json`)** `Data` `Core` — Define Ambush, Hunt, Trap, Kin Rescue and Hideout Attack scenarios in JSON instead of hardcoding behaviors.
- [ ] **Visible rival clashes & funerals** `Core` `Adapter` `Plugin` — Turn selected power struggles and lieutenant/boss funerals into live map events where two rival squads fight (`ADD_RELATIONSHIP_GROUP`, `SET_RELATIONSHIP_BETWEEN_GROUPS`) and the player can intervene.
- [ ] **Global tension meter** `Core` `Sim` `Adapter` — Cool down the encounter director after intense *non-mod* gunfights so rival ambushes never stack onto long story-free firefights; gated by new invariants in `Vendetta.Sim`.
- [ ] **Optional post-1.0 extensions** — Bounty hunters (Q2), in-game SMS taunts (if supported by the engine), optional offline voices only if strict text-only policy is relaxed and determinism holds.

---

<details open>
<summary><strong>Explicit non-goals</strong></summary>

> [!IMPORTANT]
> To keep Vendetta focused, stable and compliant with Rockstar's modding guidelines, these stay out of scope:

- **Single-player only**: no multiplayer/online support; the mod refuses to run outside story mode once detected.
- **No story edits**: official missions, cutscenes and named story characters are never altered or turned into rivals.
- **No army domination, fortresses or online vendettas**: Vendetta is about personal criminal vendettas, pacing and a rival cop — not recruiting armies or running castle sieges.
- **No bloated world-economy simulation**: no sprawling multi-currency camp economies or dozens of unsimulated background factions that undermine pacing or performance.
- **No copyrighted assets or incompatible code**: GPL-3.0 clean-room implementation; zero game files, zero incompatible third-party code, values or text.

</details>

<details>
<summary><strong>Guide for contributors & AI assistants</strong></summary>

> [!TIP]
> Check this table before opening a PR or starting an automated implementation task.

| Rule | Why / How to verify |
| --- | --- |
| **Keep `Vendetta.Core` game-agnostic** | `src/Vendetta.Core` (`netstandard2.0`) only talks through `IGameBridge`. Never reference game types or natives there. |
| **Deterministic RNG only** | Use `RngSet` (`PCG32`). Never use `System.Random`. |
| **Keep runtime toggles in JSON** | Never hide features behind compile-time constants. Add new settings to `data/*.json` and validate them in `DataValidator`. |
| **Single-threaded engine, ABI boundary** | Native game calls stay on plugin fibers. Core runs on its own thread via `adapters/gta6/include/vendetta_abi.h`. Bump ABI version whenever structs/commands change, and install `vendetta.asi` + `Vendetta.Native.dll` together. |
| **Keep docs in sync** | Update `docs/ARCHITECTURE.md` and `CHANGELOG.md` in every PR that changes behavior. |
| **Always verify via tests & simulator** | Run `dotnet test Vendetta.sln` and `dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --out sim-out` (CI must pass all checks). |
| **Keep platform docs generic** | Do not name specific third-party launchers or compatibility layers in repository code or documentation. |

</details>

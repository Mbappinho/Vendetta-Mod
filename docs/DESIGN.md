# Vendetta: design document

## Status and conventions

Public version of December 2026. This document is the reference spec for coding `Vendetta.Core` and `Vendetta.Sim`: what is not in it is not in the MVP.

- **\[H1\]**, **\[H2\]**…: assumption. A choice made for lack of information. It holds until someone challenges it.
- **\[Q1\]**, **\[Q2\]**…: open question that needs a decision from the maintainer. They are all listed in the "Assumptions and open questions" section.
- Numbers (probabilities, caps, delays) are starting values. They live in the data files and will be rebalanced with `Vendetta.Sim`.
- Every design change is dated in the [changelog](../CHANGELOG.md).

## Vision and pillars

Vendetta turns GTA 6's generic enemies who survive a fight into named rivals who remember, climb the ranks and come back for revenge, without ever touching the official story. It is a single-player, free and open-source mod.

Four pillars guide every trade-off:

1. **Enemies who remember.** Each rival carries a history with the player: where, when, against which protagonist, and what it cost them.
2. **Controlled pacing.** Never an endless army, never harassment, never an empty stretch. Pacing is defined by numeric invariants and checked outside the game.
3. **Readable.** The player always knows who is coming back and why.
4. **Invisible when it should be.** Nothing during a mission or a cutscene. Every subsystem can be turned off, and the mod uninstalls without leaving a trace.

The concept already exists in other games (enRAGE for RDR2, Nemesis Grudge City for GTA V, enRAGE IV for GTA IV). Vendetta therefore aims to be better on pacing, stability and depth, not to be first. We take inspiration from their design as players, never from their code.

## What Nemesis and enRAGE teach us

Nemesis shows that a rival only exists for the player if the simulation is visible and can be outplayed. enRAGE shows that a mod that aims for scale (8 factions, wars, economy) then fights against pacing and bugs. Vendetta must therefore aim for depth and reliability, not scale. First analysis done on 2026-12-15 from articles and the mod's page, without reading any code.

| Aspect | Nemesis (Shadow of Mordor 2014, Shadow of War 2017) | enRAGE (RDR2, nicklovin99, early access since 2026-10-17, v0.9.7.1) | What Vendetta does with it |
| --- | --- | --- | --- |
| Birth of a rival | The orc who kills the player becomes a captain. An orc who flees burned or wounded can rise in rank and keeps their scars | Every stranger met gets a name and a temperament. A hidden grudge grows with insults, thefts and murders of friends, then escalates to murder | Geneses G1 to G3, centred on combat, which is the heart of GTA. Social grudges are out of scope |
| Player death | The game does not reload: time passes, the killer is promoted, the captains fight over the posts | Not documented | **Added to the MVP**: death or arrest moves the world forward, with a recap on leaving the hospital |
| Hierarchy | Captains, warchiefs with bodyguards, Overlord. An empty post is taken over | 8 groups, each with a leader, 3 officer levels, camps and territory. Vacant posts filled in a few days | 3 ranks per gang, Boss protected by their Lieutenants. No territory in the MVP |
| Visible simulation | Announced duels, feasts and power struggles that the player can join to change the outcome | Unscripted wars, officer routines, funerals that can be attacked | Rumours in the MVP. **In V1**: announced score-settling with a place and a time window, where the player can step in |
| Memory and return | Lines about how you killed them, scars, returns from the dead with an intro scene | Lasting wounds (limp, paralysis), journals, world chronicle, telegrams | Memories, scars, intro card, Unkillable trait. **Lead**: taunts by text message if GTA 6 allows it **\[H13\]** |
| Strengths and weaknesses | Immunities, weaknesses, fears (fire, beasts), rage triggers, revealed by intel | 7 temperaments (Hothead, Proud, Cold, Coward…) | Traits as data. **In V1**: interrogating a wounded gang member reveals a trait or a rival's position |
| Player identity | — | Wearing a mask prevents grudges as long as nobody sees the face | **Added to D3**: a masked player is not identified, and the hate goes to "the masked man" rather than to a protagonist |
| Links between NPCs | Blood brothers, betrayals, domination | A victim's relatives can seek revenge | **In V1**: blood brothers. The partner of the killed cop is a first case |
| Pacing | Criticised as complex and confusing | "Full" and "Light" presets, frequencies lowered after release (patrols from 12% to 7%) | **Added to the MVP**: Intense, Normal and Light presets, each checked by the invariants |
| Robustness | — | Mission protection added late (v0.9.7.1). "Script not responding" freeze tied to the disk (OneDrive, antivirus) | INV-07 from the start. **Added**: the mod's save is written off the script thread and never blocks the game |

**What we do not take.** enRAGE gives its gang leaders to official characters of the game (Colm O'Driscoll, Angelo Bronte). GTA 6's guidelines forbid this, so our bosses stay generated. Shadow of War's domination and personal army are off topic for Vendetta, which is about revenge.

Sources: [Game Developer, Shadow of War analysis](https://www.gamedeveloper.com/design/core-system-analysis-of-middle-earth-shadow-of-war) · [GamesRadar, Nemesis](https://gamesradar.com/shadow-mordor-nemesis-system-amazing-how-works) · [Game Informer, initial version](https://www.gameinformer.com/b/news/archive/2015/01/20/shadow-of-mordor-s-nemesis-system-was-once-a-bit-more-complicated.aspx) · [RPG Site, domination](https://rpgsite.net/feature/6192-shadow-of-war-domination-guide-the-nemesis-system-betrayal-death-threats-and-more-orc-dominating-mechanics-explained) · [Shacknews](https://shacknews.com/article/101634/shadow-of-war---nemesis-system-explained) · [enRAGE on Nexus Mods](https://www.nexusmods.com/reddeadredemption2/mods/10967) · [Wccftech, enRAGE](https://wccftech.com/red-dead-redemption-2-enrage-mod-nemesis-style-dead-mens-kin-revenge/) · [DSOGaming, enRAGE](https://www.dsogaming.com/mods/this-rdr2-mod-adds-a-nemesis-system-inspired-by-middle-earth-shadow-of-mordor/)

## Three proposed differentiators

**These three differentiators are frozen since 2026-12-15.** They are the ones a Grudge City or enRAGE player would notice in less than an hour, and all three are built in the core, testable without the game.

| # | Differentiator | What the player experiences | How we prove it |
| --- | --- | --- | --- |
| D1 | Pacing guaranteed by simulation | No endless army, no harassment, no long stretch without a rival. | The numeric invariants pass on 50 seeds × 3 profiles × 200 days, on every build. |
| D2 | Rival cop | A police officer who rises in rank with every successful escape and ends up leading the hunt themselves. | A dedicated genesis, hierarchy and returns, simulated by the "runner" profile. |
| D3 | Memory per protagonist | Rivals know which of the two protagonists fought them and do not settle scores the same way with each. | Hate and memory per protagonist, taunts that depend on them. |

**Revision of 2026-12-15.** After analysing Nemesis and enRAGE, all three are kept. Neither has a personal rival cop or memory tied to two protagonists, and enRAGE had to lower its frequencies after release, which confirms the value of D1. D3 gains the mask: a masked player is not recognised, and the rival then holds a grudge against "the masked man".

The two other candidates from the plan become **baseline requirements** rather than differentiators, because a serious mod must have them anyway:

- **Readability**: rival journal, taunts drawn from memory, intro card when a rival returns. It is in the MVP.
- **Robustness**: zero orphan peds, clean uninstall, every subsystem can be turned off. It is measured by invariants INV-06, INV-07 and INV-10.

Alternative considered: replace D2 with deeper readability (traits revealed by investigation, informants). D2 is more spectacular, but it depends more on the engine (GTA 6's police behaviour, still unknown).

## Frozen MVP

The MVP covers 2 fictional gangs and 1 fictional police force, 2 types of rivals (gang and cop), 3 genesis paths, 2 types of return and the journal. Everything else waits for V1 **\[Q2\]**. The MVP is first delivered in `Vendetta.Core` + `Vendetta.Sim`, then plugged into the game through an adapter.

| Area | In the MVP | Out of the MVP (V1 and later) |
| --- | --- | --- |
| Factions | 2 gangs + 1 police force, fictional, in JSON | 3rd gang, bounty hunters, factions per region |
| Rival types | Gang member, cop | Bounty hunter |
| Ranks | Gang: Soldier, Lieutenant, Boss. Police: Officer, Sergeant, Detective, Captain | Extra ranks, honorary titles |
| Genesis | Wounded survivor, player's killer, escape from the police | Humiliation (KO, disarmed), witness, family revenge |
| Offscreen simulation | Recovery, forgetting, promotions, power struggles | Betrayals, alliances, turf wars |
| Returns | Ambush, hunt | Trap, safehouse attack, vehicle theft |
| Resolutions | Death, rival flees, rival wins, player flees | Rallying, humiliation, rival who fakes their death |
| Readability | Journal, notifications, subtitled taunts, intro card | Traits revealed by investigation, informants |
| Languages | English and French, texts in data **\[Q5\]** | Other languages by the community |
| Adapter | GTA 6 only | — |

**Additions of 2026-12-15, drawn from Nemesis and enRAGE.** In the MVP: the player's death or arrest moves the world forward, the mask prevents identifying the protagonist, and three pacing presets (Intense, Normal, Light) are offered. In V1: visible score-settling where the player can step in, interrogation of a wounded gang member, blood brothers, taunts by text message.

## Gameplay loop

A rival is born from a fight, grows stronger offscreen while the player lives their life, comes back at the moment chosen by the director, then goes back into the simulation as long as they survive.

*Diagram: A rival survives, grows stronger offscreen and comes back until their death (Gameplay loop · 5 steps, 2 exits)*

The loop only ends with the rival's death or retirement (forgetting). Each pass through "Resolution" adds a memory, and often a scar or a rank.

## Rival data model

A rival is a data record in the core, independent of any game entity. The ped in the game is only a temporary incarnation, created for an encounter and then removed.

| Field | Type | Role |
| --- | --- | --- |
| `Id` | integer | Stable, sequential identifier assigned by the registry |
| `Name` | first name + nickname + last name | Generated from `names.json`, for example Ricky "Deux-Doigts" Vasquez. Unique among living rivals |
| `Kind` | `Gang` \| `Police` | Rival type (`BountyHunter` in V1) |
| `FactionId` | string | Faction in `factions.json` |
| `Rank` | integer 1..N | Rank in the faction, N defined by the faction |
| `Renown` | integer 0..1000 | Reputation. It rises when the rival survives or wins, and drives promotions and power struggles |
| `Power` | integer 1..20 | Combat strength, derived from rank, traits and scars. Used by the adapter (health, accuracy, escort) |
| `Traits` | 2 or 3 identifiers | Catalogue in `traits.json`, at most 1 trait from each exclusive group |
| `Scars` | list, at most 4 | Scars with their cause, see below |
| `Memory` | list, at most 12 | Dated memories, see below |
| `Hate` | 0..100 per protagonist | `Hate[P1]`, `Hate[P2]` and `Hate[Masked]`, the heart of D3. A fight while masked feeds `Hate[Masked]`: the rival holds a grudge against a stranger and only targets them when the player is masked again |
| `Status` | enumeration | `Active`, `Wounded`, `Retired`, `Dead` (`Jailed` in V1) |
| `AvailableFromDay` | game day | End of recovery or cooldown |
| `Appearance` | `ModelKey` + `AppearanceSeed` | The adapter always recreates the same face and outfit |
| `CreatedDay`, `LastEncounterDay` | game day | For forgetting and pacing |
| `EscapeCount` | integer | Rival cop only: the player's successful escapes from them |

**Protagonists.** The core only knows two slots, `P1` and `P2`. The adapter maps them to the game's characters. No official character name is stored in the core or in the mod's saves.

**Memories (`MemoryEntry`).** Each memory holds the day, the type (`Fought`, `WoundedBy`, `Fled`, `KilledPlayer`, `PlayerEscaped`, `Promoted`, `RivalryWon`, `SurvivedDeath`), the protagonist involved, the zone, the weapon or vehicle if known, and an emotional weight from 1 to 5. Beyond 12 memories, the core merges the oldest ones of the same type and always keeps the first contact and the heaviest memory.

**Scars.** A scar is born when a rival survives a serious wound. Its form comes from the cause: burn (fire, explosion), bullet (firearm, with the body part hit if the adapter knows it), blade, impact (vehicle, fall). Each scar adds 1 `Power` and can give a fear or hate trait, for example *Afraid of fire* or *Hates cars*. How it looks depends on what GTA 6 allows **\[H1\]**. At the very least it is textual, in the journal and the taunts.

**Traits.** A trait changes named parameters, never code. Examples:

| Trait | Exclusive group | Effects |
| --- | --- | --- |
| Grudging | Memory | Hate ×1.5 on every memory, forgets twice as slowly |
| Cautious | Courage | Flees at 40% health, prefers ambushes |
| Hothead | Courage | Never flees, prefers hunting, +1 `Power` |
| Braggart | Speech | Taunts as soon as they are 150 m away, which gives away their position |
| Paranoid | Escort | +1 bodyguard, never comes alone |
| Marksman | Combat | Accuracy +20%, attacks from afar |
| Unkillable | Survival | 80% chance to survive a death, only once, even in fire (50% for other rivals) |
| Vindictive | Target | Can go after the protagonist who did not fight them |

## Genesis

A generic ped becomes a rival only at the end of a fight with the player, through one of the three MVP paths, and only if the caps allow it. Every rival therefore has at least one memory tied to the player.

| Path | Trigger | Base probability | Starting rank |
| --- | --- | --- | --- |
| G1 Wounded survivor | Enemy ped from a known faction, health under 60%, still alive when the fight resolves (they fled, or the player left) | 60% (× 1.5 if the gang is empty, × 0.3 if only one slot is left) | Soldier |
| G2 Player's killer | Ped from a known faction who lands the fatal blow on the player | 100% | Soldier, or Lieutenant if a post is free |
| G3 Escape | The player escapes a wanted level of 3 or more and no rival cop is active | 60% | Officer |

**Common conditions**, checked by the core through `IGameBridge.Inspect`:

- The ped is neither a story character nor a mission entity (`IsStoryEntity == false`), and no story content is active.
- Their faction is recognised by the adapter through the keys in `factions.json`.
- The caps are respected: 1 genesis per fight, 3 per game day, active rivals under the global cap and the faction cap. If a cap is reached, the genesis is refused. An existing rival is never replaced.

**Modifiers.** The base probability is multiplied by the free room in the faction (1.0 if the faction is empty, 0.3 if it is one post from the cap). This naturally slows growth.

**What genesis does.** It draws a unique name, 2 traits (3 for a Lieutenant), an appearance fixed by the adapter, a scar if the wound explains one, and the first memory. Initial hate is 40 towards the protagonist involved, 0 towards the other. The adapter shows a short "New rival" card only once the ped is out of sight, so as not to break the fight **\[H2\]**.

## Hierarchy and offscreen simulation

Each gang has at most 10 rivals spread over 3 ranks, and the world moves forward one step per game day, in a fixed and deterministic order. The core never depends on real time: the adapter provides the clock.

| Rank (gang) | Posts per faction | Promotion threshold (`Renown`) | Cooldown between two returns |
| --- | --- | --- | --- |
| Boss | 1 | 400 | 5 game days |
| Lieutenant | 3 | 150 | 3 game days |
| Soldier | 6 | — | 2 game days |

With 2 gangs and 1 rival cop, the MVP caps at 21 active rivals. The technical global cap is 24.

**Opening boss \[H3\].** When a playthrough starts, each gang gets a Boss with no memory of the player. It is the only exception to the rule "every rival comes from a fight": it gives the player a target at the top from the start. They do not come after the player as long as they have no hate.

**Daily tick**, run at every game day change, or caught up day by day after a load or a time skip (sleep, prison), with at most 30 days caught up:

1. **Recovery.** `Wounded` rivals whose `AvailableFromDay` is reached become `Active` again.
2. **Forgetting.** Hate drops by 0.5 per day without an encounter (half as much for a Grudging rival). A Soldier or Lieutenant whose highest hate drops under 10, with no encounter for 45 days, retires and leaves town, if their faction is at least half full. A Boss never leaves.
3. **Promotions.** For each vacant post, the best candidate of the rank below who reaches the threshold is promoted, with at most 1 promotion per faction per day. A Boss post vacant for 7 days with no candidate brings in a new opening Boss.
4. **Power struggles.** Each faction has a 4% chance per day of triggering a duel between a rival and their direct superior. The outcome depends on `Power`, `Renown` and a roll. The loser dies (30%) or is demoted (70%), and the winner gains 50 `Renown`.
5. **Rumours.** If the player has already met a rival involved in a promotion, a struggle or a retirement, a rumour is queued. The adapter shows it when it is safe, at most 1 per real hour.
6. **Desire for revenge.** For each active rival, `Desire = highest hate × trait factor × readiness`. Readiness is 0 during the cooldown, then rises linearly to 1 over 3 days. Rivals whose `Desire` reaches 30 enter the encounter director's queue.

At most 2 narrative events per day, all factions combined (promotion, struggle, retirement), so that the journal stays readable.

**Time \[H4\].** A GTA 6 game day lasts 144 real minutes (announced duration). The mod's calendar does not follow the game day: it counts in "mod days" of 8 game hours (`gameMinutesPerSimDay` = 480), about 48 real minutes. All delays in days in this document (returns, recovery, forgetting, retirement, genesis, invariants at D200) are mod days. Decided by the maintainer on 2026-12-15 to keep the real-time pacing the balancing was tuned on.

## Encounter director

The director decides in real time when a rival comes back. It never starts more than one encounter at a time, nor more than 2 per real hour, and it starts nothing during story content. It is evaluated every 30 real seconds, and one evaluation costs less than 0.5 ms.

**Gates.** All of them must be open to start an encounter:

| Gate | Starting rule |
| --- | --- |
| Story | `IsStoryContentActive == false` (no mission, no cutscene, no scripted activity) |
| Warm-up | At least 15 real minutes since the playthrough was loaded |
| Global cooldown | At least 20 real minutes since the end of the last encounter |
| Hourly budget | At most 2 encounters over the last 60 real minutes |
| Wanted | No gang ambush if the wanted level is 3 or more (the rival cop is the exception) |
| Location | Player on foot or in a land vehicle, not inside and not in a safehouse **\[H5\]** |
| Subsystem | The "encounters" subsystem is enabled in the config |

**Selection.** The director draws a rival at random from its queue, weighted by `Desire`, keeping only those who hold a grudge against the active protagonist. A *Vindictive* rival can target the other protagonist with half the weight. A Boss is only eligible once at least 1 Lieutenant of their faction has been defeated by the player. The same rival cannot come back twice in a row if another candidate exists.

**Return types (MVP).**

- **Ambush.** The rival and their escort wait on the player's likely route, or arrive by vehicle and stop 30-60 m away. Cautious rivals and Marksmen prefer it.
- **Hunt.** The rival appears 200-400 m away and tracks the player down. Hotheads prefer it.

**Escort.** Soldier: 1 or 2 men. Lieutenant: 2 or 3. Boss: 4, with a vehicle. Paranoid: +1. The mod never has more than 8 peds in the world at once.

**Sequence.**

1. The director asks the adapter for a spawn point: at least 80 m away, out of the camera's view, on walkable ground. After 3 refusals, the encounter is delayed by 5 minutes.
2. It spawns the squad, marks the rival (name above the head, map icon) and assigns a behaviour (`Ambush` or `Hunt`).
3. As the rival approaches, an intro card and a subtitled taunt explain why they are back.
4. The director waits for the resolution, that is the `CombatResolved` event, or an abandon.
5. It cleans up: every ped still alive is removed out of view, and the orphan counter must go back to 0.

**Abandon.** A mission starting, a player more than 500 m away or 5 minutes without contact cancel the encounter. The rival neither gains nor loses anything, and goes back into the queue with half their cooldown.

**Resolutions.**

| Outcome | Effect on the rival |
| --- | --- |
| The player kills the rival | `Dead`, final. Every rival has a 50% chance to survive once (never after fire or an explosion), an Unkillable rival 80% whatever the cause: they come back with a scar and the `SurvivedDeath` memory |
| The rival flees or survives | +40 `Renown`, +15 hate, scar if seriously wounded, recovery of 1 to 3 days |
| The rival kills the player | +80 `Renown`, +10 hate, `KilledPlayer` memory, taunt on the next return |
| The player flees | +20 `Renown`, +5 hate |

Each outcome adds a memory and can trigger a promotion on the next tick.

**Details settled in the code (v0.4).** For the Boss rule, a Lieutenant is "defeated" if they are killed or put to flight. The player "flees" when they move more than 500 m away after a first contact (contact = rival within 100 m); without contact, it is a neutral abandon. If the rival's ped dies, the encounter is resolved at once. If a man from the escort kills the player, the win goes to the rival. Each encounter with contact reveals one of the rival's hidden traits. The ped of a surviving rival can never become a second rival through genesis.

**Tuning from the simulator (v0.6).** Vendetta.Sim showed that with the starting values the population collapsed (5 rivals at D200) and that the same rival came back too often. Additions: a rival flees under 30% health if no trait sets their threshold (Hothead: never); any "killed" rival can come back once; births are capped at 6 per 20-day window, a sparse gang recruits faster and a nearly full gang more slowly; a rival present in 7 of the last 20 encounters waits their turn; the rival cop comes back after 2 days instead of 1. Result on 50 seeds × 3 profiles × 200 days: the 16 invariants hold, a median of 11 rivals at D200 for the balanced profile, one encounter every 52 min of free play (40 min for the Runner, 64 for the Aggressive).

**Player death or arrest.** As in Nemesis, the world moves forward instead of stopping. The core immediately runs a partial tick (possible promotion of the one responsible, rumours). On leaving the hospital or the station, the adapter shows a "While you were away" recap of at most 3 lines.

## Rival cop

The rival cop is a fictional police officer who rises in rank every time the player escapes them, until they lead the hunt themselves. The MVP allows 1 active at a time, and V1 may go up to 2.

| Rank | Total escapes | What they bring when joining a chase |
| --- | --- | --- |
| Officer | 0 (genesis G3) | One extra patrol car |
| Sergeant | 2 | Unmarked car, better accuracy |
| Detective | 4 | 2 vehicles, closer roadblocks |
| Captain | 7 | Air support if the game allows it **\[H6\]**, radio taunts |

**Differences from a gang rival:**

- **Ground.** They step in during a wanted level of 2 or more. The director's "Wanted" gate is reversed for them. They never attack a player who is not wanted.
- **Escape.** The escape is counted when the stars go from 3 or more to red ("Alert"): the game then reports a wanted level of 0, even if the cops are still searching the area (decided on 2026-12-15). Each successful escape while they are active adds 1 escape, +30 `Renown`, +10 hate and the `PlayerEscaped` memory.
- **Arrest.** If they arrest the player or take part in the arrest, they gain +60 `Renown` and prepare a taunt.
- **Death.** If they are killed, they are removed. 7 days later, their partner can become the new rival cop, with the memory "saw their partner die" and an initial hate of 70. This follow-up moves to V1 if time runs short **\[Q2\]**.
- **Forgetting.** They never retire as long as the player keeps being wanted at least once per game week.

The police used is entirely generic. The mod names no real law enforcement agency and does not change the story's police characters.

## Readability: taunts, notifications, journal

The player must be able to answer "who is this and why do they hate me?" in less than 5 seconds. Everything goes through text: subtitles, notifications and menus. No voice is recorded or reused.

- **Intro card.** When a rival returns, it shows their name, rank, faction, known traits and a line of context drawn from their heaviest memory, for example "You burned him alive in Port Gellhorn, 12 days ago".
- **Taunts.** They are templates in `taunts.json`, chosen by memory type and filled with placeholders such as `{scar}`, `{zone}`, `{weapon}`, `{days}` or `{partner}`. Example for `KilledPlayer`: "Last time, you stayed on the ground. This time I'm staying to watch." The same taunt does not come back before 10 others.
- **Notifications.** They cover geneses, promotions and rumours, with at most 1 notification per minute.
- **Journal.** A menu lists living rivals by faction and rank. A rival's page shows their portrait if the adapter can produce one, their scars, their memory history and their hate towards each protagonist. Dead rivals can still be viewed in a "Trophy board" section.
- **Hidden traits.** A trait only appears in the journal after an encounter where it showed. V1 will add investigation and informants.

## Pacing and robustness invariants

These 16 invariants define "good pacing" in a measurable way. `Vendetta.Sim` checks them on every tick over 50 seeds × 3 profiles × 200 game days, and a single failure fails the build. The starting values are in `balance.json` **\[H7\]**.

| ID | Invariant | Threshold | Checked |
| --- | --- | --- | --- |
| INV-01 | Simultaneous active rivals | ≤ 24 in total and ≤ each faction's cap | Every tick |
| INV-02 | Population at D200, balanced profile | Median of the 50 runs between 10 and 21 active rivals, no run under 5 or above 21 | End of run |
| INV-03 | Bounded growth | ≤ 60 rivals created in 200 days, ≤ 3 geneses per day, ≤ 6 per 20-day window | End of run, per day |
| INV-04 | No harassment | ≤ 2 encounters per 60 real minute window, ≥ 20 min between two | Continuously |
| INV-05 | No desert | With ≥ 3 eligible rivals, ≤ 90 real minutes of free play without an encounter | Continuously |
| INV-06 | Zero orphans | Peds created − peds removed − peds dead = 0 at the end of each encounter | Per encounter |
| INV-07 | Story is respected | 0 spawns, 0 notifications, 0 taunts during story content | Per bridge call |
| INV-08 | Consistent hierarchy | 1 Boss per gang (after at most 7 days of vacancy), no dead rival in a post, ranks within bounds | Every tick |
| INV-09 | Determinism | Same seed and same inputs give the same state hash | Doubled run |
| INV-10 | Save round trip | Save, load then save gives identical JSON | Every 10 days |
| INV-11 | Bounded memory | ≤ 12 memories per rival, file ≤ 1 MB at D200 | Every tick |
| INV-12 | Variety | No rival makes up more than 40% of 20 consecutive encounters | Sliding window |
| INV-13 | Simultaneous peds | ≤ 8 mod peds at the same time | Per bridge call |
| INV-14 | Rival cop | ≤ 1 active (MVP) | Every tick |
| INV-15 | Traceability | Every active rival, except an opening Boss, has ≥ 1 memory tied to the player | Every tick |
| INV-16 | Performance | Daily tick < 5 ms with 30 rivals, director evaluation < 0.5 ms | Measured in Sim |

INV-04 and INV-05 frame pacing on both sides: the target is on average one rival encounter every 30 to 45 minutes of free play **\[Q6\]**.

## Data: fictional Leonida factions and traits

Factions, names, traits, taunts and balancing live in versioned JSON files, loaded at startup and validated against a schema. Changing game or rebalancing needs no recompilation.

| File | Contents |
| --- | --- |
| `factions.json` | Factions, ranks, caps, zones, recognition keys per adapter |
| `traits.json` | Trait catalogue, exclusive groups, effects |
| `names.json` | Fictional first names, last names and nicknames per faction |
| `taunts.json` | Taunts per memory type and per language |
| `balance.json` | Probabilities, thresholds, cooldowns, invariant caps |

The two MVP gangs are invented for the occasion. They are neither real gangs nor official factions of the game. The zones follow the regions of Leonida shown by Rockstar, and the GTA 6 adapter will map them to the engine's real zones **\[H8\]**.

```json
{
  "schemaVersion": 1,
  "factions": [
    {
      "id": "saltwater_kings",
      "displayName": "Saltwater Kings",
      "kind": "Gang",
      "flavor": "Contrebandiers des Keys, bateaux rapides et armes légères",
      "zones": ["leonida_keys", "vice_city"],
      "ranks": [
        { "id": "soldier",    "name": "Soldat",     "slots": 6 },
        { "id": "lieutenant", "name": "Lieutenant", "slots": 3, "promoteAt": 150 },
        { "id": "boss",       "name": "Chef",       "slots": 1, "promoteAt": 400 }
      ],
      "preferredWeapons": ["pistol", "smg"],
      "preferredVehicles": ["speedboat", "sports_car"],
      "adapterKeys": {
        "gtav": { "relationshipGroups": ["AMBIENT_GANG_SALVA"] },
        "gta6": null
      }
    },
    {
      "id": "gator_hollow",
      "displayName": "Gator Hollow Boys",
      "kind": "Gang",
      "flavor": "Clan des marais, fusils de chasse et pick-up",
      "zones": ["grassrivers", "ambrosia"],
      "ranks": [
        { "id": "soldier",    "name": "Soldat",     "slots": 6 },
        { "id": "lieutenant", "name": "Lieutenant", "slots": 3, "promoteAt": 150 },
        { "id": "boss",       "name": "Chef",       "slots": 1, "promoteAt": 400 }
      ],
      "preferredWeapons": ["shotgun", "rifle"],
      "preferredVehicles": ["pickup", "airboat"],
      "adapterKeys": {
        "gtav": { "relationshipGroups": ["AMBIENT_GANG_HILLBILLY"] },
        "gta6": null
      }
    },
    {
      "id": "law",
      "displayName": "Forces de l'ordre",
      "kind": "Police",
      "zones": ["*"],
      "ranks": [
        { "id": "officer",    "name": "Agent",      "slots": 1 },
        { "id": "sergeant",   "name": "Sergent",    "slots": 1, "escapesAt": 2 },
        { "id": "detective",  "name": "Inspecteur", "slots": 1, "escapesAt": 4 },
        { "id": "captain",    "name": "Capitaine",  "slots": 1, "escapesAt": 7 }
      ],
      "maxActive": 1,
      "adapterKeys": {
        "gtav": { "relationshipGroups": ["COP"] },
        "gta6": null
      }
    }
  ]
}
```

The display texts in this example (`flavor`, rank `name`) are in-game texts and are in French for now. For the police, `slots` is 1 at every rank because there is only one rival cop, who changes rank.

Excerpt from `traits.json`:

```json
{
  "schemaVersion": 1,
  "traits": [
    {
      "id": "grudging",
      "name": { "fr": "Rancunier", "en": "Grudging" },
      "group": "memory",
      "effects": { "hateGainMultiplier": 1.5, "hateDecayPerDay": 0.5 }
    },
    {
      "id": "cautious",
      "name": { "fr": "Prudent", "en": "Cautious" },
      "group": "courage",
      "effects": { "fleeHealthRatio": 0.4, "returnWeights": { "ambush": 2.0, "hunt": 0.5 } }
    },
    {
      "id": "hothead",
      "name": { "fr": "Tête brûlée", "en": "Hothead" },
      "group": "courage",
      "effects": { "fleeHealthRatio": 0.0, "powerBonus": 1, "returnWeights": { "hunt": 2.0 } }
    },
    {
      "id": "unkillable",
      "name": { "fr": "Increvable", "en": "Unkillable" },
      "group": "survival",
      "effects": { "cheatDeathChance": 0.8, "cheatDeathMaxUses": 1 }
    }
  ]
}
```

## IGameBridge interface

`IGameBridge` is the only door between the core and a game: the core never sees a ScriptHookVDotNet or GTA 6 type, only opaque identifiers and simple structures. Events are **pulled** by the core (`DrainEvents`) on every update, not pushed by callback. This avoids re-entrancy in the game's script loop and makes the simulation replayable.

```csharp
// Vendetta.Core, netstandard2.0. Sketch of the contract, not the actual code.
public interface IGameBridge
{
    // Reading state
    GameClock Now { get; }                 // game day, game minute, real ms since load
    Vec3 PlayerPosition { get; }
    ProtagonistSlot ActiveCharacter { get; }   // P1 or P2
    int WantedLevel { get; }
    bool IsPlayerMasked { get; }           // a masked player is not identified (D3)
    bool IsStoryContentActive { get; }     // mission, cutscene, scripted activity
    bool IsPlayerInSafeArea { get; }       // safehouse, interior
    PlayerTravelMode PlayerTravel { get; } // on foot, land vehicle, plane, boat ("Location" gate)
    string ZoneAt(Vec3 position);          // zone identifier from factions.json
    bool TryFindSpawnPoint(Vec3 near, float minDist, float maxDist, out Vec3 point);
    bool IsSafeToSpawn(Vec3 position);     // out of view, walkable, not in water
    PedInfo? Inspect(PedHandle ped);       // null if the ped no longer exists

    // Actions
    SquadHandle SpawnSquad(SquadRequest request);   // rival + escort + optional vehicle
    void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle? target); // Hunt, Ambush, Flee, Guard
    void MarkRival(PedHandle ped, RivalCard card);  // name, map icon
    void Despawn(PedHandle ped, bool onlyWhenOffscreen);
    void Notify(string text);
    void Subtitle(string text, int durationMs);
    void ShowIntroCard(RivalCard card);
    void Log(LogLevel level, string message);

    // Events, drained by the core on every Update
    IReadOnlyList<GameEvent> DrainEvents();
}
```

| Event | Data | Use |
| --- | --- | --- |
| `CombatResolved` | Participants with their outcome (`Dead`, `Fled`, `Alive`), whether the player died, killer, zone, weapon category | Geneses G1 and G2, resolving an encounter |
| `PedDied` | Ped, killer, cause (bullet, fire, explosion, vehicle, fall) | Scars, orphan counter |
| `PlayerDied` / `PlayerBusted` | Who was responsible, if known | Rival win, arrest |
| `WantedLevelChanged` | Old and new level, highest level reached | Genesis G3, escapes |
| `StoryContentChanged` | Active or not | Immediate abandon of the encounter |
| `CharacterSwitched` | New active protagonist | Director filter |
| `GameSaved` / `GameLoaded` | Save slot key | Persistence |

**Division of work.** The core decides *what* and *when*. The adapter decides *how*: 3D model, weapons, driving, detecting the end of a fight. Detecting that a fight is "resolved" is the main engine pitfall, and it is entirely the adapter's job **\[H9\]**.

**Entry point.** `VendettaEngine.Update(IGameBridge bridge)` is called by the adapter about every 100 ms. It drains the events, advances the daily tick if the day changed and evaluates the director every 30 seconds. In `Vendetta.Sim`, a `SimGameBridge` implements the same interface and generates the events from a player profile.

## Persistence, deterministic RNG and uninstalling

The mod's state is written to one JSON file per save slot, in the mod's folder, never in the game's save. Deleting the `Vendetta` folder is therefore enough to uninstall the mod.

**File.** `Vendetta/saves/<slot key>.vendetta.json` contains: `schemaVersion`, `modVersion`, `gameId` (`gtav` or `gta6`), the RNG state, the clock, the factions' state, the list of rivals, the director's state (cooldowns, queue) and statistics.

- **When.** The file is written on `GameSaved` and read on `GameLoaded`. If the adapter cannot identify the slot **\[H10\]**, a single `default` profile is used.
- **Atomic writes.** Writing happens off the script thread, so as never to freeze the game (the flaw seen in enRAGE with OneDrive and antivirus software). The mod first writes a temporary file then renames it, and keeps the last 3 versions as `.bak`. An unreadable file is set aside and the mod starts again from the last valid `.bak`, with a clear message.
- **Versions.** Every schema change brings a tested `vN → vN+1` migration. A file from a future version is never overwritten.
- **Consistency with the game's save.** Each written state carries the game clock of the moment. If the player loads a save older than the mod's state, the mod keeps its most recent state and warns once. Per-save snapshots arrive in V1. Implementation (v0.5): the file carries a day offset (DayOffset); when the game day is behind the mod's, the offset grows so that the mod's calendar never goes back.
- **Identifying the loaded save (planned).** The game does not say which slot it loads. Today the adapter takes the slot saved last, which gives the wrong state if the player reloads an older save. Each slot file will therefore also carry the player's position at the time of the save. On load, the adapter picks the slot whose game clock and position match the player's, within a tolerance (set in the data, to be tuned in game). If it finds none, it keeps the current rule and writes it to the log.

**RNG.** The core uses its own generator (PCG32), and never `System.Random`, whose algorithm differs between .NET Framework 4.8 and .NET 8. This is essential for the game and the simulator to give the same results. A master seed is drawn on the first playthrough and saved. Each subsystem (genesis, names, tick, director) has its own stream derived from the seed, so that a draw added in one does not shift the others. A bug can be reproduced with the save file and the event log.

**Uninstalling and robustness.**

- No mod ped stays persistent outside an encounter. When the script stops, every ped it created is removed.
- An orphan counter is written to the log at the end of every encounter (INV-06).
- `vendetta.ini` lets the player separately turn off genesis, simulation, encounters, the rival cop, notifications and the journal, without losing the state.
- **Crash log (planned).** The plugin keeps the last natives it called in a small memory-mapped file. This file survives a crash or a freeze of the game. On the next start, the mod reads it back and writes to the log what it was doing when it stopped.
- **Checking natives at startup (planned).** On load, the plugin checks every native in its table. If a required native is missing, the mod does not start and says so clearly. If an optional native is missing, only the feature that depends on it is turned off, and the log names it.

## Vendetta.Sim: player profiles and acceptance criteria

`Vendetta.Sim` runs the real core against a `SimGameBridge` that imitates a player. It proves D1 without the game: the core is accepted when the 16 invariants pass on 50 seeds × 3 profiles × 200 game days.

```
dotnet run --project src/Vendetta.Sim -c Release -- --seeds 50 --days 200 --data ./data --out ./sim-out
```

| Profile parameter | Aggressive | Balanced | Runner |
| --- | --- | --- | --- |
| Gang fights per real hour | 3 | 1.5 | 0.8 |
| Share of enemies killed (otherwise they flee or survive) | 90% | 70% | 40% |
| Chance that the player dies in a fight | 8% | 5% | 3% |
| Wanted levels ≥ 3 per real hour | 1 | 0.5 | 1.5 |
| Chance of escaping a wanted level | 50% | 60% | 85% |
| Time spent in story content | 30% | 40% | 30% |
| Time played with P1 / P2 | 60 / 40 | 50 / 50 | 70 / 30 |

These values are player estimates **\[H11\]**. They will be corrected with real measurements as soon as an adapter runs.

**Outputs.**

- `report.json`: invariants passed or failed per seed and per profile, with the first day of failure.
- `summary.md`: distributions of population, encounters per hour and ranks, and the 5 worst seeds.
- `chronicle-<profile>-<seed>.md`: the readable chronicle of a run ("D34: Ricky "Deux-Doigts" Vasquez becomes Lieutenant"). It is the tool to judge whether the stories produced are interesting, not only correct.

**Acceptance criteria for phase B (core + simulator).**

- [ ] The 16 invariants pass on 50 seeds × 3 profiles × 200 days.
- [ ] A 200-day run is simulated in less than 2 seconds.
- [ ] Test coverage of `Vendetta.Core` is above 80%.
- [ ] The maintainer reads 3 chronicles and finds the stories believable.

## Rockstar and legal constraints

Vendetta follows [Rockstar's Mod Guidelines](https://www.gamesradar.com/games/grand-theft-auto/ahead-of-gta-6-rockstar-releases-modding-guidelines-that-axe-new-missions-maps-ports-and-more-respect-our-games/), published on 2026-09-21. Each rule becomes a design requirement. GTA 6 was released on PS5 and Xbox Series on 2026-11-19, and no PC release date is confirmed to date ([Hollywood Life, 2026-11-18](https://hollywoodlife.com/2026/11/18/when-will-gta-6-come-to-pc/)).

| Rule | Requirement in Vendetta |
| --- | --- |
| Do not extend or change the story, missions or official characters | Rivals only come from generic peds (`IsStoryEntity == false`). Director closed during story content (INV-07). No official character name in the core |
| No voices or likenesses of real people, no protected brands or music | Text-only taunts. Generated fictional names. Invented factions and police, with no real brand |
| Single-player, offline, no impact on multiplayer | The mod refuses to start if it detects an online session **\[H12\]** |
| Non-commercial | Free, no conditional donations, no paid early access |

**Project commitments.**

- No line of code taken from enRAGE, Nemesis Grudge City or enRAGE IV. We only take inspiration from what a player sees.
- The public name will not use "Nemesis", a term associated with Warner Bros.' patented system. The patent remains a low risk for a free mod, and would be a deal-breaker in case of monetisation.
- The repository is open source. **It is licensed under GPL-3.0 (decided on 2026-12-15): any modified version that is distributed must stay open source under the same license.**

## Assumptions and open questions

Q1, Q3, Q7 and Q8 have been settled since 2026-12-15. The others remain open; opinions are welcome in the issues.

| ID | Question | Recommendation |
| --- | --- | --- |
| Q1 | Do we freeze the 3 differentiators D1, D2 and D3? | Settled on 2026-12-15: yes, with the mask added to D3 |
| Q2 | Do bounty hunters and the killed cop's partner move to V1? | Yes, to keep the MVP short |
| Q3 | Which open-source license? | Settled on 2026-12-15: GPL-3.0, so that forks stay open |
| Q4 | Do we keep "Vendetta" as the public name? | Yes for now, never using "Nemesis" |
| Q5 | Which languages for the mod's texts? | English and French from the MVP |
| Q6 | Is the target pacing, one encounter every 30 to 45 minutes of free play, right? | Yes as a starting point, to adjust while playing |
| Q7 | Do we accept GTA V as a test bench for the adapter before GTA 6 on PC? | Settled on 2026-12-15: no GTA V test bench. In-game tests are done on GTA 6 ONLY |
| Q8 | Which name for the GitHub repository? | Done: `Vendetta-Mod` |

| ID | Assumption | If it fails |
| --- | --- | --- |
| H1 | GTA 6 can show scars on a ped | Scars only in text |
| H2 | The "New rival" card can be shown once the ped is out of sight | Simple notification |
| H3 | Each gang starts with a Boss with no memory of the player | The Boss post stays empty until the first promotion |
| H4 | Settled on 2026-12-15: a GTA 6 day lasts 144 real minutes, a mod day 8 game hours (about 48 real minutes) | — |
| H5 | The adapter can detect safehouses and interiors | "Location" gate reduced to "not in a building" |
| H6 | Air support can be added to a chase | The Captain brings vehicles instead |
| H7 | The starting balancing values are reasonable | Nothing to recode, `balance.json` is tuned with Sim |
| H8 | The mod's zones follow the regions of Leonida shown by Rockstar | Zones are remapped in `factions.json` |
| H9 | The adapter can detect the end of a fight | End by a timeout with no shots and no line of sight |
| H10 | The adapter can identify the save slot | Single `default` profile |
| H11 | Sim's player profiles look like real players | They are recalibrated on in-game measurements |
| H12 | Online mode can be detected | Warning in the README, on top of the game's own blocking |
| H13 | GTA 6 can send the player a text message from a fictional sender | The taunt goes through a notification instead |

# Vendetta for GTA 6

The mod itself: a ScriptHook VI plugin (`vendetta.asi`) that loads Vendetta's core compiled to native code (`vendetta\Vendetta.Native.dll`, no .NET to install). All its lines in `shvi.log` start with `vendetta:`.

Target: GTA 6 build `1794606036` (1.0.2.1), ScriptHook VI v0.8.1. On another build, the plugin loads and then stays idle.

## What this first version does

- A gang enemy who survives a fight against you under 60% health can become a named rival (notification "… a survécu"). An enemy who is subdued (yellow marker) stays alive for the game: they count as a survivor (to be confirmed in game). The guards of open-world gang bases count too, even though the game marks them as "mission" peds; during a real mission or a scene, no rival is born.
- After their return delay, they come back with an escort, behind you, and attack. At 60 m, a card introduces them (name, rank, scars, what they hold against you).
- The encounter ends with their death, their survival (they flee under 30% health), your death, your arrest or your flight. The result is shown and changes their hate, renown and scars.
- Two opening bosses exist from the start; a boss only comes after one of their lieutenants is defeated.
- Vendetta's story is saved when the game saves, one per game save slot (`SARC00NN`), and loaded again when you load that slot.
- Nothing starts during a mission, a cutscene, a black screen, a loading screen or a character switch (an encounter in progress is then abandoned).
- The mod's messages ("Vendetta prêt", new rival, intro card, end of encounter, status) are shown in the game's help bubble, top left, one at a time, and copied to `shvi.log` (`vendetta: message: …`). The ScriptHook VI notification is only used if the bubble is refused: it goes through its drawing layer, which does not always attach to the game's screen (`overlay status: not attached` in `shvi.log`).
- The rival talks, in the game's own subtitles at the bottom of the screen ("Name: line", the name in colour): when he comes back (about what you did to him last time), when he is badly hurt, and when he flees, kills you or dies. His tone comes from his traits (boastful, brutal, cold, grudging or plain); the 45 lines, in French and English, are in `data\taunts.json`. If the game's subtitles cannot be reached, the line goes to the help bubble.
- **F7** (configurable: `statusKey`) shows the status: number of rivals, mod day, next encounter, slot.

In-game texts are localized in French (`fr`, default) and English (`en`); `shvi.log` lines are in English.

Not yet: map icons, rival cop, zones and street names (lines that name a street give way to a plain line), conversation gestures and voices for the taunts, rivals' weapons and vehicles.

## Installing

In ScriptHook VI's `shvi\plugins\` folder:

```
shvi\plugins\
  vendetta.asi
  vendetta\
    Vendetta.Native.dll
    data\        balance.json, factions.json, gta6.json, names.json, taunts.json, traits.json
    saves\       created by the mod: its saves, one per slot
```

The CI's `vendetta-gta6` artifact (Actions tab of the pull request or of `main`) contains exactly this tree: unzip it directly into `shvi\plugins\`, without creating a subfolder (otherwise `shvi.log` says `no plugins` and nothing starts). On every merge to `main`, CI also pushes the same tree (without the `.pdb`, with a `COMMIT` file) to the `builds-gta6` branch, a single commit overwritten each time: it is the latest version, available through git without going through the Actions tab. To update, replace `vendetta.asi`, `Vendetta.Native.dll` and the files in `data\` with the game closed, keeping your own `gta6.json` (only add the new fields to it). As for the probe, the full native table is needed: copy `extras\native_table_full.json` from the ScriptHook VI zip in place of `shvi\natives\1794606036.json`.

To uninstall, delete `vendetta.asi` and the `vendetta\` folder. The mod writes nothing to the game's saves.

## Settings (`vendetta\data\gta6.json`)

| Field | Default | Role |
| --- | --- | --- |
| `preset` | `normal` | Preset from `balance.json`. `normal` to play. `test`: mod day of 10 game minutes, short warm-up and breaks, survival always kept, desire threshold at 20, forgetting 10 times slower (0.05 hate point per mod day) so that a rival stays motivated for several hours of play, to see a rival come back within a few minutes. |
| `savesFolder` | empty | The game's `saves` folder (the `SARC00NN` folders are searched below it). Write the path with `/` or `\\`. Empty: a single story, under the `default` slot. |
| `characters` | `P1` and `P2` empty | Model of each protagonist (hash as 8 hex digits). Empty: the first model seen is P1, the next one P2, remembered in `saves\gta6-characters.json`. |
| `maskKits` | `CB02BF1C` | Equipped kits that hide the face (found by the probe): the hate then goes to the masked player. |
| `storyScripts` | `EF4199F8` | Game scripts that mean "mission in progress". |
| `policeGroups` | empty | Police relationship groups, never counted as a gang. |
| `unknownEnemyFaction` | `saltwater_kings` | Faction given to an enemy that the `gta6` keys of `factions.json` do not recognise, if they fight you with no wanted level. `null`: those enemies are ignored. Until the real gangs are mapped. |
| `tunePeds` | `false` | Applies the rival's power to the health and accuracy of the spawned peds. |
| `despawnDistance` | 80 | A living ped the mod no longer needs is only removed out of sight and at least this far away (m). Before that, it is sent away (it walks off). A body is removed at once. |
| `keepRivalPeds` | `true` | A rival keeps the very ped he was born from, so his face stays the same: that ped is hidden out of sight between his returns and comes back for the next encounter. `false`: he comes back as a new ped of his birth model (another face). |
| `maxKeptPeds` | 5 | How many rivals' own peds are kept at once (0 to 20). Past that, the one kept longest is let go and its rival comes back with his birth model. |
| `fleeDistance` | 60 | A fighter at this distance at the end of the fight has fled (m). |
| `fightEndSeconds` | 10 | A fight ends after this time with nobody fighting you. |
| `downHealth` | 0.2 | A game enemy at or under this share of their health who stays where they fell for `downSeconds` is down: out of the fight, alive (the game leaves them "in combat" for good). |
| `downSeconds` | 8 | How long a badly hurt enemy must stay in place to count as down. |
| `language` | `fr` | Language of in-game texts, trait/rank/faction names, nicknames and rivals' lines: `fr` or `en`. |
| `taunts` | `true` | Rivals talk in the game's subtitles. `false` silences them. |
| `modules` | all `true` | Runtime subsystem toggles (`genesis`, `simulation`, `encounters`, `policeRival`, `notifications`, `journal`). Turning one off keeps saved state intact; manual `F7` status and critical save/startup alerts stay visible when `notifications` is `false`. |
| `statusKey` | `F7` | Key that shows the mod's status: `F1` to `F24`, or a Windows virtual key code (`0x24`). Avoid F10, which opens the overlay of some compatibility layers. |
| `recordTrace` | `false` | Records what the plugin sees and does (snapshots with peds, commands, log lines) to `vendetta\traces\trace-YYYYMMDD-HHMMSS.jsonl`, to replay a scene offline. At most 20 MB per session, the last 3 sessions kept. Turn it on to report a bug. |

The `gta6` keys of each faction in `factions.json` (`groups`, `models`, `spawnModels`) say which gang a ped belongs to and which models to spawn. Both gangs use `ie_gange_m_00` for now.

**A rival keeps his face.** In GTA 6 a model is a population of faces, and no native reads or copies a face: the probe's ninth run (2026-12-17) showed that a new ped of the same model key is another person. So the rival keeps the very ped he was born from (`keepRivalPeds`). Once you are away from it (out of sight and `despawnDistance` away), that ped is hidden 150 m under where it stood, frozen, invincible and invisible, and made a mission entity so that the game does not clean it up. For his next encounter it is brought back behind the camera, healed and tuned like a spawned rival; if he survives, it is hidden again instead of being removed. His escort stays new peds of his gang. At most `maxKeptPeds` (5) are kept; past that, the one kept longest is let go. After a restart of the game (or if the game removed the ped), the rival comes back with the model of the ped he was born from, without a message: by its name when ScriptHook VI knows it, otherwise by the whole 64-bit model key the plugin reads (most passers-by). His face and outfit then differ: the game picks a new person of the model each time.

## Testing in game

1. Install, set `savesFolder`, and set `preset` to `test` (rivals come back within minutes; put `normal` back to play).
2. Start story mode. In `shvi.log`: `vendetta: data loaded` then `vendetta: ready`. The "Vendetta prêt" notification waits until you have had control for 3 s (not during the loading screen); F7 replaces it at any time. The `natives missing` line lists those the game does not have: the mod does without them.
3. Start a fight with gang members with no stars and subdue one (yellow marker) instead of killing them, or wound one and let them flee. At the end of the fight (10 s without combat), `shvi.log` gives the outcome of each fighter (`dead`, `alive at 35%`, `fled at 40%`) and a notification announces the new rival if one is kept. Otherwise, a `no rival:` line says why (`mission or scene in progress`, or for each one: `dead`, `mission ped`, `not from a gang`, `not hurt enough`, `lost from sight`, or a candidate turned down by the roll or the caps). A fight that lasts is explained every 15 s (`fight going on for … kept open by …`).
4. Play freely for a few minutes (F7 for the status). The rival appears behind you with their escort and attacks; the intro card shows at 60 m.
5. Kill them, let them flee, or die: a notification gives the result.
6. Save the game: `vendetta: the game saved slot SARC00NN` then a file `vendetta\saves\SARC00NN.vendetta.json`. Load that slot later: `game load seen` and the same rivals.

Send `shvi.log` if something goes wrong.

## Automatic in-game test

A `test.on` file in `shvi\plugins\vendetta\` asks for the in-game test at the next start (with the line `then: stop`, the mod stays off after the test, so your own story is not touched). The mod renames it `test.done` at once (one pass, even if the game crashes), waits until you have had control for 5 s, then plays alone what the steps above ask of you, through the plugin:

1. You become invincible for the test (given back at the end, and by the plugin if the core stops first).
2. A gang enemy (first spawn model of `unknownEnemyFaction`) appears 12 to 20 m away; a script camera shows his face for 6 s, then he attacks; the mod must see the fight.
3. The enemy is wounded to 10% and runs off: a rival must be born, with that enemy's model, and must keep that very ped, which is then hidden.
4. The rival must come back (within 5 min), with that same model, as that same ped; the camera shows his face again once he is within 50 m (to compare with the screen captures of step 2), then he is killed.
5. The encounter must end (`RivalKilled`), the rival must have said at least one line in the subtitles (the report quotes them), then the save of the test's slot must be written and read back with the rival dead.

The test plays with the `test` preset whatever `gta6.json` says, on a story of its own, in `vendetta\saves-test\` (emptied at each test, slot `autotest`), with its own balance (2-game-minute mod days, no break, survival always kept, opening bosses kept out of the way): your saves and your rivals are never touched. It writes `vendetta\rapport-test.txt` (in French: each step OK or ÉCHEC, the log lines that explain a failure, the mod's last lines), the log gets `in-game test: ok: …` / `FAIL: …` lines and `in-game test over: N/M steps ok`, and the test's own story is marked `[test]` in `shvi.log`. Then the normal mod starts. Stay on foot, outdoors, and touch nothing for 3 to 5 minutes.

## Replaying a session offline

With `recordTrace` on, each session leaves a trace in `vendetta\traces\`. `dotnet run --project src/Vendetta.Replay -- <trace.jsonl> [--original] [--grep text]` plays it through today's adapter and core (throwaway saves) and prints what the adapter writes; `--original` also prints the lines written in game. A fix to what the mod reads from the game (the end of a fight, a ped's faction) can then be checked on the real scene without playing it again. A snapshot is kept when it shows peds or the player's state changes, otherwise every 10 s; commands are answered as in the recording, and a spawn the recording never saw fails.

`tools/shvi_log_summary.py <shvi.log>` sums up a session: start, in-game test, probe verdict, rivals and encounters, the last fight lines, errors (`--since HH:MM` to start at a time, `--all` for every fight line).

## How it works

- **Watch fiber** (every 250 ms): player (health, death, arrest, vehicle, water, air, interior, wanted level), context (game camera, black screen, loading, character switch, conversation, phone), clock, scripts and equipped kits (every second), peds within 100 m in combat or hurt by the player, and the mod's own peds (at most 96). The snapshot is published under a lock.
- **Command fiber** (every frame): spawn point out of sight, behind the camera first, then wider, then all around (18 tries, the reasons of the failures logged), spawn, attack, flee, send away, removal (on the owner tick, given up after 60 s). For the in-game test only: spawn a ped that counts as the game's (`VD_CMD_SPAWN_AMBIENT`), set a ped's health with the player as the cause (`VD_CMD_SET_HEALTH`, `SET_ENTITY_HEALTH`), make the player invincible (`VD_CMD_INVINCIBLE`, `SET_ENTITY_INVINCIBLE`), film a ped's face with a script camera for a few seconds (`VD_CMD_FILM`, on the next owner tick, the ped put on its feet and frozen meanwhile; this camera does not count as a cutscene). A rival's own ped: `VD_CMD_KEEP` (followed for good, counted as the mod's, `SET_ENTITY_AS_MISSION_ENTITY` on the next owner tick), `VD_CMD_HIDE` (tasks cleared, events blocked, invincible, moved, frozen, invisible), `VD_CMD_BRING` (visible, free, mortal, moved and turned, health from its maximum before the first return, accuracy).
- **Core thread**: native .NET does not follow fiber switches, so it runs in its own thread (`vd_run`). Every 100 ms it reads the snapshot, advances the engine (`VendettaHost`) and sends its commands, waiting at most 5 s for each (30 s for a spawn).
- Optional natives, checked at startup: `GET_CLOCK_YEAR`, `GET_CLOCK_MONTH`, `GET_SAFE_COORD_FOR_PED`, `IS_SPHERE_VISIBLE`, `GET_GAMEPLAY_CAM_ROT`, `TASK_FLEE_PED`, `TASK_WANDER_STANDARD`, `IS_ENTITY_IN_WATER`, `IS_ENTITY_IN_AIR`, `HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY`, `IS_PED_IN_COMBAT`, `IS_PED_ARMED`, `SET_PED_ACCURACY`, `SET_ENTITY_MAX_HEALTH`, `SET_ENTITY_HEALTH`, `SET_ENTITY_INVINCIBLE`. They are not yet checked in game.
- The game does not report a load: the mod infers it from a loading screen followed by a move of 300 m or more or a clock going back, outside the 90 s that follow a death or an arrest, and takes the most recently saved slot.

## Building

The native core first (.NET 8 SDK; on Windows, Visual Studio 2022 with C++), then the plugin:

```
dotnet publish src/Vendetta.Native -c Release -r win-x64 -o build/native
cmake -S adapters/gta6 -B build/gta6 -A x64 -DVENDETTA_NATIVE_DIR=<absolute path>/build/native
cmake --build build/gta6 --config Release
ctest --test-dir build/gta6 -C Release --output-on-failure
```

On Linux, `-r linux-x64` and no `-A x64` (you also need `clang` and `zlib1g-dev`): the plugin is built for the ScriptHook VI simulator. The tests:

- `vendetta_sim`: the plugin in the simulator, which must write `data loaded` (with the default preset, `normal`), `ready` and the status after F7.
- `vendetta_selftest`: a whole playthrough (fight, rival, return, card, death, save, reload) played in the native library against a scripted game, then the in-game test on the same scripted game. It proves that reading the data and the saves works once the code is compiled to native.
- `vendetta_ingame_sim`: with a `test.on` file, the plugin in the simulator must take the in-game test (`in-game test: waiting for the player to be in control`; the simulated player never gets control).

Without `VENDETTA_NATIVE_DIR`, the plugin builds on its own and the test checks that it reports the missing core.

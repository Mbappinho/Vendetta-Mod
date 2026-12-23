using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// The in-game test, asked for by a test.on file in the mod's folder (next to data\). Once the player is in
/// control it plays, through the plugin, what the player used to do by hand: the player is made invincible, an
/// enemy is spawned and filmed in close-up, attacks, is wounded and runs off, a rival is born with his model and his
/// own ped is hidden, the rival comes back as that very ped (filmed again), he is killed, the encounter ends, and
/// the save is written and read back. It plays on a story of
/// its own (saves-test\), never on the player's rivals. It writes rapport-test.txt, then the normal mod starts.
/// One pass: test.on becomes test.done as soon as the test is taken, so a crash never makes it run again.
/// </summary>
public sealed class InGameTest
{
    public const string FlagFileName = "test.on";
    public const string DoneFileName = "test.done";
    public const string ReportFileName = "rapport-test.txt";
    public const string SaveFolderName = "saves-test";
    public const string Slot = "autotest";

    /// <summary>The player must have been in control this long before the test starts.</summary>
    public const long ReadyMilliseconds = 5000;

    public const long FightTimeoutMilliseconds = 20000;
    public const long BirthTimeoutMilliseconds = 60000;
    public const long ReturnTimeoutMilliseconds = 300000;
    public const long ContactTimeoutMilliseconds = 25000;
    public const long EndTimeoutMilliseconds = 60000;
    /// <summary>The game's save is handed to the core, then the test waits this long before reading it back.</summary>
    public const long SaveDelayMilliseconds = 2000;

    /// <summary>The wounded enemy is left with this much health (percent).</summary>
    public const int WoundPercent = 10;

    /// <summary>The returning rival is killed once this close, or after <see cref="ContactTimeoutMilliseconds"/>.</summary>
    public const float KillDistance = 50f;

    /// <summary>
    /// A close-up of the face of the ped the rival will be born from, on its feet as it appears, and at his return
    /// (the plugin's script camera). At the birth itself the ped is down, and the first runs (2026-12-17) filmed
    /// the place and not the face.
    /// </summary>
    public const int FilmMilliseconds = 6000;

    /// <summary>The test waits this long for a close-up: the camera waits for an owner tick of the plugin first.</summary>
    public const long FilmWaitMilliseconds = 14000;

    private const int CommandTimeoutMilliseconds = 3000;
    private const int MaxLogLines = 400;

    private readonly RecordingHost _host;
    private readonly Gta6Runtime _runtime;
    private readonly string _saveDirectory;
    private readonly List<TestStep> _steps = new List<TestStep>();
    private Stage _stage = Stage.WaitInGame;
    private long _stageStartMs = -1;
    private long _inGameSinceMs = -1;
    private long _startedMs = -1;
    private bool _invincible;
    private bool _prepared;
    private bool _stopped;
    private long _enemy;
    private string _enemyModel = string.Empty;
    private Rival? _rival;
    private RivalCreated? _created;
    private EncounterStarted? _encounterStarted;
    private EncounterEnded? _encounterEnded;
    private long _filmedReturnAtMs = -1;
    private bool _keptAtBirth;
    private bool _filmedSpawn;
    private long _returnRivalPed;
    private bool _fleeSentToReturnedRival;
    private float _maxReturnedHealth;
    private bool _returnBehaviorChecked;

    public InGameTest(IGta6Host host, string dataDirectory, string modFolder)
    {
        if (host == null)
        {
            throw new ArgumentNullException(nameof(host));
        }

        _host = new RecordingHost(host);
        _host.CommandSent += OnCommandSent;
        _saveDirectory = Path.Combine(modFolder ?? throw new ArgumentNullException(nameof(modFolder)), SaveFolderName);
        if (Directory.Exists(_saveDirectory))
        {
            Directory.Delete(_saveDirectory, true);
        }

        Directory.CreateDirectory(_saveDirectory);
        _runtime = new Gta6Runtime(_host, dataDirectory, _saveDirectory, new RuntimeOptions
        {
            Seed = SelfTest.Seed,
            FixedSlot = Slot,
            Preset = SelfTest.TestPreset,
            ForceAllModules = true,
            TuneBalance = Tune,
        });
        _runtime.EventSeen += OnEvent;
    }

    private enum Stage
    {
        WaitInGame,
        FilmSpawn,
        WaitFight,
        WaitRival,
        WaitReturn,
        WaitContact,
        WaitEnd,
        WaitSave,
        Done,
    }

    /// <summary>A line of test.on: after the test, the mod stays off until the game is launched again.</summary>
    public const string StopAfterLine = "then: stop";

    public bool Finished => _stage == Stage.Done;

    public IReadOnlyList<TestStep> Steps => _steps;

    public int Failures => _steps.Count(s => !s.Ok);

    public Gta6Runtime Runtime => _runtime;

    /// <summary>
    /// Takes the test asked for in <paramref name="modFolder"/>: test.on becomes test.done at once. False when
    /// no test is asked (or the file cannot be renamed: the test would run at every start).
    /// </summary>
    public static bool TakeFlag(string modFolder, IGta6Host host) => TakeFlag(modFolder, host, out _);

    /// <summary>
    /// As <see cref="TakeFlag(string, IGta6Host)"/>; <paramref name="stopAfter"/> is true when test.on holds the
    /// line "then: stop": the mod stays off after the test, so a test launched from outside the game leaves the
    /// player's own story untouched.
    /// </summary>
    public static bool TakeFlag(string modFolder, IGta6Host host, out bool stopAfter)
    {
        stopAfter = false;
        string flag = Path.Combine(modFolder, FlagFileName);
        if (!File.Exists(flag))
        {
            return false;
        }

        try
        {
            foreach (string line in File.ReadAllLines(flag))
            {
                stopAfter |= string.Equals(line.Trim(), StopAfterLine, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception)
        {
            // An unreadable flag still asks for the test.
        }

        string done = Path.Combine(modFolder, DoneFileName);
        try
        {
            if (File.Exists(done))
            {
                File.Delete(done);
            }

            File.Move(flag, done);
            return true;
        }
        catch (Exception ex)
        {
            host?.Log("in-game test skipped: " + FlagFileName + " cannot be renamed (" + ex.Message + ")");
            return false;
        }
    }

    /// <summary>Plays the test until it is over or the plugin stops, then writes the report.</summary>
    public static void Run(IGta6Host host, string dataDirectory, string modFolder)
    {
        string reportPath = Path.Combine(modFolder, ReportFileName);
        InGameTest? test = null;
        string? crash = null;
        try
        {
            test = new InGameTest(host, dataDirectory, modFolder);
            host.Log("in-game test: waiting for the player to be in control");
            while (!host.ShouldStop && !test.Finished)
            {
                test.Tick();
                Thread.Sleep(Gta6Runtime.TickMilliseconds);
            }

            if (!test.Finished)
            {
                test.Abort("le jeu s'est arrêté pendant le test");
            }
        }
        catch (Exception ex)
        {
            crash = ex.ToString();
            host.Log("in-game test crashed: " + ex);
            test?.Abort("erreur du mod : " + ex.Message);
        }

        string report = test != null ? test.Report() : "Test automatique de Vendetta\r\nÉCHEC : le test n'a pas pu démarrer (" + crash + ")\r\n";
        try
        {
            File.WriteAllText(reportPath, report, new UTF8Encoding(true));
        }
        catch (Exception ex)
        {
            host.Log("in-game test: report not written (" + ex.Message + ")");
        }

        int failures = test?.Failures ?? 1;
        int total = test?.Steps.Count ?? 1;
        host.Log("in-game test over: " + (total - failures) + "/" + total + " steps ok, report in " + reportPath);
        if (!host.ShouldStop)
        {
            host.Notify(failures == 0
                ? "Vendetta : test automatique réussi (" + total + "/" + total + "). Tu peux jouer."
                : "Vendetta : test automatique, " + failures + " échec(s) sur " + total + ". Rapport dans vendetta\\" + ReportFileName, 10000);
        }
    }

    /// <summary>One update: the test's runtime, then the stage in progress.</summary>
    public void Tick()
    {
        if (Finished)
        {
            return;
        }

        _runtime.Tick();
        WorldSnapshot? s = _runtime.Bridge.Snapshot;
        if (s == null || !_runtime.Started)
        {
            return;
        }

        if (!_prepared)
        {
            Prepare();
        }

        long now = s.RealMilliseconds;
        if (_stageStartMs < 0)
        {
            _stageStartMs = now;
        }

        long inStage = now - _stageStartMs;
        switch (_stage)
        {
            case Stage.WaitInGame:
                WaitInGame(s, now);
                break;
            case Stage.WaitFight:
                if (_runtime.InFight)
                {
                    Pass("le mod voit le combat (" + Seconds(inStage) + ")");
                    HostResult hurt = Send(new HostCommand { Kind = CommandKind.SetHealth, Ped = _enemy, I0 = WoundPercent });
                    if (!hurt.Ok)
                    {
                        Fail("blesser l'ennemi : refusé par le plugin (" + HostStatus.Describe(hurt.Status) + ")");
                        Finish();
                        break;
                    }

                    Send(new HostCommand { Kind = CommandKind.Flee, Ped = _enemy }, 0);
                    _host.Log("in-game test: enemy wounded to " + WoundPercent + "% and sent away");
                    Enter(Stage.WaitRival, now);
                }
                else if (inStage > FightTimeoutMilliseconds)
                {
                    Fail("le mod ne voit pas le combat en " + Seconds(inStage), "fight:");
                    Finish();
                }

                break;
            case Stage.WaitRival:
                if (_created != null)
                {
                    _rival = _created.Result.Rival;
                    string model = _rival.Appearance.ModelKey;
                    Check(string.Equals(model, _enemyModel, StringComparison.OrdinalIgnoreCase),
                        "un rival naît : " + _rival.Name + " (" + Seconds(inStage) + "), modèle " + model
                        + (string.Equals(model, _enemyModel, StringComparison.OrdinalIgnoreCase) ? string.Empty : " au lieu de " + _enemyModel));
                    long kept = _runtime.Bridge.KeptPedOf(_rival.Id);
                    Check(kept == _enemy, kept == _enemy
                        ? "le rival garde son propre PNJ (" + _enemy + "), donc son visage"
                        : "le rival ne garde pas son propre PNJ (il reviendra avec son modèle, un autre visage)", "keeps his own ped", "cannot be kept", "is gone", "is dead");
                    if (kept != _enemy)
                    {
                        Send(new HostCommand { Kind = CommandKind.Delete, Ped = _enemy }, 0);
                        SetDirector(true);
                        Enter(Stage.WaitReturn, now);
                        break;
                    }

                    _keptAtBirth = true;
                    // Hidden at once, in view: the player's usual case (hidden once off screen and away) takes longer.
                    bool hidden = _runtime.Bridge.HideKeptNow(_rival.Id);
                    Check(hidden && _runtime.Bridge.IsKeptHidden(_rival.Id),
                        hidden ? "son PNJ est caché hors de vue jusqu'à son retour" : "son PNJ ne peut pas être caché", "hidden", "cannot be hidden");
                    SetDirector(true);
                    Enter(Stage.WaitReturn, now);
                }
                else if (inStage > BirthTimeoutMilliseconds)
                {
                    Fail("aucun rival ne naît en " + Seconds(inStage), "no rival:", "fight going on", "fight over");
                    Finish();
                }

                break;
            case Stage.FilmSpawn:
                if (!_filmedSpawn || inStage >= FilmWaitMilliseconds)
                {
                    HostResult attack = Send(new HostCommand { Kind = CommandKind.Attack, Ped = _enemy });
                    if (!attack.Ok)
                    {
                        Fail("l'ennemi attaque : refusé (" + HostStatus.Describe(attack.Status) + ")");
                        Finish();
                        break;
                    }

                    SetGenesis(true);
                    Enter(Stage.WaitFight, now);
                }

                break;
            case Stage.WaitReturn:
                if (_encounterStarted != null)
                {
                    bool same = _rival != null && _encounterStarted.RivalId == _rival.Id;
                    string spawned = _runtime.Bridge.LastRivalModel ?? "?";
                    Check(same, "le rival revient (" + Seconds(inStage) + ")" + (same ? string.Empty : " : c'est un autre rival (" + _encounterStarted.RivalId + ")"));
                    Check(_rival != null && string.Equals(spawned, _rival.Appearance.ModelKey, StringComparison.OrdinalIgnoreCase),
                        "il revient avec son modèle de naissance (" + spawned + ")");
                    long back = _runtime.Vendetta.Engine?.Director.Current?.RivalPed.Value ?? 0;
                    _returnRivalPed = back;
                    _fleeSentToReturnedRival = false;
                    _maxReturnedHealth = 0f;
                    _returnBehaviorChecked = false;
                    if (_keptAtBirth)
                    {
                        Check(back == _enemy && _runtime.Bridge.LastRivalWasKept,
                            back == _enemy ? "c'est le même PNJ qu'à sa naissance (" + _enemy + "), même visage"
                                : "ce n'est pas le même PNJ (" + back + " au lieu de " + _enemy + ")", "cannot come back", "no longer has");
                    }

                    Enter(Stage.WaitContact, now);
                }
                else if (inStage > ReturnTimeoutMilliseconds)
                {
                    DirectorDecision? decision = _runtime.Vendetta.Engine?.Director.LastDecision;
                    Fail("le rival ne revient pas en " + Seconds(inStage) + " (dernière décision : "
                        + Gta6Runtime.Gate(decision?.BlockedBy) + ")", "no spawn point", "spawn");
                    Finish();
                }

                break;
            case Stage.WaitContact:
            {
                ActiveEncounter? current = _runtime.Vendetta.Engine?.Director.Current;
                if (current == null)
                {
                    // Ended before the kill (abandoned...): the next stage reports how.
                    Enter(Stage.WaitEnd, now);
                    break;
                }

                PedSnapshot? rival = s.Find(current.RivalPed.Value);
                if (rival != null && rival.IsAlive)
                {
                    _maxReturnedHealth = Math.Max(_maxReturnedHealth, rival.Health);
                }

                bool close = rival != null && rival.Position.DistanceTo(s.Player) <= KillDistance;
                if ((close || inStage > ContactTimeoutMilliseconds) && _filmedReturnAtMs < 0 && rival != null && rival.IsAlive)
                {
                    // His face again, to set beside the one filmed at his birth.
                    _filmedReturnAtMs = Film(current.RivalPed.Value, "à son retour") ? now : now - FilmWaitMilliseconds;
                    break;
                }

                if (_filmedReturnAtMs >= 0 && now - _filmedReturnAtMs < FilmWaitMilliseconds)
                {
                    break;
                }

                if (close || inStage > ContactTimeoutMilliseconds)
                {
                    CheckReturnBehavior();
                    _host.Log("in-game test: the rival is killed " + (rival == null ? "(not seen yet)" : Math.Round(rival.Position.DistanceTo(s.Player)) + " m away"));
                    HostResult kill = Send(new HostCommand { Kind = CommandKind.SetHealth, Ped = current.RivalPed.Value, I0 = 0 });
                    if (!kill.Ok)
                    {
                        Fail("tuer le rival : refusé par le plugin (" + HostStatus.Describe(kill.Status) + ")");
                        Finish();
                        break;
                    }

                    foreach (PedHandle escort in current.Escort)
                    {
                        Send(new HostCommand { Kind = CommandKind.SetHealth, Ped = escort.Value, I0 = 0 }, 0);
                    }

                    Enter(Stage.WaitEnd, now);
                }

                break;
            }

            case Stage.WaitEnd:
                if (_encounterEnded != null)
                {
                    CheckReturnBehavior();
                    EncounterOutcome outcome = _encounterEnded.Report.Outcome;
                    Check(outcome == EncounterOutcome.RivalKilled || outcome == EncounterOutcome.RivalCheatedDeath,
                        "la rencontre se termine (" + Seconds(inStage) + ") : " + outcome
                        + (_encounterEnded.Report.AbandonReason == AbandonReason.None ? string.Empty : " (" + _encounterEnded.Report.AbandonReason + ")"));
                    Check(_host.Subtitles.Count > 0, _host.Subtitles.Count > 0
                        ? "le rival parle dans les sous-titres (" + _host.Subtitles.Count + " réplique" + (_host.Subtitles.Count > 1 ? "s" : string.Empty) + ") : « " + string.Join(" » puis « ", _host.Subtitles) + " »"
                        : "le rival n'a rien dit (ni à son retour, ni en mourant)", "taunt", "subtitle");
                    bool hasBirthNotice = _host.Notifications.Any(n => n.IndexOf("survécu", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool hasIntroNotice = _rival != null && _host.Notifications.Any(n => n.IndexOf(_rival.Name.ToString(), StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf('|') >= 0);
                    Check(hasBirthNotice && hasIntroNotice, hasBirthNotice && hasIntroNotice
                        ? "les notifications en jeu sont affichées (naissance et carte de retour)"
                        : "notifications manquantes (naissance : " + (hasBirthNotice ? "oui" : "non") + ", carte de retour : " + (hasIntroNotice ? "oui" : "non") + ")", "message:");
                    _runtime.Bridge.Push(new GameSaved { SlotKey = Slot });
                    Enter(Stage.WaitSave, now);
                }
                else if (inStage > EndTimeoutMilliseconds)
                {
                    Fail("la rencontre ne se termine pas en " + Seconds(inStage), "fight going on", "encounter");
                    Finish();
                }

                break;
            case Stage.WaitSave:
            {
                if (inStage < SaveDelayMilliseconds)
                {
                    break;
                }

                // Stopping the test's story waits for its pending saves (written off this thread).
                StopRuntime();
                string? problem = CheckSave();
                Check(problem == null, problem == null
                    ? "la sauvegarde est écrite et relue (" + Path.Combine(SaveFolderName, Slot + SaveStore.Extension) + ")"
                    : "sauvegarde : " + problem, "save");
                Finish();
                break;
            }
        }
    }

    /// <summary>The test cannot go on: what is missing is a failure, then the cleanup.</summary>
    public void Abort(string why)
    {
        if (Finished)
        {
            return;
        }

        Fail("test interrompu : " + why);
        Finish();
    }

    /// <summary>The report written to rapport-test.txt (French: it is read by the player).</summary>
    public string Report()
    {
        var text = new StringBuilder();
        text.Append("Test automatique de Vendetta ").Append(VendettaHost.ModVersion).Append("\r\n");
        text.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            .Append(" : ").Append(_steps.Count - Failures).Append('/').Append(_steps.Count).Append(" étapes OK\r\n\r\n");
        foreach (TestStep step in _steps)
        {
            text.Append(step.Ok ? "OK     " : "ÉCHEC  ").Append(step.Text).Append("\r\n");
            foreach (string line in step.Evidence)
            {
                text.Append("         | ").Append(line).Append("\r\n");
            }
        }

        if (Failures > 0)
        {
            text.Append("\r\nDernières lignes du mod pendant le test :\r\n");
            foreach (string line in _host.Lines.Skip(Math.Max(0, _host.Lines.Count - 40)))
            {
                text.Append("  ").Append(line).Append("\r\n");
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The test's balance: everything comes at once, near the player, and the rival always survives his first
    /// fight. A sim day lasts 2 game minutes, so the rival's rest after his wound ends in well under a minute.
    /// </summary>
    private static void Tune(BalanceSettings b)
    {
        b.GameMinutesPerSimDay = 2;
        b.SurvivorChance = 1.0;
        b.SurvivorHealthThreshold = 0.6;
        b.MaxGenesisPerEncounter = 1;
        b.MaxGenesisPerDay = 10;
        b.MaxGenesisPerWindow = 10;
        b.DesireThreshold = 1.0;
        b.ReadinessRampDays = 1.0;
        b.DirectorIntervalSeconds = 3.0;
        b.WarmupMinutes = 0.0;
        b.GlobalCooldownMinutes = 0.0;
        b.MaxEncountersPerHour = 60;
        b.MinSpawnDistance = 35f;
        b.AmbushMaxDistance = 70f;
        b.HuntMinDistance = 40f;
        b.HuntMaxDistance = 80f;
        b.SpawnRetryDelayMinutes = 0.1;
        b.HateDecayPerDay = 0.0;
        b.PowerStruggleChancePerFactionPerDay = 0.0;
        b.MaxNarrativeEventsPerDay = 0;
        b.BaseCheatDeathChance = 0.0;
    }

    /// <summary>
    /// Once the test's story has started: no rival is born before the test's fight, no encounter until the
    /// test's rival is born, and the opening bosses
    /// stay out of the way, so that the rival who comes back is the one the test made.
    /// </summary>
    private void Prepare()
    {
        _prepared = true;
        SetDirector(false);
        SetGenesis(false);
        foreach (Rival rival in _runtime.Vendetta.Engine?.Registry.State.Rivals ?? new List<Rival>())
        {
            rival.AvailableFromDay = int.MaxValue / 2;
        }
    }

    /// <summary>Only the test's fight makes a rival (not one the player picked before the test began).</summary>
    private void SetGenesis(bool enabled)
    {
        VendettaEngine? engine = _runtime.Vendetta.Engine;
        if (engine != null)
        {
            engine.GenesisEnabled = enabled;
        }
    }

    private void SetDirector(bool enabled)
    {
        EncounterDirector? director = _runtime.Vendetta.Engine?.Director;
        if (director != null)
        {
            director.Enabled = enabled;
        }
    }

    private void WaitInGame(WorldSnapshot s, long now)
    {
        bool inGame = s.Has(PlayerFlags.Playing) && !s.Has(PlayerFlags.Loading) && !s.Has(PlayerFlags.ScreenFaded)
            && !s.Has(PlayerFlags.Switching) && !s.Has(PlayerFlags.Dead) && !_runtime.Bridge.IsStoryContentActive;
        if (!inGame)
        {
            _inGameSinceMs = -1;
            return;
        }

        if (_inGameSinceMs < 0)
        {
            _inGameSinceMs = now;
        }

        if (now - _inGameSinceMs < ReadyMilliseconds)
        {
            return;
        }

        _startedMs = now;
        _host.Notify("Vendetta : test automatique en cours (3 à 5 min). Reste à pied, dehors, et ne touche à rien.", 10000);
        HostResult invincible = Send(new HostCommand { Kind = CommandKind.SetInvincible, I0 = 1 });
        if (!invincible.Ok)
        {
            Fail("rendre le perso invincible : refusé par le plugin (" + HostStatus.Describe(invincible.Status) + "), test annulé");
            Finish();
            return;
        }

        _invincible = true;
        Pass("perso invincible pendant le test");

        string? faction = _runtime.Matcher.UnknownEnemyFaction
            ?? _runtime.Data.Factions.Factions.FirstOrDefault(f => f.Kind == RivalKind.Gang && _runtime.Matcher.SpawnModels(f.Id).Count > 0)?.Id;
        IReadOnlyList<string> models = faction == null ? Array.Empty<string>() : _runtime.Matcher.SpawnModels(faction);
        if (models.Count == 0)
        {
            Fail("aucun modèle de gang à faire apparaître (adapterKeys.gta6.spawnModels dans factions.json)");
            Finish();
            return;
        }

        _enemyModel = models[0];
        Vec3 at = _runtime.Bridge.FindSpawnPoint(s.Player, 12f, 20f) ?? new Vec3(s.Player.X + 12f, s.Player.Y, s.Player.Z);
        HostResult spawned = Send(new HostCommand
        {
            Kind = CommandKind.SpawnAmbient,
            Model = ModelKey.Of(_enemyModel),
            Position = at,
            Heading = HeadingTo(at, s.Player),
        }, Gta6Bridge.SpawnTimeoutMilliseconds);
        if (!spawned.Ok || spawned.Ped <= 0)
        {
            Fail("faire apparaître un ennemi (" + _enemyModel + ") : refusé (" + HostStatus.Describe(spawned.Status) + ")");
            Finish();
            return;
        }

        _enemy = spawned.Ped;
        Pass("un ennemi apparaît (" + _enemyModel + ", " + Math.Round(at.DistanceTo(s.Player)) + " m)");
        // His face first, while he stands: the rival will be born from him.
        _filmedSpawn = Film(_enemy, "spawn");
        Enter(Stage.FilmSpawn, now);
    }

    /// <summary>Null when the save of the test's slot exists and holds the rival, dead.</summary>
    private string? CheckSave()
    {
        var store = new SaveStore(_saveDirectory);
        if (!File.Exists(store.PathFor(Slot)))
        {
            return "fichier " + Slot + SaveStore.Extension + " absent";
        }

        StoreLoadResult loaded;
        try
        {
            loaded = store.Load(Slot, new SaveSerializer());
        }
        catch (Exception ex)
        {
            return "relecture impossible (" + ex.Message + ")";
        }

        if (loaded.Status != LoadStatus.Loaded || loaded.File == null)
        {
            return "relecture : " + loaded.Status;
        }

        Rival? saved = _rival == null ? null : loaded.File.World.Rivals.FirstOrDefault(r => r.Id == _rival.Id);
        if (saved == null)
        {
            return "le rival n'est pas dans la sauvegarde";
        }

        return saved.Status == RivalStatus.Dead ? null : "le rival est " + saved.Status + " au lieu de Dead";
    }

    /// <summary>Gives back normal damage and hands the test's peds back to the game.</summary>
    private void Finish()
    {
        if (_invincible)
        {
            HostResult result = Send(new HostCommand { Kind = CommandKind.SetInvincible, I0 = 0 });
            _invincible = !result.Ok;
            if (!result.Ok)
            {
                Fail("rendre au perso ses dégâts normaux : refusé (" + HostStatus.Describe(result.Status) + "), recharge ta partie");
            }
        }

        if (_enemy > 0 && _rival == null)
        {
            Send(new HostCommand { Kind = CommandKind.Delete, Ped = _enemy }, 0);
        }

        // The test's rivals are not the player's: their kept peds go.
        _runtime.Bridge.ReleaseKept();
        StopRuntime();
        if (_startedMs >= 0 && _runtime.Bridge.Snapshot != null)
        {
            _host.Log("in-game test: played in " + Seconds(_runtime.Bridge.Snapshot.RealMilliseconds - _startedMs));
        }

        _stage = Stage.Done;
    }

    private void StopRuntime()
    {
        if (!_stopped)
        {
            _stopped = true;
            _runtime.Stop();
        }
    }

    private void OnEvent(EngineEvent e)
    {
        switch (e)
        {
            case RivalCreated created when _created == null && _stage == Stage.WaitRival:
                _created = created;
                break;
            case EncounterStarted started when _encounterStarted == null && _stage == Stage.WaitReturn:
                _encounterStarted = started;
                break;
            case EncounterEnded ended when _encounterEnded == null && (_stage == Stage.WaitContact || _stage == Stage.WaitEnd):
                _encounterEnded = ended;
                break;
        }
    }

    private void OnCommandSent(HostCommand command)
    {
        if (_stage == Stage.WaitContact && _returnRivalPed > 0 && command.Kind == CommandKind.Flee && command.Ped == _returnRivalPed)
        {
            _fleeSentToReturnedRival = true;
        }
    }

    private void CheckReturnBehavior()
    {
        if (_returnBehaviorChecked)
        {
            return;
        }

        _returnBehaviorChecked = true;
        bool ok = !_fleeSentToReturnedRival && _maxReturnedHealth >= 0.8f;
        Check(ok, ok
            ? "le rival revient en pleine santé (" + Math.Round(_maxReturnedHealth * 100.0) + " %) et attaque sans fuir"
            : "comportement anormal au retour (santé max " + Math.Round(_maxReturnedHealth * 100.0) + " %, fuite ordonnée : " + (_fleeSentToReturnedRival ? "oui" : "non") + ")", "flees", "brought back");
    }

    private void Enter(Stage stage, long now)
    {
        _stage = stage;
        _stageStartMs = now;
    }

    private HostResult Send(HostCommand command, int timeoutMilliseconds = CommandTimeoutMilliseconds) => _host.Send(command, timeoutMilliseconds);

    /// <summary>A close-up of a ped's face (shown on screen, caught by the screen captures); false when refused.</summary>
    private bool Film(long ped, string when)
    {
        HostResult film = Send(new HostCommand { Kind = CommandKind.Film, Ped = ped, I0 = FilmMilliseconds });
        _host.Log("in-game test: close-up of the " + (when == "spawn" ? "enemy's face as he appears" : "rival's face at his return")
            + (film.Ok ? string.Empty : " refused (" + HostStatus.Describe(film.Status) + ")"));
        return film.Ok;
    }

    private void Pass(string text) => Check(true, text);

    private void Fail(string text, params string[] evidence) => Check(false, text, evidence);

    private void Check(bool ok, string text, params string[] evidence)
    {
        var step = new TestStep(ok, text);
        if (!ok)
        {
            foreach (string key in evidence)
            {
                string? line = _host.Lines.LastOrDefault(l => l.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
                if (line != null && !step.Evidence.Contains(line))
                {
                    step.Evidence.Add(line);
                }
            }
        }

        _steps.Add(step);
        _host.Log("in-game test: " + (ok ? "ok: " : "FAIL: ") + text);
    }

    private static string Seconds(long milliseconds) => (milliseconds / 1000) + " s";

    /// <summary>Game heading (degrees, 0 = north, 90 = west) from <paramref name="from"/> towards <paramref name="to"/>.</summary>
    private static float HeadingTo(Vec3 from, Vec3 to)
    {
        double degrees = Math.Atan2(-(to.X - from.X), to.Y - from.Y) * 180.0 / Math.PI;
        return (float)((degrees + 360.0) % 360.0);
    }

    /// <summary>The plugin as the test's runtime sees it: its log lines are marked and kept for the report.</summary>
    private sealed class RecordingHost : IGta6Host
    {
        private readonly IGta6Host _inner;

        public RecordingHost(IGta6Host inner)
        {
            _inner = inner;
        }

        public List<string> Lines { get; } = new List<string>();

        /// <summary>Rivals' lines sent to the subtitles during the test.</summary>
        public List<string> Subtitles { get; } = new List<string>();

        /// <summary>Notifications shown during the test.</summary>
        public List<string> Notifications { get; } = new List<string>();

        public event Action<HostCommand>? CommandSent;

        public bool ShouldStop => _inner.ShouldStop;

        public WorldSnapshot? ReadSnapshot() => _inner.ReadSnapshot();

        public HostResult Send(HostCommand command, int timeoutMilliseconds)
        {
            CommandSent?.Invoke(command);
            return _inner.Send(command, timeoutMilliseconds);
        }

        public void Log(string message)
        {
            Lines.Add(message);
            if (Lines.Count > MaxLogLines)
            {
                Lines.RemoveAt(0);
            }

            _inner.Log(message.StartsWith("in-game test", StringComparison.Ordinal) ? message : "[test] " + message);
        }

        public void Notify(string message, int durationMilliseconds)
        {
            Notifications.Add(message);
            _inner.Notify(message, durationMilliseconds);
        }

        public void Subtitle(string line, int durationMilliseconds)
        {
            Subtitles.Add(line);
            _inner.Subtitle(line, durationMilliseconds);
        }
    }
}

/// <summary>One line of the in-game test's report.</summary>
public sealed class TestStep
{
    public TestStep(bool ok, string text)
    {
        Ok = ok;
        Text = text;
    }

    public bool Ok { get; }

    public string Text { get; }

    /// <summary>Log lines that explain a failure.</summary>
    public List<string> Evidence { get; } = new List<string>();
}

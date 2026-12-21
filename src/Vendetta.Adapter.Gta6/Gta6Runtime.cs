using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// The adapter's own thread: about every 100 ms it takes the plugin's latest snapshot, runs the core
/// (<see cref="VendettaHost"/>) through <see cref="Gta6Bridge"/>, and turns what the core reports into
/// notifications and log lines. It never runs on a ScriptHook VI fiber.
/// </summary>
public sealed class Gta6Runtime
{
    public const int TickMilliseconds = 100;
    public const string GameId = "gta6";

    /// <summary>The save folder is polled this often (real milliseconds).</summary>
    public const long SavePollMilliseconds = 2000;

    /// <summary>A loading screen this soon after a death or an arrest is a respawn, not a load.</summary>
    public const long RespawnGraceMilliseconds = 90000;

    /// <summary>A load moves the player at least this far, or sets the clock back.</summary>
    public const float LoadJumpDistance = 300f;

    private const int MaxConsecutiveErrors = 20;

    private readonly IGta6Host _host;
    private readonly GameData _data;
    private readonly VendettaHost _vendetta;
    private readonly Gta6Bridge _bridge;
    private readonly EventTracker _tracker;
    private readonly FactionMatcher _matcher;
    private readonly SaveSlotWatcher _saves;
    private readonly string? _fixedSlot;
    private bool _started;
    private uint _lastSequence;
    private long _lastSavePoll;
    private bool _loading;
    private bool _storyBeforeLoading;
    private WorldSnapshot? _beforeLoading;
    private long _lastDownMs = long.MinValue / 2;
    private readonly BalanceSettings _balance;
    private bool _readyPending;
    private long _inGameSinceMs = -1;

    /// <summary>"Vendetta prêt" waits until the player has been in control this long (not during the loading screen).</summary>
    public const long ReadyDelayMilliseconds = 3000;

    /// <summary>Loads the data and the config. <paramref name="seed"/>: seed of a new story, null to draw one (the game); the self-test fixes it.</summary>
    public Gta6Runtime(IGta6Host host, string dataDirectory, string saveDirectory, ulong? seed = null)
        : this(host, dataDirectory, saveDirectory, new RuntimeOptions { Seed = seed })
    {
    }

    /// <summary>Loads the data and the config, with the in-game test's changes when <paramref name="options"/> asks.</summary>
    public Gta6Runtime(IGta6Host host, string dataDirectory, string saveDirectory, RuntimeOptions options)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        options ??= new RuntimeOptions();
        ulong? seed = options.Seed;
        _fixedSlot = options.FixedSlot;
        _data = DataLoader.LoadFromDirectory(dataDirectory);
        Config = Gta6Config.Load(dataDirectory);
        if (options.Preset != null)
        {
            Config.Preset = options.Preset;
        }

        BalanceSettings balance = _data.Balance.Resolve(Config.Preset).Clone();
        options.TuneBalance?.Invoke(balance);
        _balance = balance;
        var matcher = new FactionMatcher(_data, Config);
        _matcher = matcher;
        var characters = new CharacterMap(Config, Path.Combine(saveDirectory, CharacterMap.LearnedFileName));
        _tracker = new EventTracker(Config, matcher, characters);
        _bridge = new Gta6Bridge(host, Config, matcher, _tracker, new ClockReader(balance.GameMinutesPerSimDay));
        _saves = new SaveSlotWatcher(_fixedSlot == null ? Config.SavesFolder : string.Empty);
        _vendetta = new VendettaHost(_data, balance, new SaveStore(saveDirectory), GameId, seed.HasValue ? () => seed.Value : (Func<ulong>?)null);
        _vendetta.Options.Language = Config.Language;
        _vendetta.Options.Taunts = Config.Taunts;
        _vendetta.Options.PoliceRival = matcher.SpawnModels("law").Count > 0;
        _host.Log("data loaded: preset " + Config.Preset + ", " + _data.Factions.Factions.Count + " factions, "
            + _data.Taunts.Lines.Count + " taunts (" + Config.Language + "), "
            + (_saves.Enabled ? "game saves watched in " + Config.SavesFolder : "game saves not watched (savesFolder empty)")
            + (matcher.UnknownEnemyFaction != null ? ", unknown enemies counted as " + matcher.UnknownEnemyFaction : string.Empty));
    }

    public Gta6Config Config { get; }

    public Gta6Bridge Bridge => _bridge;

    public VendettaHost Vendetta => _vendetta;

    public bool Started => _started;

    public FactionMatcher Matcher => _matcher;

    public GameData Data => _data;

    /// <summary>True while a fight involving the player is going on.</summary>
    public bool InFight => _tracker.InFight;

    /// <summary>Every event the core reports, as it is presented (the in-game test follows the story with it).</summary>
    public event Action<EngineEvent>? EventSeen;

    /// <summary>
    /// Runs until the plugin stops. Returns 0, or a negative code when the data could not be loaded.
    /// </summary>
    public static int Run(IGta6Host host, string dataDirectory, string saveDirectory)
    {
        if (host == null)
        {
            throw new ArgumentNullException(nameof(host));
        }

        string fullData = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string modFolder = Path.GetDirectoryName(fullData) ?? fullData;
        TraceRecorder? trace = null;
        try
        {
            if (Gta6Config.Load(dataDirectory).RecordTrace)
            {
                trace = new TraceRecorder(modFolder, host.Log);
                host = new TracingHost(host, trace);
            }
        }
        catch (Exception)
        {
            // An unreadable gta6.json is reported by the runtime below.
        }

        try
        {
            return RunRecorded(host, dataDirectory, saveDirectory, modFolder);
        }
        finally
        {
            trace?.Dispose();
        }
    }

    private static int RunRecorded(IGta6Host host, string dataDirectory, string saveDirectory, string modFolder)
    {
        if (InGameTest.TakeFlag(modFolder, host, out bool stopAfter))
        {
            InGameTest.Run(host, dataDirectory, modFolder);
            if (!host.ShouldStop && stopAfter)
            {
                host.Log("in-game test: the mod stays off until the next launch (" + InGameTest.StopAfterLine + ")");
                while (!host.ShouldStop)
                {
                    Thread.Sleep(200);
                }
            }

            if (host.ShouldStop)
            {
                host.Log("stopped");
                return 0;
            }
        }

        Gta6Runtime runtime;
        try
        {
            runtime = new Gta6Runtime(host, dataDirectory, saveDirectory);
        }
        catch (Exception ex)
        {
            host.Log("cannot start: " + ex.Message);
            host.Notify("Vendetta : démarrage impossible (voir shvi.log)", 8000);
            return -1;
        }

        int errors = 0;
        bool abortedByErrors = false;
        while (!host.ShouldStop)
        {
            try
            {
                runtime.Tick();
                errors = 0;
            }
            catch (Exception ex)
            {
                errors++;
                host.Log("error: " + ex);
                if (errors >= MaxConsecutiveErrors)
                {
                    host.Notify("Vendetta s'arrête après trop d'erreurs (voir shvi.log)", 8000);
                    abortedByErrors = true;
                    break;
                }
            }

            Thread.Sleep(TickMilliseconds);
        }

        runtime.Stop();
        return abortedByErrors ? -1 : 0;
    }

    /// <summary>One update: snapshot, saves, core, notifications, then the mod's peds.</summary>
    public void Tick()
    {
        WorldSnapshot? snapshot = _host.ReadSnapshot();
        if (!_started)
        {
            if (snapshot == null || snapshot.Has(PlayerFlags.Loading))
            {
                return;
            }

            _lastSequence = snapshot.Sequence;
            _bridge.Apply(snapshot);
            _saves.Poll();
            _lastSavePoll = snapshot.RealMilliseconds;
            string slot = _fixedSlot ?? _saves.NewestSlot ?? SaveStore.DefaultSlot;
            _vendetta.Start(_bridge, slot);
            _started = true;
            HostResult key = _host.Send(new HostCommand { Kind = CommandKind.SetStatusKey, I0 = (int)Config.StatusKeyCode }, 2000);
            _host.Log(key.Ok ? "status key: " + Config.StatusKey : "status key refused by the plugin (" + HostStatus.Describe(key.Status) + ")");
            _loading = false;
            _storyBeforeLoading = _tracker.StoryActive;
            _beforeLoading = snapshot;
            Present(_vendetta.DrainOutbox());
            int rivals = _vendetta.Engine?.Registry.LivingCount ?? 0;
            int modDay = _bridge.Now.Day + _vendetta.DayOffset;
            _host.Log("clock: " + ClockReader.Describe(snapshot) + ", mod day " + modDay);
            _host.Log("ready: slot " + _vendetta.SlotKey + ", " + rivals + " rivals, day " + modDay
                + (_saves.NewestSlot == null ? string.Empty : " (latest game save: " + _saves.NewestSlot + ")"));
            _readyPending = true;
            return;
        }

        bool fresh = snapshot != null && snapshot.Sequence != _lastSequence;
        if (fresh)
        {
            _lastSequence = snapshot!.Sequence;
            _bridge.Apply(snapshot);
        }

        if (fresh)
        {
            AnnounceReady(snapshot!);
            WatchLoads(snapshot!);
            if ((snapshot!.Keys & HostKeys.Status) != 0)
            {
                ShowStatus();
            }
        }

        long now = _bridge.Now.RealMilliseconds;
        if (now - _lastSavePoll >= SavePollMilliseconds || now < _lastSavePoll)
        {
            _lastSavePoll = now;
            foreach (string slot in _saves.Poll())
            {
                _host.Log("the game saved slot " + slot);
                _bridge.Push(new GameSaved { SlotKey = slot });
            }

            if (_saves.LastError != null)
            {
                _host.Log("saves folder unreadable: " + _saves.LastError);
            }
        }

        _vendetta.Update(_bridge);
        IReadOnlyList<EngineEvent> outbox = _vendetta.DrainOutbox();
        CombatResolved? fight = _bridge.LastFight;
        if (fight != null)
        {
            _bridge.LastFight = null;
            if (!outbox.Any(e => e is RivalCreated))
            {
                _host.Log("no rival: " + ExplainNoRival(fight));
            }
        }

        Present(outbox);
        _bridge.Tend();
        VendettaEngine? engine = _vendetta.Engine;
        if (engine != null)
        {
            _bridge.PruneKept(_vendetta.SlotKey, id => engine.Registry.Find(id)?.IsAlive == true);
        }
    }

    /// <summary>The plugin stops: the encounter is abandoned and pending saves get a moment to finish.</summary>
    public void Stop()
    {
        if (_started)
        {
            _vendetta.Shutdown(_bridge, TimeSpan.FromSeconds(2));
            Present(_vendetta.DrainOutbox());
        }

        _host.Log("stopped");
    }

    /// <summary>
    /// A loading screen that ends far from where it started, or with the clock set back, and not right
    /// after a death or an arrest, is a load: the game does not say which slot, so the newest save is taken.
    /// </summary>
    private void WatchLoads(WorldSnapshot s)
    {
        if (s.Has(PlayerFlags.Dead) || s.Has(PlayerFlags.Arrested))
        {
            _lastDownMs = s.RealMilliseconds;
        }

        bool loading = s.Has(PlayerFlags.Loading);
        if (loading && !_loading)
        {
            _loading = true;
            return;
        }

        if (!loading)
        {
            if (_loading && _beforeLoading != null)
            {
                bool respawn = s.RealMilliseconds - _lastDownMs < RespawnGraceMilliseconds;
                bool moved = s.Player.DistanceTo(_beforeLoading.Player) >= LoadJumpDistance;
                bool bothDated = s.Has(PlayerFlags.HasDate) && _beforeLoading.Has(PlayerFlags.HasDate);
                // Ignore clock rewinds during missions/story content (mission abandon restores the checkpoint clock).
                bool clockBack = !_storyBeforeLoading && bothDated && Compare(s, _beforeLoading) < 0;
                if (!respawn && (moved || clockBack))
                {
                    _saves.Poll();
                    string slot = _fixedSlot ?? _saves.NewestSlot ?? SaveStore.DefaultSlot;
                    _host.Log("game load seen (" + (moved ? "moved" : "clock went back") + "): slot " + slot + " assumed");
                    _bridge.Push(new GameLoaded { SlotKey = slot });
                }
            }

            _loading = false;
            _beforeLoading = s;
            _storyBeforeLoading = _tracker.StoryActive;
        }
    }

    private static int Compare(WorldSnapshot a, WorldSnapshot b)
    {
        long ka = (((((long)a.Year * 13) + a.Month) * 32) + a.DayOfMonth) * 1440L + a.MinuteOfDay;
        long kb = (((((long)b.Year * 13) + b.Month) * 32) + b.DayOfMonth) * 1440L + b.MinuteOfDay;
        return ka.CompareTo(kb);
    }

    private void ShowStatus()
    {
        VendettaEngine? engine = _vendetta.Engine;
        if (engine == null)
        {
            return;
        }

        int modDay = _bridge.Now.Day + _vendetta.DayOffset;
        int rivals = engine.Registry.LivingCount;
        int ready = engine.Registry.Living.Count(r => r.Status == RivalStatus.Active && r.AvailableFromDay <= modDay);
        ActiveEncounter? current = engine.Director.Current;
        string encounter = current != null
            ? "rencontre en cours avec " + Name(current.RivalId)
            : "prochaine rencontre : " + Gate(engine.Director.LastDecision?.BlockedBy);
        string text = "Vendetta : " + rivals + " rivaux (" + ready + " disponibles), jour " + modDay + ", " + encounter
            + (_tracker.StoryActive ? ", histoire en cours" : string.Empty) + (_tracker.Masked ? ", masqué" : string.Empty)
            + ", " + _tracker.Character;
        _host.Notify(text, 8000);
        _host.Log("status: " + text);
        if (_bridge.Snapshot != null)
        {
            _host.Log("clock: " + ClockReader.Describe(_bridge.Snapshot));
        }
    }

    internal static string Gate(DirectorGate? gate)
    {
        switch (gate)
        {
            case null:
                return "pas encore évaluée";
            case DirectorGate.None:
                return "lancée";
            case DirectorGate.Story:
                return "attend la fin de l'histoire";
            case DirectorGate.Warmup:
                return "échauffement";
            case DirectorGate.Cooldown:
                return "pause entre deux rencontres";
            case DirectorGate.HourlyBudget:
                return "assez de rencontres pour cette heure";
            case DirectorGate.Location:
                return "lieu ou déplacement exclu";
            case DirectorGate.SpawnDelay:
            case DirectorGate.NoSpawnPoint:
                return "pas de point d'apparition";
            case DirectorGate.NoCandidate:
                return "aucun rival prêt";
            case DirectorGate.SpawnRefused:
                return "apparition refusée";
            default:
                return gate.Value.ToString();
        }
    }

    /// <summary>Notifies "Vendetta prêt" once the player has been in control for a moment.</summary>
    private void AnnounceReady(WorldSnapshot s)
    {
        if (!_readyPending)
        {
            return;
        }

        bool inGame = s.Has(PlayerFlags.Playing) && !s.Has(PlayerFlags.Loading) && !s.Has(PlayerFlags.ScreenFaded)
            && !s.Has(PlayerFlags.Switching) && !s.Has(PlayerFlags.Dead);
        if (!inGame)
        {
            _inGameSinceMs = -1;
            return;
        }

        if (_inGameSinceMs < 0)
        {
            _inGameSinceMs = s.RealMilliseconds;
        }

        if (s.RealMilliseconds - _inGameSinceMs >= ReadyDelayMilliseconds)
        {
            _readyPending = false;
            _host.Notify(Texts.Ready(_vendetta.SlotKey, _vendetta.Engine?.Registry.LivingCount ?? 0), 10000);
        }
    }

    /// <summary>Why a finished fight made no rival, fighter by fighter, for the log.</summary>
    private string ExplainNoRival(CombatResolved fight)
    {
        if (_bridge.IsStoryContentActive)
        {
            return "mission or scene in progress";
        }

        var reasons = new List<string>();
        bool candidate = false;
        foreach (CombatParticipant p in fight.Participants)
        {
            PedInfo? info = _bridge.Inspect(p.Ped);
            string why;
            if (info == null)
            {
                why = "lost from sight";
            }
            else if (info.IsStoryEntity)
            {
                why = "mission ped";
            }
            else if (info.FactionId == null || _data.Faction(info.FactionId)?.Kind != RivalKind.Gang)
            {
                why = "not from a gang";
            }
            else if (_bridge.IsKeptPed(p.Ped) || (_vendetta.Engine?.Director.IsRivalPed(p.Ped) == true))
            {
                why = "already a rival";
            }
            else if (p.Outcome == CombatOutcome.Dead)
            {
                why = "dead";
            }
            else if (p.HealthRatio >= _balance.SurvivorHealthThreshold)
            {
                why = "not hurt enough (" + (int)Math.Round(p.HealthRatio * 100.0) + "%)";
            }
            else
            {
                why = "candidate";
                candidate = true;
            }

            reasons.Add("ped " + p.Ped.Value + " " + why);
        }

        if (reasons.Count == 0)
        {
            return "no fighter";
        }

        return string.Join(", ", reasons) + (candidate ? "; candidate turned down by the roll or the caps (1 per fight, 3 per day, free slots)" : string.Empty);
    }

    private void Present(IReadOnlyList<EngineEvent> events)
    {
        foreach (EngineEvent e in events)
        {
            EventSeen?.Invoke(e);
            switch (e)
            {
                case RivalCreated created:
                {
                    Rival rival = created.Result.Rival;
                    string faction = _data.Faction(rival.FactionId)?.DisplayName ?? rival.FactionId;
                    _host.Log("rival created: " + rival.Name + " (" + faction + ", rank " + rival.Rank + ", " + created.Result.Path + ")");
                    _bridge.Keep(rival.Id, created.Result.SourcePed, _vendetta.SlotKey);
                    string? text = Texts.RivalCreated(created, faction);
                    if (text != null)
                    {
                        _host.Notify(text, 6000);
                    }

                    break;
                }

                case EncounterStarted started:
                    _host.Log("encounter started: " + Name(started.RivalId) + " (" + started.Kind + ") against " + started.Target);
                    break;

                case EncounterEnded ended:
                {
                    EncounterReport report = ended.Report;
                    _host.Log("encounter ended: " + Name(report.RivalId) + ", " + report.Outcome
                        + (report.AbandonReason == AbandonReason.None ? string.Empty : " (" + report.AbandonReason + ")"));
                    string? text = Texts.EncounterEnded(report, Name(report.RivalId));
                    if (text != null)
                    {
                        _host.Notify(text, 6000);
                    }

                    break;
                }

                case WorldNews news:
                    _host.Log("offscreen: " + news.News.Kind + " (" + news.News.FactionId + ", rival " + news.News.RivalId + ")");
                    break;

                case AbsenceRecap recap:
                    _host.Log("while away: " + recap.News.Count + " news");
                    break;

                case PersistenceNotice notice:
                {
                    _host.Log("save: " + notice.Message);
                    string? text = Texts.Notice(notice, _vendetta.SlotKey);
                    if (text != null)
                    {
                        _host.Notify(text, 6000);
                    }

                    break;
                }
            }
        }
    }

    private string Name(int rivalId) => _vendetta.Engine?.Registry.Find(rivalId)?.Name.ToString() ?? "ton rival";
}

/// <summary>How a runtime differs from the normal mod (the self-test and the in-game test).</summary>
public sealed class RuntimeOptions
{
    /// <summary>Seed of a new story; null draws one.</summary>
    public ulong? Seed { get; set; }

    /// <summary>Changes the balance after the preset is resolved.</summary>
    public Action<BalanceSettings>? TuneBalance { get; set; }

    /// <summary>Plays this slot whatever the game saves: the game's save folder is not watched.</summary>
    public string? FixedSlot { get; set; }

    /// <summary>
    /// Preset of balance.json to play with instead of gta6.json's (null: gta6.json's). The self-test and the
    /// in-game test use "test", whatever the player chose.
    /// </summary>
    public string? Preset { get; set; }
}

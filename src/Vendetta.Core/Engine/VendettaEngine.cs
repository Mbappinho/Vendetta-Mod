using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Encounters;
using Vendetta.Core.Genesis;
using Vendetta.Core.Randomness;
using Vendetta.Core.Simulation;
using Vendetta.Core.World;

namespace Vendetta.Core.Engine;

/// <summary>
/// The core's single entry point. The adapter calls <see cref="Update"/> about every 100 ms:
/// it drains the game events, runs the daily tick when the day changes and lets the director
/// evaluate every <see cref="BalanceSettings.DirectorIntervalSeconds"/> real seconds.
/// Single-threaded: call it from the script thread only.
/// </summary>
public sealed class VendettaEngine
{
    private readonly List<EngineEvent> _outbox = new List<EngineEvent>();
    private bool _sessionStarted;
    private long _lastEvaluation;
    private bool _partialTickPending;
    private bool _partialTickBusted;
    private EncounterReport? _encounterAtDown;
    private EncounterReport? _lastReport;
    private bool _loadRequested;

    public VendettaEngine(GameData data, BalanceSettings balance, WorldState state)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        Balance = balance ?? throw new ArgumentNullException(nameof(balance));
        State = state ?? throw new ArgumentNullException(nameof(state));

        Rng = RngSet.Restore(state.MasterSeed, state.RngStreams);
        Registry = new RivalRegistry(data, balance, state);
        Genesis = new GenesisService(data, balance, Registry, Rng);
        Offscreen = new OffscreenSimulation(data, balance, Registry, Genesis, Rng);
        Desire = new RevengeDesire(data, balance);
        Resolver = new EncounterResolver(data, balance, Registry, Genesis, Rng);
        Cards = new RivalCardBuilder(data);
        Taunts = new TauntDirector(data.Taunts, Rng);
        Director = new EncounterDirector(data, balance, Registry, Desire, Resolver, Cards, Rng) { Taunts = Taunts };
    }

    public GameData Data { get; }

    public BalanceSettings Balance { get; }

    public WorldState State { get; }

    public RngSet Rng { get; }

    public RivalRegistry Registry { get; }

    public GenesisService Genesis { get; }

    public OffscreenSimulation Offscreen { get; }

    public RevengeDesire Desire { get; }

    public EncounterResolver Resolver { get; }

    public RivalCardBuilder Cards { get; }

    public EncounterDirector Director { get; }

    /// <summary>What rivals say. Its <see cref="TauntDirector.Language"/> follows the adapter's setting.</summary>
    public TauntDirector Taunts { get; }

    /// <summary>The "genesis" subsystem of vendetta.ini.</summary>
    public bool GenesisEnabled { get; set; } = true;

    /// <summary>The "simulation" subsystem of vendetta.ini (daily tick and partial tick).</summary>
    public bool SimulationEnabled { get; set; } = true;

    /// <summary>
    /// A new playthrough: fresh state, master seed, and one opening boss per gang (H3).
    /// </summary>
    public static VendettaEngine NewGame(GameData data, BalanceSettings balance, ulong masterSeed, int day, string language = "fr")
    {
        var state = new WorldState { MasterSeed = masterSeed, CurrentDay = day };
        var engine = new VendettaEngine(data, balance, state);
        engine.Genesis.Language = language;
        engine.Taunts.Language = language;
        engine.Cards.Language = language;
        foreach (GenesisResult boss in engine.Genesis.CreateOpeningBosses(day))
        {
            engine._outbox.Add(new RivalCreated(boss) { At = new GameClock(day, 0, 0) });
        }

        return engine;
    }

    /// <summary>Copies the random streams into <see cref="State"/>. Call it before saving.</summary>
    public WorldState CaptureState()
    {
        State.RngStreams = Rng.Capture();
        return State;
    }

    /// <summary>Everything that happened since the previous call, oldest first.</summary>
    public IReadOnlyList<EngineEvent> DrainOutbox()
    {
        var events = _outbox.ToList();
        _outbox.Clear();
        return events;
    }

    public void Update(IGameBridge bridge)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        GameClock now = bridge.Now;
        _lastReport = null;
        _loadRequested = false;
        if (!_sessionStarted)
        {
            StartSession(now);
        }

        foreach (GameEvent e in bridge.DrainEvents())
        {
            Handle(bridge, e);
            if (_loadRequested)
            {
                // Stop updating the old engine immediately so the new save's clock/state never mutates it.
                return;
            }
        }

        if (bridge.WantedLevel > 0)
        {
            State.LastPursuitDay = Math.Max(State.LastPursuitDay, now.Day);
        }

        if (_partialTickPending)
        {
            RunPartialTick(now);
        }

        // Defer the daily tick while an encounter is live so a power struggle or retirement cannot affect the active rival.
        if (now.Day > State.CurrentDay && Director.Current == null)
        {
            if (SimulationEnabled)
            {
                foreach (NarrativeEvent news in Offscreen.AdvanceTo(now.Day))
                {
                    _outbox.Add(new WorldNews(news, false) { At = now });
                }
            }
            else
            {
                State.CurrentDay = now.Day;
            }
        }

        Report(Director.Monitor(bridge, now), now);

        if (now.RealMilliseconds - _lastEvaluation >= Balance.DirectorIntervalSeconds * 1000.0)
        {
            _lastEvaluation = now.RealMilliseconds;
            ActiveEncounter? started = Director.Evaluate(bridge, now);
            if (started != null)
            {
                _outbox.Add(new EncounterStarted(started.RivalId, started.Kind, started.Target) { At = now });
            }
        }
    }

    /// <summary>The script stops: every ped of the mod goes away.</summary>
    public void Shutdown(IGameBridge bridge)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        Report(Director.Abandon(bridge, AbandonReason.Shutdown, bridge.Now), bridge.Now);
    }

    private void StartSession(GameClock now)
    {
        _sessionStarted = true;
        _lastEvaluation = now.RealMilliseconds;
        Director.StartSession(now.RealMilliseconds);
    }

    private void Handle(IGameBridge bridge, GameEvent e)
    {
        switch (e)
        {
            case CombatResolved fight:
                // Genesis first, while the squad is still in the world. The rival's own ped is hidden
                // from it, so a surviving rival is never turned into a second rival; his escort can be.
                if (GenesisEnabled)
                {
                    Func<PedHandle, PedInfo?> inspect = ped => Director.IsRivalPed(ped) ? null : bridge.Inspect(ped);
                    foreach (GenesisResult created in Genesis.OnCombatResolved(fight, inspect, bridge.IsStoryContentActive))
                    {
                        Director.RememberRivalPed(created.SourcePed);
                        _outbox.Add(new RivalCreated(created) { At = fight.At });
                    }
                }

                Report(Director.OnCombatResolved(bridge, fight), fight.At);
                break;

            case PedDied death:
                Report(Director.OnPedDied(bridge, death), death.At);
                break;

            case PlayerDied died:
                PlayerDown(bridge, died.Responsible, false, died.At);
                break;

            case PlayerBusted busted:
                PlayerDown(bridge, busted.Responsible, true, busted.At);
                break;

            case WantedLevelChanged wanted:
                if (wanted.NewLevel > 0)
                {
                    State.LastPursuitDay = Math.Max(State.LastPursuitDay, wanted.At.Day);
                }

                Report(Director.OnWantedLevelChanged(bridge, wanted), wanted.At);
                if (GenesisEnabled && Director.PoliceRivalEnabled)
                {
                    GenesisResult? cop = Genesis.OnWantedLevelChanged(wanted, bridge.ActiveCharacter, bridge.IsPlayerMasked, bridge.IsStoryContentActive);
                    if (cop != null)
                    {
                        _outbox.Add(new RivalCreated(cop) { At = wanted.At });
                    }
                }

                break;

            case StoryContentChanged story when story.Active:
                Report(Director.Abandon(bridge, AbandonReason.StoryContent, story.At), story.At);
                break;

            case CharacterSwitched switched:
                ActiveEncounter? current = Director.Current;
                if (current != null && current.ActiveCharacter != switched.NewCharacter)
                {
                    Report(Director.Abandon(bridge, AbandonReason.CharacterSwitched, switched.At), switched.At);
                }

                break;

            case GameSaved saved:
                _outbox.Add(new SaveRequested(saved.SlotKey) { At = saved.At });
                break;

            case GameLoaded loaded:
                // The host swaps in the state of the loaded slot; the warm-up starts again either way.
                Report(Director.Abandon(bridge, AbandonReason.Shutdown, loaded.At), loaded.At);
                StartSession(loaded.At);
                _outbox.Add(new LoadRequested(loaded.SlotKey) { At = loaded.At });
                _loadRequested = true;
                break;
        }
    }

    private void PlayerDown(IGameBridge bridge, PedHandle responsible, bool busted, GameClock at)
    {
        EncounterReport? report = Director.OnPlayerDown(bridge, responsible, busted, at);
        Report(report, at);
        _encounterAtDown = report ?? _lastReport ?? _encounterAtDown;
        _partialTickPending = true;
        _partialTickBusted |= busted;
    }

    private void RunPartialTick(GameClock now)
    {
        var recap = new AbsenceRecap { At = now, Busted = _partialTickBusted, Encounter = _encounterAtDown };
        if (SimulationEnabled)
        {
            foreach (NarrativeEvent news in Offscreen.PartialTick(now.Day))
            {
                _outbox.Add(new WorldNews(news, true) { At = now });
                if (recap.News.Count < AbsenceRecap.MaxLines)
                {
                    recap.News.Add(news);
                }
            }
        }

        _outbox.Add(recap);
        _partialTickPending = false;
        _partialTickBusted = false;
        _encounterAtDown = null;
    }

    private void Report(EncounterReport? report, GameClock at)
    {
        if (report != null)
        {
            _lastReport = report;
            _outbox.Add(new EncounterEnded(report) { At = at });
        }
    }
}

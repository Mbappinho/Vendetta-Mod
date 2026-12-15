using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;
using Vendetta.Core.World;

namespace Vendetta.Sim;

public sealed class InvariantResult
{
    public InvariantResult(string id, string label)
    {
        Id = id;
        Label = label;
    }

    public string Id { get; }

    public string Label { get; }

    public bool Passed => Failures == 0;

    public int Failures { get; private set; }

    public int? FirstFailDay { get; private set; }

    public string? Detail { get; private set; }

    public void Fail(int day, string detail)
    {
        if (Failures == 0)
        {
            FirstFailDay = day;
            Detail = detail;
        }

        Failures++;
    }
}

/// <summary>
/// The 16 invariants of the design document, checked during one run. INV-09 (determinism)
/// and INV-16 (performance) need several runs and are checked by the program.
/// </summary>
public sealed class InvariantMonitor
{
    public const double MaxDesertMinutes = 90.0;
    public const int MinEligibleForDesert = 3;
    public const int VarietyWindow = 20;
    public const double VarietyShare = 0.4;
    public const int MaxBytes = 1_000_000;
    public const int RoundTripEveryDays = 10;

    /// <summary>INV-02: the median of the balanced runs lies between these bounds (checked by the program)...</summary>
    public const int MinMedianLiving = 10;

    public const int MaxLiving = 21;

    /// <summary>...and no single balanced run ends below this.</summary>
    public const int MinLivingPerRun = 5;

    private readonly BalanceSettings _balance;
    private readonly GameData _data;
    private readonly PlayerProfile _profile;
    private readonly int _days;
    private readonly Dictionary<string, InvariantResult> _results = new Dictionary<string, InvariantResult>(StringComparer.Ordinal);
    private readonly List<long> _starts = new List<long>();
    private readonly List<int> _startRivals = new List<int>();
    private readonly Dictionary<int, int> _genesisPerDay = new Dictionary<int, int>();
    private readonly SaveSerializer _serializer = new SaveSerializer();
    private long? _lastEnd;
    private double _desertMinutes;
    private int _lastRoundTripDay = -1;

    public InvariantMonitor(GameData data, BalanceSettings balance, PlayerProfile profile, int days)
    {
        _data = data;
        _balance = balance;
        _profile = profile;
        _days = days;
        foreach ((string id, string label) in Labels)
        {
            _results[id] = new InvariantResult(id, label);
        }
    }

    public static IReadOnlyList<(string Id, string Label)> Labels { get; } = new[]
    {
        ("INV-01", "Simultaneous active rivals"),
        ("INV-02", "Population at D200, balanced profile (median 10-21, no run under 5)"),
        ("INV-03", "Bounded growth"),
        ("INV-04", "No harassment"),
        ("INV-05", "No desert"),
        ("INV-06", "Zero orphans"),
        ("INV-07", "Story is respected"),
        ("INV-08", "Consistent hierarchy"),
        ("INV-09", "Determinism"),
        ("INV-10", "Save round trip"),
        ("INV-11", "Bounded memory"),
        ("INV-12", "Variety"),
        ("INV-13", "Simultaneous peds"),
        ("INV-14", "Rival cop"),
        ("INV-15", "Traceability"),
        ("INV-16", "Performance"),
    };

    public IReadOnlyCollection<InvariantResult> Results => _results.Values;

    public int RivalsCreated { get; private set; }

    public int EncountersStarted => _starts.Count;

    public List<long> EncounterGapsMs { get; } = new List<long>();

    public InvariantResult this[string id] => _results[id];

    /// <summary>After each engine update: pacing, peds, story.</summary>
    public void AfterUpdate(VendettaEngine engine, SimGameBridge bridge, IReadOnlyList<EngineEvent> events, int day)
    {
        foreach (EngineEvent e in events)
        {
            switch (e)
            {
                case RivalCreated created when created.Result.Path != GenesisPath.OpeningBoss:
                    RivalsCreated++;
                    _genesisPerDay.TryGetValue(e.At.Day, out int today);
                    _genesisPerDay[e.At.Day] = today + 1;
                    if (today + 1 > _balance.MaxGenesisPerDay)
                    {
                        this["INV-03"].Fail(day, (today + 1) + " geneses on day " + e.At.Day);
                    }

                    break;

                case EncounterStarted started:
                    OnStart(started, day);
                    break;

                case EncounterEnded ended:
                    _lastEnd = ended.Report.EndedMilliseconds;
                    if (ended.Report.Orphans != 0)
                    {
                        this["INV-06"].Fail(day, ended.Report.Orphans + " orphans after the encounter with rival " + ended.Report.RivalId);
                    }

                    break;
            }
        }

        int expected = engine.Director.ModPedCount;
        if (bridge.ModPedsInWorld != expected)
        {
            this["INV-06"].Fail(day, bridge.ModPedsInWorld + " mod peds in the world for " + expected + " tracked");
        }
    }

    /// <summary>Once a minute of game time: the "no desert" counter.</summary>
    public void EveryMinute(VendettaEngine engine, SimGameBridge bridge, bool freePlay, int day)
    {
        if (!freePlay || engine.Director.Current != null)
        {
            return;
        }

        int eligible = engine.Director.EligibleCount(bridge.ActiveCharacter, bridge.IsPlayerMasked, day, bridge.WantedLevel);
        if (eligible < MinEligibleForDesert)
        {
            return;
        }

        _desertMinutes += 1.0;
        if (_desertMinutes > MaxDesertMinutes)
        {
            this["INV-05"].Fail(day, "more than " + MaxDesertMinutes + " min of free play without an encounter with " + eligible + " eligible rivals");
            _desertMinutes = 0.0;
        }
    }

    /// <summary>Once per game day: population, hierarchy, memory, police, traceability, save round trip.</summary>
    public void EveryDay(VendettaEngine engine, int day)
    {
        RivalRegistry registry = engine.Registry;
        if (registry.LivingCount > _balance.MaxActiveRivals)
        {
            this["INV-01"].Fail(day, registry.LivingCount + " active rivals");
        }

        foreach (FactionDefinition faction in _data.Factions.Factions)
        {
            int count = registry.CountInFaction(faction.Id);
            if (count > faction.Capacity)
            {
                this["INV-01"].Fail(day, faction.Id + ": " + count + " rivals for " + faction.Capacity + " slots");
            }

            CheckHierarchy(engine, faction, day);
        }

        foreach (Rival rival in registry.Living)
        {
            if (rival.Memory.Count > _balance.MaxMemoryEntries)
            {
                this["INV-11"].Fail(day, "rival " + rival.Id + ": " + rival.Memory.Count + " memories");
            }

            if (!rival.IsOpeningBoss && !rival.KnowsPlayer)
            {
                this["INV-15"].Fail(day, "rival " + rival.Id + " with no memory of the player");
            }
        }

        int cops = registry.Living.Count(r => r.Kind == RivalKind.Police);
        if (cops > 1)
        {
            this["INV-14"].Fail(day, cops + " rival cops");
        }

        if (day - _lastRoundTripDay >= RoundTripEveryDays)
        {
            _lastRoundTripDay = day;
            RoundTrip(engine, day);
        }
    }

    public void Finish(VendettaEngine engine, SimGameBridge bridge, int day)
    {
        if (_profile.Id == PlayerProfile.Balanced.Id && _days >= 200)
        {
            int living = engine.Registry.LivingCount;
            if (living < MinLivingPerRun || living > MaxLiving)
            {
                this["INV-02"].Fail(day, living + " active rivals at D" + day);
            }
        }

        int maxCreated = (int)Math.Ceiling(60.0 * _days / 200.0);
        if (RivalsCreated > maxCreated)
        {
            this["INV-03"].Fail(day, RivalsCreated + " rivals created in " + _days + " days");
        }

        if (bridge.CallsDuringStory > 0)
        {
            this["INV-07"].Fail(day, bridge.CallsDuringStory + " calls during story content");
        }

        if (bridge.MaxModPedsSeen > _balance.MaxModPeds)
        {
            this["INV-13"].Fail(day, bridge.MaxModPedsSeen + " mod peds at the same time");
        }

        for (int i = 0; i + VarietyWindow <= _startRivals.Count; i++)
        {
            IGrouping<int, int> top = _startRivals.Skip(i).Take(VarietyWindow).GroupBy(id => id).OrderByDescending(g => g.Count()).First();
            if (top.Count() > VarietyWindow * VarietyShare)
            {
                string faction = engine.Registry.Find(top.Key)?.FactionId ?? "?";
                this["INV-12"].Fail(day, "one rival (" + faction + ") in " + top.Count() + " encounters out of " + VarietyWindow);
                break;
            }
        }

        string json = Serialize(engine);
        if (json.Length > MaxBytes)
        {
            this["INV-11"].Fail(day, "save of " + json.Length + " bytes");
        }

        RoundTrip(engine, day);
    }

    private void OnStart(EncounterStarted started, int day)
    {
        long t = started.At.RealMilliseconds;
        if (_lastEnd.HasValue)
        {
            long gap = t - _lastEnd.Value;
            EncounterGapsMs.Add(gap);
            if (gap < _balance.GlobalCooldownMinutes * 60_000.0)
            {
                this["INV-04"].Fail(day, "encounter " + (gap / 60_000.0).ToString("0.0") + " min after the previous one");
            }
        }

        int inHour = _starts.Count(s => t - s < 3_600_000) + 1;
        if (inHour > _balance.MaxEncountersPerHour)
        {
            this["INV-04"].Fail(day, inHour + " encounters in 60 min");
        }

        _starts.Add(t);
        _startRivals.Add(started.RivalId);
        _desertMinutes = 0.0;
    }

    private void CheckHierarchy(VendettaEngine engine, FactionDefinition faction, int day)
    {
        RivalRegistry registry = engine.Registry;
        foreach (Rival rival in registry.Living.Where(r => r.FactionId == faction.Id))
        {
            if (rival.Rank < 1 || rival.Rank > faction.Ranks.Count)
            {
                this["INV-08"].Fail(day, "rival " + rival.Id + " at rank " + rival.Rank);
            }
        }

        for (int rank = 1; rank <= faction.Ranks.Count; rank++)
        {
            int count = registry.CountAtRank(faction.Id, rank);
            if (count > faction.RankAt(rank).Slots)
            {
                this["INV-08"].Fail(day, faction.Id + ": " + count + " at rank " + rank);
            }
        }

        if (faction.Kind == RivalKind.Gang && registry.CountAtRank(faction.Id, faction.Ranks.Count) == 0)
        {
            int? since = engine.State.FactionStateFor(faction.Id).BossVacantSinceDay;
            if (since.HasValue && day - since.Value > _balance.BossVacancyDays + 1)
            {
                this["INV-08"].Fail(day, faction.Id + " without a boss for " + (day - since.Value) + " days");
            }
        }
    }

    private void RoundTrip(VendettaEngine engine, int day)
    {
        string first = Serialize(engine);
        LoadResult loaded = _serializer.Deserialize(first);
        if (loaded.Status != LoadStatus.Loaded || loaded.File == null)
        {
            this["INV-10"].Fail(day, "reload failed: " + loaded.Error);
            return;
        }

        string second = _serializer.Serialize(loaded.File);
        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            this["INV-10"].Fail(day, "the JSON changes after a round trip");
        }
    }

    private string Serialize(VendettaEngine engine) => _serializer.Serialize(new SaveFile
    {
        ModVersion = "sim",
        GameId = "sim",
        SlotKey = "sim",
        GameDay = engine.State.CurrentDay,
        World = engine.CaptureState(),
    });
}

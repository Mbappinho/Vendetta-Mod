using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;

namespace Vendetta.Core.Simulation;

/// <summary>
/// The world moves on while the player lives his life: one step per in-game day, in a fixed order
/// (convalescence, forgetting, promotions, power struggles, rumors). Deterministic for a given seed.
/// </summary>
public sealed class OffscreenSimulation
{
    public const int MaxPendingRumors = 10;

    private const int PromotionMemoryWeight = 2;
    private const int RivalryMemoryWeight = 3;
    private const int StruggleDieSides = 6;

    private readonly GameData _data;
    private readonly BalanceSettings _balance;
    private readonly RivalRegistry _registry;
    private readonly GenesisService _genesis;
    private readonly RngSet _rng;

    private int _narrativeToday;

    public OffscreenSimulation(GameData data, BalanceSettings balance, RivalRegistry registry, GenesisService genesis, RngSet rng)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
    }

    private WorldState State => _registry.State;

    private Pcg32 Rng => _rng[RngStream.DailyTick];

    /// <summary>
    /// Runs every day after <see cref="WorldState.CurrentDay"/> up to <paramref name="day"/>.
    /// After a long absence (load, sleep, prison) at most <see cref="BalanceSettings.MaxCatchUpDays"/> days are simulated.
    /// </summary>
    public List<NarrativeEvent> AdvanceTo(int day)
    {
        var events = new List<NarrativeEvent>();
        if (day <= State.CurrentDay)
        {
            return events;
        }

        int maxCatchUp = Math.Max(1, _balance.MaxCatchUpDays);
        int first = Math.Max(State.CurrentDay + 1, day - maxCatchUp + 1);
        for (int d = first; d <= day; d++)
        {
            events.AddRange(Tick(d));
        }

        return events;
    }

    /// <summary>One in-game day. Prefer <see cref="AdvanceTo"/>, which also handles catch-up.</summary>
    public List<NarrativeEvent> Tick(int day)
    {
        var events = new List<NarrativeEvent>();
        _narrativeToday = 0;
        State.CurrentDay = day;

        Convalescence(day);
        Forgetting(day, events);
        foreach (FactionDefinition faction in _data.Factions.Factions)
        {
            if (faction.Kind == RivalKind.Gang)
            {
                GangPromotions(faction, day, events);
            }
            else
            {
                PolicePromotions(faction, day, events);
            }
        }

        foreach (FactionDefinition gang in _data.Gangs)
        {
            PowerStruggle(gang, day, events);
        }

        QueueRumors(events);
        return events;
    }

    /// <summary>
    /// Right after the player dies or is arrested, the world moves on at once (as in Nemesis):
    /// promotions (the rival responsible may go up a rank) and rumors, with their own narrative budget.
    /// No forgetting and no power struggle: those belong to the daily tick.
    /// </summary>
    public List<NarrativeEvent> PartialTick(int day)
    {
        var events = new List<NarrativeEvent>();
        _narrativeToday = 0;
        foreach (FactionDefinition faction in _data.Factions.Factions)
        {
            if (faction.Kind == RivalKind.Gang)
            {
                GangPromotions(faction, day, events);
            }
            else
            {
                PolicePromotions(faction, day, events);
            }
        }

        QueueRumors(events);
        return events;
    }

    private bool NarrativeBudgetLeft => _narrativeToday < _balance.MaxNarrativeEventsPerDay;

    private void Record(List<NarrativeEvent> events, NarrativeEvent e)
    {
        _narrativeToday++;
        events.Add(e);
    }

    private void Convalescence(int day)
    {
        foreach (Rival rival in State.Rivals.Where(r => r.Status == RivalStatus.Wounded && r.AvailableFromDay <= day))
        {
            rival.Status = RivalStatus.Active;
        }
    }

    private void Forgetting(int day, List<NarrativeEvent> events)
    {
        foreach (Rival rival in _registry.Living.ToList())
        {
            if (rival.LastEncounterDay >= day)
            {
                continue;
            }

            double multiplier = 1.0;
            foreach (string traitId in rival.Traits)
            {
                multiplier *= _data.Trait(traitId)?.Effects.HateDecayMultiplier ?? 1.0;
            }

            rival.Hate.Decay(_balance.HateDecayPerDay * multiplier);

            if (NarrativeBudgetLeft && ShouldRetire(rival, day))
            {
                rival.Status = RivalStatus.Retired;
                Record(events, new NarrativeEvent { Day = day, Kind = NarrativeKind.Retirement, FactionId = rival.FactionId, RivalId = rival.Id, NewRank = rival.Rank });
            }
        }
    }

    private bool ShouldRetire(Rival rival, int day)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        if (faction == null)
        {
            return false;
        }

        bool isBoss = faction.Kind == RivalKind.Gang && rival.Rank == faction.Ranks.Count;
        if (isBoss || rival.Hate.Highest >= _balance.RetireHateThreshold
            || day - rival.LastEncounterDay < _balance.RetireAfterDaysWithoutEncounter)
        {
            return false;
        }

        if (_registry.CountInFaction(faction.Id) < _balance.RetireMinFactionShare * faction.Capacity)
        {
            return false;
        }

        if (faction.Kind == RivalKind.Police && State.LastPursuitDay >= 0
            && day - State.LastPursuitDay < _balance.PoliceRetireAfterDaysWithoutPursuit)
        {
            return false;
        }

        return true;
    }

    private void GangPromotions(FactionDefinition gang, int day, List<NarrativeEvent> events)
    {
        int topRank = gang.Ranks.Count;
        FactionState factionState = State.FactionStateFor(gang.Id);
        if (_registry.CountAtRank(gang.Id, topRank) == 0 && !factionState.BossVacantSinceDay.HasValue)
        {
            factionState.BossVacantSinceDay = day;
        }

        int promotions = 0;
        for (int rank = topRank; rank >= 2 && promotions < _balance.MaxPromotionsPerFactionPerDay; rank--)
        {
            RankDefinition definition = gang.RankAt(rank);
            if (_registry.CountAtRank(gang.Id, rank) >= definition.Slots || !NarrativeBudgetLeft)
            {
                continue;
            }

            int threshold = definition.PromoteAt ?? 0;
            Rival? candidate = _registry.AtRank(gang.Id, rank - 1)
                .Where(r => r.Renown >= threshold)
                .OrderByDescending(r => r.Renown)
                .ThenBy(r => r.Id)
                .FirstOrDefault();
            if (candidate == null)
            {
                continue;
            }

            Promote(candidate, rank, day);
            promotions++;
            Record(events, new NarrativeEvent { Day = day, Kind = NarrativeKind.Promotion, FactionId = gang.Id, RivalId = candidate.Id, NewRank = rank });
        }

        if (_registry.CountAtRank(gang.Id, topRank) > 0)
        {
            factionState.BossVacantSinceDay = null;
            return;
        }

        if (day - factionState.BossVacantSinceDay!.Value >= _balance.BossVacancyDays && NarrativeBudgetLeft)
        {
            GenesisResult? boss = _genesis.CreateBoss(gang, day);
            if (boss != null)
            {
                Record(events, new NarrativeEvent { Day = day, Kind = NarrativeKind.NewBoss, FactionId = gang.Id, RivalId = boss.Rival.Id, NewRank = topRank });
            }
        }
    }

    private void PolicePromotions(FactionDefinition police, int day, List<NarrativeEvent> events)
    {
        int promotions = 0;
        foreach (Rival cop in _registry.Living.Where(r => r.FactionId == police.Id).ToList())
        {
            if (promotions >= _balance.MaxPromotionsPerFactionPerDay)
            {
                break;
            }

            int target = 1;
            for (int rank = 2; rank <= police.Ranks.Count; rank++)
            {
                if (cop.EscapeCount >= (police.RankAt(rank).EscapesAt ?? int.MaxValue))
                {
                    target = rank;
                }
            }

            if (target > cop.Rank && NarrativeBudgetLeft && _registry.CountAtRank(police.Id, target) < police.RankAt(target).Slots)
            {
                Promote(cop, target, day);
                promotions++;
                Record(events, new NarrativeEvent { Day = day, Kind = NarrativeKind.Promotion, FactionId = police.Id, RivalId = cop.Id, NewRank = target });
            }
        }
    }

    private void Promote(Rival rival, int rank, int day)
    {
        rival.Rank = rank;
        rival.AddMemory(new MemoryEntry { Day = day, Kind = MemoryKind.Promoted, Detail = "rank:" + rank, Weight = PromotionMemoryWeight }, _balance.MaxMemoryEntries);
    }

    private void PowerStruggle(FactionDefinition gang, int day, List<NarrativeEvent> events)
    {
        if (!NarrativeBudgetLeft || !Rng.Chance(_balance.PowerStruggleChancePerFactionPerDay))
        {
            return;
        }

        // A challenger with a direct superior, both able to fight.
        List<Rival> challengers = _registry.Living
            .Where(r => r.FactionId == gang.Id && r.Status == RivalStatus.Active && r.Rank < gang.Ranks.Count
                && _registry.AtRank(gang.Id, r.Rank + 1).Any(s => s.Status == RivalStatus.Active))
            .OrderBy(r => r.Id)
            .ToList();
        if (challengers.Count == 0)
        {
            return;
        }

        Rival challenger = Rng.Pick(challengers);
        List<Rival> superiors = _registry.AtRank(gang.Id, challenger.Rank + 1)
            .Where(s => s.Status == RivalStatus.Active)
            .OrderBy(r => r.Id)
            .ToList();
        Rival superior = Rng.Pick(superiors);

        double challengerScore = Score(challenger);
        double superiorScore = Score(superior);
        bool challengerWins = challengerScore > superiorScore;
        Rival winner = challengerWins ? challenger : superior;
        Rival loser = challengerWins ? superior : challenger;
        bool loserDies = Rng.Chance(_balance.PowerStruggleLoserDiesChance);

        winner.AddRenown(_balance.PowerStruggleWinnerRenown);
        winner.AddMemory(new MemoryEntry { Day = day, Kind = MemoryKind.RivalryWon, Detail = "rival:" + loser.Id, Weight = RivalryMemoryWeight }, _balance.MaxMemoryEntries);

        if (challengerWins)
        {
            // The challenger takes the superior's place, dead or demoted.
            int superiorRank = superior.Rank;
            superior.Rank = challenger.Rank;
            challenger.Rank = superiorRank;
        }
        else if (!loserDies)
        {
            loser.AddRenown(-_balance.PowerStruggleWinnerRenown);
        }

        if (loserDies)
        {
            loser.Status = RivalStatus.Dead;
        }

        Record(events, new NarrativeEvent
        {
            Day = day,
            Kind = NarrativeKind.PowerStruggle,
            FactionId = gang.Id,
            RivalId = winner.Id,
            OtherRivalId = loser.Id,
            LoserDied = loserDies,
            NewRank = winner.Rank,
        });
    }

    private double Score(Rival rival) =>
        _registry.PowerOf(rival) + (rival.Renown / 100.0) + Rng.NextInt(1, StruggleDieSides + 1);

    private void QueueRumors(List<NarrativeEvent> events)
    {
        foreach (NarrativeEvent e in events)
        {
            var known = new List<int>();
            foreach (int id in new[] { e.RivalId, e.OtherRivalId })
            {
                Rival? rival = id > 0 ? _registry.Find(id) : null;
                if (rival != null && rival.KnowsPlayer)
                {
                    known.Add(id);
                }
            }

            if (known.Count == 0)
            {
                continue;
            }

            State.PendingRumors.Add(new Rumor { Event = e, KnownRivalIds = known });
            while (State.PendingRumors.Count > MaxPendingRumors)
            {
                State.PendingRumors.RemoveAt(0);
            }
        }
    }
}

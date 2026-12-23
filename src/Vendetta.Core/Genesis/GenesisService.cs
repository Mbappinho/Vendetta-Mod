using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;

namespace Vendetta.Core.Genesis;

/// <summary>
/// Turns generic enemies into rivals, following the three paths of the design document
/// (G1 wounded survivor, G2 player killer, G3 police escape) and the opening bosses.
/// </summary>
public sealed class GenesisService
{
    public const string FearOfFireTrait = "fear_fire";
    public const string HatesCarsTrait = "hates_cars";

    private const int WoundedSurvivorMemoryWeight = 3;
    private const int PlayerKillerMemoryWeight = 4;
    private const int PoliceEscapeMemoryWeight = 3;
    private const double FearTraitChance = 0.5;

    private readonly GameData _data;
    private readonly BalanceSettings _balance;
    private readonly RivalRegistry _registry;
    private readonly RngSet _rng;
    private readonly NameGenerator _names;
    private readonly TraitPicker _traits;

    public GenesisService(GameData data, BalanceSettings balance, RivalRegistry registry, RngSet rng)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
        _names = new NameGenerator(data.Names);
        _traits = new TraitPicker(data.Traits);
    }

    /// <summary>Language code used for localized nicknames (fr or en).</summary>
    public string Language { get; set; } = "fr";

    private WorldState State => _registry.State;

    /// <summary>
    /// Gives every gang its opening boss (hypothesis H3): a boss with no memory of the player,
    /// so that the top of the hierarchy exists from the start.
    /// </summary>
    public List<GenesisResult> CreateOpeningBosses(int day)
    {
        var created = new List<GenesisResult>();
        foreach (FactionDefinition gang in _data.Gangs)
        {
            GenesisResult? boss = CreateBoss(gang, day);
            if (boss != null)
            {
                created.Add(boss);
            }
        }

        return created;
    }

    /// <summary>
    /// Brings in a boss with no memory of the player when a gang has none, at the start of a
    /// playthrough or after the boss slot stayed vacant too long. Returns null if the slot is taken.
    /// </summary>
    public GenesisResult? CreateBoss(FactionDefinition gang, int day)
    {
        int bossRank = gang.Ranks.Count;
        if (gang.Kind != RivalKind.Gang || _registry.CountAtRank(gang.Id, bossRank) > 0 || !_registry.HasFreeSlot(gang.Id, bossRank))
        {
            return null;
        }

        Rival boss = NewRival(gang, bossRank, day);
        boss.IsOpeningBoss = true;
        boss.Renown = gang.RankAt(bossRank).PromoteAt ?? 0;
        boss.AvailableFromDay = day;
        boss.LastEncounterDay = day;
        _registry.Add(boss);
        State.FactionStateFor(gang.Id).BossVacantSinceDay = null;
        return new GenesisResult(boss, GenesisPath.OpeningBoss);
    }

    /// <summary>
    /// G1 and G2: looks at a finished fight and promotes at most
    /// <see cref="BalanceSettings.MaxGenesisPerEncounter"/> enemies to rivals.
    /// </summary>
    /// <param name="fight">The fight reported by the adapter.</param>
    /// <param name="inspect">Reads a ped through the bridge.</param>
    /// <param name="storyContentActive">True during missions and cutscenes: nothing is created then.</param>
    public List<GenesisResult> OnCombatResolved(CombatResolved fight, Func<PedHandle, PedInfo?> inspect, bool storyContentActive)
    {
        var created = new List<GenesisResult>();
        if (fight == null || inspect == null || storyContentActive)
        {
            return created;
        }

        int day = fight.At.Day;
        ProtagonistSlot target = fight.PlayerWasMasked ? ProtagonistSlot.Masked : fight.Protagonist;

        foreach (Candidate candidate in Candidates(fight, inspect))
        {
            if (created.Count >= _balance.MaxGenesisPerEncounter || !DailyBudgetLeft(day))
            {
                break;
            }

            FactionDefinition faction = candidate.Faction;
            int? rank = ChooseRank(faction, candidate.Path);
            if (!rank.HasValue)
            {
                continue;
            }

            double chance = candidate.Path == GenesisPath.PlayerKiller ? _balance.PlayerKillerChance : _balance.SurvivorChance;
            chance *= CapacityMultiplier(faction);
            if (chance <= 0.0 || !_rng[RngStream.Genesis].Chance(chance))
            {
                continue;
            }

            Rival rival = NewRival(faction, rank.Value, day);
            rival.Appearance.ModelKey = candidate.Info.ModelKey ?? string.Empty;
            rival.LastEncounterDay = day;
            ApplyFirstGrudge(rival, target);

            if (candidate.Path == GenesisPath.PlayerKiller)
            {
                rival.AddMemory(Memory(day, MemoryKind.KilledPlayer, target, fight, PlayerKillerMemoryWeight), _balance.MaxMemoryEntries);
                rival.AvailableFromDay = day + faction.RankAt(rival.Rank).ReturnCooldownDays;
            }
            else
            {
                rival.AddMemory(Memory(day, MemoryKind.WoundedBy, target, fight, WoundedSurvivorMemoryWeight), _balance.MaxMemoryEntries);
                rival.Status = RivalStatus.Wounded;
                rival.AvailableFromDay = day + _rng[RngStream.Genesis].NextInt(_balance.WoundedDaysMin, _balance.WoundedDaysMax + 1);
            }

            if (candidate.Path == GenesisPath.WoundedSurvivor || candidate.Participant.HealthRatio < _balance.SurvivorHealthThreshold)
            {
                AddScar(rival, candidate.Participant.WorstDamage, day, target, _rng[RngStream.Genesis]);
            }
            _registry.Add(rival);
            CountGenesis(day);
            created.Add(new GenesisResult(rival, candidate.Path, candidate.Participant.Ped));
        }

        return created;
    }

    /// <summary>
    /// G3: the player escaped a pursuit of at least <see cref="BalanceSettings.EscapeMinWantedLevel"/>
    /// stars while no police rival is active.
    /// </summary>
    public GenesisResult? OnWantedLevelChanged(WantedLevelChanged change, ProtagonistSlot protagonist, bool masked, bool storyContentActive)
    {
        if (change == null || storyContentActive || change.NewLevel != 0 || !change.Escaped
            || change.PeakLevel < _balance.EscapeMinWantedLevel)
        {
            return null;
        }

        FactionDefinition? police = _data.Factions.Factions.FirstOrDefault(f => f.Kind == RivalKind.Police);
        int day = change.At.Day;
        if (police == null || !DailyBudgetLeft(day) || _registry.FreeCapacity(police.Id) <= 0
            || !_registry.HasFreeSlot(police.Id, 1))
        {
            return null;
        }

        if (!_rng[RngStream.Genesis].Chance(_balance.EscapeChance))
        {
            return null;
        }

        ProtagonistSlot target = masked ? ProtagonistSlot.Masked : protagonist;
        Rival cop = NewRival(police, 1, day);
        cop.LastEncounterDay = day;
        cop.AvailableFromDay = day + police.RankAt(1).ReturnCooldownDays;
        ApplyFirstGrudge(cop, target);
        cop.AddMemory(
            new MemoryEntry { Day = day, Kind = MemoryKind.PlayerEscaped, Protagonist = target, Detail = "wanted:" + change.PeakLevel, Weight = PoliceEscapeMemoryWeight },
            _balance.MaxMemoryEntries);
        _registry.Add(cop);
        CountGenesis(day);
        return new GenesisResult(cop, GenesisPath.PoliceEscape);
    }

    /// <summary>
    /// Chance multiplier from the room left in a faction: <see cref="BalanceSettings.EmptyFactionMultiplier"/>
    /// when it is empty, <see cref="BalanceSettings.NearlyFullFactionMultiplier"/> with one place left, 0 when full.
    /// A thin gang recruits faster, a crowded one slower: the population settles instead of drifting.
    /// </summary>
    public double CapacityMultiplier(FactionDefinition faction)
    {
        int free = _registry.FreeCapacity(faction.Id);
        if (free <= 0)
        {
            return 0.0;
        }

        int capacity = Math.Max(1, Math.Min(faction.Capacity, _balance.MaxActiveRivals));
        double empty = _balance.EmptyFactionMultiplier;
        if (capacity <= 1 || free >= capacity)
        {
            return empty;
        }

        double nearlyFull = _balance.NearlyFullFactionMultiplier;
        return nearlyFull + ((empty - nearlyFull) * (free - 1) / (capacity - 1));
    }

    private bool DailyBudgetLeft(int day)
    {
        int window = State.RecentGenesisDays.Count(d => d > day - _balance.GenesisWindowDays && d <= day);
        if (window >= _balance.MaxGenesisPerWindow)
        {
            return false;
        }

        if (State.GenesisCountDay != day)
        {
            return true;
        }

        return State.GenesisCountToday < _balance.MaxGenesisPerDay;
    }

    private void CountGenesis(int day)
    {
        if (State.GenesisCountDay != day)
        {
            State.GenesisCountDay = day;
            State.GenesisCountToday = 0;
        }

        State.GenesisCountToday++;
        State.RecentGenesisDays.Add(day);
        State.RecentGenesisDays.RemoveAll(d => d <= day - _balance.GenesisWindowDays);
    }

    private IEnumerable<Candidate> Candidates(CombatResolved fight, Func<PedHandle, PedInfo?> inspect)
    {
        var killers = new List<Candidate>();
        var survivors = new List<Candidate>();
        foreach (CombatParticipant participant in fight.Participants)
        {
            PedInfo? info = inspect(participant.Ped);
            if (info == null || info.IsStoryEntity || string.IsNullOrEmpty(info.FactionId))
            {
                continue;
            }

            FactionDefinition? faction = _data.Faction(info.FactionId!);
            if (faction == null || faction.Kind != RivalKind.Gang)
            {
                continue;
            }

            if (participant.Outcome == CombatOutcome.Dead || !info.IsAlive)
            {
                continue;
            }

            bool isKiller = fight.PlayerDied && !fight.Killer.IsNone && fight.Killer.Equals(participant.Ped);
            if (isKiller)
            {
                killers.Add(new Candidate(participant, info, faction, GenesisPath.PlayerKiller));
            }
            else if (participant.HealthRatio < _balance.SurvivorHealthThreshold)
            {
                survivors.Add(new Candidate(participant, info, faction, GenesisPath.WoundedSurvivor));
            }
        }

        // The killer first, then the most badly wounded survivors.
        return killers.Concat(survivors.OrderBy(c => c.Participant.HealthRatio));
    }

    private int? ChooseRank(FactionDefinition faction, GenesisPath path)
    {
        if (path == GenesisPath.PlayerKiller && faction.Ranks.Count > 2 && _registry.HasFreeSlot(faction.Id, 2))
        {
            return 2;
        }

        if (_registry.HasFreeSlot(faction.Id, 1))
        {
            return 1;
        }

        return null;
    }

    private Rival NewRival(FactionDefinition faction, int rank, int day)
    {
        int traitCount = rank >= 2 ? _balance.TraitsForLieutenantOrAbove : _balance.TraitsForSoldier;
        return new Rival
        {
            Name = _names.Generate(faction.Id, _rng[RngStream.Names], _registry.TakenNames(), Language),
            Kind = faction.Kind,
            FactionId = faction.Id,
            Rank = rank,
            Traits = _traits.Pick(faction.Kind, traitCount, _rng[RngStream.Genesis]),
            Appearance = new Appearance { Seed = (int)(_rng[RngStream.Genesis].NextUInt() & 0x7FFFFFFF) },
            CreatedDay = day,
            Status = RivalStatus.Active,
        };
    }

    private void ApplyFirstGrudge(Rival rival, ProtagonistSlot target)
    {
        double multiplier = 1.0;
        foreach (string traitId in rival.Traits)
        {
            multiplier *= _data.Trait(traitId)?.Effects.HateGainMultiplier ?? 1.0;
        }

        rival.Hate.Add(target, _balance.InitialHate * multiplier);
    }

    /// <summary>
    /// Adds the scar of a serious wound (if the cause leaves one and there is room) and, half of the time,
    /// the matching fear trait. Shared with the encounter resolution, which passes its own stream.
    /// </summary>
    internal void AddScar(Rival rival, DamageCause cause, int day, ProtagonistSlot target, Pcg32 rng)
    {
        ScarCause? scar = ScarFrom(cause);
        if (!scar.HasValue || rival.Scars.Count >= _balance.MaxScars)
        {
            return;
        }

        rival.Scars.Add(new Scar { Day = day, Cause = scar.Value, Protagonist = target });

        string? fear = scar.Value == ScarCause.Burn ? FearOfFireTrait
            : cause == DamageCause.Vehicle ? HatesCarsTrait
            : null;
        if (fear != null && _data.Trait(fear) != null && rng.Chance(FearTraitChance))
        {
            _traits.TryAdd(rival.Traits, fear);
        }
    }

    internal static ScarCause? ScarFrom(DamageCause cause) => cause switch
    {
        DamageCause.Fire => ScarCause.Burn,
        DamageCause.Explosion => ScarCause.Burn,
        DamageCause.Bullet => ScarCause.Bullet,
        DamageCause.Blade => ScarCause.Blade,
        DamageCause.Melee => ScarCause.Impact,
        DamageCause.Vehicle => ScarCause.Impact,
        DamageCause.Fall => ScarCause.Impact,
        _ => null,
    };

    private static MemoryEntry Memory(int day, MemoryKind kind, ProtagonistSlot target, CombatResolved fight, int weight) => new MemoryEntry
    {
        Day = day,
        Kind = kind,
        Protagonist = target,
        Zone = fight.Zone,
        Street = fight.Street,
        Detail = fight.WeaponCategory,
        Weight = weight,
    };

    private sealed class Candidate
    {
        public Candidate(CombatParticipant participant, PedInfo info, FactionDefinition faction, GenesisPath path)
        {
            Participant = participant;
            Info = info;
            Faction = faction;
            Path = path;
        }

        public CombatParticipant Participant { get; }

        public PedInfo Info { get; }

        public FactionDefinition Faction { get; }

        public GenesisPath Path { get; }
    }
}

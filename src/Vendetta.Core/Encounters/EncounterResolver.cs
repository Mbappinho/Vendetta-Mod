using System;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;

namespace Vendetta.Core.Encounters;

/// <summary>
/// What an encounter does to the rival, following the resolution table of the design document.
/// Every method updates the rival in place and returns the outcome it applied.
/// </summary>
public sealed class EncounterResolver
{
    private const int SurvivedDeathWeight = 5;
    private const int KilledPlayerWeight = 5;
    private const int ArrestedPlayerWeight = 4;
    private const int WoundedWeight = 3;
    private const int FledWeight = 3;
    private const int FoughtWeight = 2;
    private const int PlayerEscapedWeight = 2;
    private const int PlayerFledWeight = 1;

    private readonly GameData _data;
    private readonly BalanceSettings _balance;
    private readonly RivalRegistry _registry;
    private readonly GenesisService _genesis;
    private readonly RngSet _rng;

    public EncounterResolver(GameData data, BalanceSettings balance, RivalRegistry registry, GenesisService genesis, RngSet rng)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _genesis = genesis ?? throw new ArgumentNullException(nameof(genesis));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
    }

    private Pcg32 Rng => _rng[RngStream.Resolution];

    /// <summary>
    /// The player killed the rival. Any rival may turn up again once (not after fire or an explosion);
    /// an unkillable rival uses his trait's chance, whatever the cause.
    /// </summary>
    public EncounterOutcome RivalDied(Rival rival, int day, ProtagonistSlot target, DamageCause cause, string? zone, string? weapon, string? street = null)
    {
        Touch(rival, day);
        CountDefeat(rival, day, target);

        TraitEffects? cheat = rival.Traits
            .Select(t => _data.Trait(t)?.Effects)
            .FirstOrDefault(e => e != null && e.CheatDeathChance > 0.0 && rival.CheatDeathUses < e.CheatDeathMaxUses);
        double chance = cheat != null
            ? cheat.CheatDeathChance
            : (rival.CheatDeathUses == 0 && cause != DamageCause.Fire && cause != DamageCause.Explosion ? _balance.BaseCheatDeathChance : 0.0);
        if (chance > 0.0 && Rng.Chance(chance))
        {
            rival.CheatDeathUses++;
            rival.AddRenown(_balance.RenownWhenRivalSurvives);
            AddHate(rival, target, _balance.HateWhenRivalSurvives);
            rival.AddMemory(Memory(day, MemoryKind.SurvivedDeath, target, zone, weapon, SurvivedDeathWeight, street), _balance.MaxMemoryEntries);
            _genesis.AddScar(rival, cause == DamageCause.Unknown ? DamageCause.Bullet : cause, day, target, Rng);
            Convalesce(rival, day);
            return EncounterOutcome.RivalCheatedDeath;
        }

        rival.Status = RivalStatus.Dead;
        return EncounterOutcome.RivalKilled;
    }

    /// <summary>The rival left the fight alive, on his own feet (fled) or still standing (survived).</summary>
    public EncounterOutcome RivalSurvived(Rival rival, int day, ProtagonistSlot target, CombatParticipant participant, string? zone, string? weapon, string? street = null)
    {
        Touch(rival, day);
        bool fled = participant.Outcome == CombatOutcome.Fled;
        if (fled)
        {
            CountDefeat(rival, day, target);
        }

        bool seriouslyWounded = participant.HealthRatio < _balance.SurvivorHealthThreshold;
        MemoryKind kind = fled ? MemoryKind.Fled : (seriouslyWounded ? MemoryKind.WoundedBy : MemoryKind.Fought);
        int weight = fled ? FledWeight : (seriouslyWounded ? WoundedWeight : FoughtWeight);

        rival.AddRenown(_balance.RenownWhenRivalSurvives);
        AddHate(rival, target, _balance.HateWhenRivalSurvives);
        rival.AddMemory(Memory(day, kind, target, zone, weapon, weight, street), _balance.MaxMemoryEntries);
        if (seriouslyWounded)
        {
            _genesis.AddScar(rival, participant.WorstDamage, day, target, Rng);
            Convalesce(rival, day);
        }
        else
        {
            rival.Status = RivalStatus.Active;
            rival.AvailableFromDay = Math.Max(rival.AvailableFromDay, day + Cooldown(rival));
        }

        return fled ? EncounterOutcome.RivalFled : EncounterOutcome.RivalSurvived;
    }

    public EncounterOutcome RivalKilledPlayer(Rival rival, int day, ProtagonistSlot target, string? zone, string? weapon, string? street = null)
    {
        Touch(rival, day);
        rival.AddRenown(_balance.RenownWhenRivalKillsPlayer);
        AddHate(rival, target, _balance.HateWhenRivalKillsPlayer);
        rival.AddMemory(Memory(day, MemoryKind.KilledPlayer, target, zone, weapon, KilledPlayerWeight, street), _balance.MaxMemoryEntries);
        return EncounterOutcome.RivalKilledPlayer;
    }

    public EncounterOutcome RivalArrestedPlayer(Rival rival, int day, ProtagonistSlot target)
    {
        Touch(rival, day);
        rival.AddRenown(_balance.RenownPerArrest);
        rival.AddMemory(Memory(day, MemoryKind.ArrestedPlayer, target, null, null, ArrestedPlayerWeight), _balance.MaxMemoryEntries);
        return EncounterOutcome.RivalArrestedPlayer;
    }

    /// <summary>The player shook off a pursuit led by the police rival: one more escape toward the next rank.</summary>
    public EncounterOutcome PlayerEscaped(Rival rival, int day, ProtagonistSlot target, int peakWantedLevel)
    {
        Touch(rival, day);
        rival.EscapeCount++;
        rival.AddRenown(_balance.RenownPerEscape);
        AddHate(rival, target, _balance.HatePerEscape);
        rival.AddMemory(Memory(day, MemoryKind.PlayerEscaped, target, null, "wanted:" + peakWantedLevel, PlayerEscapedWeight), _balance.MaxMemoryEntries);
        return EncounterOutcome.PlayerEscaped;
    }

    /// <summary>The player ran away after the fight had started.</summary>
    public EncounterOutcome PlayerFled(Rival rival, int day, ProtagonistSlot target)
    {
        Touch(rival, day);
        rival.AddRenown(_balance.RenownWhenPlayerFlees);
        AddHate(rival, target, _balance.HateWhenPlayerFlees);
        rival.AddMemory(Memory(day, MemoryKind.Fought, target, null, "player_fled", PlayerFledWeight), _balance.MaxMemoryEntries);
        return EncounterOutcome.PlayerFled;
    }

    /// <summary>
    /// Cancelled encounter: the rival neither gains nor loses anything and goes back
    /// to the queue with half of his rank's cooldown.
    /// </summary>
    public EncounterOutcome Abandoned(Rival rival, int day)
    {
        if (rival.Status == RivalStatus.Active)
        {
            int cooldown = Cooldown(rival);
            rival.AvailableFromDay = Math.Max(rival.AvailableFromDay, day + ((cooldown + 1) / 2));
        }

        return EncounterOutcome.Abandoned;
    }

    /// <summary>Reveals one trait the player had not seen yet, if any.</summary>
    public string? RevealTrait(Rival rival)
    {
        var hidden = rival.Traits.Where(t => !rival.RevealedTraits.Contains(t)).ToList();
        if (hidden.Count == 0)
        {
            return null;
        }

        string trait = Rng.Pick(hidden);
        rival.RevealedTraits.Add(trait);
        return trait;
    }

    private void Touch(Rival rival, int day)
    {
        rival.LastEncounterDay = Math.Max(rival.LastEncounterDay, day);
    }

    private void Convalesce(Rival rival, int day)
    {
        rival.Status = RivalStatus.Wounded;
        int days = Rng.NextInt(_balance.WoundedDaysMin, _balance.WoundedDaysMax + 1);
        rival.AvailableFromDay = Math.Max(rival.AvailableFromDay, day + Math.Max(1, days));
    }

    /// <summary>A lieutenant beaten by the player opens the way to the boss and draws the boss's grudge.</summary>
    private void CountDefeat(Rival rival, int day, ProtagonistSlot target)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        if (faction == null || faction.Kind != RivalKind.Gang || faction.Ranks.Count < 2 || rival.Rank != faction.Ranks.Count - 1)
        {
            return;
        }

        _registry.State.FactionStateFor(faction.Id).LieutenantsDefeated++;
        Rival? boss = _registry.AtRank(faction.Id, faction.Ranks.Count).FirstOrDefault();
        if (boss != null)
        {
            AddHate(boss, target, _balance.InitialHate);
            boss.AddMemory(Memory(day, MemoryKind.Fought, target, null, "lieutenant:" + rival.Id, WoundedWeight), _balance.MaxMemoryEntries);
        }
    }

    private int Cooldown(Rival rival)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        return faction != null && rival.Rank >= 1 && rival.Rank <= faction.Ranks.Count
            ? faction.RankAt(rival.Rank).ReturnCooldownDays
            : 1;
    }

    private void AddHate(Rival rival, ProtagonistSlot target, double amount)
    {
        double multiplier = 1.0;
        foreach (string traitId in rival.Traits)
        {
            multiplier *= _data.Trait(traitId)?.Effects.HateGainMultiplier ?? 1.0;
        }

        rival.Hate.Add(target, amount * multiplier);
    }

    private static MemoryEntry Memory(int day, MemoryKind kind, ProtagonistSlot target, string? zone, string? detail, int weight, string? street = null) =>
        new MemoryEntry { Day = day, Kind = kind, Protagonist = target, Zone = zone, Street = street, Detail = detail, Weight = weight };
}

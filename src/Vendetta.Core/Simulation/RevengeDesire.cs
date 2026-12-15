using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.World;

namespace Vendetta.Core.Simulation;

/// <summary>A rival who wants to come back for a given protagonist, and how badly.</summary>
public sealed class RevengeCandidate
{
    public RevengeCandidate(Rival rival, double desire, bool targetsOtherProtagonist)
    {
        Rival = rival;
        Desire = desire;
        TargetsOtherProtagonist = targetsOtherProtagonist;
    }

    public Rival Rival { get; }

    public double Desire { get; }

    /// <summary>True when a vindictive rival goes after the protagonist who never fought him.</summary>
    public bool TargetsOtherProtagonist { get; }
}

/// <summary>
/// Desire = hate × trait multiplier × readiness. Readiness is 0 during the rank's return cooldown,
/// then grows linearly to 1 over <see cref="BalanceSettings.ReadinessRampDays"/> days.
/// </summary>
public sealed class RevengeDesire
{
    private const double OtherProtagonistWeight = 0.5;

    private readonly GameData _data;
    private readonly BalanceSettings _balance;

    public RevengeDesire(GameData data, BalanceSettings balance)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
    }

    public double Readiness(Rival rival, int day)
    {
        if (rival.Status != RivalStatus.Active || day < rival.AvailableFromDay)
        {
            return 0.0;
        }

        FactionDefinition? faction = _data.Faction(rival.FactionId);
        int cooldown = faction != null && rival.Rank >= 1 && rival.Rank <= faction.Ranks.Count
            ? faction.RankAt(rival.Rank).ReturnCooldownDays
            : 1;
        int since = day - rival.LastEncounterDay;
        if (since < cooldown)
        {
            return 0.0;
        }

        double ramp = Math.Max(1.0, _balance.ReadinessRampDays);
        return Math.Min(1.0, (since - cooldown + 1) / ramp);
    }

    /// <summary>Desire of a rival to come back for <paramref name="target"/> on <paramref name="day"/>.</summary>
    public RevengeCandidate? Evaluate(Rival rival, ProtagonistSlot target, int day)
    {
        double readiness = Readiness(rival, day);
        if (readiness <= 0.0)
        {
            return null;
        }

        double multiplier = 1.0;
        bool vindictive = false;
        foreach (string traitId in rival.Traits)
        {
            TraitEffects? effects = _data.Trait(traitId)?.Effects;
            if (effects == null)
            {
                continue;
            }

            multiplier *= effects.DesireMultiplier;
            vindictive |= effects.CanTargetOtherProtagonist;
        }

        double direct = rival.Hate.Get(target);
        double indirect = 0.0;
        if (vindictive && target != ProtagonistSlot.Masked)
        {
            ProtagonistSlot other = target == ProtagonistSlot.P1 ? ProtagonistSlot.P2 : ProtagonistSlot.P1;
            indirect = rival.Hate.Get(other) * OtherProtagonistWeight;
        }

        double hate = Math.Max(direct, indirect);
        double desire = hate * multiplier * readiness;
        return desire > 0.0 ? new RevengeCandidate(rival, desire, indirect > direct) : null;
    }

    /// <summary>
    /// Rivals whose desire reaches the threshold for the active protagonist, strongest first, ties by id.
    /// When the player is masked, only grudges against the masked player count.
    /// </summary>
    public List<RevengeCandidate> Queue(IEnumerable<Rival> rivals, ProtagonistSlot activeCharacter, bool masked, int day)
    {
        ProtagonistSlot target = masked ? ProtagonistSlot.Masked : activeCharacter;
        return rivals
            .Select(r => Evaluate(r, target, day))
            .Where(c => c != null && c.Desire >= _balance.DesireThreshold)
            .Select(c => c!)
            .OrderByDescending(c => c.Desire)
            .ThenBy(c => c.Rival.Id)
            .ToList();
    }
}

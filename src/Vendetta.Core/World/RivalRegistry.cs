using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Model;

namespace Vendetta.Core.World;

/// <summary>Reads and adds rivals while enforcing the caps of the design document.</summary>
public sealed class RivalRegistry
{
    private readonly GameData _data;
    private readonly BalanceSettings _balance;

    public RivalRegistry(GameData data, BalanceSettings balance, WorldState state)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        State = state ?? throw new ArgumentNullException(nameof(state));
    }

    public WorldState State { get; }

    /// <summary>Rivals still in the game (active or wounded), in creation order.</summary>
    public IEnumerable<Rival> Living => State.Rivals.Where(r => r.IsAlive);

    public int LivingCount => State.Rivals.Count(r => r.IsAlive);

    public Rival? Find(int id) => State.Rivals.FirstOrDefault(r => r.Id == id);

    public int CountInFaction(string factionId) =>
        State.Rivals.Count(r => r.IsAlive && string.Equals(r.FactionId, factionId, StringComparison.Ordinal));

    public int CountAtRank(string factionId, int rank) =>
        State.Rivals.Count(r => r.IsAlive && r.Rank == rank && string.Equals(r.FactionId, factionId, StringComparison.Ordinal));

    public IEnumerable<Rival> AtRank(string factionId, int rank) =>
        State.Rivals.Where(r => r.IsAlive && r.Rank == rank && string.Equals(r.FactionId, factionId, StringComparison.Ordinal));

    public bool HasFreeSlot(string factionId, int rank)
    {
        FactionDefinition? faction = _data.Faction(factionId);
        if (faction == null || rank < 1 || rank > faction.Ranks.Count)
        {
            return false;
        }

        return CountAtRank(factionId, rank) < faction.RankAt(rank).Slots
            && CountInFaction(factionId) < faction.Capacity
            && LivingCount < _balance.MaxActiveRivals;
    }

    /// <summary>Free places left in a faction, also bounded by the global cap.</summary>
    public int FreeCapacity(string factionId)
    {
        FactionDefinition? faction = _data.Faction(factionId);
        if (faction == null)
        {
            return 0;
        }

        int inFaction = faction.Capacity - CountInFaction(factionId);
        int global = _balance.MaxActiveRivals - LivingCount;
        return Math.Max(0, Math.Min(inFaction, global));
    }

    /// <summary>Name keys of living rivals, to keep names unique.</summary>
    public HashSet<string> TakenNames() => new HashSet<string>(Living.Select(r => r.Name.Key), StringComparer.Ordinal);

    /// <summary>Gives the rival the next id and adds it. Caps must be checked by the caller.</summary>
    public Rival Add(Rival rival)
    {
        if (rival == null)
        {
            throw new ArgumentNullException(nameof(rival));
        }

        rival.Id = State.NextRivalId++;
        State.Rivals.Add(rival);
        return rival;
    }

    /// <summary>Combat strength from 1 to 20: rank base, trait bonuses and one point per scar.</summary>
    public int PowerOf(Rival rival)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        int power = faction != null && rival.Rank >= 1 && rival.Rank <= faction.Ranks.Count
            ? faction.RankAt(rival.Rank).BasePower
            : 1;
        foreach (string traitId in rival.Traits)
        {
            power += _data.Trait(traitId)?.Effects.PowerBonus ?? 0;
        }

        power += rival.Scars.Count;
        return Math.Max(1, Math.Min(20, power));
    }
}

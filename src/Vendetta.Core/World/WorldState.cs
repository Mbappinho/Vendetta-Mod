using System;
using System.Collections.Generic;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Core.World;

/// <summary>Per-faction bookkeeping that is not part of any rival.</summary>
public sealed class FactionState
{
    /// <summary>Day the boss slot became vacant, or null while a boss holds it.</summary>
    public int? BossVacantSinceDay { get; set; }

    /// <summary>Lieutenants the player defeated (killed or put to flight). The boss only shows up after one.</summary>
    public int LieutenantsDefeated { get; set; }
}

/// <summary>What the encounter director keeps between sessions.</summary>
public sealed class DirectorMemory
{
    public const int MaxRecent = 20;

    /// <summary>Rival of the last encounter, or 0.</summary>
    public int LastRivalId { get; set; }

    /// <summary>Rivals of the latest encounters, oldest first, at most <see cref="MaxRecent"/>.</summary>
    public List<int> RecentRivalIds { get; set; } = new List<int>();

    public int EncountersStarted { get; set; }

    /// <summary>Ids of the latest taunts said, oldest first: a line does not come back while it is here.</summary>
    public List<string> RecentTauntIds { get; set; } = new List<string>();

    /// <summary>Adds a taunt said and keeps the <paramref name="gap"/> latest.</summary>
    public void RememberTaunt(string id, int gap)
    {
        RecentTauntIds.Add(id);
        while (RecentTauntIds.Count > gap)
        {
            RecentTauntIds.RemoveAt(0);
        }
    }

    public void Remember(int rivalId)
    {
        LastRivalId = rivalId;
        EncountersStarted++;
        RecentRivalIds.Add(rivalId);
        while (RecentRivalIds.Count > MaxRecent)
        {
            RecentRivalIds.RemoveAt(0);
        }
    }
}

/// <summary>
/// Everything Vendetta remembers about one playthrough. This is what the mod saves,
/// in its own file, never inside the game's save.
/// </summary>
public sealed class WorldState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public ulong MasterSeed { get; set; }

    public SortedDictionary<string, RngStreamState> RngStreams { get; set; } = new SortedDictionary<string, RngStreamState>(StringComparer.Ordinal);

    /// <summary>Last in-game day the daily tick processed.</summary>
    public int CurrentDay { get; set; }

    public int NextRivalId { get; set; } = 1;

    public List<Rival> Rivals { get; set; } = new List<Rival>();

    public SortedDictionary<string, FactionState> Factions { get; set; } = new SortedDictionary<string, FactionState>(StringComparer.Ordinal);

    /// <summary>Day counted by <see cref="GenesisCountToday"/>.</summary>
    public int GenesisCountDay { get; set; } = -1;

    public int GenesisCountToday { get; set; }

    /// <summary>Days of the births inside the current genesis window, oldest first.</summary>
    public List<int> RecentGenesisDays { get; set; } = new List<int>();

    /// <summary>Last day the player had a wanted level, or -1. Keeps a police rival from retiring.</summary>
    public int LastPursuitDay { get; set; } = -1;

    /// <summary>Off-screen news the player may hear about, oldest first. Shown by the adapter when safe.</summary>
    public List<Rumor> PendingRumors { get; set; } = new List<Rumor>();

    public DirectorMemory Director { get; set; } = new DirectorMemory();

    public FactionState FactionStateFor(string factionId)
    {
        if (!Factions.TryGetValue(factionId, out FactionState? state))
        {
            state = new FactionState();
            Factions[factionId] = state;
        }

        return state;
    }
}

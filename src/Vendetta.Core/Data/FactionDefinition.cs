using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Model;

namespace Vendetta.Core.Data;

public sealed class RankDefinition
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Slots { get; set; }

    /// <summary>Gang ranks: renown needed to be promoted into this rank.</summary>
    public int? PromoteAt { get; set; }

    /// <summary>Police ranks: escapes needed to reach this rank.</summary>
    public int? EscapesAt { get; set; }

    /// <summary>In-game days between two returns of a rival of this rank.</summary>
    public int ReturnCooldownDays { get; set; } = 2;

    /// <summary>Escort size, inclusive bounds.</summary>
    public int EscortMin { get; set; }

    public int EscortMax { get; set; }

    public bool WithVehicle { get; set; }

    /// <summary>Base combat strength before traits and scars.</summary>
    public int BasePower { get; set; } = 5;
}

public sealed class FactionDefinition
{
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public RivalKind Kind { get; set; }

    public string? Flavor { get; set; }

    public List<string> Zones { get; set; } = new List<string>();

    /// <summary>Ranks from lowest (index 0, rank 1) to highest.</summary>
    public List<RankDefinition> Ranks { get; set; } = new List<RankDefinition>();

    public List<string> PreferredWeapons { get; set; } = new List<string>();

    public List<string> PreferredVehicles { get; set; } = new List<string>();

    /// <summary>Police factions: how many rivals may be active at once.</summary>
    public int? MaxActive { get; set; }

    /// <summary>Per-adapter recognition keys, opaque to the core (null = not known yet).</summary>
    public Dictionary<string, JToken?> AdapterKeys { get; set; } = new Dictionary<string, JToken?>();

    /// <summary>Sum of the slots of every rank.</summary>
    public int Capacity
    {
        get
        {
            int total = 0;
            foreach (RankDefinition rank in Ranks)
            {
                total += rank.Slots;
            }

            return MaxActive.HasValue && MaxActive.Value < total ? MaxActive.Value : total;
        }
    }

    /// <summary>The rank definition for a 1-based rank number.</summary>
    public RankDefinition RankAt(int rank) => Ranks[rank - 1];
}

public sealed class FactionFile
{
    public int SchemaVersion { get; set; }

    public List<FactionDefinition> Factions { get; set; } = new List<FactionDefinition>();
}

using System.Collections.Generic;

namespace Vendetta.Core.Data;

/// <summary>Fictional name pools. Any resemblance to real people is unintended.</summary>
public sealed class NamePool
{
    public List<string> First { get; set; } = new List<string>();

    public List<string> Last { get; set; } = new List<string>();

    public List<string> Nicknames { get; set; } = new List<string>();
}

public sealed class NameFile
{
    public int SchemaVersion { get; set; }

    /// <summary>Pools by faction id. The "default" pool serves factions without their own.</summary>
    public Dictionary<string, NamePool> Pools { get; set; } = new Dictionary<string, NamePool>();

    public const string DefaultPool = "default";

    public NamePool? PoolFor(string factionId)
    {
        if (Pools.TryGetValue(factionId, out NamePool? pool))
        {
            return pool;
        }

        return Pools.TryGetValue(DefaultPool, out NamePool? fallback) ? fallback : null;
    }
}

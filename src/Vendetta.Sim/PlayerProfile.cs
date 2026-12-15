using System.Collections.Generic;

namespace Vendetta.Sim;

/// <summary>
/// How a simulated player plays. The numbers come from the design document (H11) and will be
/// corrected with real measurements once an adapter runs.
/// </summary>
public sealed class PlayerProfile
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>Fights with a gang per real hour of free play (outside rival encounters).</summary>
    public double GangFightsPerHour { get; init; }

    /// <summary>Share of enemies killed; the others flee or survive.</summary>
    public double KillShare { get; init; }

    /// <summary>Chance that the player dies in a fight.</summary>
    public double PlayerDeathChance { get; init; }

    /// <summary>Pursuits of 3 stars or more per real hour.</summary>
    public double Wanted3PerHour { get; init; }

    /// <summary>Pursuits of 2 stars per real hour.</summary>
    public double Wanted2PerHour { get; init; } = 0.5;

    public double EscapeChance { get; init; }

    /// <summary>Share of the time spent in missions and cutscenes.</summary>
    public double StoryShare { get; init; }

    /// <summary>Share of the time played with the first protagonist.</summary>
    public double P1Share { get; init; }

    /// <summary>Chance of running away when a rival shows up.</summary>
    public double FleeChance { get; init; }

    /// <summary>Share of free play spent with a mask on.</summary>
    public double MaskShare { get; init; } = 0.1;

    public static readonly PlayerProfile Aggressive = new PlayerProfile
    {
        Id = "aggressive",
        Name = "Aggressive",
        GangFightsPerHour = 3.0,
        KillShare = 0.9,
        PlayerDeathChance = 0.08,
        Wanted3PerHour = 1.0,
        EscapeChance = 0.5,
        StoryShare = 0.3,
        P1Share = 0.6,
        FleeChance = 0.05,
    };

    public static readonly PlayerProfile Balanced = new PlayerProfile
    {
        Id = "balanced",
        Name = "Balanced",
        GangFightsPerHour = 1.5,
        KillShare = 0.7,
        PlayerDeathChance = 0.05,
        Wanted3PerHour = 0.5,
        EscapeChance = 0.6,
        StoryShare = 0.4,
        P1Share = 0.5,
        FleeChance = 0.1,
    };

    public static readonly PlayerProfile Fleeing = new PlayerProfile
    {
        Id = "fleeing",
        Name = "Runner",
        GangFightsPerHour = 0.8,
        KillShare = 0.4,
        PlayerDeathChance = 0.03,
        Wanted3PerHour = 1.5,
        EscapeChance = 0.85,
        StoryShare = 0.3,
        P1Share = 0.7,
        FleeChance = 0.35,
    };

    public static IReadOnlyList<PlayerProfile> All { get; } = new[] { Aggressive, Balanced, Fleeing };
}

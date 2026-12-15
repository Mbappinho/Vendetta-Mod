using System.Collections.Generic;

namespace Vendetta.Core.World;

public enum NarrativeKind
{
    Promotion,
    PowerStruggle,
    Retirement,
    NewBoss,
}

/// <summary>Something that happened off-screen, for the chronicle and the rumors.</summary>
public sealed class NarrativeEvent
{
    public int Day { get; set; }

    public NarrativeKind Kind { get; set; }

    public string FactionId { get; set; } = string.Empty;

    /// <summary>Main rival (promoted, winner, retired, new boss).</summary>
    public int RivalId { get; set; }

    /// <summary>Other rival involved (loser of a power struggle), or 0.</summary>
    public int OtherRivalId { get; set; }

    /// <summary>Power struggles: true if the loser died, false if demoted.</summary>
    public bool LoserDied { get; set; }

    /// <summary>Rank reached by the main rival after the event.</summary>
    public int NewRank { get; set; }
}

/// <summary>A narrative event the player can hear about, because he knows a rival involved.</summary>
public sealed class Rumor
{
    public NarrativeEvent Event { get; set; } = new NarrativeEvent();

    public List<int> KnownRivalIds { get; set; } = new List<int>();
}

namespace Vendetta.Core.Model;

/// <summary>One dated memory of a rival. Weight goes from 1 (minor) to 5 (life-changing).</summary>
public sealed class MemoryEntry
{
    public int Day { get; set; }

    public MemoryKind Kind { get; set; }

    /// <summary>The protagonist involved, or null for events without the player (promotion, duel).</summary>
    public ProtagonistSlot? Protagonist { get; set; }

    /// <summary>Zone identifier from factions.json, if known.</summary>
    public string? Zone { get; set; }

    /// <summary>Street name where it happened, if the adapter can read it (fills {rue} in taunts).</summary>
    public string? Street { get; set; }

    /// <summary>Free detail for taunts: weapon category, vehicle category, rival id...</summary>
    public string? Detail { get; set; }

    public int Weight { get; set; } = 1;

    public MemoryEntry Clone() => (MemoryEntry)MemberwiseClone();
}

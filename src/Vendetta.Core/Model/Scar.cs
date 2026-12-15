namespace Vendetta.Core.Model;

/// <summary>A lasting injury. The adapter may show it; the journal and taunts always mention it.</summary>
public sealed class Scar
{
    public int Day { get; set; }

    public ScarCause Cause { get; set; }

    /// <summary>Body zone if the adapter reported one (face, leg, arm...).</summary>
    public string? BodyZone { get; set; }

    public ProtagonistSlot? Protagonist { get; set; }
}

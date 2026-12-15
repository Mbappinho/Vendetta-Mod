namespace Vendetta.Core.Model;

/// <summary>
/// Who a rival holds a grudge against.
/// the adapter maps P1 and P2 to the game's protagonists. <see cref="Masked"/> is the
/// unidentified player who fought with a mask on (differentiator D3).
/// </summary>
public enum ProtagonistSlot
{
    P1 = 0,
    P2 = 1,
    Masked = 2,
}

public enum RivalKind
{
    Gang,
    Police,
}

public enum RivalStatus
{
    Active,
    Wounded,
    Retired,
    Dead,
}

public enum MemoryKind
{
    Fought,
    WoundedBy,
    Fled,
    KilledPlayer,
    ArrestedPlayer,
    PlayerEscaped,
    Promoted,
    RivalryWon,
    SurvivedDeath,
}

public enum ScarCause
{
    Burn,
    Bullet,
    Blade,
    Impact,
}

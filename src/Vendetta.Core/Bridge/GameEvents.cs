using System.Collections.Generic;
using Vendetta.Core.Model;

namespace Vendetta.Core.Bridge;

/// <summary>Base class of everything the adapter reports. Events are pulled by the core.</summary>
public abstract class GameEvent
{
    public GameClock At { get; set; }
}

public enum CombatOutcome
{
    Dead,
    Fled,
    Alive,
}

public enum DamageCause
{
    Unknown,
    Bullet,
    Fire,
    Explosion,
    Blade,
    Melee,
    Vehicle,
    Fall,
}

public sealed class CombatParticipant
{
    public PedHandle Ped { get; set; }

    public CombatOutcome Outcome { get; set; }

    public float HealthRatio { get; set; }

    /// <summary>Main cause of the ped's injuries, used for scars.</summary>
    public DamageCause WorstDamage { get; set; }
}

/// <summary>A fight involving the player has ended. Detecting this is the adapter's job.</summary>
public sealed class CombatResolved : GameEvent
{
    public List<CombatParticipant> Participants { get; set; } = new List<CombatParticipant>();

    public bool PlayerDied { get; set; }

    public PedHandle Killer { get; set; }

    public ProtagonistSlot Protagonist { get; set; }

    public bool PlayerWasMasked { get; set; }

    public string? Zone { get; set; }

    /// <summary>Street name where the fight happened, or null when the adapter cannot read it.</summary>
    public string? Street { get; set; }

    public string? WeaponCategory { get; set; }
}

public sealed class PedDied : GameEvent
{
    public PedHandle Ped { get; set; }

    public PedHandle Killer { get; set; }

    public DamageCause Cause { get; set; }
}

public sealed class PlayerDied : GameEvent
{
    public PedHandle Responsible { get; set; }
}

public sealed class PlayerBusted : GameEvent
{
    public PedHandle Responsible { get; set; }
}

public sealed class WantedLevelChanged : GameEvent
{
    public int OldLevel { get; set; }

    public int NewLevel { get; set; }

    /// <summary>Highest level reached during the pursuit that just ended (when NewLevel is 0).</summary>
    public int PeakLevel { get; set; }

    /// <summary>True when the pursuit ended because the player escaped, not because of death or arrest.</summary>
    public bool Escaped { get; set; }
}

public sealed class StoryContentChanged : GameEvent
{
    public bool Active { get; set; }
}

public sealed class CharacterSwitched : GameEvent
{
    public ProtagonistSlot NewCharacter { get; set; }
}

public sealed class GameSaved : GameEvent
{
    public string SlotKey { get; set; } = string.Empty;
}

public sealed class GameLoaded : GameEvent
{
    public string SlotKey { get; set; } = string.Empty;
}

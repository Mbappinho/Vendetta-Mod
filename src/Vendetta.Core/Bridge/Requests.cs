using System.Collections.Generic;
using Vendetta.Core.Model;

namespace Vendetta.Core.Bridge;

/// <summary>What the adapter knows about a ped, as plain data.</summary>
public sealed class PedInfo
{
    public PedHandle Handle { get; set; }

    public bool IsAlive { get; set; }

    /// <summary>True for story characters and mission entities: they can never become rivals.</summary>
    public bool IsStoryEntity { get; set; }

    /// <summary>Faction id from factions.json, or null if the adapter does not recognise the ped.</summary>
    public string? FactionId { get; set; }

    /// <summary>Health from 0 to 1.</summary>
    public float HealthRatio { get; set; }

    public Vec3 Position { get; set; }

    /// <summary>Adapter model key, kept in the rival's appearance at genesis.</summary>
    public string? ModelKey { get; set; }
}

/// <summary>Everything the core asks the adapter to spawn for one encounter.</summary>
public sealed class SquadRequest
{
    public int RivalId { get; set; }

    public string FactionId { get; set; } = string.Empty;

    public Appearance RivalAppearance { get; set; } = new Appearance();

    /// <summary>Combat strength 1 to 20; the adapter turns it into health and accuracy.</summary>
    public int Power { get; set; }

    public int EscortCount { get; set; }

    public bool WithVehicle { get; set; }

    /// <summary>Health ratio under which the rival flees, or null for the adapter's default.</summary>
    public double? FleeHealthRatio { get; set; }

    /// <summary>Extra accuracy from traits, 0 to 1.</summary>
    public double AccuracyBonus { get; set; }

    public Vec3 Position { get; set; }

    /// <summary>Degrees, game convention (0 = north, counter-clockwise), facing the player.</summary>
    public float Heading { get; set; }

    /// <summary>Weapon categories in order of preference (pistol, smg, shotgun, rifle...).</summary>
    public List<string> WeaponCategories { get; set; } = new List<string>();
}

/// <summary>Result of a spawn: the rival's ped and its escort.</summary>
public sealed class SpawnedSquad
{
    public SquadHandle Handle { get; set; }

    public PedHandle Rival { get; set; }

    public List<PedHandle> Escort { get; set; } = new List<PedHandle>();
}

/// <summary>Data for the intro card, the overhead name and the journal.</summary>
public sealed class RivalCard
{
    public int RivalId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string RankName { get; set; } = string.Empty;

    public string FactionName { get; set; } = string.Empty;

    /// <summary>Display names of the traits the player has already seen at work.</summary>
    public List<string> KnownTraits { get; set; } = new List<string>();

    /// <summary>Scars, as causes (burn, bullet, blade, impact).</summary>
    public List<ScarCause> Scars { get; set; } = new List<ScarCause>();

    /// <summary>The heaviest memory the card should explain, or null for a rival who never met the player.</summary>
    public MemoryKind? ContextKind { get; set; }

    /// <summary>Days since that memory.</summary>
    public int ContextDaysAgo { get; set; }

    public string? ContextZone { get; set; }

    public string? ContextDetail { get; set; }

    /// <summary>One line of context, written by the dialogue module (empty until then).</summary>
    public string Context { get; set; } = string.Empty;
}

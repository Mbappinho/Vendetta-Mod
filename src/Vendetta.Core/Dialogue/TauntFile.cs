using System.Collections.Generic;

namespace Vendetta.Core.Dialogue;

/// <summary>How a rival talks, from his traits (taunts.json, "traitTones").</summary>
public enum TauntTone
{
    Neutral,
    Boastful,
    Brutal,
    Cold,
    Grudging,
}

/// <summary>When a rival talks.</summary>
public enum TauntSituation
{
    /// <summary>Back, at the intro card: the heaviest memory is "the player wounded him".</summary>
    ReturnWounded,

    /// <summary>Back: the heaviest memory is "he fled".</summary>
    ReturnFled,

    /// <summary>Back: the heaviest memory is "he killed the player".</summary>
    ReturnKilledPlayer,

    /// <summary>Back: the heaviest memory is "left for dead".</summary>
    ReturnLeftForDead,

    /// <summary>Back: the heaviest memory is a fight without a serious wound (also an escape or an arrest).</summary>
    ReturnFought,

    /// <summary>During the fight, his health falls under taunts.json "hurtHealth".</summary>
    BadlyHurt,

    /// <summary>The fight ends with him running away.</summary>
    Flees,

    /// <summary>He (or his squad) kills the player.</summary>
    KillsPlayer,

    /// <summary>He goes down for good (or so the player thinks).</summary>
    Dies,
}

/// <summary>One line, in French and in English. {jours}/{days} and {rue}/{street} are filled by the mod.</summary>
public sealed class TauntLine
{
    public TauntSituation Situation { get; set; }

    public TauntTone Tone { get; set; }

    public string Fr { get; set; } = string.Empty;

    public string En { get; set; } = string.Empty;
}

/// <summary>taunts.json: what rivals say, and the rules for saying it.</summary>
public sealed class TauntFile
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>A line does not come back before this many other lines were said.</summary>
    public int RepeatGap { get; set; } = 10;

    /// <summary>
    /// A line that cannot be said (unknown place, too recent) gives way to the Neutral line of the same situation.
    /// False: the rival says nothing then.
    /// </summary>
    public bool FallbackToNeutral { get; set; } = true;

    /// <summary>Health (0..1) under which a rival says his "badly hurt" line, once per encounter.</summary>
    public double HurtHealth { get; set; } = 0.5;

    /// <summary>Trait id to tone. The first of the rival's traits found here gives his tone; none: Neutral.</summary>
    public Dictionary<string, TauntTone> TraitTones { get; set; } = new Dictionary<string, TauntTone>();

    public List<TauntLine> Lines { get; set; } = new List<TauntLine>();
}

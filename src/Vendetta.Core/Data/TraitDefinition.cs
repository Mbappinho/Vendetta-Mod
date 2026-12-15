using System.Collections.Generic;

namespace Vendetta.Core.Data;

/// <summary>What a trait changes. Every field has a neutral default.</summary>
public sealed class TraitEffects
{
    public double HateGainMultiplier { get; set; } = 1.0;

    /// <summary>Multiplies the daily hate decay of the balance settings (0.5 = forgets twice as slowly).</summary>
    public double HateDecayMultiplier { get; set; } = 1.0;

    /// <summary>Health ratio under which the rival flees. Null = the adapter's default.</summary>
    public double? FleeHealthRatio { get; set; }

    public int PowerBonus { get; set; }

    public double AccuracyBonus { get; set; }

    public int ExtraBodyguards { get; set; }

    /// <summary>Multipliers on the choice of return type (ambush, hunt).</summary>
    public Dictionary<string, double> ReturnWeights { get; set; } = new Dictionary<string, double>();

    public double CheatDeathChance { get; set; }

    public int CheatDeathMaxUses { get; set; }

    /// <summary>Distance in metres at which the rival taunts, revealing his position. 0 = normal.</summary>
    public float EarlyTauntDistance { get; set; }

    /// <summary>The rival may go after the protagonist who never fought him (half weight).</summary>
    public bool CanTargetOtherProtagonist { get; set; }

    /// <summary>Multiplier on the desire for revenge.</summary>
    public double DesireMultiplier { get; set; } = 1.0;
}

public sealed class TraitDefinition
{
    public string Id { get; set; } = string.Empty;

    /// <summary>Display name per language code (fr, en).</summary>
    public Dictionary<string, string> Name { get; set; } = new Dictionary<string, string>();

    /// <summary>At most one trait per group on a rival.</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>Kinds of rival that can draw this trait. Empty = all.</summary>
    public List<string> AllowedKinds { get; set; } = new List<string>();

    /// <summary>Relative draw weight at genesis. 0 = only given by scars or events.</summary>
    public double Weight { get; set; } = 1.0;

    public TraitEffects Effects { get; set; } = new TraitEffects();
}

public sealed class TraitFile
{
    public int SchemaVersion { get; set; }

    public List<TraitDefinition> Traits { get; set; } = new List<TraitDefinition>();
}

using Vendetta.Core.Model;

namespace Vendetta.Core.Genesis;

public enum GenesisPath
{
    /// <summary>Opening boss, created at the start of a playthrough without any memory.</summary>
    OpeningBoss,

    /// <summary>G1: a wounded enemy survived the fight.</summary>
    WoundedSurvivor,

    /// <summary>G2: the enemy who killed the player.</summary>
    PlayerKiller,

    /// <summary>G3: the player escaped a high wanted level.</summary>
    PoliceEscape,
}

/// <summary>A rival that was just born, and how.</summary>
public sealed class GenesisResult
{
    public GenesisResult(Rival rival, GenesisPath path)
    {
        Rival = rival;
        Path = path;
    }

    public Rival Rival { get; }

    public GenesisPath Path { get; }
}

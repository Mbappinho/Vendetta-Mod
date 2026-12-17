using Vendetta.Core.Bridge;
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
        : this(rival, path, PedHandle.None)
    {
    }

    public GenesisResult(Rival rival, GenesisPath path, PedHandle sourcePed)
    {
        Rival = rival;
        Path = path;
        SourcePed = sourcePed;
    }

    public Rival Rival { get; }

    public GenesisPath Path { get; }

    /// <summary>
    /// The ped the rival was born from (the survivor or the killer), <see cref="PedHandle.None"/> when he was not
    /// born from one (opening boss, police escape). An adapter may keep that very ped for his returns, so that he
    /// keeps his face.
    /// </summary>
    public PedHandle SourcePed { get; }
}

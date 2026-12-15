using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Encounters;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.World;

namespace Vendetta.Core.Engine;

/// <summary>
/// What the engine tells the outside world: the dialogue module turns these into notifications,
/// the journal keeps them, and the simulator checks them against the invariants.
/// </summary>
public abstract class EngineEvent
{
    public GameClock At { get; set; }
}

/// <summary>A new rival was born (G1, G2, G3, opening or replacement boss).</summary>
public sealed class RivalCreated : EngineEvent
{
    public RivalCreated(GenesisResult result)
    {
        Result = result;
    }

    public GenesisResult Result { get; }
}

/// <summary>Something happened off-screen (promotion, power struggle, retirement, new boss).</summary>
public sealed class WorldNews : EngineEvent
{
    public WorldNews(NarrativeEvent news, bool fromPartialTick)
    {
        News = news;
        FromPartialTick = fromPartialTick;
    }

    public NarrativeEvent News { get; }

    /// <summary>True when it came from the partial tick after the player's death or arrest.</summary>
    public bool FromPartialTick { get; }
}

public sealed class EncounterStarted : EngineEvent
{
    public EncounterStarted(int rivalId, ReturnKind kind, ProtagonistSlot target)
    {
        RivalId = rivalId;
        Kind = kind;
        Target = target;
    }

    public int RivalId { get; }

    public ReturnKind Kind { get; }

    public ProtagonistSlot Target { get; }
}

public sealed class EncounterEnded : EngineEvent
{
    public EncounterEnded(EncounterReport report)
    {
        Report = report;
    }

    public EncounterReport Report { get; }
}

/// <summary>
/// "While you were out": up to three lines to show when the player leaves the hospital or the police station.
/// </summary>
public sealed class AbsenceRecap : EngineEvent
{
    public const int MaxLines = 3;

    public bool Busted { get; set; }

    /// <summary>How the encounter in progress ended, if there was one.</summary>
    public EncounterReport? Encounter { get; set; }

    public List<NarrativeEvent> News { get; set; } = new List<NarrativeEvent>();
}

/// <summary>The game saved: the host writes the mod's state for that slot.</summary>
public sealed class SaveRequested : EngineEvent
{
    public SaveRequested(string slotKey)
    {
        SlotKey = slotKey;
    }

    public string SlotKey { get; }
}

/// <summary>The game loaded a save: the host reads the mod's state for that slot.</summary>
public sealed class LoadRequested : EngineEvent
{
    public LoadRequested(string slotKey)
    {
        SlotKey = slotKey;
    }

    public string SlotKey { get; }
}

public enum NoticeKind
{
    BackupRestored,
    SaveDamaged,
    NewerSave,
    OlderGameSave,
    SaveFailed,
    NewPlaythrough,
}

/// <summary>A message about the mod's own files, to show once to the player and write to the log.</summary>
public sealed class PersistenceNotice : EngineEvent
{
    public PersistenceNotice(NoticeKind kind, string message)
    {
        Kind = kind;
        Message = message;
    }

    public NoticeKind Kind { get; }

    public string Message { get; }
}

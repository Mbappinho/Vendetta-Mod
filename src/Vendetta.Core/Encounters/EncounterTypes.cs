using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;

namespace Vendetta.Core.Encounters;

/// <summary>How a rival comes back.</summary>
public enum ReturnKind
{
    /// <summary>Waits on the player's way, or drives up and stops at 30-60 m.</summary>
    Ambush,

    /// <summary>Appears 200-400 m away and tracks the player down.</summary>
    Hunt,

    /// <summary>Police rival joining a pursuit.</summary>
    Pursuit,
}

public enum EncounterOutcome
{
    RivalKilled,
    RivalCheatedDeath,
    RivalSurvived,
    RivalFled,
    RivalKilledPlayer,
    RivalArrestedPlayer,
    PlayerEscaped,
    PlayerFled,
    Abandoned,
}

public enum AbandonReason
{
    None,
    StoryContent,
    TooFar,
    NoContact,
    RivalLost,
    PlayerDown,
    CharacterSwitched,
    PursuitEnded,
    Shutdown,
}

/// <summary>Why the director did or did not start an encounter at an evaluation.</summary>
public enum DirectorGate
{
    /// <summary>Every gate was open and an encounter started.</summary>
    None,
    Disabled,
    Busy,
    Story,
    Warmup,
    Cooldown,
    HourlyBudget,
    Location,
    SpawnDelay,
    NoCandidate,
    NoSpawnPoint,
    SpawnRefused,
}

/// <summary>The result of one evaluation, kept for the log and the simulator.</summary>
public sealed class DirectorDecision
{
    public long AtMilliseconds { get; set; }

    public DirectorGate BlockedBy { get; set; }

    /// <summary>The chosen rival, or 0.</summary>
    public int RivalId { get; set; }

    /// <summary>Candidates left after every filter.</summary>
    public int CandidateCount { get; set; }

    public bool Started => BlockedBy == DirectorGate.None && RivalId > 0;
}

/// <summary>The encounter in progress. There is never more than one.</summary>
public sealed class ActiveEncounter
{
    public int RivalId { get; set; }

    public ReturnKind Kind { get; set; }

    /// <summary>Who the rival came for: the protagonist played at the start, or the masked player.</summary>
    public ProtagonistSlot Target { get; set; }

    /// <summary>The character played when the encounter started.</summary>
    public ProtagonistSlot ActiveCharacter { get; set; }

    /// <summary>A vindictive rival who came after this protagonist because of the other one.</summary>
    public bool TargetsOtherProtagonist { get; set; }

    public int Day { get; set; }

    public SquadHandle Squad { get; set; }

    public PedHandle RivalPed { get; set; }

    public List<PedHandle> Escort { get; set; } = new List<PedHandle>();

    public long StartedMilliseconds { get; set; }

    public long LastContactMilliseconds { get; set; }

    public bool ContactMade { get; set; }

    public bool IntroShown { get; set; }

    /// <summary>The "badly hurt" line was said (once per encounter).</summary>
    public bool HurtSaid { get; set; }

    /// <summary>A copy of the rival's heaviest memory of the player when he came back: what his taunts speak of.</summary>
    public MemoryEntry? Grievance { get; set; }

    public int PedCount => 1 + Escort.Count;

    public bool Contains(PedHandle ped) => !ped.IsNone && (ped.Equals(RivalPed) || Escort.Contains(ped));

    public IEnumerable<PedHandle> AllPeds()
    {
        yield return RivalPed;
        foreach (PedHandle ped in Escort)
        {
            yield return ped;
        }
    }
}

/// <summary>How an encounter ended. Every report closes exactly one encounter.</summary>
public sealed class EncounterReport
{
    public int RivalId { get; set; }

    public ReturnKind Kind { get; set; }

    public ProtagonistSlot Target { get; set; }

    public EncounterOutcome Outcome { get; set; }

    public AbandonReason AbandonReason { get; set; }

    public int Day { get; set; }

    public long StartedMilliseconds { get; set; }

    public long EndedMilliseconds { get; set; }

    public bool ContactMade { get; set; }

    /// <summary>Peds handed back to the adapter for removal.</summary>
    public int PedsReleased { get; set; }

    /// <summary>Peds the director still tracks after the cleanup. Always 0 (invariant INV-06).</summary>
    public int Orphans { get; set; }
}

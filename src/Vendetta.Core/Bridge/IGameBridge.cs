using System.Collections.Generic;
using Vendetta.Core.Model;

namespace Vendetta.Core.Bridge;

/// <summary>
/// The only door between the core and a game. The core decides what and when;
/// the adapter decides how (models, weapons, driving, detecting the end of a fight).
/// No game type ever crosses this interface.
/// </summary>
public interface IGameBridge
{
    // State
    GameClock Now { get; }

    Vec3 PlayerPosition { get; }

    ProtagonistSlot ActiveCharacter { get; }

    int WantedLevel { get; }

    /// <summary>A masked player is not identified (differentiator D3).</summary>
    bool IsPlayerMasked { get; }

    /// <summary>Mission, cutscene or scripted activity: the mod must do nothing.</summary>
    bool IsStoryContentActive { get; }

    /// <summary>Safehouse or interior.</summary>
    bool IsPlayerInSafeArea { get; }

    PlayerTravelMode PlayerTravel { get; }

    /// <summary>Zone identifier from factions.json at a position, or null.</summary>
    string? ZoneAt(Vec3 position);

    /// <summary>A walkable point out of the camera's view, between the two distances, or null.</summary>
    Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance);

    bool IsSafeToSpawn(Vec3 position);

    /// <summary>Null if the ped no longer exists.</summary>
    PedInfo? Inspect(PedHandle ped);

    // Actions
    SpawnedSquad? SpawnSquad(SquadRequest request);

    /// <summary>Gives a ped its combat behaviour. <see cref="PedHandle.None"/> as target means the player.</summary>
    void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target);

    void MarkRival(PedHandle ped, RivalCard card);

    void Despawn(PedHandle ped, bool onlyWhenOffscreen);

    void Notify(string text);

    void Subtitle(string text, int durationMilliseconds);

    void ShowIntroCard(RivalCard card);

    void Log(LogLevel level, string message);

    // Events
    /// <summary>Every event since the previous call, oldest first. Called once per core update.</summary>
    IReadOnlyList<GameEvent> DrainEvents();
}

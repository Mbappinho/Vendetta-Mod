using System;
using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;

namespace Vendetta.Core.Engine;

/// <summary>
/// Shows the core the game's clock plus a day offset, so that the mod's calendar never runs
/// backwards when the player loads an older game save. Everything else passes through.
/// </summary>
public sealed class DayShiftedBridge : IGameBridge
{
    private readonly IGameBridge _inner;

    public DayShiftedBridge(IGameBridge inner, int dayOffset)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        DayOffset = dayOffset;
    }

    public int DayOffset { get; }

    public GameClock Now => Shift(_inner.Now);

    public Vec3 PlayerPosition => _inner.PlayerPosition;

    public ProtagonistSlot ActiveCharacter => _inner.ActiveCharacter;

    public int WantedLevel => _inner.WantedLevel;

    public bool IsPlayerMasked => _inner.IsPlayerMasked;

    public bool IsStoryContentActive => _inner.IsStoryContentActive;

    public bool IsPlayerInSafeArea => _inner.IsPlayerInSafeArea;

    public PlayerTravelMode PlayerTravel => _inner.PlayerTravel;

    public string? ZoneAt(Vec3 position) => _inner.ZoneAt(position);

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance) => _inner.FindSpawnPoint(near, minDistance, maxDistance);

    public bool IsSafeToSpawn(Vec3 position) => _inner.IsSafeToSpawn(position);

    public PedInfo? Inspect(PedHandle ped) => _inner.Inspect(ped);

    public SpawnedSquad? SpawnSquad(SquadRequest request) => _inner.SpawnSquad(request);

    public void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target) => _inner.AssignBehavior(ped, behavior, target);

    public void MarkRival(PedHandle ped, RivalCard card) => _inner.MarkRival(ped, card);

    public void Despawn(PedHandle ped, bool onlyWhenOffscreen) => _inner.Despawn(ped, onlyWhenOffscreen);

    public void Notify(string text) => _inner.Notify(text);

    public void Subtitle(string text, int durationMilliseconds) => _inner.Subtitle(text, durationMilliseconds);

    public void ShowIntroCard(RivalCard card) => _inner.ShowIntroCard(card);

    public void Log(LogLevel level, string message) => _inner.Log(level, message);

    public IReadOnlyList<GameEvent> DrainEvents()
    {
        IReadOnlyList<GameEvent> events = _inner.DrainEvents();
        if (DayOffset != 0)
        {
            foreach (GameEvent e in events)
            {
                e.At = Shift(e.At);
            }
        }

        return events;
    }

    private GameClock Shift(GameClock clock) => new GameClock(clock.Day + DayOffset, clock.MinuteOfDay, clock.RealMilliseconds);
}

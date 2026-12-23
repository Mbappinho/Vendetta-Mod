using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;

namespace Vendetta.Core.Tests;

/// <summary>
/// An in-memory game for tests: a clock, a player, peds in a dictionary, and a queue of events.
/// Every call the core makes is recorded.
/// </summary>
internal sealed class FakeGameBridge : IGameBridge
{
    public const string RivalModel = "rival_model";
    public const string EscortModel = "escort_model";

    private readonly Queue<GameEvent> _events = new Queue<GameEvent>();
    private long _nextHandle = 1000;

    public int Day { get; set; } = 10;

    public int MinuteOfDay { get; set; } = 600;

    public long RealMilliseconds { get; set; }

    public GameClock Now => new GameClock(Day, MinuteOfDay, RealMilliseconds);

    public Vec3 PlayerPosition { get; set; } = new Vec3(0f, 0f, 0f);

    public ProtagonistSlot ActiveCharacter { get; set; } = ProtagonistSlot.P1;

    public int WantedLevel { get; set; }

    public bool IsPlayerMasked { get; set; }

    public bool IsStoryContentActive { get; set; }

    public bool IsPlayerInSafeArea { get; set; }

    public PlayerTravelMode PlayerTravel { get; set; } = PlayerTravelMode.OnFoot;

    /// <summary>The next calls to FindSpawnPoint that return null.</summary>
    public int SpawnPointFailures { get; set; }

    public bool RefuseSpawn { get; set; }

    /// <summary>Distance from the player of the spawn points handed out (clamped to the requested range).</summary>
    public float SpawnDistance { get; set; } = 120f;

    public Dictionary<long, PedInfo> Peds { get; } = new Dictionary<long, PedInfo>();

    public int MaxSimultaneousPeds { get; private set; }

    public int PedsCreated { get; private set; }

    public List<SquadRequest> SpawnRequests { get; } = new List<SquadRequest>();

    public List<SpawnedSquad> Squads { get; } = new List<SpawnedSquad>();

    public List<RivalCard> MarkedCards { get; } = new List<RivalCard>();

    public List<RivalCard> IntroCards { get; } = new List<RivalCard>();

    public List<(PedHandle Ped, BehaviorKind Behavior)> Behaviors { get; } = new List<(PedHandle, BehaviorKind)>();

    public List<PedHandle> Despawned { get; } = new List<PedHandle>();

    public List<string> Notifications { get; } = new List<string>();

    public List<string> Subtitles { get; } = new List<string>();

    public List<string> Logs { get; } = new List<string>();

    /// <summary>Spawns, intro cards or notifications made while story content was active (INV-07).</summary>
    public int CallsDuringStory { get; private set; }

    public void AdvanceMinutes(double minutes) => RealMilliseconds += (long)(minutes * 60_000.0);

    public void AdvanceSeconds(double seconds) => RealMilliseconds += (long)(seconds * 1000.0);

    public T Push<T>(T e)
        where T : GameEvent
    {
        e.At = Now;
        _events.Enqueue(e);
        return e;
    }

    /// <summary>Puts a ped at a distance from the player, east of him.</summary>
    public void Place(PedHandle ped, float distance)
    {
        PedInfo info = Peds[ped.Value];
        info.Position = new Vec3(PlayerPosition.X + distance, PlayerPosition.Y, PlayerPosition.Z);
    }

    public void Kill(PedHandle ped) => Peds[ped.Value].IsAlive = false;

    public string? ZoneAt(Vec3 position) => "vice_city";

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance)
    {
        if (SpawnPointFailures > 0)
        {
            SpawnPointFailures--;
            return null;
        }

        float d = Math.Max(minDistance, Math.Min(maxDistance, SpawnDistance));
        return new Vec3(near.X + d, near.Y, near.Z);
    }

    public bool IsSafeToSpawn(Vec3 position) => true;

    public PedInfo? Inspect(PedHandle ped) => Peds.TryGetValue(ped.Value, out PedInfo? info) ? info : null;

    public SpawnedSquad? SpawnSquad(SquadRequest request)
    {
        if (IsStoryContentActive)
        {
            CallsDuringStory++;
        }

        SpawnRequests.Add(request);
        if (RefuseSpawn)
        {
            return null;
        }

        var squad = new SpawnedSquad { Handle = new SquadHandle(_nextHandle++), Rival = NewPed(request.FactionId, request.Position, RivalModel) };
        for (int i = 0; i < request.EscortCount; i++)
        {
            squad.Escort.Add(NewPed(request.FactionId, request.Position, EscortModel));
        }

        Squads.Add(squad);
        MaxSimultaneousPeds = Math.Max(MaxSimultaneousPeds, Peds.Count);
        return squad;
    }

    public void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target) => Behaviors.Add((ped, behavior));

    public void MarkRival(PedHandle ped, RivalCard card) => MarkedCards.Add(card);

    public void Despawn(PedHandle ped, bool onlyWhenOffscreen)
    {
        Despawned.Add(ped);
        Peds.Remove(ped.Value);
    }

    public void Notify(string text)
    {
        if (IsStoryContentActive)
        {
            CallsDuringStory++;
        }

        Notifications.Add(text);
    }

    public void Subtitle(string text, int durationMilliseconds)
    {
        if (IsStoryContentActive)
        {
            CallsDuringStory++;
        }

        Subtitles.Add(text);
    }

    public void ShowIntroCard(RivalCard card)
    {
        if (IsStoryContentActive)
        {
            CallsDuringStory++;
        }

        IntroCards.Add(card);
    }

    public void Log(LogLevel level, string message) => Logs.Add(level + ": " + message);

    public IReadOnlyList<GameEvent> DrainEvents()
    {
        var events = _events.ToList();
        _events.Clear();
        return events;
    }

    private PedHandle NewPed(string factionId, Vec3 position, string model)
    {
        var handle = new PedHandle(_nextHandle++);
        Peds[handle.Value] = new PedInfo
        {
            Handle = handle,
            IsAlive = true,
            FactionId = factionId,
            HealthRatio = 1f,
            Position = position,
            ModelKey = model,
        };
        PedsCreated++;
        return handle;
    }
}

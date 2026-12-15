using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Sim;

/// <summary>A ped of the simulated world. Positions are reduced to a distance from the player.</summary>
public sealed class SimPed
{
    public SimPed(PedInfo info, bool isMod)
    {
        Info = info;
        IsMod = isMod;
    }

    public PedInfo Info { get; }

    /// <summary>Spawned for the mod (rival or escort), as opposed to the game's own peds.</summary>
    public bool IsMod { get; }

    public float Distance { get; set; }
}

/// <summary>
/// The game as the simulator sees it: a clock, a player at the origin, peds as distances,
/// and counters for the invariants that are checked at the bridge (INV-07, INV-13).
/// </summary>
public sealed class SimGameBridge : IGameBridge
{
    private const double SpawnPointFailureChance = 0.05;

    private readonly Queue<GameEvent> _events = new Queue<GameEvent>();
    private readonly Dictionary<long, SimPed> _peds = new Dictionary<long, SimPed>();
    private readonly Pcg32 _rng;
    private long _nextHandle = 1;

    public SimGameBridge(double realMinutesPerGameDay, int gameMinutesPerSimDay, Pcg32 rng)
    {
        MillisecondsPerGameDay = realMinutesPerGameDay * 60_000.0;
        MillisecondsPerDay = MillisecondsPerGameDay * gameMinutesPerSimDay / 1440.0;
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
    }

    /// <summary>Real milliseconds in one day of the mod's calendar.</summary>
    public double MillisecondsPerDay { get; }

    /// <summary>Real milliseconds in one day of the game's clock.</summary>
    public double MillisecondsPerGameDay { get; }

    public long RealMilliseconds { get; set; }

    public GameClock Now
    {
        get
        {
            int day = (int)(RealMilliseconds / MillisecondsPerDay);
            long gameMinutes = (long)(RealMilliseconds / MillisecondsPerGameDay * 1440.0);
            return new GameClock(day, (int)(gameMinutes % 1440), RealMilliseconds);
        }
    }

    public Vec3 PlayerPosition => new Vec3(0f, 0f, 0f);

    public ProtagonistSlot ActiveCharacter { get; set; } = ProtagonistSlot.P1;

    public int WantedLevel { get; set; }

    public bool IsPlayerMasked { get; set; }

    public bool IsStoryContentActive { get; set; }

    public bool IsPlayerInSafeArea { get; set; }

    public PlayerTravelMode PlayerTravel { get; set; } = PlayerTravelMode.OnFoot;

    /// <summary>Spawns, intro cards, notifications and subtitles made during story content (INV-07).</summary>
    public int CallsDuringStory { get; private set; }

    public int MaxModPedsSeen { get; private set; }

    public int ModPedsInWorld => _peds.Values.Count(p => p.IsMod);

    public int SquadsSpawned { get; private set; }

    public IEnumerable<SimPed> Peds => _peds.Values;

    public SimPed? Find(PedHandle ped) => _peds.TryGetValue(ped.Value, out SimPed? p) ? p : null;

    public void Push(GameEvent e)
    {
        e.At = Now;
        _events.Enqueue(e);
    }

    /// <summary>A ped of the game itself (a gang member in a street fight).</summary>
    public PedHandle AddGamePed(string factionId, float distance)
    {
        return Add(factionId, distance, isMod: false, "street_" + factionId);
    }

    public void Remove(PedHandle ped) => _peds.Remove(ped.Value);

    public string? ZoneAt(Vec3 position) => null;

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance)
    {
        if (_rng.Chance(SpawnPointFailureChance))
        {
            return null;
        }

        float distance = minDistance + ((float)_rng.NextDouble() * (maxDistance - minDistance));
        return new Vec3(near.X + distance, near.Y, near.Z);
    }

    public bool IsSafeToSpawn(Vec3 position) => true;

    public PedInfo? Inspect(PedHandle ped)
    {
        if (!_peds.TryGetValue(ped.Value, out SimPed? p))
        {
            return null;
        }

        p.Info.Position = new Vec3(p.Distance, 0f, 0f);
        return p.Info;
    }

    public SpawnedSquad? SpawnSquad(SquadRequest request)
    {
        CountStory();
        SquadsSpawned++;
        float distance = request.Position.X;
        var squad = new SpawnedSquad
        {
            Handle = new SquadHandle(_nextHandle++),
            Rival = Add(request.FactionId, distance, isMod: true, "rival"),
        };
        for (int i = 0; i < request.EscortCount; i++)
        {
            squad.Escort.Add(Add(request.FactionId, distance, isMod: true, "escort"));
        }

        MaxModPedsSeen = Math.Max(MaxModPedsSeen, ModPedsInWorld);
        return squad;
    }

    public void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target)
    {
    }

    public void MarkRival(PedHandle ped, RivalCard card) => CountStory();

    public void Despawn(PedHandle ped, bool onlyWhenOffscreen) => _peds.Remove(ped.Value);

    public void Notify(string text) => CountStory();

    public void Subtitle(string text, int durationMilliseconds) => CountStory();

    public void ShowIntroCard(RivalCard card) => CountStory();

    public void Log(LogLevel level, string message)
    {
    }

    public IReadOnlyList<GameEvent> DrainEvents()
    {
        if (_events.Count == 0)
        {
            return Array.Empty<GameEvent>();
        }

        var events = _events.ToList();
        _events.Clear();
        return events;
    }

    private PedHandle Add(string factionId, float distance, bool isMod, string model)
    {
        var handle = new PedHandle(_nextHandle++);
        var info = new PedInfo { Handle = handle, IsAlive = true, FactionId = factionId, HealthRatio = 1f, ModelKey = model };
        _peds[handle.Value] = new SimPed(info, isMod) { Distance = distance };
        return handle;
    }

    private void CountStory()
    {
        if (IsStoryContentActive)
        {
            CallsDuringStory++;
        }
    }
}

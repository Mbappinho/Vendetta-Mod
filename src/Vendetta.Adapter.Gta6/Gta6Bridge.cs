using System;
using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// IGameBridge for GTA 6. State comes from the plugin's latest snapshot; actions become orders for the
/// plugin's script fiber. A living ped the mod no longer needs is only deleted off screen and far from the
/// player: in game, a living ped deleted in view stays on screen (and keeps fighting) until a pause.
/// A rival keeps the very ped he was born from (in GTA 6 a model is a population of faces, and no native copies
/// a face): the runtime hands it over with <see cref="Keep"/>, it is hidden out of sight once the player is away,
/// brought back for his next encounter and hidden again if he survives it. At most maxKeptPeds at once; a rival
/// whose ped is gone (let go, a restart of the game) comes back as a new ped of his birth model.
/// </summary>
public sealed class Gta6Bridge : IGameBridge
{
    public const int SpawnTimeoutMilliseconds = 30000;
    public const int QueryTimeoutMilliseconds = 5000;

    /// <summary>A ped the plugin made is trusted to exist this long before it shows in a snapshot.</summary>
    public const long SpawnGraceMilliseconds = 5000;

    /// <summary>
    /// A kept ped just brought back from hiding ignores stale low-health snapshots until a newer snapshot
    /// reports restored health, or for at most this long (covers a watch fiber tick lagging behind Bring).
    /// </summary>
    public const long BringGraceMilliseconds = 1500;

    /// <summary>A delete is ordered again if the ped is still there this long after.</summary>
    public const long DeleteRetryMilliseconds = 30000;

    /// <summary>A kept ped is hidden this far under where it stood (metres): out of sight, below the map.</summary>
    public const float HideDepth = 150f;

    private readonly IGta6Host _host;
    private readonly Gta6Config _config;
    private readonly FactionMatcher _matcher;
    private readonly EventTracker _tracker;
    private readonly ClockReader _clock;
    private readonly List<GameEvent> _events = new List<GameEvent>();
    private readonly Dictionary<long, ModPed> _modPeds = new Dictionary<long, ModPed>();
    private readonly Dictionary<int, KeptPed> _kept = new Dictionary<int, KeptPed>();
    private long _nextSquad = 1;
    private long _keptOrder;
    private GameClock _now;

    public Gta6Bridge(IGta6Host host, Gta6Config config, FactionMatcher matcher, EventTracker tracker, ClockReader clock)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _matcher = matcher ?? throw new ArgumentNullException(nameof(matcher));
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public WorldSnapshot? Snapshot { get; private set; }

    /// <summary>Peds the mod spawned and still holds (alive, dead, or waiting to be deleted).</summary>
    public int ModPedCount => _modPeds.Count;

    /// <summary>Rivals whose own ped is kept (hidden, waiting to be hidden, or out in an encounter).</summary>
    public int KeptCount => _kept.Count;

    /// <summary>The ped kept for this rival, 0 if none.</summary>
    public long KeptPedOf(int rivalId) => _kept.TryGetValue(rivalId, out KeptPed? kept) ? kept.PedId : 0;

    /// <summary>True when this ped is kept for any rival.</summary>
    public bool IsKeptPed(PedHandle ped)
    {
        if (ped.IsNone)
        {
            return false;
        }

        foreach (KeptPed kept in _kept.Values)
        {
            if (kept.PedId == ped.Value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when this rival's own ped has been hidden and not brought back since.</summary>
    public bool IsKeptHidden(int rivalId) => _kept.TryGetValue(rivalId, out KeptPed? kept) && kept.Hidden;

    /// <summary>True when the last rival spawned came back as his own ped.</summary>
    public bool LastRivalWasKept { get; private set; }

    public GameClock Now => _now;

    public Vec3 PlayerPosition => Snapshot?.Player ?? default;

    public ProtagonistSlot ActiveCharacter => _tracker.Character;

    public int WantedLevel => Snapshot?.WantedLevel ?? 0;

    public bool IsPlayerMasked => _tracker.Masked;

    public bool IsStoryContentActive => Snapshot == null || _tracker.StoryActive;

    public bool IsPlayerInSafeArea => Snapshot != null && Snapshot.Has(PlayerFlags.Interior);

    public PlayerTravelMode PlayerTravel
    {
        get
        {
            WorldSnapshot? s = Snapshot;
            if (s == null || !s.Has(PlayerFlags.InVehicle))
            {
                return PlayerTravelMode.OnFoot;
            }

            if (s.Has(PlayerFlags.InAir))
            {
                return PlayerTravelMode.Aircraft;
            }

            return s.Has(PlayerFlags.InWater) ? PlayerTravelMode.Boat : PlayerTravelMode.LandVehicle;
        }
    }

    /// <summary>Takes a new snapshot: the clock moves and the events it shows are queued.</summary>
    public void Apply(WorldSnapshot snapshot)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _now = _clock.Read(snapshot);
        List<GameEvent> found = _tracker.Process(snapshot, _now);
        foreach (GameEvent e in found)
        {
            if (e is CombatResolved fight)
            {
                LastFight = fight;
            }
        }

        _events.AddRange(found);
        foreach (string message in _tracker.Messages)
        {
            _host.Log(message);
        }

        _tracker.Messages.Clear();
    }

    /// <summary>Model of the last rival spawned (the in-game test checks it is his birth model).</summary>
    public string? LastRivalModel { get; private set; }

    /// <summary>The last fight handed to the core, to explain in the log why it made no rival.</summary>
    public CombatResolved? LastFight { get; set; }

    /// <summary>Queues an event the adapter found outside the snapshot (a save, a load).</summary>
    public void Push(GameEvent e)
    {
        if (e == null)
        {
            throw new ArgumentNullException(nameof(e));
        }

        if (e is GameLoaded)
        {
            _tracker.ResetFight();
        }

        e.At = _now;
        _events.Add(e);
    }

    /// <summary>Zones of GTA 6 are not mapped yet.</summary>
    public string? ZoneAt(Vec3 position) => null;

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance)
    {
        HostResult result = _host.Send(
            new HostCommand { Kind = CommandKind.FindSpawnPoint, Position = near, A = minDistance, B = maxDistance },
            QueryTimeoutMilliseconds);
        if (!result.Ok)
        {
            _host.Log("no spawn point found (" + HostStatus.Describe(result.Status) + ")");
            return null;
        }

        return result.Position;
    }

    public bool IsSafeToSpawn(Vec3 position) =>
        _host.Send(new HostCommand { Kind = CommandKind.IsSafeToSpawn, Position = position }, QueryTimeoutMilliseconds).Ok;

    public PedInfo? Inspect(PedHandle ped)
    {
        if (ped.IsNone)
        {
            return null;
        }

        _modPeds.TryGetValue(ped.Value, out ModPed? mod);
        if (mod != null && mod.AwaitingFreshHealth && Snapshot != null && Snapshot.Sequence <= mod.SpawnedSequence)
        {
            return new PedInfo
            {
                Handle = ped,
                IsAlive = true,
                FactionId = mod.FactionId,
                HealthRatio = 1f,
                Position = mod.SpawnPosition,
                ModelKey = mod.ModelKey,
            };
        }

        PedSnapshot? seen = Snapshot?.Find(ped.Value) ?? (mod == null ? _tracker.LastSeenFighter(ped.Value) : null);
        if (seen != null)
        {
            string? faction;
            if (mod != null)
            {
                faction = mod.FactionId;
            }
            else if (!_tracker.TryGetFaction(seen.Id, out faction))
            {
                faction = _matcher.FactionOf(seen, (Snapshot?.WantedLevel ?? 0) == 0);
            }

            return new PedInfo
            {
                Handle = ped,
                IsAlive = seen.IsAlive,
                // The game marks as "mission" the peds of its open-world activities too (gang hideouts): they
                // only count as story while a mission or a scene is on.
                IsStoryEntity = seen.Has(PedFlags.Mission) && !seen.Has(PedFlags.Mod) && _tracker.StoryActive,
                FactionId = faction,
                HealthRatio = seen.IsAlive ? Math.Max(0f, Math.Min(1f, seen.Health)) : 0f,
                Position = seen.Position,
                ModelKey = mod?.ModelKey ?? _matcher.ModelKeyOf(seen.Model, seen.ModelKey),
            };
        }

        if (mod != null && !mod.DeleteOrdered && _now.RealMilliseconds - mod.SpawnedMs < SpawnGraceMilliseconds)
        {
            return new PedInfo
            {
                Handle = ped,
                IsAlive = true,
                FactionId = mod.FactionId,
                HealthRatio = 1f,
                Position = mod.SpawnPosition,
                ModelKey = mod.ModelKey,
            };
        }

        return null;
    }

    public SpawnedSquad? SpawnSquad(SquadRequest request)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        IReadOnlyList<string> models = _matcher.SpawnModels(request.FactionId);
        string? ownModel = _matcher.SpawnableName(request.RivalAppearance.ModelKey);
        string rivalModel = ownModel
            ?? (models.Count > 0 ? models[Index(request.RivalAppearance.Seed, models.Count)] : string.Empty);
        int healthPercent = 0;
        int accuracy = -1;
        if (_config.TunePeds)
        {
            healthPercent = Math.Max(60, Math.Min(220, 100 + ((request.Power - 5) * 8)));
            accuracy = (int)Math.Round(Math.Max(10, Math.Min(90, 25 + (request.Power * 2) + (request.AccuracyBonus * 30))));
        }

        // His own ped first (his face); else a new ped of his birth model, without a word to the player.
        ModPed? rival = BringKept(request, rivalModel, healthPercent, accuracy);
        LastRivalWasKept = rival != null;
        if (rival == null)
        {
            if (ownModel == null && !string.IsNullOrWhiteSpace(request.RivalAppearance.ModelKey))
            {
                _host.Log("rival's birth model unknown (" + request.RivalAppearance.ModelKey + "): faction model");
            }

            if (rivalModel.Length == 0)
            {
                _host.Log("spawn refused: no model to spawn for " + request.FactionId + " (adapterKeys.gta6.spawnModels)");
                return null;
            }

            rival = Spawn(rivalModel, request.FactionId, request.Position, request.Heading, healthPercent, accuracy);
        }

        if (rival == null)
        {
            return null;
        }

        rival.FleeHealthRatio = request.FleeHealthRatio;
        var squad = new SpawnedSquad { Handle = new SquadHandle(_nextSquad++), Rival = new PedHandle(rival.Id) };
        for (int i = 0; i < request.EscortCount; i++)
        {
            string model = models.Count > 0 ? models[Index(request.RivalAppearance.Seed + i + 1, models.Count)] : rivalModel;
            double angle = (i + 1) * 2.0 * Math.PI / (request.EscortCount + 1);
            var at = new Vec3(
                request.Position.X + (float)(2.5 * Math.Cos(angle)),
                request.Position.Y + (float)(2.5 * Math.Sin(angle)),
                request.Position.Z);
            ModPed? guard = Spawn(model, request.FactionId, at, request.Heading, 0, -1);
            if (guard != null)
            {
                guard.FleeHealthRatio = request.FleeHealthRatio;
                squad.Escort.Add(new PedHandle(guard.Id));
            }
        }

        LastRivalModel = rival.ModelKey.Length > 0 ? rival.ModelKey : rivalModel;
        _host.Log("encounter: rival " + request.RivalId + " (" + (LastRivalWasKept ? "his own ped " + rival.Id : rivalModel)
            + ") and " + squad.Escort.Count + " escorts at " + Format(request.Position) + ", "
            + Math.Round(request.Position.DistanceTo(PlayerPosition)) + " m away");
        return squad;
    }

    /// <summary>
    /// A rival was just born from <paramref name="source"/>: that ped is kept for his returns (on the plugin's side
    /// it counts as the mod's from now on). The one kept longest is let go past maxKeptPeds. False when keeping is
    /// off, the ped is gone or dead, or the plugin refuses.
    /// </summary>
    public bool Keep(int rivalId, PedHandle source, string slot)
    {
        if (!_config.KeepRivalPeds || _config.MaxKeptPeds <= 0 || source.IsNone)
        {
            return false;
        }

        PedSnapshot? seen = Snapshot?.Find(source.Value);
        if (seen == null || !seen.IsAlive)
        {
            _host.Log("rival " + rivalId + ": his ped " + source.Value + " is " + (seen == null ? "gone" : "dead")
                + ", he will come back with his birth model");
            return false;
        }

        foreach (KeyValuePair<int, KeptPed> pair in _kept)
        {
            if (pair.Key != rivalId && pair.Value.PedId == source.Value)
            {
                _host.Log("rival " + rivalId + ": ped " + source.Value + " is already kept by rival " + pair.Key
                    + ", he will come back with his birth model");
                return false;
            }
        }

        HostResult result = _host.Send(new HostCommand { Kind = CommandKind.Keep, Ped = source.Value }, QueryTimeoutMilliseconds);
        if (!result.Ok)
        {
            _host.Log("rival " + rivalId + ": his ped " + source.Value + " cannot be kept (" + HostStatus.Describe(result.Status)
                + "), he will come back with his birth model");
            return false;
        }

        if (_kept.TryGetValue(rivalId, out KeptPed? previous) && previous.PedId != source.Value)
        {
            LetGo(rivalId, "replaced");
        }

        while (_kept.Count >= _config.MaxKeptPeds)
        {
            int oldest = -1;
            long order = long.MaxValue;
            foreach (KeyValuePair<int, KeptPed> pair in _kept)
            {
                if (!pair.Value.Out && pair.Value.Order < order)
                {
                    order = pair.Value.Order;
                    oldest = pair.Key;
                }
            }

            if (oldest < 0)
            {
                break;
            }

            LetGo(oldest, "more than " + _config.MaxKeptPeds + " kept");
        }

        _kept[rivalId] = new KeptPed(source.Value, slot ?? string.Empty, ++_keptOrder);
        _host.Log("rival " + rivalId + " keeps his own ped " + source.Value + " (" + _kept.Count + "/" + _config.MaxKeptPeds
            + " kept); hidden once off screen and " + Math.Round(_config.DespawnDistance) + " m away");
        return true;
    }

    /// <summary>Hides a rival's own ped at once, in view or not (the in-game test).</summary>
    public bool HideKeptNow(int rivalId)
    {
        if (!_kept.TryGetValue(rivalId, out KeptPed? kept) || kept.Out || kept.Hidden)
        {
            return false;
        }

        PedSnapshot? seen = Snapshot?.Find(kept.PedId);
        if (seen == null || !seen.IsAlive)
        {
            return false;
        }

        if (!Hide(rivalId, kept, seen))
        {
            _kept.Remove(rivalId);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Lets go the kept peds of rivals no longer alive in the story being played, or of another save slot (rival ids
    /// are per slot). The runtime calls it once per update.
    /// </summary>
    public void PruneKept(string slot, Func<int, bool> livingRival)
    {
        if (_kept.Count == 0 || livingRival == null)
        {
            return;
        }

        var drop = new List<int>();
        foreach (KeyValuePair<int, KeptPed> pair in _kept)
        {
            if (!pair.Value.Out && (!string.Equals(pair.Value.Slot, slot ?? string.Empty, StringComparison.Ordinal) || !livingRival(pair.Key)))
            {
                drop.Add(pair.Key);
            }
        }

        foreach (int rivalId in drop)
        {
            LetGo(rivalId, "rival gone from the story");
        }
    }

    /// <summary>Lets go every kept ped (the in-game test's story ends).</summary>
    public void ReleaseKept()
    {
        foreach (int rivalId in new List<int>(_kept.Keys))
        {
            LetGo(rivalId, "story over");
        }
    }

    public void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target)
    {
        if (!_modPeds.TryGetValue(ped.Value, out ModPed? mod))
        {
            return;
        }

        CommandKind kind = behavior == BehaviorKind.Flee ? CommandKind.Flee : CommandKind.Attack;
        mod.FleeOrdered |= kind == CommandKind.Flee;
        _host.Send(new HostCommand { Kind = kind, Ped = ped.Value }, 0);
    }

    public void MarkRival(PedHandle ped, RivalCard card)
    {
        if (card != null && _modPeds.TryGetValue(ped.Value, out ModPed? mod))
        {
            mod.RivalName = card.Name;
        }
    }

    /// <summary>
    /// A corpse is deleted at once; a living ped is first sent away, then deleted once off screen and at least
    /// despawnDistance away, whatever <paramref name="onlyWhenOffscreen"/> says. A rival's own ped is hidden again
    /// at that point instead of being deleted.
    /// </summary>
    public void Despawn(PedHandle ped, bool onlyWhenOffscreen)
    {
        if (!_modPeds.TryGetValue(ped.Value, out ModPed? mod) || mod.Releasing)
        {
            return;
        }

        mod.Releasing = true;
        PedSnapshot? seen = Snapshot?.Find(ped.Value);
        if (seen == null || seen.IsAlive)
        {
            _host.Send(new HostCommand { Kind = CommandKind.Release, Ped = ped.Value }, 0);
        }

        Tend();
    }

    public void Notify(string text)
    {
        if (_config.Modules.Notifications)
        {
            _host.Notify(text, 5000);
        }
    }

    /// <summary>A rival's line, in the game's own subtitles (the plugin calls the engine; a message when it cannot).</summary>
    public void Subtitle(string text, int durationMilliseconds) => _host.Subtitle(text, Math.Max(2000, durationMilliseconds));

    public void ShowIntroCard(RivalCard card)
    {
        if (card != null && _config.Modules.Notifications)
        {
            _host.Notify(Texts.IntroCard(card, _config.Language), 8000);
        }
    }

    public void Log(LogLevel level, string message)
    {
        if (level != LogLevel.Debug)
        {
            _host.Log(level == LogLevel.Info ? message : level.ToString().ToLowerInvariant() + " : " + message);
        }
    }

    public IReadOnlyList<GameEvent> DrainEvents()
    {
        if (_events.Count == 0)
        {
            return Array.Empty<GameEvent>();
        }

        var events = new List<GameEvent>(_events);
        _events.Clear();
        return events;
    }

    /// <summary>
    /// Once per update: a wounded mod ped below its flee threshold runs, and the peds being released are
    /// deleted when the rules allow it. Peds that left the game are forgotten.
    /// </summary>
    public void Tend()
    {
        WorldSnapshot? s = Snapshot;
        if (s == null)
        {
            return;
        }

        long now = _now.RealMilliseconds;
        var gone = new List<long>();
        foreach (ModPed mod in _modPeds.Values)
        {
            PedSnapshot? seen = s.Find(mod.Id);
            if (seen == null)
            {
                if (mod.DeleteOrdered || now - mod.SpawnedMs >= SpawnGraceMilliseconds)
                {
                    gone.Add(mod.Id);
                    if (mod.KeptRivalId.HasValue)
                    {
                        _kept.Remove(mod.KeptRivalId.Value);
                    }
                }

                continue;
            }

            bool staleBringSnapshot = mod.AwaitingFreshHealth && s.Sequence <= mod.SpawnedSequence;
            if (mod.AwaitingFreshHealth && s.Sequence > mod.SpawnedSequence)
            {
                if (!mod.FleeHealthRatio.HasValue
                    || (seen.IsAlive && seen.Health >= mod.FleeHealthRatio.Value)
                    || now - mod.SpawnedMs >= BringGraceMilliseconds)
                {
                    mod.AwaitingFreshHealth = false;
                }
            }

            if (!staleBringSnapshot && mod.KeptRivalId.HasValue && !seen.IsAlive && _kept.Remove(mod.KeptRivalId.Value))
            {
                _host.Log("rival " + mod.KeptRivalId.Value + ": his own ped " + mod.Id + " died");
            }

            if (seen.IsAlive && !mod.Releasing && !mod.FleeOrdered && !mod.AwaitingFreshHealth && mod.FleeHealthRatio.HasValue && seen.Health < mod.FleeHealthRatio.Value)
            {
                mod.FleeOrdered = true;
                _host.Send(new HostCommand { Kind = CommandKind.Flee, Ped = mod.Id }, 0);
                _host.Log("ped " + mod.Id + " flees (health " + Math.Round(seen.Health * 100.0) + "%)");
            }

            if (!mod.Releasing)
            {
                continue;
            }

            bool allowed = !seen.IsAlive
                || (!seen.Has(PedFlags.OnScreen) && seen.Position.DistanceTo(s.Player) >= _config.DespawnDistance);
            if (allowed && seen.IsAlive && mod.KeptRivalId.HasValue && _kept.TryGetValue(mod.KeptRivalId.Value, out KeptPed? back))
            {
                // He survived: his own ped goes back into hiding for his next return.
                back.Out = false;
                if (!Hide(mod.KeptRivalId.Value, back, seen))
                {
                    _kept.Remove(mod.KeptRivalId.Value);
                }

                gone.Add(mod.Id);
                continue;
            }

            if (allowed && (!mod.DeleteOrdered || now - mod.DeleteOrderedMs >= DeleteRetryMilliseconds))
            {
                mod.DeleteOrdered = true;
                mod.DeleteOrderedMs = now;
                _host.Send(new HostCommand { Kind = CommandKind.Delete, Ped = mod.Id }, 0);
            }
        }

        foreach (long id in gone)
        {
            _modPeds.Remove(id);
        }

        TendKept(s, now);
    }

    /// <summary>Kept peds waiting for the player to be away are hidden; those the game no longer has are forgotten.</summary>
    private void TendKept(WorldSnapshot s, long now)
    {
        var drop = new List<int>();
        foreach (KeyValuePair<int, KeptPed> pair in _kept)
        {
            KeptPed kept = pair.Value;
            if (kept.Out)
            {
                continue;
            }

            PedSnapshot? seen = s.Find(kept.PedId);
            if (seen == null)
            {
                if (kept.MissingSinceMs < 0)
                {
                    kept.MissingSinceMs = now;
                }
                else if (now - kept.MissingSinceMs >= SpawnGraceMilliseconds)
                {
                    _host.Log("rival " + pair.Key + ": the game no longer has his own ped " + kept.PedId + ", he will come back with his birth model");
                    drop.Add(pair.Key);
                }

                continue;
            }

            kept.MissingSinceMs = -1;
            if (!seen.IsAlive)
            {
                _host.Log("rival " + pair.Key + ": his own ped " + kept.PedId + " died before hiding, he will come back with his birth model");
                _host.Send(new HostCommand { Kind = CommandKind.Delete, Ped = kept.PedId }, 0);
                drop.Add(pair.Key);
                continue;
            }

            if (!kept.Hidden && !seen.Has(PedFlags.OnScreen) && seen.Position.DistanceTo(s.Player) >= _config.DespawnDistance)
            {
                if (!Hide(pair.Key, kept, seen))
                {
                    drop.Add(pair.Key);
                }
            }
        }

        foreach (int rivalId in drop)
        {
            _kept.Remove(rivalId);
        }
    }

    private bool Hide(int rivalId, KeptPed kept, PedSnapshot seen)
    {
        var at = new Vec3(seen.Position.X, seen.Position.Y, seen.Position.Z - HideDepth);
        HostResult result = _host.Send(new HostCommand { Kind = CommandKind.Hide, Ped = kept.PedId, Position = at }, QueryTimeoutMilliseconds);
        if (!result.Ok)
        {
            _host.Log("rival " + rivalId + ": his own ped " + kept.PedId + " cannot be hidden (" + HostStatus.Describe(result.Status)
                + "), he will come back with his birth model");
            if (result.Status != HostStatus.UnknownPed)
            {
                _host.Send(new HostCommand { Kind = CommandKind.Delete, Ped = kept.PedId }, 0);
            }

            return false;
        }

        kept.Hidden = true;
        _host.Log("rival " + rivalId + ": his own ped " + kept.PedId + " hidden " + Math.Round(seen.Position.DistanceTo(PlayerPosition))
            + " m from the player");
        return true;
    }

    /// <summary>A kept ped no longer needed: deleted (hidden first when it is still in the open).</summary>
    private void LetGo(int rivalId, string why)
    {
        if (!_kept.TryGetValue(rivalId, out KeptPed? kept))
        {
            return;
        }

        _kept.Remove(rivalId);
        if (!kept.Hidden)
        {
            PedSnapshot? seen = Snapshot?.Find(kept.PedId);
            if (seen != null && seen.IsAlive)
            {
                _host.Send(new HostCommand { Kind = CommandKind.Hide, Ped = kept.PedId, Position = new Vec3(seen.Position.X, seen.Position.Y, seen.Position.Z - HideDepth) }, 0);
            }
        }

        _host.Send(new HostCommand { Kind = CommandKind.Delete, Ped = kept.PedId }, 0);
        _host.Log("rival " + rivalId + ": his own ped " + kept.PedId + " let go (" + why + "), he will come back with his birth model");
    }

    private ModPed? BringKept(SquadRequest request, string rivalModel, int healthPercent, int accuracy)
    {
        if (!_kept.TryGetValue(request.RivalId, out KeptPed? kept) || kept.Out)
        {
            return null;
        }

        HostResult result = _host.Send(
            new HostCommand
            {
                Kind = CommandKind.Bring,
                Ped = kept.PedId,
                Position = request.Position,
                Heading = request.Heading,
                I0 = healthPercent,
                I1 = accuracy,
            },
            QueryTimeoutMilliseconds);
        if (!result.Ok)
        {
            _host.Log("rival " + request.RivalId + ": his own ped " + kept.PedId + " cannot come back (" + HostStatus.Describe(result.Status)
                + "), birth model instead");
            if (result.Status != HostStatus.UnknownPed)
            {
                _host.Send(new HostCommand { Kind = CommandKind.Delete, Ped = kept.PedId }, 0);
            }

            _kept.Remove(request.RivalId);
            return null;
        }

        kept.Out = true;
        kept.Hidden = false;
        string modelKey = request.RivalAppearance.ModelKey ?? string.Empty;
        var mod = new ModPed(kept.PedId, request.FactionId, _matcher.SpawnableName(modelKey) ?? rivalModel, _now.RealMilliseconds, request.Position)
        {
            KeptRivalId = request.RivalId,
            SpawnedSequence = Snapshot?.Sequence ?? 0,
            AwaitingFreshHealth = true,
        };
        _modPeds[mod.Id] = mod;
        return mod;
    }

    private ModPed? Spawn(string modelName, string factionId, Vec3 position, float heading, int healthPercent, int accuracy)
    {
        HostResult result = _host.Send(
            new HostCommand
            {
                Kind = CommandKind.Spawn,
                Model = FactionMatcher.SpawnKey(modelName),
                Position = position,
                Heading = heading,
                I0 = healthPercent,
                I1 = accuracy,
            },
            SpawnTimeoutMilliseconds);
        if (!result.Ok || result.Ped <= 0)
        {
            _host.Log("spawn of " + modelName + " refused (" + HostStatus.Describe(result.Status) + ")");
            return null;
        }

        var mod = new ModPed(result.Ped, factionId, modelName, _now.RealMilliseconds, position)
        {
            SpawnedSequence = Snapshot?.Sequence ?? 0,
        };
        _modPeds[mod.Id] = mod;
        return mod;
    }

    private static int Index(int seed, int count) => (int)((uint)seed % (uint)count);

    private static string Format(Vec3 v) => Math.Round((double)v.X) + " " + Math.Round((double)v.Y) + " " + Math.Round((double)v.Z);

    private sealed class ModPed
    {
        public ModPed(long id, string factionId, string modelKey, long spawnedMs, Vec3 spawnPosition)
        {
            Id = id;
            FactionId = factionId;
            ModelKey = modelKey;
            SpawnedMs = spawnedMs;
            SpawnPosition = spawnPosition;
        }

        public long Id { get; }

        public string FactionId { get; }

        public string ModelKey { get; }

        public long SpawnedMs { get; }

        public Vec3 SpawnPosition { get; }

        public uint SpawnedSequence { get; set; }

        public bool AwaitingFreshHealth { get; set; }

        public double? FleeHealthRatio { get; set; }

        public bool FleeOrdered { get; set; }

        public bool Releasing { get; set; }

        public bool DeleteOrdered { get; set; }

        public long DeleteOrderedMs { get; set; }

        public string? RivalName { get; set; }

        /// <summary>Set when this ped is the rival's own, kept between his returns.</summary>
        public int? KeptRivalId { get; set; }
    }

    private sealed class KeptPed
    {
        public KeptPed(long pedId, string slot, long order)
        {
            PedId = pedId;
            Slot = slot;
            Order = order;
        }

        public long PedId { get; }

        /// <summary>Save slot of the story the rival belongs to (rival ids are per slot).</summary>
        public string Slot { get; }

        /// <summary>Kept order: the lowest is let go first.</summary>
        public long Order { get; }

        public bool Hidden { get; set; }

        /// <summary>Out of hiding for an encounter: the ped is in the mod's peds meanwhile.</summary>
        public bool Out { get; set; }

        public long MissingSinceMs { get; set; } = -1;
    }
}

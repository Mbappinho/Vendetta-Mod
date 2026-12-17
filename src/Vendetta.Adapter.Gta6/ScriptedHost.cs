using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// A scripted stand-in for the plugin, for the tests and the self-test of the native library: a clock, a
/// player and peds, with no game. Orders are answered at once; spawned peds appear in the next snapshot,
/// on screen unless told otherwise.
/// </summary>
public sealed class ScriptedHost : IGta6Host
{
    private uint _sequence;
    private long _nextPed = 100;

    public ScriptedHost()
    {
        Year = 2026;
        Month = 5;
        Day = 10;
        Hour = 12;
        Flags = PlayerFlags.Playing | PlayerFlags.HasDate | PlayerFlags.KitsRead;
        PlayerModel = 0x11111111;
    }

    public List<string> Logs { get; } = new List<string>();

    public List<string> Notifications { get; } = new List<string>();

    /// <summary>Lines sent to the game's subtitles, oldest first.</summary>
    public List<string> Subtitles { get; } = new List<string>();

    public List<HostCommand> Commands { get; } = new List<HostCommand>();

    public Dictionary<long, PedSnapshot> Peds { get; } = new Dictionary<long, PedSnapshot>();

    public bool Published { get; set; } = true;

    public bool ShouldStop { get; set; }

    public long RealMs { get; set; }

    public int Year { get; set; }

    public int Month { get; set; }

    public int Day { get; set; }

    public int Hour { get; set; }

    public int Minute { get; set; }

    public int Wanted { get; set; }

    public Vec3 Player { get; set; } = new Vec3(0f, 0f, 0f);

    public PlayerFlags Flags { get; set; }

    public uint PlayerModel { get; set; }

    public long Killer { get; set; }

    public HostKeys PendingKeys { get; set; }

    public List<uint> Scripts { get; } = new List<uint>();

    public List<uint> Kits { get; } = new List<uint>();

    /// <summary>Spawned peds start on screen (true) or off screen.</summary>
    public bool SpawnOnScreen { get; set; } = true;

    public bool RefuseSpawn { get; set; }

    /// <summary>
    /// Peds answer orders as in the game: attack puts them in combat, flee makes them run, release calms them.
    /// Off by default (the older tests set the flags themselves).
    /// </summary>
    public bool ReactToOrders { get; set; }

    /// <summary>Set by <see cref="CommandKind.SetInvincible"/>.</summary>
    public bool PlayerInvincible { get; set; }

    /// <summary>Peds kept by <see cref="CommandKind.Keep"/> (they count as the mod's from then on).</summary>
    public HashSet<long> Kept { get; } = new HashSet<long>();

    /// <summary>Kept peds hidden by <see cref="CommandKind.Hide"/> (off screen until brought back).</summary>
    public HashSet<long> Hidden { get; } = new HashSet<long>();

    /// <summary>Answer to <see cref="CommandKind.Keep"/> (Unsupported plays a plugin without the natives).</summary>
    public int KeepStatus { get; set; } = HostStatus.Ok;

    public WorldSnapshot? ReadSnapshot()
    {
        if (!Published)
        {
            return null;
        }

        var s = new WorldSnapshot
        {
            Sequence = ++_sequence,
            RealMilliseconds = RealMs,
            Year = Year,
            Month = Month,
            DayOfMonth = Day,
            Hour = Hour,
            Minute = Minute,
            WantedLevel = Wanted,
            Player = Player,
            Health = 1f,
            Flags = Flags,
            PlayerModel = PlayerModel,
            Killer = Killer,
            Keys = PendingKeys,
            Scripts = Scripts.ToArray(),
            Kits = Kits.ToArray(),
        };
        PendingKeys = HostKeys.None;
        foreach (PedSnapshot ped in Peds.Values)
        {
            s.Peds.Add(Copy(ped));
        }

        return s;
    }

    public HostResult Send(HostCommand command, int timeoutMilliseconds)
    {
        Commands.Add(command);
        switch (command.Kind)
        {
            case CommandKind.FindSpawnPoint:
                return new HostResult { Status = HostStatus.Ok, Position = new Vec3(command.Position.X + command.A + 5f, command.Position.Y, command.Position.Z) };
            case CommandKind.IsSafeToSpawn:
            case CommandKind.SetStatusKey:
                return HostResult.Of(HostStatus.Ok);
            case CommandKind.Spawn:
            case CommandKind.SpawnAmbient:
                if (RefuseSpawn)
                {
                    return HostResult.Of(HostStatus.Failed);
                }

                long id = _nextPed++;
                Peds[id] = new PedSnapshot
                {
                    Id = id,
                    Position = command.Position,
                    Health = 1f,
                    Model = ModelKey.Short(command.Model),
                    ModelKey = command.Model,
                    Group = 0xAAAA0000,
                    Flags = PedFlags.Alive | PedFlags.Armed | (SpawnOnScreen ? PedFlags.OnScreen : PedFlags.None)
                        | (command.Kind == CommandKind.Spawn ? PedFlags.Mod : PedFlags.None),
                };
                return new HostResult { Status = HostStatus.Ok, Ped = id };
            case CommandKind.SetHealth:
                if (!Peds.TryGetValue(command.Ped, out PedSnapshot? hurt))
                {
                    return HostResult.Of(HostStatus.UnknownPed);
                }

                hurt.Health = Math.Max(0, Math.Min(100, command.I0)) / 100f;
                hurt.Flags |= PedFlags.Damaged;
                if (command.I0 <= 0)
                {
                    hurt.Flags &= ~(PedFlags.Alive | PedFlags.InCombat | PedFlags.Fleeing);
                    hurt.Killer = WorldSnapshot.PlayerKiller;
                }

                return HostResult.Of(timeoutMilliseconds > 0 ? HostStatus.Ok : HostStatus.Queued);
            case CommandKind.SetInvincible:
                PlayerInvincible = command.I0 != 0;
                return HostResult.Of(HostStatus.Ok);
            case CommandKind.Attack:
            case CommandKind.Flee:
            case CommandKind.Release:
                if (ReactToOrders && Peds.TryGetValue(command.Ped, out PedSnapshot? ordered) && ordered.IsAlive)
                {
                    ordered.Flags &= ~(PedFlags.InCombat | PedFlags.Fleeing);
                    ordered.Flags |= command.Kind == CommandKind.Attack ? PedFlags.InCombat
                        : command.Kind == CommandKind.Flee ? PedFlags.Fleeing : PedFlags.None;
                }

                return HostResult.Of(timeoutMilliseconds > 0 ? HostStatus.Ok : HostStatus.Queued);
            case CommandKind.Delete:
                Peds.Remove(command.Ped);
                Kept.Remove(command.Ped);
                Hidden.Remove(command.Ped);
                return HostResult.Of(timeoutMilliseconds > 0 ? HostStatus.Ok : HostStatus.Queued);
            case CommandKind.Keep:
                if (!Peds.TryGetValue(command.Ped, out PedSnapshot? kept))
                {
                    return HostResult.Of(HostStatus.UnknownPed);
                }

                if (KeepStatus != HostStatus.Ok || !kept.IsAlive)
                {
                    return HostResult.Of(KeepStatus != HostStatus.Ok ? KeepStatus : HostStatus.Failed);
                }

                Kept.Add(command.Ped);
                kept.Flags |= PedFlags.Mod;
                return HostResult.Of(HostStatus.Ok);
            case CommandKind.Hide:
                if (!Peds.TryGetValue(command.Ped, out PedSnapshot? hidden) || !Kept.Contains(command.Ped))
                {
                    return HostResult.Of(hidden == null ? HostStatus.UnknownPed : HostStatus.Failed);
                }

                Hidden.Add(command.Ped);
                hidden.Position = command.Position;
                hidden.Flags &= ~(PedFlags.OnScreen | PedFlags.InCombat | PedFlags.Fleeing);
                return HostResult.Of(HostStatus.Ok);
            case CommandKind.Bring:
                if (!Peds.TryGetValue(command.Ped, out PedSnapshot? brought) || !Kept.Contains(command.Ped))
                {
                    return HostResult.Of(brought == null ? HostStatus.UnknownPed : HostStatus.Failed);
                }

                if (!brought.IsAlive)
                {
                    return HostResult.Of(HostStatus.Failed);
                }

                Hidden.Remove(command.Ped);
                brought.Position = command.Position;
                brought.Health = 1f;
                brought.Flags |= SpawnOnScreen ? PedFlags.OnScreen : PedFlags.None;
                return HostResult.Of(HostStatus.Ok);
            default:
                return HostResult.Of(timeoutMilliseconds > 0 ? HostStatus.Ok : HostStatus.Queued);
        }
    }

    public void Log(string message) => Logs.Add(message);

    public void Notify(string message, int durationMilliseconds) => Notifications.Add(message);

    public void Subtitle(string line, int durationMilliseconds) => Subtitles.Add(line);

    public PedSnapshot AddPed(long id, Vec3 position, uint group = 0x12345678, uint model = 0x0C07459E, PedFlags flags = PedFlags.Alive)
    {
        var ped = new PedSnapshot { Id = id, Position = position, Health = 1f, Group = group, Model = model, Flags = flags };
        Peds[id] = ped;
        return ped;
    }

    public void Advance(long milliseconds)
    {
        RealMs += milliseconds;
    }

    public IEnumerable<HostCommand> Of(CommandKind kind) => Commands.Where(c => c.Kind == kind);

    private static PedSnapshot Copy(PedSnapshot p) => new PedSnapshot
    {
        Id = p.Id,
        Position = p.Position,
        Health = p.Health,
        Model = p.Model,
        ModelKey = p.ModelKey,
        Group = p.Group,
        DeathCause = p.DeathCause,
        Killer = p.Killer,
        Flags = p.Flags,
    };
}

using System;
using System.Collections.Generic;
using Vendetta.Core.Bridge;

namespace Vendetta.Adapter.Gta6;

/// <summary>What the plugin read about the player and the screen (VD_PLAYER_* in vendetta_abi.h).</summary>
[Flags]
public enum PlayerFlags : uint
{
    None = 0,
    Dead = 0x0001,
    Arrested = 0x0002,
    InVehicle = 0x0004,
    InWater = 0x0008,
    InAir = 0x0010,
    Interior = 0x0020,
    Switching = 0x0080,
    ScriptedCamera = 0x0100,
    ScreenFaded = 0x0200,
    Loading = 0x0400,
    Conversation = 0x0800,
    Phone = 0x1000,
    Playing = 0x2000,
    HasDate = 0x4000,
    KitsRead = 0x8000,
}

/// <summary>What the plugin read about a ped (VD_PED_* in vendetta_abi.h).</summary>
[Flags]
public enum PedFlags : uint
{
    None = 0,
    Alive = 0x01,
    Fleeing = 0x02,
    InCombat = 0x04,
    Damaged = 0x08,
    OnScreen = 0x10,
    Mission = 0x20,
    Mod = 0x40,
    Armed = 0x80,
}

/// <summary>Keys pressed since the previous snapshot (VD_KEY_* in vendetta_abi.h).</summary>
[Flags]
public enum HostKeys : uint
{
    None = 0,
    Status = 0x01,
}

/// <summary>A ped the plugin follows: one the mod made, or one that fought the player.</summary>
public sealed class PedSnapshot
{
    /// <summary>The plugin's handle, never reused during a game session.</summary>
    public long Id { get; set; }

    public Vec3 Position { get; set; }

    /// <summary>Health from 0 to 1 of its maximum.</summary>
    public float Health { get; set; }

    /// <summary>GET_ENTITY_MODEL: the low 32 bits of the model key.</summary>
    public uint Model { get; set; }

    /// <summary>
    /// The whole 64-bit model key GET_ENTITY_MODEL returns (the plugin reads its full result cell), 0 when the
    /// plugin did not get one. With it, a ped whose model name nobody knows can be spawned again.
    /// </summary>
    public ulong ModelKey { get; set; }

    /// <summary>Relationship group hash.</summary>
    public uint Group { get; set; }

    /// <summary>Cause of death (weapon hash) once dead.</summary>
    public uint DeathCause { get; set; }

    /// <summary>Once dead: who killed it, <see cref="WorldSnapshot.PlayerKiller"/> for the player, 0 if unknown.</summary>
    public long Killer { get; set; }

    public PedFlags Flags { get; set; }

    public bool IsAlive => (Flags & PedFlags.Alive) != 0;

    public bool Has(PedFlags flag) => (Flags & flag) == flag;
}

/// <summary>The game as the plugin last read it (about 4 times a second).</summary>
public sealed class WorldSnapshot
{
    /// <summary>Killer id that means "the player".</summary>
    public const long PlayerKiller = -1;

    public uint Sequence { get; set; }

    /// <summary>Real milliseconds of play since the plugin started, pauses excluded.</summary>
    public long RealMilliseconds { get; set; }

    /// <summary>Game date, when <see cref="PlayerFlags.HasDate"/> is set (month as the game gives it).</summary>
    public int Year { get; set; }

    public int Month { get; set; }

    public int DayOfMonth { get; set; }

    public int Hour { get; set; }

    public int Minute { get; set; }

    public int WantedLevel { get; set; }

    public Vec3 Player { get; set; }

    /// <summary>Degrees.</summary>
    public float Heading { get; set; }

    public float Health { get; set; }

    public PlayerFlags Flags { get; set; }

    public uint PlayerModel { get; set; }

    public uint PlayerWeapon { get; set; }

    /// <summary>The player's cause of death, once dead.</summary>
    public uint DeathCause { get; set; }

    /// <summary>The player's killer (a ped id), once dead; 0 if unknown.</summary>
    public long Killer { get; set; }

    public HostKeys Keys { get; set; }

    public List<PedSnapshot> Peds { get; set; } = new List<PedSnapshot>();

    /// <summary>Name hashes of the game scripts running.</summary>
    public uint[] Scripts { get; set; } = Array.Empty<uint>();

    /// <summary>Item kits the player has equipped (clothes, mask...).</summary>
    public uint[] Kits { get; set; } = Array.Empty<uint>();

    public int MinuteOfDay => (Hour * 60) + Minute;

    public bool Has(PlayerFlags flag) => (Flags & flag) == flag;

    public PedSnapshot? Find(long id)
    {
        foreach (PedSnapshot ped in Peds)
        {
            if (ped.Id == id)
            {
                return ped;
            }
        }

        return null;
    }
}

/// <summary>Orders for the plugin (VD_CMD_* in vendetta_abi.h).</summary>
public enum CommandKind
{
    FindSpawnPoint = 1,
    IsSafeToSpawn = 2,
    Spawn = 3,
    Attack = 4,
    Flee = 5,
    Release = 6,
    Delete = 7,

    /// <summary>I0: virtual-key code of the status key. Answered at once.</summary>
    SetStatusKey = 8,

    /// <summary>In-game test: like <see cref="Spawn"/>, but the ped counts as one of the game's, not the mod's.</summary>
    SpawnAmbient = 9,

    /// <summary>In-game test: sets the ped's health to I0 percent of its maximum, the player as the cause (0 kills it).</summary>
    SetHealth = 10,

    /// <summary>In-game test: I0 = 1 makes the player invincible, 0 gives back normal damage.</summary>
    SetInvincible = 11,

    /// <summary>
    /// A newborn rival's own ped: the plugin follows it for good (it counts as the mod's) and makes it a mission
    /// entity on its next owner tick, so the game does not clean it up.
    /// </summary>
    Keep = 12,

    /// <summary>A kept ped is moved to Position, out of sight: frozen, invincible, invisible, without collision.</summary>
    Hide = 13,

    /// <summary>
    /// A kept ped comes back at Position, facing Heading: visible, free, mortal again; I0 and I1 as for
    /// <see cref="Spawn"/>. UnknownPed when the game no longer has it, Failed when it is dead.
    /// </summary>
    Bring = 14,

    /// <summary>In-game test: a script camera on the ped's face for I0 milliseconds (the ped is frozen meanwhile).</summary>
    Film = 15,
}

public sealed class HostCommand
{
    public CommandKind Kind { get; set; }

    public long Ped { get; set; }

    /// <summary>Full 64-bit model key (see <see cref="ModelKey"/>).</summary>
    public ulong Model { get; set; }

    public Vec3 Position { get; set; }

    /// <summary>Degrees.</summary>
    public float Heading { get; set; }

    /// <summary>FindSpawnPoint: minimum distance. </summary>
    public float A { get; set; }

    /// <summary>FindSpawnPoint: maximum distance.</summary>
    public float B { get; set; }

    /// <summary>
    /// Spawn and Bring: health multiplier in percent (0 keeps the game's). SetHealth: health in percent.
    /// SetInvincible: 1 or 0. Film: milliseconds.
    /// </summary>
    public int I0 { get; set; }

    /// <summary>Spawn and Bring: accuracy 0 to 100 (-1 keeps the game's).</summary>
    public int I1 { get; set; } = -1;
}

/// <summary>Status codes of the plugin (VD_OK, VD_E_*).</summary>
public static class HostStatus
{
    public const int Ok = 0;
    public const int Failed = -1;
    public const int Timeout = -2;
    public const int Stopping = -3;
    public const int UnknownPed = -4;
    public const int Unsupported = -5;
    public const int Queued = 1;

    public static string Describe(int status) => status switch
    {
        Ok => "ok",
        Failed => "failed",
        Timeout => "timed out",
        Stopping => "stopping",
        UnknownPed => "unknown ped",
        Unsupported => "unsupported",
        Queued => "queued",
        _ => "code " + status,
    };
}

public sealed class HostResult
{
    public int Status { get; set; }

    public long Ped { get; set; }

    public Vec3 Position { get; set; }

    public bool Ok => Status == HostStatus.Ok;

    public static HostResult Of(int status) => new HostResult { Status = status };
}

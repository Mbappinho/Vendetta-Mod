using System;

namespace Vendetta.Core.Bridge;

/// <summary>A position in the game world, in metres.</summary>
public readonly struct Vec3 : IEquatable<Vec3>
{
    public Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public float X { get; }

    public float Y { get; }

    public float Z { get; }

    public float DistanceTo(Vec3 other)
    {
        float dx = X - other.X;
        float dy = Y - other.Y;
        float dz = Z - other.Z;
        return (float)Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    public bool Equals(Vec3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

    public override bool Equals(object? obj) => obj is Vec3 other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = X.GetHashCode();
            hash = (hash * 397) ^ Y.GetHashCode();
            return (hash * 397) ^ Z.GetHashCode();
        }
    }

    public override string ToString() => "(" + X + ", " + Y + ", " + Z + ")";
}

/// <summary>
/// Game time as the adapter reports it. The core never reads the system clock.
/// </summary>
public readonly struct GameClock
{
    public GameClock(int day, int minuteOfDay, long realMilliseconds)
    {
        Day = day;
        MinuteOfDay = minuteOfDay;
        RealMilliseconds = realMilliseconds;
    }

    /// <summary>
    /// Day of the mod's calendar, from 0 at the start of the playthrough. One mod day is
    /// gameMinutesPerSimDay minutes of game time (balance.json), not a whole game day.
    /// </summary>
    public int Day { get; }

    /// <summary>Minute of the in-game day, 0 to 1439.</summary>
    public int MinuteOfDay { get; }

    /// <summary>Real milliseconds played since the save was loaded (pauses excluded).</summary>
    public long RealMilliseconds { get; }
}

/// <summary>Opaque handle to a ped, given by the adapter. Zero means "none".</summary>
public readonly struct PedHandle : IEquatable<PedHandle>
{
    public PedHandle(long value)
    {
        Value = value;
    }

    public long Value { get; }

    public bool IsNone => Value == 0;

    public static PedHandle None => default;

    public bool Equals(PedHandle other) => Value == other.Value;

    public override bool Equals(object? obj) => obj is PedHandle other && Equals(other);

    public override int GetHashCode() => Value.GetHashCode();

    public override string ToString() => "Ped#" + Value;
}

/// <summary>Opaque handle to a squad spawned for an encounter.</summary>
public readonly struct SquadHandle : IEquatable<SquadHandle>
{
    public SquadHandle(long value)
    {
        Value = value;
    }

    public long Value { get; }

    public bool IsNone => Value == 0;

    public bool Equals(SquadHandle other) => Value == other.Value;

    public override bool Equals(object? obj) => obj is SquadHandle other && Equals(other);

    public override int GetHashCode() => Value.GetHashCode();
}

/// <summary>How the player is moving. Encounters only start on foot or in a land vehicle.</summary>
public enum PlayerTravelMode
{
    OnFoot,
    LandVehicle,
    Aircraft,
    Boat,
}

public enum BehaviorKind
{
    Hunt,
    Ambush,
    Flee,
    Guard,
}

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

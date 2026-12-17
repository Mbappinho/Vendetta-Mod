using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Vendetta.Native;

// Mirrors of adapters/gta6/include/vendetta_abi.h. Sizes are checked by the tests and by static_assert in C++.

/// <summary>Constants of vendetta_abi.h.</summary>
public static class Abi
{
    public const uint Version = 4;
    public const int MaxPeds = 96;
    public const int MaxScripts = 256;
    public const int MaxKits = 256;
    public const int SnapshotSize = 2152;
    public const int PedSize = 56;
    public const int CommandSize = 56;
    public const int ResultSize = 32;
    public const int HostSize = 72;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VdSnapshot
{
    public uint Size;
    public uint Sequence;
    public long RealMs;
    public int Year;
    public int Month;
    public int Day;
    public int Hour;
    public int Minute;
    public int Wanted;
    public float X;
    public float Y;
    public float Z;
    public float Heading;
    public float Health;
    public uint Flags;
    public uint PlayerModel;
    public uint PlayerWeapon;
    public uint DeathCause;
    public uint Keys;
    public long Killer;
    public int PedCount;
    public int ScriptCount;
    public int KitCount;
    public uint Reserved;
    public fixed uint Scripts[Abi.MaxScripts];
    public fixed uint Kits[Abi.MaxKits];
}

[StructLayout(LayoutKind.Sequential)]
public struct VdPed
{
    public long Id;
    public float X;
    public float Y;
    public float Z;
    public float Health;
    public uint Model;
    public uint Group;
    public uint DeathCause;
    public uint Flags;
    public long Killer;
    public ulong ModelKey;
}

[StructLayout(LayoutKind.Sequential)]
public struct VdCommand
{
    public int Kind;
    public int I0;
    public long Ped;
    public ulong Model;
    public float X;
    public float Y;
    public float Z;
    public float Heading;
    public float A;
    public float B;
    public int I1;
    public int Reserved;
}

[StructLayout(LayoutKind.Sequential)]
public struct VdResult
{
    public int Status;
    public int Reserved;
    public long Ped;
    public float X;
    public float Y;
    public float Z;
    public float Reserved2;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VdHost
{
    public uint Size;
    public uint AbiVersion;
    public byte* DataDir;
    public byte* SaveDir;
    public delegate* unmanaged[Cdecl]<byte*, void> Log;
    public delegate* unmanaged[Cdecl]<byte*, int, void> Notify;
    public delegate* unmanaged[Cdecl]<VdSnapshot*, VdPed*, int, int> Snapshot;
    public delegate* unmanaged[Cdecl]<VdCommand*, VdResult*, int, int> Command;
    public delegate* unmanaged[Cdecl]<int> ShouldStop;
    public delegate* unmanaged[Cdecl]<byte*, int, void> Subtitle;
}

internal static class AbiSizes
{
    public static unsafe int Snapshot => sizeof(VdSnapshot);

    public static unsafe int Ped => sizeof(VdPed);

    public static unsafe int Command => sizeof(VdCommand);

    public static unsafe int Result => sizeof(VdResult);

    public static unsafe int Host => sizeof(VdHost);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Match() =>
        Snapshot == Abi.SnapshotSize && Ped == Abi.PedSize && Command == Abi.CommandSize && Result == Abi.ResultSize && Host == Abi.HostSize;
}

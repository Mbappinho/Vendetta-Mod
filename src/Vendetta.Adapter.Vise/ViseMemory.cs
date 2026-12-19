using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Vendetta.Adapter.Vise;

internal readonly struct HandleKey : IEquatable<HandleKey>
{
    public HandleKey(ulong lo, ulong hi)
    {
        Lo = lo;
        Hi = hi;
    }

    public ulong Lo { get; }

    public ulong Hi { get; }

    public bool IsValid => Lo != 0 || Hi != 0;

    public bool Equals(HandleKey other) => Lo == other.Lo && Hi == other.Hi;

    public override bool Equals(object? obj) => obj is HandleKey other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Lo, Hi);
}

/// <summary>
/// Reads the RAGE 9 managed scrArray behind a native output buffer. The VISE ABI has no generic
/// memory accessor, so this reads the adapter's own process through kernel32!ReadProcessMemory,
/// which fails cleanly on an unmapped address instead of faulting the game.
/// <para>
/// Layout (verified against the GTA VI 1.0.2.1 native profile and VISE-menu's MIT-licensed
/// <c>scan_managed_entity_array</c>, credited to ACDevkit/Kerosene): header words q[0..4] with the
/// element count in q[2], elements starting at +0x28, 16 bytes (lo, hi) per entity handle.
/// </para>
/// <para>
/// Ownership and lifetime: the pointer written by <c>GET_PED_NEARBY_PEDS</c> refers to a temporary
/// array owned by the game/script VM. The adapter only borrows it during the call, copies the
/// handles immediately and never allocates, frees or retains it after <see cref="TryReadEntityArray"/>.
/// </para>
/// </summary>
internal static unsafe class ViseMemory
{
    private const int MaxNearbyPeds = 256;
    private const int ArrayHeaderBytes = 0x30;
    private const int FirstElementOffset = 0x28;
    private const int ElementBytes = 16;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(
        IntPtr hProcess, IntPtr lpBaseAddress, byte* lpBuffer, nuint nSize, out nuint lpNumberOfBytesRead);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    /// <summary>
    /// Parses an array of 16-byte entity handles from the scrArray at <paramref name="arrayPointer"/>.
    /// Returns false when the array cannot be read or looks implausible; the output is cleared first.
    /// </summary>
    public static bool TryReadEntityArray(ulong arrayPointer, List<HandleKey> output)
    {
        output.Clear();
        if (arrayPointer < 0x10000)
        {
            return false;
        }

        byte* header = stackalloc byte[ArrayHeaderBytes];
        if (!TryRead(arrayPointer, header, ArrayHeaderBytes))
        {
            return false;
        }

        ulong* words = (ulong*)header;
        ulong count = words[2];
        if (count > MaxNearbyPeds)
        {
            return false;
        }

        byte* element = stackalloc byte[ElementBytes];
        for (ulong i = 0; i < count; i++)
        {
            ulong address = arrayPointer + FirstElementOffset + (i * ElementBytes);
            if (!TryRead(address, element, ElementBytes))
            {
                output.Clear();
                return false;
            }

            ulong* pair = (ulong*)element;
            if (pair[0] != 0 || pair[1] != 0)
            {
                output.Add(new HandleKey(pair[0], pair[1]));
            }
        }

        return true;
    }

    private static bool TryRead(ulong address, byte* buffer, int size)
    {
        if (address < 0x10000 || buffer == null || size <= 0)
        {
            return false;
        }

        return ReadProcessMemory(GetCurrentProcess(), (IntPtr)(nuint)address, buffer, (nuint)size, out nuint read)
            && read == (nuint)size;
    }
}

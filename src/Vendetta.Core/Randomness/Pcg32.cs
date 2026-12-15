using System;
using System.Collections.Generic;

namespace Vendetta.Core.Randomness;

/// <summary>
/// PCG32 (XSH RR) random number generator, after M. O'Neill's reference implementation.
/// Vendetta never uses <see cref="System.Random"/>: its algorithm differs between
/// .NET Framework and .NET 8, which would make the game and the simulator disagree.
/// </summary>
public sealed class Pcg32
{
    private const ulong Multiplier = 6364136223846793005UL;

    private ulong _state;
    private readonly ulong _increment;

    /// <summary>Seeds a generator the way <c>pcg32_srandom_r(initstate, initseq)</c> does.</summary>
    public Pcg32(ulong seed, ulong stream)
    {
        _state = 0UL;
        _increment = (stream << 1) | 1UL;
        NextUInt();
        _state = unchecked(_state + seed);
        NextUInt();
    }

    private Pcg32(ulong state, ulong increment, bool _)
    {
        _state = state;
        _increment = increment | 1UL;
    }

    /// <summary>Internal state, saved with the game so that a load resumes the same sequence.</summary>
    public ulong State => _state;

    /// <summary>Stream selector (always odd).</summary>
    public ulong Increment => _increment;

    /// <summary>Rebuilds a generator from a saved <see cref="State"/> and <see cref="Increment"/>.</summary>
    public static Pcg32 FromState(ulong state, ulong increment) => new Pcg32(state, increment, true);

    public uint NextUInt()
    {
        ulong old = _state;
        _state = unchecked(old * Multiplier + _increment);
        uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xorShifted >> rot) | (xorShifted << ((-rot) & 31));
    }

    /// <summary>Uniform integer in [0, maxExclusive), without modulo bias.</summary>
    public int NextInt(int maxExclusive)
    {
        if (maxExclusive <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Must be positive.");
        }

        uint bound = (uint)maxExclusive;
        uint threshold = unchecked(0u - bound) % bound;
        while (true)
        {
            uint r = NextUInt();
            if (r >= threshold)
            {
                return (int)(r % bound);
            }
        }
    }

    /// <summary>Uniform integer in [minInclusive, maxExclusive).</summary>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Must be greater than minInclusive.");
        }

        return minInclusive + NextInt(maxExclusive - minInclusive);
    }

    /// <summary>Uniform double in [0, 1), with 32 bits of precision.</summary>
    public double NextDouble() => NextUInt() * (1.0 / 4294967296.0);

    /// <summary>True with probability <paramref name="probability"/> (clamped to [0, 1]).</summary>
    public bool Chance(double probability)
    {
        if (probability <= 0.0)
        {
            return false;
        }

        if (probability >= 1.0)
        {
            return true;
        }

        return NextDouble() < probability;
    }

    public T Pick<T>(IReadOnlyList<T> items)
    {
        if (items == null || items.Count == 0)
        {
            throw new ArgumentException("Cannot pick from an empty list.", nameof(items));
        }

        return items[NextInt(items.Count)];
    }

    /// <summary>
    /// Index drawn with probability proportional to its weight. Negative weights count as zero.
    /// Returns -1 when every weight is zero.
    /// </summary>
    public int PickWeighted(IReadOnlyList<double> weights)
    {
        if (weights == null)
        {
            throw new ArgumentNullException(nameof(weights));
        }

        double total = 0.0;
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i] > 0.0)
            {
                total += weights[i];
            }
        }

        if (total <= 0.0)
        {
            return -1;
        }

        double roll = NextDouble() * total;
        int last = -1;
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i] <= 0.0)
            {
                continue;
            }

            last = i;
            roll -= weights[i];
            if (roll < 0.0)
            {
                return i;
            }
        }

        return last;
    }
}

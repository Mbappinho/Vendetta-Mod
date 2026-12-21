using System;
using System.Collections.Generic;
using System.Linq;

namespace Vendetta.Core.Randomness;

/// <summary>Serializable state of one stream.</summary>
public sealed class RngStreamState
{
    public ulong State { get; set; }

    public ulong Increment { get; set; }
}

/// <summary>
/// The set of random streams of one playthrough, all derived from a single master seed.
/// </summary>
public sealed class RngSet
{
    private readonly Dictionary<RngStream, Pcg32> _streams = new Dictionary<RngStream, Pcg32>();

    public RngSet(ulong masterSeed)
    {
        MasterSeed = masterSeed;
    }

    public ulong MasterSeed { get; }

    /// <summary>The generator of a stream, created from the master seed on first use.</summary>
    public Pcg32 this[RngStream stream]
    {
        get
        {
            if (!_streams.TryGetValue(stream, out Pcg32? rng))
            {
                rng = new Pcg32(MasterSeed, (ulong)stream);
                _streams.Add(stream, rng);
            }

            return rng;
        }
    }

    /// <summary>Snapshot of every stream used so far, keyed by stream name, in a stable order.</summary>
    public SortedDictionary<string, RngStreamState> Capture()
    {
        var result = new SortedDictionary<string, RngStreamState>(StringComparer.Ordinal);
        foreach (KeyValuePair<RngStream, Pcg32> pair in _streams.OrderBy(p => (ulong)p.Key))
        {
            result[pair.Key.ToString()] = new RngStreamState { State = pair.Value.State, Increment = pair.Value.Increment };
        }

        return result;
    }

    /// <summary>Rebuilds a set from a master seed and a snapshot made by <see cref="Capture"/>.</summary>
    public static RngSet Restore(ulong masterSeed, IDictionary<string, RngStreamState>? snapshot)
    {
        var set = new RngSet(masterSeed);
        if (snapshot == null)
        {
            return set;
        }

        foreach (KeyValuePair<string, RngStreamState> pair in snapshot)
        {
            if (pair.Value != null
                && Enum.TryParse(pair.Key, ignoreCase: false, out RngStream stream)
                && Enum.IsDefined(typeof(RngStream), stream))
            {
                set._streams[stream] = Pcg32.FromState(pair.Value.State, pair.Value.Increment);
            }
        }

        return set;
    }
}

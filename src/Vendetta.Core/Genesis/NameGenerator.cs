using System;
using System.Collections.Generic;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Core.Genesis;

/// <summary>Draws fictional names that are unique among living rivals.</summary>
public sealed class NameGenerator
{
    private const int RandomAttempts = 64;
    private readonly NameFile _names;

    public NameGenerator(NameFile names)
    {
        _names = names ?? throw new ArgumentNullException(nameof(names));
    }

    public RivalName Generate(string factionId, Pcg32 rng, ISet<string> taken, string language = "fr")
    {
        NamePool pool = _names.PoolFor(factionId)
            ?? throw new InvalidOperationException("No name pool for faction " + factionId);
        List<string> nicknames = pool.NicknamesFor(language);

        for (int attempt = 0; attempt < RandomAttempts; attempt++)
        {
            var candidate = new RivalName
            {
                First = rng.Pick(pool.First),
                Nickname = rng.Pick(nicknames),
                Last = rng.Pick(pool.Last),
            };
            if (!taken.Contains(candidate.Key))
            {
                return candidate;
            }
        }

        // Pool nearly exhausted: scan every combination from a random starting point.
        int total = pool.First.Count * nicknames.Count * pool.Last.Count;
        int start = rng.NextInt(total);
        for (int offset = 0; offset < total; offset++)
        {
            int index = (start + offset) % total;
            var candidate = new RivalName
            {
                First = pool.First[index % pool.First.Count],
                Nickname = nicknames[(index / pool.First.Count) % nicknames.Count],
                Last = pool.Last[index / (pool.First.Count * nicknames.Count)],
            };
            if (!taken.Contains(candidate.Key))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Every name of the pool for " + factionId + " is taken.");
    }
}

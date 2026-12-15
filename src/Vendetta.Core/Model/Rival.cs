using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Vendetta.Core.Model;

/// <summary>
/// A named rival. It is pure data: the ped in the game is only a temporary embodiment,
/// spawned for an encounter and removed afterwards.
/// </summary>
public sealed class Rival
{
    public int Id { get; set; }

    public RivalName Name { get; set; } = new RivalName();

    public RivalKind Kind { get; set; }

    public string FactionId { get; set; } = string.Empty;

    /// <summary>Rank index, 1-based, into the faction's rank list.</summary>
    public int Rank { get; set; } = 1;

    /// <summary>Reputation, 0 to 1000. Drives promotions and power struggles.</summary>
    public int Renown { get; set; }

    public List<string> Traits { get; set; } = new List<string>();

    /// <summary>Traits the player has already seen at work, shown in the journal and on the intro card.</summary>
    public List<string> RevealedTraits { get; set; } = new List<string>();

    public List<Scar> Scars { get; set; } = new List<Scar>();

    public List<MemoryEntry> Memory { get; set; } = new List<MemoryEntry>();

    public HateTable Hate { get; set; } = new HateTable();

    public RivalStatus Status { get; set; } = RivalStatus.Active;

    public int AvailableFromDay { get; set; }

    public Appearance Appearance { get; set; } = new Appearance();

    public int CreatedDay { get; set; }

    public int LastEncounterDay { get; set; }

    /// <summary>Police rival only: escapes the player made while this rival was active.</summary>
    public int EscapeCount { get; set; }

    /// <summary>How many times the rival already cheated death (trait "unkillable").</summary>
    public int CheatDeathUses { get; set; }

    /// <summary>True for an opening boss created without any memory of the player.</summary>
    public bool IsOpeningBoss { get; set; }

    [JsonIgnore]
    public bool IsAlive => Status != RivalStatus.Dead && Status != RivalStatus.Retired;

    public const int MaxRenown = 1000;

    public void AddRenown(int amount) => Renown = Math.Max(0, Math.Min(MaxRenown, Renown + amount));

    /// <summary>True if at least one memory involves the player (any slot).</summary>
    [JsonIgnore]
    public bool KnowsPlayer => Memory.Any(m => m.Protagonist.HasValue);

    /// <summary>
    /// Adds a memory and keeps the list within <paramref name="maxEntries"/>.
    /// When full, the oldest two memories of the same kind are merged; failing that,
    /// the oldest memory is dropped. The first contact and the heaviest memory are always kept.
    /// </summary>
    public void AddMemory(MemoryEntry entry, int maxEntries)
    {
        if (entry == null)
        {
            throw new ArgumentNullException(nameof(entry));
        }

        if (maxEntries < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries), "Must keep at least two memories.");
        }

        Memory.Add(entry);
        while (Memory.Count > maxEntries)
        {
            CompactOnce();
        }
    }

    /// <summary>The memory a taunt or an intro card should mention first.</summary>
    public MemoryEntry? HeaviestMemory()
    {
        MemoryEntry? best = null;
        foreach (MemoryEntry m in Memory)
        {
            // Ties go to the most recent memory.
            if (best == null || m.Weight >= best.Weight)
            {
                best = m;
            }
        }

        return best;
    }

    private void CompactOnce()
    {
        int protectedFirst = 0;
        int protectedHeaviest = IndexOfHeaviest();

        // Oldest pair of the same kind, both unprotected: keep the newer one with the higher weight.
        for (int i = 0; i < Memory.Count; i++)
        {
            if (i == protectedFirst || i == protectedHeaviest)
            {
                continue;
            }

            for (int j = i + 1; j < Memory.Count; j++)
            {
                if (j == protectedHeaviest || Memory[j].Kind != Memory[i].Kind)
                {
                    continue;
                }

                Memory[j].Weight = Math.Max(Memory[j].Weight, Memory[i].Weight);
                Memory.RemoveAt(i);
                return;
            }
        }

        // No pair: drop the oldest unprotected memory.
        for (int i = 0; i < Memory.Count; i++)
        {
            if (i != protectedFirst && i != protectedHeaviest)
            {
                Memory.RemoveAt(i);
                return;
            }
        }
    }

    private int IndexOfHeaviest()
    {
        int index = -1;
        int weight = int.MinValue;
        for (int i = 0; i < Memory.Count; i++)
        {
            // Earliest wins ties, so the protected memory stays stable while compacting.
            if (Memory[i].Weight > weight)
            {
                weight = Memory[i].Weight;
                index = i;
            }
        }

        return index;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Core.Genesis;

/// <summary>Draws traits by weight, at most one per exclusive group.</summary>
public sealed class TraitPicker
{
    private readonly TraitFile _traits;

    public TraitPicker(TraitFile traits)
    {
        _traits = traits ?? throw new ArgumentNullException(nameof(traits));
    }

    /// <summary>Adds up to <paramref name="count"/> traits to <paramref name="existing"/>, respecting groups.</summary>
    public List<string> Pick(RivalKind kind, int count, Pcg32 rng, IEnumerable<string>? existing = null)
    {
        var result = new List<string>(existing ?? Enumerable.Empty<string>());
        var usedGroups = new HashSet<string>(
            result.Select(id => _traits.Traits.FirstOrDefault(t => t.Id == id)?.Group ?? string.Empty),
            StringComparer.Ordinal);

        int target = result.Count + count;
        while (result.Count < target)
        {
            List<TraitDefinition> candidates = _traits.Traits
                .Where(t => t.Weight > 0
                    && !usedGroups.Contains(t.Group)
                    && (t.AllowedKinds.Count == 0 || t.AllowedKinds.Contains(kind.ToString())))
                .ToList();
            int index = rng.PickWeighted(candidates.Select(t => t.Weight).ToList());
            if (index < 0)
            {
                break;
            }

            TraitDefinition chosen = candidates[index];
            result.Add(chosen.Id);
            usedGroups.Add(chosen.Group);
        }

        return result;
    }

    /// <summary>Adds a specific trait unless its group is already taken. Returns true if added.</summary>
    public bool TryAdd(List<string> traits, string traitId)
    {
        TraitDefinition? trait = _traits.Traits.FirstOrDefault(t => t.Id == traitId);
        if (trait == null || traits.Contains(traitId))
        {
            return false;
        }

        bool groupTaken = traits.Any(id => _traits.Traits.FirstOrDefault(t => t.Id == id)?.Group == trait.Group);
        if (groupTaken)
        {
            return false;
        }

        traits.Add(traitId);
        return true;
    }
}

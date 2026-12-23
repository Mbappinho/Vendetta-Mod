using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Model;

namespace Vendetta.Core.Data;

public sealed class RankDefinition
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Optional localized rank names keyed by language code (e.g. "fr", "en").</summary>
    public Dictionary<string, string>? Names { get; set; }

    public int Slots { get; set; }

    /// <summary>Gang ranks: renown needed to be promoted into this rank.</summary>
    public int? PromoteAt { get; set; }

    /// <summary>Police ranks: escapes needed to reach this rank.</summary>
    public int? EscapesAt { get; set; }

    /// <summary>In-game days between two returns of a rival of this rank.</summary>
    public int ReturnCooldownDays { get; set; } = 2;

    /// <summary>Escort size, inclusive bounds.</summary>
    public int EscortMin { get; set; }

    public int EscortMax { get; set; }

    public bool WithVehicle { get; set; }

    /// <summary>Base combat strength before traits and scars.</summary>
    public int BasePower { get; set; } = 5;

    public string LocalizedName(string? language) => LocalizedText.Pick(Names, language, Name);
}

public sealed class FactionDefinition
{
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Optional localized display names keyed by language code (e.g. "fr", "en").</summary>
    public Dictionary<string, string>? DisplayNames { get; set; }

    public RivalKind Kind { get; set; }

    public string? Flavor { get; set; }

    /// <summary>Optional localized flavor descriptions keyed by language code (e.g. "fr", "en").</summary>
    public Dictionary<string, string>? Flavors { get; set; }

    public List<string> Zones { get; set; } = new List<string>();

    /// <summary>Ranks from lowest (index 0, rank 1) to highest.</summary>
    public List<RankDefinition> Ranks { get; set; } = new List<RankDefinition>();

    public List<string> PreferredWeapons { get; set; } = new List<string>();

    public List<string> PreferredVehicles { get; set; } = new List<string>();

    /// <summary>Police factions: how many rivals may be active at once.</summary>
    public int? MaxActive { get; set; }

    /// <summary>Per-adapter recognition keys, opaque to the core (null = not known yet).</summary>
    public Dictionary<string, JToken?> AdapterKeys { get; set; } = new Dictionary<string, JToken?>();

    /// <summary>Sum of the slots of every rank.</summary>
    public int Capacity
    {
        get
        {
            int total = 0;
            foreach (RankDefinition rank in Ranks)
            {
                total += rank.Slots;
            }

            return MaxActive.HasValue && MaxActive.Value < total ? MaxActive.Value : total;
        }
    }

    /// <summary>The rank definition for a 1-based rank number.</summary>
    public RankDefinition RankAt(int rank) => Ranks[rank - 1];

    public string LocalizedDisplayName(string? language) => LocalizedText.Pick(DisplayNames, language, DisplayName);

    public string? LocalizedFlavor(string? language) =>
        Flavor == null && (Flavors == null || Flavors.Count == 0)
            ? null
            : LocalizedText.Pick(Flavors, language, Flavor ?? string.Empty);
}

internal static class LocalizedText
{
    public static string Pick(Dictionary<string, string>? values, string? language, string fallback)
    {
        if (values == null || values.Count == 0 || string.IsNullOrWhiteSpace(language))
        {
            return fallback;
        }

        string target = language!.Trim();
        if (TryFind(values, target, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact!;
        }

        int sep = target.IndexOfAny(new[] { '-', '_' });
        if (sep > 0)
        {
            string baseTag = target.Substring(0, sep);
            if (TryFind(values, baseTag, out string? shortMatch) && !string.IsNullOrWhiteSpace(shortMatch))
            {
                return shortMatch!;
            }
        }

        if (TryFind(values, "fr", out string? fr) && !string.IsNullOrWhiteSpace(fr))
        {
            return fr!;
        }

        return fallback;
    }

    public static bool TryFind<T>(Dictionary<string, T> map, string key, out T value)
    {
        foreach (KeyValuePair<string, T> pair in map)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = default!;
        return false;
    }
}

public sealed class FactionFile
{
    public int SchemaVersion { get; set; }

    public List<FactionDefinition> Factions { get; set; } = new List<FactionDefinition>();
}

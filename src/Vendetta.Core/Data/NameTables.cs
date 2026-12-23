using System.Collections.Generic;

namespace Vendetta.Core.Data;

/// <summary>Fictional name pools. Any resemblance to real people is unintended.</summary>
public sealed class NamePool
{
    public List<string> First { get; set; } = new List<string>();

    public List<string> Last { get; set; } = new List<string>();

    public List<string> Nicknames { get; set; } = new List<string>();

    /// <summary>Optional localized nicknames keyed by language code (e.g. "en"). Falls back to <see cref="Nicknames"/>.</summary>
    public Dictionary<string, List<string>>? NicknamesByLanguage { get; set; }

    public List<string> NicknamesFor(string? language)
    {
        if (NicknamesByLanguage == null || NicknamesByLanguage.Count == 0 || string.IsNullOrWhiteSpace(language))
        {
            return Nicknames;
        }

        string target = language!.Trim();
        if (LocalizedText.TryFind(NicknamesByLanguage, target, out List<string>? exact) && exact != null && exact.Count > 0)
        {
            return exact;
        }

        int sep = target.IndexOfAny(new[] { '-', '_' });
        if (sep > 0)
        {
            string baseTag = target.Substring(0, sep);
            if (LocalizedText.TryFind(NicknamesByLanguage, baseTag, out List<string>? shortMatch) && shortMatch != null && shortMatch.Count > 0)
            {
                return shortMatch;
            }
        }

        return Nicknames;
    }
}

public sealed class NameFile
{
    public int SchemaVersion { get; set; }

    /// <summary>Pools by faction id. The "default" pool serves factions without their own.</summary>
    public Dictionary<string, NamePool> Pools { get; set; } = new Dictionary<string, NamePool>();

    public const string DefaultPool = "default";

    public NamePool? PoolFor(string factionId)
    {
        if (Pools.TryGetValue(factionId, out NamePool? pool))
        {
            return pool;
        }

        return Pools.TryGetValue(DefaultPool, out NamePool? fallback) ? fallback : null;
    }
}

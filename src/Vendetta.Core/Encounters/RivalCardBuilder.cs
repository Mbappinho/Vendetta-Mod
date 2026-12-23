using System;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Model;

namespace Vendetta.Core.Encounters;

/// <summary>Builds the data of the intro card: who he is and why he is back, in under 5 seconds.</summary>
public sealed class RivalCardBuilder
{
    private readonly GameData _data;

    public RivalCardBuilder(GameData data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
    }

    /// <summary>Language code of trait names (fr or en).</summary>
    public string Language { get; set; } = "fr";

    public RivalCard Build(Rival rival, int day)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        var card = new RivalCard
        {
            RivalId = rival.Id,
            Name = rival.Name.ToString(),
            RankName = faction != null && rival.Rank >= 1 && rival.Rank <= faction.Ranks.Count ? faction.RankAt(rival.Rank).LocalizedName(Language) : string.Empty,
            FactionName = faction?.LocalizedDisplayName(Language) ?? rival.FactionId,
            KnownTraits = rival.RevealedTraits.Select(TraitName).ToList(),
            Scars = rival.Scars.Select(s => s.Cause).ToList(),
        };

        MemoryEntry? memory = rival.Memory.Where(m => m.Protagonist.HasValue).OrderBy(m => m.Weight).ThenBy(m => m.Day).LastOrDefault();
        if (memory != null)
        {
            card.ContextKind = memory.Kind;
            card.ContextDaysAgo = Math.Max(0, day - memory.Day);
            card.ContextZone = memory.Zone;
            card.ContextDetail = memory.Detail;
        }

        return card;
    }

    private string TraitName(string traitId)
    {
        TraitDefinition? trait = _data.Trait(traitId);
        if (trait == null)
        {
            return traitId;
        }

        foreach (var pair in trait.Name)
        {
            if (string.Equals(pair.Key, Language, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return trait.Name.Values.FirstOrDefault() ?? traitId;
    }
}

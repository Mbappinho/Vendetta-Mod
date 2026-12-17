using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Dialogue;

namespace Vendetta.Core.Data;

/// <summary>Everything loaded from the data folder, validated and ready to use.</summary>
public sealed class GameData
{
    public GameData(FactionFile factions, TraitFile traits, NameFile names, BalanceFile balance, TauntFile? taunts = null)
    {
        Taunts = taunts ?? new TauntFile();
        Factions = factions ?? throw new ArgumentNullException(nameof(factions));
        Traits = traits ?? throw new ArgumentNullException(nameof(traits));
        Names = names ?? throw new ArgumentNullException(nameof(names));
        Balance = balance ?? throw new ArgumentNullException(nameof(balance));
    }

    public FactionFile Factions { get; }

    public TraitFile Traits { get; }

    public NameFile Names { get; }

    public BalanceFile Balance { get; }

    /// <summary>taunts.json; empty when the file is missing (rivals then say nothing).</summary>
    public TauntFile Taunts { get; }

    public FactionDefinition? Faction(string id) =>
        Factions.Factions.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));

    public TraitDefinition? Trait(string id) =>
        Traits.Traits.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));

    public IEnumerable<FactionDefinition> Gangs => Factions.Factions.Where(f => f.Kind == Model.RivalKind.Gang);
}

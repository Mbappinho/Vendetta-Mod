using System;
using System.Collections.Generic;
using Vendetta.Core.Data;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Recognises the faction of a game ped from the gta6 keys of factions.json (relationship group first,
/// then model), and knows which models the mod spawns for each faction.
/// </summary>
public sealed class FactionMatcher
{
    private readonly Dictionary<string, FactionKeys> _keys = new Dictionary<string, FactionKeys>(StringComparer.Ordinal);
    private readonly List<string> _order = new List<string>();
    private readonly HashSet<uint> _policeGroups;
    private readonly Dictionary<uint, string> _modelNames = new Dictionary<uint, string>();

    public FactionMatcher(GameData data, Gta6Config config)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        if (config == null)
        {
            throw new ArgumentNullException(nameof(config));
        }

        var errors = new List<string>();
        _policeGroups = Gta6Config.Hashes(config.PoliceGroups);
        foreach (FactionDefinition faction in data.Factions.Factions)
        {
            faction.AdapterKeys.TryGetValue("gta6", out var token);
            FactionKeys keys = FactionKeys.Parse(faction.Id, token, errors);
            _keys[faction.Id] = keys;
            _order.Add(faction.Id);
            foreach (string name in keys.SpawnModels)
            {
                _modelNames[ModelKey.Short(ModelKey.Of(name))] = name;
            }

            if (faction.Kind == RivalKind.Police)
            {
                _policeGroups.UnionWith(keys.Groups);
            }
        }

        if (config.UnknownEnemyFaction != null)
        {
            FactionDefinition? fallback = data.Faction(config.UnknownEnemyFaction);
            if (fallback == null || fallback.Kind != RivalKind.Gang)
            {
                errors.Add(Gta6Config.FileName + ": unknownEnemyFaction \"" + config.UnknownEnemyFaction + "\" is not a gang of factions.json.");
            }
            else
            {
                UnknownEnemyFaction = fallback.Id;
            }
        }

        if (errors.Count > 0)
        {
            throw new DataValidationException(errors);
        }
    }

    public string? UnknownEnemyFaction { get; }

    public bool IsPolice(PedSnapshot ped) => ped != null && _policeGroups.Contains(ped.Group);

    /// <summary>
    /// The faction of a game ped, or null. <paramref name="noWantedLevel"/>: the ped started fighting the
    /// player while the police did not want him, the only case where an unknown enemy gets the stopgap faction.
    /// </summary>
    public string? FactionOf(PedSnapshot ped, bool noWantedLevel)
    {
        if (ped == null)
        {
            return null;
        }

        foreach (string id in _order)
        {
            if (_keys[id].Groups.Contains(ped.Group))
            {
                return id;
            }
        }

        foreach (string id in _order)
        {
            if (_keys[id].Models.Contains(ped.Model))
            {
                return id;
            }
        }

        if (UnknownEnemyFaction != null && noWantedLevel && !IsPolice(ped))
        {
            return UnknownEnemyFaction;
        }

        return null;
    }

    public IReadOnlyList<string> SpawnModels(string factionId) =>
        _keys.TryGetValue(factionId ?? string.Empty, out FactionKeys? keys) ? keys.SpawnModels : (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>
    /// The model name when the mod knows it (a spawn model, or a name ScriptHook VI knows), else the whole 64-bit key
    /// in hexadecimal when the plugin read it (wholeKey), else the 32-bit hash in hexadecimal.
    /// </summary>
    public string ModelKeyOf(uint model, ulong wholeKey = 0)
    {
        if (_modelNames.TryGetValue(model, out string? name))
        {
            return name;
        }

        string? known = GameModels.NameOf(model);
        if (known != null)
        {
            return known;
        }

        return wholeKey != 0 && ModelKey.Short(wholeKey) == model ? Gta6Config.FormatWholeKey(wholeKey) : Gta6Config.FormatHash(model);
    }

    /// <summary>The key to spawn a model key with: the whole key it holds, or the key of the name.</summary>
    public static ulong SpawnKey(string modelKey) => Gta6Config.ParseWholeKey(modelKey) ?? ModelKey.Of(modelKey);

    /// <summary>
    /// The model to spawn for a rival's saved model key: the name itself, the whole 64-bit key, or the name behind a
    /// bare 32-bit hash (a rival born before the hash was known). Null when the 32-bit hash is not in any table.
    /// </summary>
    public string? SpawnableName(string? modelKey)
    {
        if (IsSpawnable(modelKey))
        {
            return modelKey!.Trim();
        }

        uint? hash = Gta6Config.ParseHash(modelKey);
        if (!hash.HasValue)
        {
            return null;
        }

        string name = ModelKeyOf(hash.Value);
        return IsSpawnable(name) ? name : null;
    }

    /// <summary>A model key the mod can spawn: a model name or a whole 64-bit key. A bare 32-bit hash cannot be spawned.</summary>
    public static bool IsSpawnable(string? modelKey) =>
        !string.IsNullOrWhiteSpace(modelKey) && Gta6Config.ParseHash(modelKey) == null;
}

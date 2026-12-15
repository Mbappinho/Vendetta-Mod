using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Vendetta.Core.Data;

/// <summary>
/// balance.json: a base preset ("normal") and presets that only list what they change.
/// </summary>
public sealed class BalanceFile
{
    public const string BasePreset = "normal";

    public int SchemaVersion { get; set; }

    public string DefaultPreset { get; set; } = BasePreset;

    /// <summary>Raw presets; "normal" is complete, the others hold overrides only.</summary>
    public Dictionary<string, JObject> Presets { get; set; } = new Dictionary<string, JObject>();

    /// <summary>The settings of a preset: code defaults, then "normal", then the preset's overrides.</summary>
    public BalanceSettings Resolve(string? presetName = null)
    {
        string name = string.IsNullOrEmpty(presetName) ? DefaultPreset : presetName!;
        var settings = new BalanceSettings();
        var serializer = JsonSerializer.Create(DataLoader.SerializerSettings);

        if (Presets.TryGetValue(BasePreset, out JObject? basePreset))
        {
            using (var reader = basePreset.CreateReader())
            {
                serializer.Populate(reader, settings);
            }
        }

        if (!string.Equals(name, BasePreset, StringComparison.Ordinal))
        {
            if (!Presets.TryGetValue(name, out JObject? overrides))
            {
                throw new KeyNotFoundException("Unknown balance preset: " + name);
            }

            using (var reader = overrides.CreateReader())
            {
                serializer.Populate(reader, settings);
            }
        }

        return settings;
    }
}

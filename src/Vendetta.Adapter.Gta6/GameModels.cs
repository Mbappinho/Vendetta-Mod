using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// The ped and object model names that ScriptHook VI knows for GTA 6 build 1794606036 (its model_names.inc,
/// embedded at build time). GET_ENTITY_MODEL only gives the low 32 bits of a model's key: this table turns
/// them back into a name the mod can spawn, so that a rival comes back with the model he was born with.
/// </summary>
public static class GameModels
{
    private const string ResourceName = "Vendetta.Adapter.Gta6.model_names.inc";

    private static readonly Lazy<Dictionary<uint, string>> ByShortKey = new Lazy<Dictionary<uint, string>>(Load);

    /// <summary>Number of names known.</summary>
    public static int Count => ByShortKey.Value.Count;

    /// <summary>The model name behind a GET_ENTITY_MODEL value, or null when the table does not have it.</summary>
    public static string? NameOf(uint model) => ByShortKey.Value.TryGetValue(model, out string? name) ? name : null;

    internal static Dictionary<uint, string> Parse(string text)
    {
        var names = new Dictionary<uint, string>();
        foreach (Match match in Regex.Matches(text, "\"([^\"\\r\\n]+)\""))
        {
            string name = match.Groups[1].Value.Trim().ToLowerInvariant();
            uint key = ModelKey.Short(ModelKey.Of(name));
            if (!names.ContainsKey(key))
            {
                names[key] = name;
            }
        }

        return names;
    }

    private static Dictionary<uint, string> Load()
    {
        using (Stream? stream = typeof(GameModels).GetTypeInfo().Assembly.GetManifestResourceStream(ResourceName))
        {
            if (stream == null)
            {
                return new Dictionary<uint, string>();
            }

            using (var reader = new StreamReader(stream))
            {
                return Parse(reader.ReadToEnd());
            }
        }
    }
}

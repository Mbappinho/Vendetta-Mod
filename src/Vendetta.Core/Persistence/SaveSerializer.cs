using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Vendetta.Core.Model;

namespace Vendetta.Core.Persistence;

public enum LoadStatus
{
    Loaded,
    Missing,
    Corrupt,

    /// <summary>Written by a newer version of the mod: never loaded, never overwritten.</summary>
    FutureVersion,
}

public sealed class LoadResult
{
    public LoadStatus Status { get; set; }

    public SaveFile? File { get; set; }

    /// <summary>Schema version found in the file, before migration.</summary>
    public int FileVersion { get; set; }

    public string? Error { get; set; }
}

/// <summary>
/// Turns a save into JSON and back. Output is stable: saving, loading and saving again gives the
/// same text (invariant INV-10). Older schemas are migrated step by step on load.
/// </summary>
public sealed class SaveSerializer
{
    public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
    {
        ContractResolver = new DefaultContractResolver
        {
            NamingStrategy = new CamelCaseNamingStrategy { ProcessDictionaryKeys = false, OverrideSpecifiedNames = true },
        },
        Converters = { new StringEnumConverter { AllowIntegerValues = false } },
        MissingMemberHandling = MissingMemberHandling.Ignore,
        NullValueHandling = NullValueHandling.Include,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        DateParseHandling = DateParseHandling.None,
        FloatParseHandling = FloatParseHandling.Double,
        Culture = CultureInfo.InvariantCulture,
        Formatting = Formatting.Indented,
    };

    private readonly IReadOnlyDictionary<int, Action<JObject>> _migrations;
    private readonly int _currentVersion;

    /// <summary>The serializer of the shipped schema.</summary>
    public SaveSerializer()
        : this(new Dictionary<int, Action<JObject>>(), SaveFile.CurrentSchemaVersion)
    {
    }

    /// <param name="migrations">Step N upgrades a version-N document to N + 1, in place.</param>
    /// <param name="currentVersion">The version this build writes.</param>
    public SaveSerializer(IReadOnlyDictionary<int, Action<JObject>> migrations, int currentVersion)
    {
        _migrations = migrations ?? throw new ArgumentNullException(nameof(migrations));
        _currentVersion = currentVersion;
    }

    public int CurrentVersion => _currentVersion;

    public string Serialize(SaveFile file)
    {
        if (file == null)
        {
            throw new ArgumentNullException(nameof(file));
        }

        file.Format = SaveFile.FileFormat;
        file.SchemaVersion = _currentVersion;
        file.World.SchemaVersion = _currentVersion;
        return JsonConvert.SerializeObject(file, Settings);
    }

    public LoadResult Deserialize(string json)
    {
        JObject root;
        try
        {
            root = Parse(json);
        }
        catch (JsonException ex)
        {
            return Corrupt("not valid JSON: " + ex.Message, 0);
        }

        if (!string.Equals((string?)root["format"], SaveFile.FileFormat, StringComparison.Ordinal))
        {
            return Corrupt("not a Vendetta save", 0);
        }

        JToken? versionToken = root["schemaVersion"];
        long rawVersion;
        try
        {
            rawVersion = versionToken?.Type == JTokenType.Integer ? (long)versionToken : 0;
        }
        catch (OverflowException)
        {
            return Corrupt("invalid schema version", 0);
        }

        if (rawVersion < 1)
        {
            return Corrupt("missing schema version", 0);
        }

        if (rawVersion > int.MaxValue)
        {
            return Corrupt("invalid schema version", 0);
        }

        int version = (int)rawVersion;
        if (version > _currentVersion)
        {
            return new LoadResult { Status = LoadStatus.FutureVersion, FileVersion = version, Error = "written by a newer version of Vendetta (schema " + version + ")" };
        }

        int fileVersion = version;
        try
        {
            while (version < _currentVersion)
            {
                if (!_migrations.TryGetValue(version, out Action<JObject>? migrate))
                {
                    return Corrupt("no migration from schema " + version, fileVersion);
                }

                migrate(root);
                version++;
                root["schemaVersion"] = version;
                if (root["world"] is JObject world)
                {
                    world["schemaVersion"] = version;
                }
            }

            SaveFile? file = root.ToObject<SaveFile>(JsonSerializer.Create(Settings));
            string? problem = file == null ? "empty save" : Check(file);
            if (problem != null)
            {
                return Corrupt(problem, fileVersion);
            }

            // Re-wrap sorted dictionaries with Ordinal ordering so INV-10 holds under non-invariant OS cultures.
            file!.World.RngStreams = new SortedDictionary<string, Vendetta.Core.Randomness.RngStreamState>(file.World.RngStreams, StringComparer.Ordinal);
            file.World.Factions = new SortedDictionary<string, Vendetta.Core.World.FactionState>(file.World.Factions, StringComparer.Ordinal);

            return new LoadResult { Status = LoadStatus.Loaded, File = file, FileVersion = fileVersion };
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidCastException || ex is ArgumentException || ex is FormatException || ex is OverflowException)
        {
            return Corrupt(ex.Message, fileVersion);
        }
    }

    /// <summary>Schema version of a save, or null if it cannot be read. Used to protect newer files.</summary>
    public static int? PeekVersion(string json)
    {
        try
        {
            JToken? token = Parse(json)["schemaVersion"];
            return token != null && token.Type == JTokenType.Integer ? (int)token : (int?)null;
        }
        catch (Exception ex) when (ex is JsonException || ex is OverflowException)
        {
            return null;
        }
    }

    private static JObject Parse(string json)
    {
        using (var reader = new JsonTextReader(new StringReader(json ?? string.Empty)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double })
        {
            JToken token = JToken.ReadFrom(reader);
            return token as JObject ?? throw new JsonReaderException("the root is not an object");
        }
    }

    /// <summary>Consistency checks a hand-edited or truncated file could break.</summary>
    private static string? Check(SaveFile file)
    {
        if (file.World == null || file.World.Rivals == null || file.World.Factions == null
            || file.World.RngStreams == null || file.World.Director == null
            || file.World.PendingRumors == null || file.World.RecentGenesisDays == null)
        {
            return "incomplete world state";
        }

        if (file.World.Director.RecentRivalIds == null || file.World.Director.RecentTauntIds == null)
        {
            return "incomplete director memory";
        }

        var ids = new HashSet<int>();
        foreach (Rival rival in file.World.Rivals)
        {
            if (rival == null || rival.Id < 1 || !ids.Add(rival.Id))
            {
                return "duplicate or invalid rival id";
            }

            if (rival.Name == null || rival.Traits == null || rival.RevealedTraits == null
                || rival.Scars == null || rival.Memory == null || rival.Hate == null
                || rival.Appearance == null || string.IsNullOrWhiteSpace(rival.FactionId))
            {
                return "incomplete rival data";
            }
        }

        if (ids.Count > 0 && file.World.NextRivalId <= ids.Max())
        {
            return "nextRivalId is behind the rival ids";
        }

        return null;
    }

    private static LoadResult Corrupt(string error, int version) =>
        new LoadResult { Status = LoadStatus.Corrupt, Error = error, FileVersion = version };
}

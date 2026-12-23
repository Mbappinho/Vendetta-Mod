using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Data;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// gta6.json, next to the other data files: what the adapter knows about GTA 6 that the core does not.
/// Hashes are written as 8 hexadecimal digits, as the probe logged them.
/// </summary>
public sealed class Gta6Config
{
    public const string FileName = "gta6.json";

    public int SchemaVersion { get; set; } = 1;

    /// <summary>Preset of balance.json to play with.</summary>
    public string Preset { get; set; } = BalanceFile.BasePreset;

    /// <summary>
    /// Folder of the game's saves (the SARC00NN folders are searched under it). Empty: one Vendetta save
    /// for every game save, under the slot "default".
    /// </summary>
    public string SavesFolder { get; set; } = string.Empty;

    /// <summary>Player models per protagonist ("P1", "P2"). A model not listed is learned and remembered.</summary>
    public Dictionary<string, List<string>> Characters { get; set; } = new Dictionary<string, List<string>>();

    /// <summary>Equipped item kits that hide the player's face.</summary>
    public List<string> MaskKits { get; set; } = new List<string>();

    /// <summary>Game scripts that mean a mission is running.</summary>
    public List<string> StoryScripts { get; set; } = new List<string>();

    /// <summary>Relationship groups of the police: never counted as gang members.</summary>
    public List<string> PoliceGroups { get; set; } = new List<string>();

    /// <summary>
    /// Faction given to an enemy the gta6 keys of factions.json do not recognise, when it fought the player
    /// with no wanted level. Null: such enemies are ignored. A stopgap until the real gangs are mapped.
    /// </summary>
    public string? UnknownEnemyFaction { get; set; }

    /// <summary>Applies the rival's power to the health and accuracy of the peds the mod spawns.</summary>
    public bool TunePeds { get; set; }

    /// <summary>A living ped the mod no longer needs is deleted only off screen and at least this far (metres).</summary>
    public float DespawnDistance { get; set; } = 80f;

    /// <summary>
    /// A rival keeps the very ped he was born from, so his face stays the same: it is hidden out of sight between
    /// his returns and brought back for the next encounter. False: he comes back as a new ped of his birth model
    /// (in GTA 6 a model is a population of faces).
    /// </summary>
    public bool KeepRivalPeds { get; set; } = true;

    /// <summary>
    /// How many rivals' own peds are kept at once; past that, the one kept longest is let go and its rival comes back
    /// with his birth model.
    /// </summary>
    public int MaxKeptPeds { get; set; } = 5;

    /// <summary>A fighter this far from the player when the fight ends has fled (metres).</summary>
    public float FleeDistance { get; set; } = 60f;

    /// <summary>A fight ends after this many seconds without anyone fighting the player.</summary>
    public int FightEndSeconds { get; set; } = 10;

    /// <summary>
    /// A game ped of the fight at or under this share of its health (0 to 1) that stays in place for
    /// <see cref="DownSeconds"/> is down: it no longer keeps the fight open and comes out of it alive. The game
    /// leaves such a ped flagged "in combat" for good.
    /// </summary>
    public float DownHealth { get; set; } = 0.2f;

    /// <summary>How long a badly hurt game ped must stay within a metre of where it fell to count as down.</summary>
    public int DownSeconds { get; set; } = 8;

    /// <summary>
    /// Records what the plugin sees and does to plugins\vendetta\traces (at most 20 MB a session, the last 3
    /// kept), to replay a scene offline.
    /// </summary>
    public bool RecordTrace { get; set; } = false;

    /// <summary>Language of the rivals' lines (taunts.json) and of the trait names on the intro card: "fr" or "en".</summary>
    public string Language { get; set; } = "fr";

    /// <summary>Rivals talk: one line in the game's subtitles when they come back and at key moments of the fight.</summary>
    public bool Taunts { get; set; } = true;

    /// <summary>Runtime subsystem toggles. Turning one off keeps the saved state intact.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Include)]
    public ModuleToggles Modules { get; set; } = new ModuleToggles();

    /// <summary>Key that shows the mod's status: "F1" to "F24", or a Windows virtual-key code ("0x76").</summary>
    public string StatusKey { get; set; } = "F7";

    /// <summary>Windows virtual-key code of <see cref="StatusKey"/>; 0 if it cannot be read.</summary>
    public uint StatusKeyCode => ParseKey(StatusKey);

    /// <summary>"F7" to 0x76, "0x76" to 0x76; 0 for anything else.</summary>
    public static uint ParseKey(string? key)
    {
        string text = (key ?? string.Empty).Trim();
        if (text.Length >= 2 && (text[0] == 'F' || text[0] == 'f')
            && int.TryParse(text.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= 24)
        {
            return (uint)(0x70 + number - 1);
        }

        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code) && code >= 1 && code <= 0xFE)
        {
            return code;
        }

        return 0;
    }

    public static Gta6Config Load(string dataDirectory)
    {
        string path = Path.Combine(dataDirectory, FileName);
        if (!File.Exists(path))
        {
            throw new DataValidationException(new[] { "Missing data file: " + path });
        }

        return Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    public static Gta6Config Parse(string json)
    {
        Gta6Config? config;
        try
        {
            config = JsonConvert.DeserializeObject<Gta6Config>(json, DataLoader.SerializerSettings);
        }
        catch (JsonException ex)
        {
            throw new DataValidationException(new[] { FileName + ": " + ex.Message });
        }

        if (config == null)
        {
            throw new DataValidationException(new[] { FileName + ": empty file." });
        }

        var errors = new List<string>();
        Check(errors, "maskKits", config.MaskKits);
        Check(errors, "storyScripts", config.StoryScripts);
        Check(errors, "policeGroups", config.PoliceGroups);
        if (config.Characters == null)
        {
            errors.Add(FileName + ": characters cannot be null.");
        }
        else
        {
            foreach (KeyValuePair<string, List<string>> pair in config.Characters)
            {
                if (pair.Key != "P1" && pair.Key != "P2")
                {
                    errors.Add(FileName + ": characters only knows P1 and P2, not \"" + pair.Key + "\".");
                }

                Check(errors, "characters." + pair.Key, pair.Value);
            }
        }

        if (config.StatusKeyCode == 0)
        {
            errors.Add(FileName + ": statusKey \"" + config.StatusKey + "\" is not a key (F1 to F24, or a virtual-key code like 0x76).");
        }

        if (config.DespawnDistance <= 0f || config.FleeDistance <= 0f || config.FightEndSeconds < 1)
        {
            errors.Add(FileName + ": despawnDistance, fleeDistance and fightEndSeconds must be positive.");
        }

        if (config.Language != "fr" && config.Language != "en")
        {
            errors.Add(FileName + ": language must be \"fr\" or \"en\", not \"" + config.Language + "\".");
        }

        if (config.MaxKeptPeds < 0 || config.MaxKeptPeds > 20)
        {
            errors.Add(FileName + ": maxKeptPeds must be between 0 and 20.");
        }

        if (config.DownHealth < 0f || config.DownHealth > 1f || config.DownSeconds < 1)
        {
            errors.Add(FileName + ": downHealth must be between 0 and 1, and downSeconds positive.");
        }

        if (config.Modules == null)
        {
            errors.Add(FileName + ": modules cannot be null.");
        }

        if (errors.Count > 0)
        {
            throw new DataValidationException(errors);
        }

        return config;
    }

    /// <summary>"0C07459E" or "0x0C07459E" to a hash; null if it is not 1 to 8 hexadecimal digits.</summary>
    public static uint? ParseHash(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string value = text!.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value.Substring(2);
        }

        if (value.Length == 0 || value.Length > 8)
        {
            return null;
        }

        return uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash) ? hash : (uint?)null;
    }

    public static string FormatHash(uint hash) => hash.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>A whole 64-bit model key written as 16 hexadecimal digits (optionally after 0x), else null.</summary>
    public static ulong? ParseWholeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string value = text!.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value.Substring(2);
        }

        if (value.Length != 16)
        {
            return null;
        }

        return ulong.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong key) && (key >> 32) != 0
            ? key
            : (ulong?)null;
    }

    /// <summary>A whole 64-bit model key as 16 hexadecimal digits, the way a rival's save keeps it.</summary>
    public static string FormatWholeKey(ulong key) => key.ToString("X16", CultureInfo.InvariantCulture);

    public static HashSet<uint> Hashes(IEnumerable<string> values)
    {
        var set = new HashSet<uint>();
        foreach (string value in values)
        {
            uint? hash = ParseHash(value);
            if (hash.HasValue)
            {
                set.Add(hash.Value);
            }
        }

        return set;
    }

    private static void Check(List<string> errors, string field, List<string>? values)
    {
        if (values == null)
        {
            errors.Add(FileName + ": " + field + " cannot be null.");
            return;
        }

        foreach (string value in values)
        {
            if (!ParseHash(value).HasValue)
            {
                errors.Add(FileName + ": \"" + value + "\" in " + field + " is not a hash of 8 hexadecimal digits.");
            }
        }
    }
}

/// <summary>Runtime subsystem toggles under "modules" in gta6.json. All default to true.</summary>
public sealed class ModuleToggles
{
    public bool Genesis { get; set; } = true;

    public bool Simulation { get; set; } = true;

    public bool Encounters { get; set; } = true;

    public bool PoliceRival { get; set; } = true;

    public bool Notifications { get; set; } = true;

    public bool Journal { get; set; } = true;

    public List<string> DisabledNames()
    {
        var disabled = new List<string>();
        if (!Genesis)
        {
            disabled.Add("genesis");
        }

        if (!Simulation)
        {
            disabled.Add("simulation");
        }

        if (!Encounters)
        {
            disabled.Add("encounters");
        }

        if (!PoliceRival)
        {
            disabled.Add("policeRival");
        }

        if (!Notifications)
        {
            disabled.Add("notifications");
        }

        if (!Journal)
        {
            disabled.Add("journal");
        }

        return disabled;
    }
}

/// <summary>The "gta6" entry of a faction's adapterKeys in factions.json.</summary>
public sealed class FactionKeys
{
    /// <summary>Relationship groups of the faction's members.</summary>
    public HashSet<uint> Groups { get; } = new HashSet<uint>();

    /// <summary>Ped models (GET_ENTITY_MODEL) of the faction's members.</summary>
    public HashSet<uint> Models { get; } = new HashSet<uint>();

    /// <summary>Model names the mod spawns for this faction (ie_gange_m_00...).</summary>
    public List<string> SpawnModels { get; } = new List<string>();

    /// <summary>Reads adapterKeys.gta6; null or absent gives empty keys. Unknown fields are errors.</summary>
    public static FactionKeys Parse(string factionId, JToken? token, List<string> errors)
    {
        var keys = new FactionKeys();
        if (token == null || token.Type == JTokenType.Null)
        {
            return keys;
        }

        if (!(token is JObject obj))
        {
            errors.Add("factions.json: adapterKeys.gta6 of " + factionId + " must be an object or null.");
            return keys;
        }

        foreach (JProperty property in obj.Properties())
        {
            List<string> values = Strings(property.Value);
            switch (property.Name)
            {
                case "groups":
                    AddHashes(keys.Groups, values, factionId, property.Name, errors);
                    break;
                case "models":
                    AddHashes(keys.Models, values, factionId, property.Name, errors);
                    break;
                case "spawnModels":
                    foreach (string name in values)
                    {
                        if (name.Trim().Length > 0)
                        {
                            keys.SpawnModels.Add(name.Trim().ToLowerInvariant());
                        }
                    }

                    break;
                default:
                    errors.Add("factions.json: unknown field adapterKeys.gta6." + property.Name + " in " + factionId + ".");
                    break;
            }
        }

        return keys;
    }

    private static List<string> Strings(JToken token)
    {
        var list = new List<string>();
        if (token is JArray array)
        {
            foreach (JToken item in array)
            {
                if (item.Type == JTokenType.String)
                {
                    list.Add((string)item!);
                }
            }
        }

        return list;
    }

    private static void AddHashes(HashSet<uint> target, List<string> values, string factionId, string field, List<string> errors)
    {
        foreach (string value in values)
        {
            uint? hash = Gta6Config.ParseHash(value);
            if (hash.HasValue)
            {
                target.Add(hash.Value);
            }
            else
            {
                errors.Add("factions.json: \"" + value + "\" in adapterKeys.gta6." + field + " of " + factionId + " is not a hash.");
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Vendetta.Core.Dialogue;

namespace Vendetta.Core.Data;

/// <summary>Thrown when the data files are missing, malformed or inconsistent.</summary>
public sealed class DataValidationException : Exception
{
    public DataValidationException(IReadOnlyList<string> errors)
        : base("Invalid Vendetta data:" + Environment.NewLine + " - " + string.Join(Environment.NewLine + " - ", errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Loads and validates factions.json, traits.json, names.json, balance.json and taunts.json (optional).</summary>
public static class DataLoader
{
    public const string FactionsFile = "factions.json";
    public const string TraitsFile = "traits.json";
    public const string NamesFile = "names.json";
    public const string BalanceFileName = "balance.json";

    /// <summary>Optional: without it, rivals say nothing.</summary>
    public const string TauntsFile = "taunts.json";

    /// <summary>
    /// Shared JSON settings: camelCase names, enums as strings, and unknown properties rejected
    /// so that a typo in a data file fails loudly instead of being ignored.
    /// </summary>
    public static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
    {
        ContractResolver = new DefaultContractResolver
        {
            NamingStrategy = new CamelCaseNamingStrategy { ProcessDictionaryKeys = false, OverrideSpecifiedNames = true },
        },
        Converters = { new StringEnumConverter { AllowIntegerValues = false } },
        MissingMemberHandling = MissingMemberHandling.Error,
        NullValueHandling = NullValueHandling.Ignore,
        Formatting = Formatting.Indented,
    };

    public static GameData LoadFromDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new DataValidationException(new[] { "Data folder not found: " + directory });
        }

        return LoadFromText(
            ReadFile(directory, FactionsFile),
            ReadFile(directory, TraitsFile),
            ReadFile(directory, NamesFile),
            ReadFile(directory, BalanceFileName),
            File.Exists(Path.Combine(directory, TauntsFile)) ? ReadFile(directory, TauntsFile) : null);
    }

    public static GameData LoadFromText(string factionsJson, string traitsJson, string namesJson, string balanceJson, string? tauntsJson = null)
    {
        var errors = new List<string>();
        FactionFile? factions = Parse<FactionFile>(FactionsFile, factionsJson, errors);
        TraitFile? traits = Parse<TraitFile>(TraitsFile, traitsJson, errors);
        NameFile? names = Parse<NameFile>(NamesFile, namesJson, errors);
        BalanceFile? balance = Parse<BalanceFile>(BalanceFileName, balanceJson, errors);
        TauntFile? taunts = tauntsJson == null ? new TauntFile() : Parse<TauntFile>(TauntsFile, tauntsJson, errors);

        if (errors.Count > 0 || factions == null || traits == null || names == null || balance == null || taunts == null)
        {
            throw new DataValidationException(errors);
        }

        var data = new GameData(factions, traits, names, balance, taunts);
        errors.AddRange(DataValidator.Validate(data));
        if (errors.Count > 0)
        {
            throw new DataValidationException(errors);
        }

        return data;
    }

    private static string ReadFile(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            throw new DataValidationException(new[] { "Missing data file: " + path });
        }

        return File.ReadAllText(path, Encoding.UTF8);
    }

    private static T? Parse<T>(string fileName, string json, List<string> errors)
        where T : class
    {
        try
        {
            T? value = JsonConvert.DeserializeObject<T>(json, SerializerSettings);
            if (value == null)
            {
                errors.Add(fileName + ": empty file.");
            }

            return value;
        }
        catch (JsonException ex)
        {
            errors.Add(fileName + ": " + ex.Message);
            return null;
        }
    }
}

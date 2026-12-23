using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Model;

namespace Vendetta.Core.Data;

/// <summary>Checks the consistency of the data files. Returns every problem found, not just the first.</summary>
public static class DataValidator
{
    public const int SupportedSchemaVersion = 1;

    private static readonly Regex IdPattern = new Regex("^[a-z0-9_]+$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> Validate(GameData data)
    {
        var errors = new List<string>();
        IReadOnlyList<(string Name, BalanceSettings Settings)> presets = ValidateBalance(data.Balance, errors);
        ValidateFactions(data.Factions, presets, errors);
        ValidateTraits(data.Traits, presets, errors);
        ValidateNames(data.Names, data.Factions, errors);
        ValidateTaunts(data.Taunts, data.Traits, errors);
        return errors;
    }

    private static readonly Regex TauntPlaceholder = new Regex(@"\{([^}]*)\}", RegexOptions.CultureInvariant);

    private static void ValidateTaunts(TauntFile file, TraitFile traits, List<string> errors)
    {
        const string name = DataLoader.TauntsFile;
        CheckSchema(name, file.SchemaVersion, errors);
        if (file.RepeatGap < 0 || file.RepeatGap > 100)
        {
            errors.Add(name + ": repeatGap must be between 0 and 100.");
        }

        if (IsInvalidNumber(file.HurtHealth) || file.HurtHealth <= 0 || file.HurtHealth >= 1)
        {
            errors.Add(name + ": hurtHealth must be between 0 and 1 (excluded).");
        }

        foreach (string trait in file.TraitTones.Keys)
        {
            if (!traits.Traits.Any(t => string.Equals(t.Id, trait, StringComparison.Ordinal)))
            {
                errors.Add(name + ": traitTones names an unknown trait \"" + trait + "\".");
            }
        }

        for (int i = 0; i < file.Lines.Count; i++)
        {
            TauntLine line = file.Lines[i];
            string where = name + ": line " + (i + 1) + " (" + line.Situation + ", " + line.Tone + ")";
            if (string.IsNullOrWhiteSpace(line.Fr) || string.IsNullOrWhiteSpace(line.En))
            {
                errors.Add(where + ": needs both fr and en.");
            }

            CheckPlaceholders(where + " fr", line.Fr, new[] { "jours", "rue" }, errors);
            CheckPlaceholders(where + " en", line.En, new[] { "days", "street" }, errors);
        }
    }

    private static void CheckPlaceholders(string where, string? text, string[] allowed, List<string> errors)
    {
        foreach (Match m in TauntPlaceholder.Matches(text ?? string.Empty))
        {
            if (Array.IndexOf(allowed, m.Groups[1].Value) < 0)
            {
                errors.Add(where + ": unknown placeholder {" + m.Groups[1].Value + "} (allowed: {" + string.Join("}, {", allowed) + "}).");
            }
        }
    }

    private static void CheckSchema(string file, int version, List<string> errors)
    {
        if (version != SupportedSchemaVersion)
        {
            errors.Add(file + ": schemaVersion " + version + " is not supported (expected " + SupportedSchemaVersion + ").");
        }
    }

    private static IReadOnlyList<(string Name, BalanceSettings Settings)> ValidateBalance(BalanceFile file, List<string> errors)
    {
        var resolved = new List<(string Name, BalanceSettings Settings)>();
        CheckSchema(DataLoader.BalanceFileName, file.SchemaVersion, errors);
        if (!file.Presets.ContainsKey(BalanceFile.BasePreset))
        {
            errors.Add("balance.json: the \"normal\" preset is required.");
            return resolved;
        }

        if (!file.Presets.ContainsKey(file.DefaultPreset))
        {
            errors.Add("balance.json: defaultPreset \"" + file.DefaultPreset + "\" does not exist.");
        }

        foreach (string name in file.Presets.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            BalanceSettings settings;
            try
            {
                settings = file.Resolve(name);
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is KeyNotFoundException)
            {
                errors.Add("balance.json, preset \"" + name + "\": " + ex.Message);
                continue;
            }

            CheckSettings(name, settings, errors);
            resolved.Add((name, settings));
        }

        return resolved;
    }

    private static void CheckSettings(string preset, BalanceSettings s, List<string> errors)
    {
        string where = "balance.json, preset \"" + preset + "\": ";
        CheckProbability(where, nameof(s.SurvivorChance), s.SurvivorChance, errors);
        CheckProbability(where, nameof(s.SurvivorHealthThreshold), s.SurvivorHealthThreshold, errors);
        CheckProbability(where, nameof(s.PlayerKillerChance), s.PlayerKillerChance, errors);
        CheckProbability(where, nameof(s.EscapeChance), s.EscapeChance, errors);
        CheckProbability(where, nameof(s.NearlyFullFactionMultiplier), s.NearlyFullFactionMultiplier, errors);
        if (IsInvalidNumber(s.EmptyFactionMultiplier) || s.EmptyFactionMultiplier < s.NearlyFullFactionMultiplier || s.EmptyFactionMultiplier > 3.0)
        {
            errors.Add(where + "emptyFactionMultiplier must be between nearlyFullFactionMultiplier and 3.");
        }
        CheckProbability(where, nameof(s.PowerStruggleChancePerFactionPerDay), s.PowerStruggleChancePerFactionPerDay, errors);
        CheckProbability(where, nameof(s.PowerStruggleLoserDiesChance), s.PowerStruggleLoserDiesChance, errors);
        CheckProbability(where, nameof(s.RecentEncounterPenalty), s.RecentEncounterPenalty, errors);
        CheckProbability(where, nameof(s.DefaultFleeHealthRatio), s.DefaultFleeHealthRatio, errors);
        CheckProbability(where, nameof(s.BaseCheatDeathChance), s.BaseCheatDeathChance, errors);
        CheckProbability(where, nameof(s.RetireMinFactionShare), s.RetireMinFactionShare, errors);

        if (IsInvalidNumber(s.RealMinutesPerGameDay) || s.RealMinutesPerGameDay <= 0)
        {
            errors.Add(where + "realMinutesPerGameDay must be positive.");
        }

        if (s.GameMinutesPerSimDay < 1 || s.GameMinutesPerSimDay > 1440)
        {
            errors.Add(where + "gameMinutesPerSimDay must be between 1 and 1440.");
        }

        if (s.GenesisWindowDays < 1 || s.MaxGenesisPerWindow < s.MaxGenesisPerEncounter)
        {
            errors.Add(where + "genesisWindowDays must be at least 1 and maxGenesisPerWindow at least maxGenesisPerEncounter.");
        }

        if (s.MaxGenesisPerEncounter < 1 || s.MaxGenesisPerDay < s.MaxGenesisPerEncounter)
        {
            errors.Add(where + "genesis caps must satisfy 1 <= maxGenesisPerEncounter <= maxGenesisPerDay.");
        }

        if (s.MaxActiveRivals < 1)
        {
            errors.Add(where + "maxActiveRivals must be at least 1.");
        }

        if (s.MaxMemoryEntries < 2)
        {
            errors.Add(where + "maxMemoryEntries must be at least 2.");
        }

        if (s.MaxScars < 0)
        {
            errors.Add(where + "maxScars cannot be negative.");
        }

        if (s.TraitsForSoldier < 0)
        {
            errors.Add(where + "traitsForSoldier cannot be negative.");
        }

        if (IsInvalidNumber(s.InitialHate) || s.InitialHate < 0)
        {
            errors.Add(where + "initialHate cannot be negative.");
        }

        if (IsInvalidNumber(s.HateDecayPerDay) || s.HateDecayPerDay < 0)
        {
            errors.Add(where + "hateDecayPerDay cannot be negative.");
        }

        if (IsInvalidNumber(s.DesireThreshold) || s.DesireThreshold <= 0)
        {
            errors.Add(where + "desireThreshold must be positive.");
        }

        if (IsInvalidNumber(s.ReadinessRampDays) || s.ReadinessRampDays <= 0)
        {
            errors.Add(where + "readinessRampDays must be positive.");
        }

        if (s.MaxCatchUpDays < 1)
        {
            errors.Add(where + "maxCatchUpDays must be at least 1.");
        }

        if (IsInvalidNumber(s.WarmupMinutes) || s.WarmupMinutes < 0 || IsInvalidNumber(s.GlobalCooldownMinutes) || s.GlobalCooldownMinutes < 0)
        {
            errors.Add(where + "warmupMinutes and globalCooldownMinutes cannot be negative.");
        }

        if (s.MaxEncountersPerHour < 1)
        {
            errors.Add(where + "maxEncountersPerHour must be at least 1.");
        }

        if (s.WoundedDaysMin < 0 || s.WoundedDaysMax < s.WoundedDaysMin)
        {
            errors.Add(where + "woundedDaysMin and woundedDaysMax are inconsistent.");
        }

        if (IsInvalidNumber(s.MinSpawnDistance) || IsInvalidNumber(s.AmbushMaxDistance)
            || IsInvalidNumber(s.HuntMinDistance) || IsInvalidNumber(s.HuntMaxDistance)
            || s.MinSpawnDistance <= 0 || s.HuntMinDistance > s.HuntMaxDistance || s.MinSpawnDistance > s.AmbushMaxDistance)
        {
            errors.Add(where + "spawn distances are inconsistent.");
        }

        if (s.MaxModPeds < 1)
        {
            errors.Add(where + "maxModPeds must be at least 1.");
        }

        if (IsInvalidNumber(s.ContactDistance) || IsInvalidNumber(s.IntroCardDistance) || IsInvalidNumber(s.AbandonDistance)
            || s.ContactDistance <= 0 || s.IntroCardDistance <= 0 || s.AbandonDistance <= s.ContactDistance)
        {
            errors.Add(where + "contactDistance, introCardDistance and abandonDistance are inconsistent.");
        }

        if (s.RecentEncounterWindow < 0 || s.MaxRecentAppearances < 1 || s.SpawnRetryLimit < 1
            || IsInvalidNumber(s.DirectorIntervalSeconds) || s.DirectorIntervalSeconds <= 0)
        {
            errors.Add(where + "director settings are inconsistent.");
        }
    }

    private static bool IsInvalidNumber(double value) => double.IsNaN(value) || double.IsInfinity(value);

    private static void CheckProbability(string where, string name, double value, List<string> errors)
    {
        if (IsInvalidNumber(value) || value < 0.0 || value > 1.0)
        {
            errors.Add(where + char.ToLowerInvariant(name[0]) + name.Substring(1) + " must be between 0 and 1.");
        }
    }

    private static void ValidateFactions(FactionFile file, IReadOnlyList<(string Name, BalanceSettings Settings)> presets, List<string> errors)
    {
        CheckSchema(DataLoader.FactionsFile, file.SchemaVersion, errors);
        if (!file.Factions.Any(f => f.Kind == RivalKind.Gang))
        {
            errors.Add("factions.json: at least one gang faction is required.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        int totalCapacity = 0;
        foreach (FactionDefinition faction in file.Factions)
        {
            string where = "factions.json, faction \"" + faction.Id + "\": ";
            if (!IdPattern.IsMatch(faction.Id ?? string.Empty))
            {
                errors.Add(where + "id must use lowercase letters, digits and underscores.");
            }

            if (!seen.Add(faction.Id ?? string.Empty))
            {
                errors.Add(where + "duplicate id.");
            }

            if (string.IsNullOrWhiteSpace(faction.DisplayName))
            {
                errors.Add(where + "displayName is required.");
            }

            ValidateLocalizedMap(where + "displayNames", faction.DisplayNames, errors);
            ValidateLocalizedMap(where + "flavors", faction.Flavors, errors);

            if (faction.Ranks.Count == 0)
            {
                errors.Add(where + "at least one rank is required.");
                continue;
            }

            ValidateRanks(faction, where, errors);
            totalCapacity += faction.Capacity;
        }

        foreach ((string presetName, BalanceSettings balance) in presets)
        {
            if (totalCapacity > balance.MaxActiveRivals)
            {
                errors.Add("factions.json: preset \"" + presetName + "\" allows " + balance.MaxActiveRivals
                    + " rivals, but the factions hold " + totalCapacity + ", more than maxActiveRivals (" + balance.MaxActiveRivals + ").");
            }
        }
    }

    private static void ValidateRanks(FactionDefinition faction, string where, List<string> errors)
    {
        var rankIds = new HashSet<string>(StringComparer.Ordinal);
        int previousThreshold = -1;
        for (int i = 0; i < faction.Ranks.Count; i++)
        {
            RankDefinition rank = faction.Ranks[i];
            string rankWhere = where + "rank \"" + rank.Id + "\": ";
            if (!rankIds.Add(rank.Id ?? string.Empty) || string.IsNullOrWhiteSpace(rank.Id))
            {
                errors.Add(rankWhere + "rank ids must be unique and non-empty.");
            }

            ValidateLocalizedMap(rankWhere + "names", rank.Names, errors);

            if (rank.Slots < 1)
            {
                errors.Add(rankWhere + "slots must be at least 1.");
            }

            if (rank.EscortMin < 0 || rank.EscortMax < rank.EscortMin)
            {
                errors.Add(rankWhere + "escortMin and escortMax are inconsistent.");
            }

            if (rank.ReturnCooldownDays < 1)
            {
                errors.Add(rankWhere + "returnCooldownDays must be at least 1.");
            }

            if (rank.BasePower < 1 || rank.BasePower > 20)
            {
                errors.Add(rankWhere + "basePower must be between 1 and 20.");
            }

            if (i == 0)
            {
                continue;
            }

            int? threshold = faction.Kind == RivalKind.Gang ? rank.PromoteAt : rank.EscapesAt;
            string field = faction.Kind == RivalKind.Gang ? "promoteAt" : "escapesAt";
            if (!threshold.HasValue)
            {
                errors.Add(rankWhere + field + " is required above the first rank.");
            }
            else if (threshold.Value <= previousThreshold)
            {
                errors.Add(rankWhere + field + " must increase with the rank.");
            }
            else
            {
                previousThreshold = threshold.Value;
            }
        }

        if (faction.Kind == RivalKind.Gang && faction.Ranks[faction.Ranks.Count - 1].Slots != 1)
        {
            errors.Add(where + "the highest gang rank (the boss) must have exactly 1 slot.");
        }

        if (faction.Kind == RivalKind.Police && (!faction.MaxActive.HasValue || faction.MaxActive.Value < 1))
        {
            errors.Add(where + "police factions need maxActive >= 1.");
        }
    }

    private static void ValidateTraits(TraitFile file, IReadOnlyList<(string Name, BalanceSettings Settings)> presets, List<string> errors)
    {
        CheckSchema(DataLoader.TraitsFile, file.SchemaVersion, errors);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (TraitDefinition trait in file.Traits)
        {
            string where = "traits.json, trait \"" + trait.Id + "\": ";
            if (!IdPattern.IsMatch(trait.Id ?? string.Empty))
            {
                errors.Add(where + "id must use lowercase letters, digits and underscores.");
            }

            if (!seen.Add(trait.Id ?? string.Empty))
            {
                errors.Add(where + "duplicate id.");
            }

            if (string.IsNullOrWhiteSpace(trait.Group))
            {
                errors.Add(where + "group is required.");
            }

            foreach (string language in new[] { "fr", "en" })
            {
                if (!trait.Name.TryGetValue(language, out string? label) || string.IsNullOrWhiteSpace(label))
                {
                    errors.Add(where + "name." + language + " is required.");
                }
            }

            foreach (string kind in trait.AllowedKinds)
            {
                if (!Enum.TryParse(kind, ignoreCase: false, out RivalKind parsedKind) || !Enum.IsDefined(typeof(RivalKind), parsedKind))
                {
                    errors.Add(where + "unknown kind \"" + kind + "\" in allowedKinds.");
                }
            }

            if (IsInvalidNumber(trait.Weight) || trait.Weight < 0)
            {
                errors.Add(where + "weight cannot be negative.");
            }

            if (IsInvalidNumber(trait.Effects.CheatDeathChance) || trait.Effects.CheatDeathChance < 0 || trait.Effects.CheatDeathChance > 1)
            {
                errors.Add(where + "cheatDeathChance must be between 0 and 1.");
            }
        }

        foreach (RivalKind kind in new[] { RivalKind.Gang, RivalKind.Police })
        {
            int groups = file.Traits
                .Where(t => t.Weight > 0 && (t.AllowedKinds.Count == 0 || t.AllowedKinds.Contains(kind.ToString())))
                .Select(t => t.Group)
                .Distinct(StringComparer.Ordinal)
                .Count();
            foreach ((string presetName, BalanceSettings balance) in presets)
            {
                if (groups < balance.TraitsForLieutenantOrAbove)
                {
                    errors.Add("traits.json: preset \"" + presetName + "\" needs " + balance.TraitsForLieutenantOrAbove
                        + " trait groups for " + kind + ", only " + groups + " can be drawn.");
                }
            }
        }
    }

    private static void ValidateNames(NameFile names, FactionFile factions, List<string> errors)
    {
        CheckSchema(DataLoader.NamesFile, names.SchemaVersion, errors);
        foreach (KeyValuePair<string, NamePool> pair in names.Pools)
        {
            if (pair.Value.First.Count == 0 || pair.Value.Last.Count == 0 || pair.Value.Nicknames.Count == 0)
            {
                errors.Add("names.json, pool \"" + pair.Key + "\": first, last and nicknames must all be non-empty.");
            }

            if (pair.Value.NicknamesByLanguage != null)
            {
                foreach (KeyValuePair<string, List<string>> lang in pair.Value.NicknamesByLanguage)
                {
                    if (string.IsNullOrWhiteSpace(lang.Key) || lang.Value == null || lang.Value.Count == 0 || lang.Value.Any(string.IsNullOrWhiteSpace))
                    {
                        errors.Add("names.json, pool \"" + pair.Key + "\": nicknamesByLanguage." + lang.Key + " must be a non-empty list of non-empty strings.");
                    }
                }
            }
        }

        foreach (FactionDefinition faction in factions.Factions)
        {
            NamePool? pool = names.PoolFor(faction.Id);
            if (pool == null)
            {
                errors.Add("names.json: no pool for faction \"" + faction.Id + "\" and no default pool.");
                continue;
            }

            long combinations = (long)pool.First.Count * pool.Last.Count * Math.Max(1, pool.Nicknames.Count);
            if (combinations < 4L * faction.Capacity)
            {
                errors.Add("names.json: the pool of \"" + faction.Id + "\" gives only " + combinations + " names, at least " + (4 * faction.Capacity) + " are needed.");
            }

            if (pool.NicknamesByLanguage != null)
            {
                foreach (KeyValuePair<string, List<string>> lang in pool.NicknamesByLanguage)
                {
                    if (lang.Value == null || lang.Value.Count == 0)
                    {
                        continue;
                    }

                    long localizedCombinations = (long)pool.First.Count * pool.Last.Count * lang.Value.Count;
                    if (localizedCombinations < 4L * faction.Capacity)
                    {
                        errors.Add("names.json: the pool of \"" + faction.Id + "\" (" + lang.Key + ") gives only " + localizedCombinations + " names, at least " + (4 * faction.Capacity) + " are needed.");
                    }
                }
            }
        }
    }

    private static void ValidateLocalizedMap(string where, Dictionary<string, string>? values, List<string> errors)
    {
        if (values == null)
        {
            return;
        }

        foreach (KeyValuePair<string, string> pair in values)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
            {
                errors.Add(where + "." + pair.Key + " must be non-empty.");
            }
        }
    }
}

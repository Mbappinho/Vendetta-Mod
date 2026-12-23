using System.Linq;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Core.Tests;

public class DataLoaderTests
{
    [Fact]
    public void Repository_data_loads_and_validates()
    {
        GameData data = TestData.Load();

        Assert.Equal(2, data.Gangs.Count());
        Assert.NotNull(data.Faction("law"));
        Assert.Equal(RivalKind.Police, data.Faction("law")!.Kind);
        Assert.Equal(1, data.Faction("law")!.Capacity);
        Assert.Equal(10, data.Faction("saltwater_kings")!.Capacity);
        Assert.Equal("Rancunier", data.Trait("grudging")!.Name["fr"]);
    }

    [Fact]
    public void Gang_ranks_go_from_soldier_to_boss()
    {
        FactionDefinition gang = TestData.Load().Faction("gator_hollow")!;

        Assert.Equal(new[] { "soldier", "lieutenant", "boss" }, gang.Ranks.Select(r => r.Id));
        Assert.Equal(1, gang.RankAt(3).Slots);
        Assert.Equal(400, gang.RankAt(3).PromoteAt);
    }

    [Fact]
    public void Presets_override_only_what_they_list()
    {
        BalanceFile balance = TestData.Load().Balance;

        BalanceSettings normal = balance.Resolve("normal");
        BalanceSettings light = balance.Resolve("light");
        BalanceSettings intense = balance.Resolve("intense");

        Assert.Equal(20, normal.GlobalCooldownMinutes);
        Assert.Equal(35, light.GlobalCooldownMinutes);
        Assert.Equal(1, light.MaxEncountersPerHour);
        Assert.Equal(3, intense.MaxEncountersPerHour);
        Assert.Equal(normal.MaxActiveRivals, light.MaxActiveRivals);
        Assert.Equal(normal.WoundedDaysMax, intense.WoundedDaysMax);
    }

    [Fact]
    public void Default_preset_is_used_when_none_is_given()
    {
        BalanceFile balance = TestData.Load().Balance;

        Assert.Equal(balance.Resolve("normal").DesireThreshold, balance.Resolve().DesireThreshold);
    }

    [Fact]
    public void Unknown_property_is_rejected()
    {
        string traits = TestData.Read(DataLoader.TraitsFile).Replace("\"hateGainMultiplier\": 1.5", "\"hateGainMultiplyer\": 1.5");

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(traits: traits));

        Assert.Contains(error.Errors, e => e.StartsWith("traits.json"));
    }

    [Fact]
    public void Duplicate_faction_id_is_rejected()
    {
        string factions = TestData.Read(DataLoader.FactionsFile).Replace("\"id\": \"gator_hollow\"", "\"id\": \"saltwater_kings\"");

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(factions: factions));

        Assert.Contains(error.Errors, e => e.Contains("duplicate id"));
    }

    [Fact]
    public void Boss_rank_must_have_a_single_slot()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.FactionsFile));
        root["factions"]![0]!["ranks"]![2]!["slots"] = 2;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(factions: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("exactly 1 slot"));
    }

    [Fact]
    public void Promotion_thresholds_must_increase()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.FactionsFile));
        root["factions"]![0]!["ranks"]![2]!["promoteAt"] = 100;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(factions: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("promoteAt must increase"));
    }

    [Fact]
    public void A_mod_day_lasts_eight_game_hours_and_about_48_real_minutes()
    {
        BalanceSettings normal = TestData.Load().Balance.Resolve("normal");

        Assert.Equal(144.0, normal.RealMinutesPerGameDay);
        Assert.Equal(480, normal.GameMinutesPerSimDay);
        Assert.Equal(48.0, normal.RealMinutesPerGameDay * normal.GameMinutesPerSimDay / 1440.0, 3);
    }

    [Fact]
    public void Mod_day_longer_than_a_game_day_is_rejected()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.BalanceFileName));
        root["presets"]!["normal"]!["gameMinutesPerSimDay"] = 2000;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(balance: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("gameMinutesPerSimDay"));
    }

    [Fact]
    public void Probabilities_out_of_range_are_rejected()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.BalanceFileName));
        root["presets"]!["light"]!["survivorChance"] = 1.5;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(balance: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("preset \"light\"") && e.Contains("survivorChance"));
    }

    [Fact]
    public void Factions_cannot_exceed_the_global_rival_cap()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.BalanceFileName));
        root["presets"]!["normal"]!["maxActiveRivals"] = 15;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(balance: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("more than maxActiveRivals"));
    }

    [Fact]
    public void Non_default_presets_are_checked_against_factions_and_traits()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.BalanceFileName));
        root["presets"]!["light"]!["maxActiveRivals"] = 15;
        root["presets"]!["light"]!["traitsForLieutenantOrAbove"] = 99;

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(balance: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("preset \"light\"") && e.Contains("maxActiveRivals"));
        Assert.Contains(error.Errors, e => e.Contains("preset \"light\"") && e.Contains("trait groups"));
    }

    [Fact]
    public void Trait_names_are_required_in_french_and_english()
    {
        JObject root = JObject.Parse(TestData.Read(DataLoader.TraitsFile));
        ((JObject)root["traits"]![0]!["name"]!).Remove("en");

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(traits: root.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("name.en is required"));
    }

    [Fact]
    public void Missing_folder_is_reported()
    {
        DataValidationException error = Assert.Throws<DataValidationException>(() => DataLoader.LoadFromDirectory("/nonexistent/vendetta"));

        Assert.Contains(error.Errors, e => e.Contains("not found"));
    }

    [Fact]
    public void Factions_ranks_and_name_pools_have_french_and_english_localizations()
    {
        GameData data = TestData.Load();

        foreach (FactionDefinition faction in data.Factions.Factions)
        {
            Assert.NotNull(faction.DisplayNames);
            Assert.False(string.IsNullOrWhiteSpace(faction.DisplayNames!["fr"]));
            Assert.False(string.IsNullOrWhiteSpace(faction.DisplayNames!["en"]));
            if (faction.Flavor != null)
            {
                Assert.NotNull(faction.Flavors);
                Assert.False(string.IsNullOrWhiteSpace(faction.Flavors!["fr"]));
                Assert.False(string.IsNullOrWhiteSpace(faction.Flavors!["en"]));
            }

            foreach (RankDefinition rank in faction.Ranks)
            {
                Assert.NotNull(rank.Names);
                Assert.False(string.IsNullOrWhiteSpace(rank.Names!["fr"]));
                Assert.False(string.IsNullOrWhiteSpace(rank.Names!["en"]));
            }
        }

        Assert.Equal("Law Enforcement", data.Faction("law")!.LocalizedDisplayName("en"));
        Assert.Equal("Forces de l'ordre", data.Faction("law")!.LocalizedDisplayName("fr"));
        Assert.Equal("Detective", data.Faction("law")!.RankAt(3).LocalizedName("en"));
        Assert.Equal("Inspecteur", data.Faction("law")!.RankAt(3).LocalizedName("fr"));

        foreach (var pair in data.Names.Pools)
        {
            Assert.NotNull(pair.Value.NicknamesByLanguage);
            Assert.True(pair.Value.NicknamesByLanguage!.ContainsKey("en"));
            Assert.Equal(pair.Value.Nicknames.Count, pair.Value.NicknamesByLanguage["en"].Count);
            Assert.All(pair.Value.NicknamesByLanguage["en"], n => Assert.False(string.IsNullOrWhiteSpace(n)));
        }
    }

    [Fact]
    public void Blank_localized_faction_rank_and_nickname_entries_are_rejected()
    {
        JObject factions = JObject.Parse(TestData.Read(DataLoader.FactionsFile));
        factions["factions"]![0]!["displayNames"]!["en"] = " ";
        factions["factions"]![0]!["ranks"]![0]!["names"]!["en"] = "";

        JObject names = JObject.Parse(TestData.Read(DataLoader.NamesFile));
        names["pools"]!["default"]!["nicknamesByLanguage"]!["en"]![0] = " ";

        DataValidationException error = Assert.Throws<DataValidationException>(() => LoadWith(factions: factions.ToString(), names: names.ToString()));

        Assert.Contains(error.Errors, e => e.Contains("displayNames.en"));
        Assert.Contains(error.Errors, e => e.Contains("names.en"));
        Assert.Contains(error.Errors, e => e.Contains("nicknamesByLanguage.en"));
    }

    private static GameData LoadWith(string? factions = null, string? traits = null, string? names = null, string? balance = null) =>
        DataLoader.LoadFromText(
            factions ?? TestData.Read(DataLoader.FactionsFile),
            traits ?? TestData.Read(DataLoader.TraitsFile),
            names ?? TestData.Read(DataLoader.NamesFile),
            balance ?? TestData.Read(DataLoader.BalanceFileName));
}

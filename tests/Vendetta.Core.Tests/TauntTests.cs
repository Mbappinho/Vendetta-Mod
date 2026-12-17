using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Encounters;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;
using Xunit;

namespace Vendetta.Core.Tests;

public class TauntTests
{
    private const string Kings = "saltwater_kings";

    private static Rival Rival(params string[] traits)
    {
        var rival = new Rival { Id = 3, Name = new RivalName { First = "Abel", Last = "Duarte" } };
        rival.Traits.AddRange(traits);
        return rival;
    }

    private static MemoryEntry Memory(MemoryKind kind, int day, string? street = null) =>
        new MemoryEntry { Day = day, Kind = kind, Protagonist = ProtagonistSlot.P1, Weight = 3, Street = street };

    private static TauntDirector Taunts(TauntFile? file = null) => new TauntDirector(file ?? TestData.Load().Taunts, new RngSet(1UL));

    [Fact]
    public void The_data_file_has_one_line_for_each_situation_and_tone()
    {
        TauntFile file = TestData.Load().Taunts;

        Assert.Equal(45, file.Lines.Count);
        foreach (TauntSituation situation in Enum.GetValues(typeof(TauntSituation)))
        {
            foreach (TauntTone tone in Enum.GetValues(typeof(TauntTone)))
            {
                Assert.Single(file.Lines, l => l.Situation == situation && l.Tone == tone);
            }
        }

        Assert.Equal(10, file.RepeatGap);
        Assert.True(file.FallbackToNeutral);
    }

    [Theory]
    [InlineData("braggart", TauntTone.Boastful)]
    [InlineData("hothead", TauntTone.Brutal)]
    [InlineData("brawler", TauntTone.Brutal)]
    [InlineData("marksman", TauntTone.Cold)]
    [InlineData("vindictive", TauntTone.Grudging)]
    [InlineData("forgetful", TauntTone.Neutral)]
    public void The_tone_comes_from_the_traits(string trait, TauntTone expected)
    {
        Assert.Equal(expected, Taunts().ToneOf(Rival(trait)));
    }

    [Fact]
    public void The_first_trait_with_a_tone_wins()
    {
        Assert.Equal(TauntTone.Cold, Taunts().ToneOf(Rival("forgetful", "paranoid", "braggart")));
        Assert.Equal(TauntTone.Neutral, Taunts().ToneOf(Rival()));
    }

    [Fact]
    public void The_return_line_speaks_of_the_heaviest_memory_and_counts_the_days()
    {
        var rival = Rival("cautious");
        rival.Memory.Add(new MemoryEntry { Day = 2, Kind = MemoryKind.Promoted, Weight = 5 });
        rival.Memory.Add(Memory(MemoryKind.Fought, 3));
        rival.Memory.Add(Memory(MemoryKind.WoundedBy, 4));
        MemoryEntry? grievance = TauntDirector.Grievance(rival);

        Assert.Equal(MemoryKind.WoundedBy, grievance!.Kind);
        Assert.Equal(TauntSituation.ReturnWounded, TauntDirector.ReturnSituation(grievance));

        SpokenTaunt? line = Taunts().Pick(rival, TauntSituation.ReturnWounded, grievance, 9, new DirectorMemory());

        Assert.Equal("5 jours de convalescence. J'ai eu le temps de penser à toi.", line!.Text);
        Assert.Equal("Abel Duarte: " + line.Text, line.Subtitle);
        Assert.Equal(TauntTone.Cold, line.Tone);
    }

    [Fact]
    public void One_day_is_singular_and_the_english_line_is_used_in_english()
    {
        TauntDirector taunts = Taunts();
        MemoryEntry wound = Memory(MemoryKind.WoundedBy, 8);

        Assert.Equal("1 jour de convalescence. J'ai eu le temps de penser à toi.", taunts.Pick(Rival("cautious"), TauntSituation.ReturnWounded, wound, 9, new DirectorMemory())!.Text);

        taunts.Language = "en";
        Assert.Equal("1 day healing. Plenty of time to think about you.", taunts.Pick(Rival("cautious"), TauntSituation.ReturnWounded, wound, 9, new DirectorMemory())!.Text);
    }

    [Fact]
    public void A_line_with_an_unknown_street_gives_way_to_the_neutral_line()
    {
        TauntDirector taunts = Taunts();
        Rival grudging = Rival("grudging");

        SpokenTaunt? unknown = taunts.Pick(grudging, TauntSituation.ReturnFled, Memory(MemoryKind.Fled, 5), 9, new DirectorMemory());
        SpokenTaunt? known = taunts.Pick(grudging, TauntSituation.ReturnFled, Memory(MemoryKind.Fled, 5, "Ocean Drive"), 9, new DirectorMemory());

        Assert.Equal(TauntTone.Neutral, unknown!.Tone);
        Assert.Equal("La dernière fois j'ai filé. Cette fois je reste.", unknown.Text);
        Assert.Equal("Tu m'as fait courir comme un chien sur Ocean Drive. Plus jamais.", known!.Text);
    }

    [Fact]
    public void A_line_does_not_come_back_before_ten_others()
    {
        var bridge = new FakeGameBridge();
        TauntDirector taunts = Taunts();
        var recent = new DirectorMemory();
        Rival brutal = Rival("hothead");

        Assert.Equal(TauntTone.Brutal, taunts.Say(bridge, brutal, TauntSituation.Dies, null, 9, recent)!.Tone);
        Assert.Equal(TauntTone.Neutral, taunts.Say(bridge, brutal, TauntSituation.Dies, null, 9, recent)!.Tone);
        Assert.Null(taunts.Say(bridge, brutal, TauntSituation.Dies, null, 9, recent));
        Assert.Equal(2, bridge.Subtitles.Count);
        Assert.Equal(2, recent.RecentTauntIds.Count);

        for (int i = 0; i < 9; i++)
        {
            recent.RememberTaunt("other." + i, 10);
        }

        // The brutal line has left the last 10; the neutral one is still there.
        Assert.Equal(TauntTone.Brutal, taunts.Pick(brutal, TauntSituation.Dies, null, 9, recent)!.Tone);
        Assert.Equal(10, recent.RecentTauntIds.Count);
    }

    [Fact]
    public void Without_the_fallback_a_line_that_cannot_be_said_is_skipped()
    {
        TauntFile file = TestData.Load().Taunts;
        var strict = new TauntFile { FallbackToNeutral = false, TraitTones = file.TraitTones, Lines = file.Lines };

        Assert.Null(Taunts(strict).Pick(Rival("grudging"), TauntSituation.KillsPlayer, Memory(MemoryKind.Fought, 5), 9, new DirectorMemory()));
    }

    [Fact]
    public void A_switched_off_director_says_nothing()
    {
        TauntDirector taunts = Taunts();
        taunts.Enabled = false;

        Assert.Null(taunts.Pick(Rival(), TauntSituation.Dies, null, 9, new DirectorMemory()));
    }

    [Fact]
    public void An_unknown_placeholder_or_a_missing_language_is_refused_by_the_validator()
    {
        string bad = "{\"schemaVersion\":1,\"traitTones\":{\"nobody\":\"cold\"},\"lines\":[{\"situation\":\"dies\",\"tone\":\"cold\",\"fr\":\"Adieu {zone}\",\"en\":\"\"}]}";

        DataValidationException error = Assert.Throws<DataValidationException>(() => DataLoader.LoadFromText(
            TestData.Read(DataLoader.FactionsFile),
            TestData.Read(DataLoader.TraitsFile),
            TestData.Read(DataLoader.NamesFile),
            TestData.Read(DataLoader.BalanceFileName),
            bad));

        Assert.Contains(error.Errors, e => e.Contains("unknown trait \"nobody\"", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("{zone}", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("needs both fr and en", StringComparison.Ordinal));
    }

    [Fact]
    public void A_rival_talks_when_he_comes_back_when_badly_hurt_and_when_he_dies()
    {
        var f = new SimulationFixture();
        var bridge = new FakeGameBridge();
        f.Director.StartSession(0);
        Rival rival = f.AddRival(Kings, 1, hateP1: 60, lastEncounterDay: 4, traits: new[] { "braggart" });
        bridge.RealMilliseconds = 15 * 60_000;
        ActiveEncounter encounter = f.Director.Evaluate(bridge, bridge.Now)!;

        bridge.Place(encounter.RivalPed, 50f);
        f.Director.Monitor(bridge, bridge.Now);
        Assert.Equal(rival.Name + ": On a pas fini notre petite discussion, toi et moi.", bridge.Subtitles.Single());

        bridge.Peds[encounter.RivalPed.Value].HealthRatio = 0.3f;
        f.Director.Monitor(bridge, bridge.Now);
        f.Director.Monitor(bridge, bridge.Now);
        Assert.Equal(rival.Name + ": Joli tir. Le dernier que tu feras.", bridge.Subtitles[1]);
        Assert.Equal(2, bridge.Subtitles.Count);

        bridge.Kill(encounter.RivalPed);
        Assert.Equal(EncounterOutcome.RivalKilled, f.Director.Monitor(bridge, bridge.Now)!.Outcome);
        Assert.Equal(rival.Name + ": Tout le monde… se souviendra de moi…", bridge.Subtitles[2]);
        Assert.Equal(3, f.State.Director.RecentTauntIds.Count);
    }

    [Fact]
    public void A_rival_who_kills_the_player_speaks_of_his_old_grudge_not_of_this_fight()
    {
        var f = new SimulationFixture();
        var bridge = new FakeGameBridge();
        f.Director.StartSession(0);
        Rival rival = f.AddRival(Kings, 1, hateP1: 60, lastEncounterDay: 4, traits: new[] { "vindictive" });
        rival.Memory[0].Street = "Ocean Drive";
        bridge.RealMilliseconds = 15 * 60_000;
        ActiveEncounter encounter = f.Director.Evaluate(bridge, bridge.Now)!;

        EncounterReport? report = f.Director.OnPlayerDown(bridge, encounter.RivalPed, busted: false, bridge.Now);

        Assert.Equal(EncounterOutcome.RivalKilledPlayer, report!.Outcome);
        Assert.Equal(rival.Name + ": Ça, c'était pour Ocean Drive.", bridge.Subtitles.Single());
    }

    [Fact]
    public void A_cancelled_encounter_says_nothing()
    {
        var f = new SimulationFixture();
        var bridge = new FakeGameBridge();
        f.Director.StartSession(0);
        f.AddRival(Kings, 1, hateP1: 60);
        bridge.RealMilliseconds = 15 * 60_000;
        f.Director.Evaluate(bridge, bridge.Now);

        bridge.IsStoryContentActive = true;
        Assert.Equal(AbandonReason.StoryContent, f.Director.Monitor(bridge, bridge.Now)!.AbandonReason);
        Assert.Empty(bridge.Subtitles);
    }

    [Fact]
    public void A_fight_street_goes_into_the_memory()
    {
        var f = new SimulationFixture();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        var participant = new CombatParticipant { Outcome = CombatOutcome.Fled, HealthRatio = 0.9f };

        f.Resolver.RivalSurvived(rival, 5, ProtagonistSlot.P1, participant, "vice_city", "pistol", "Ocean Drive");

        Assert.Equal("Ocean Drive", rival.Memory.Last().Street);
    }
}

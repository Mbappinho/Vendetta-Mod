using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.World;
using Xunit;

namespace Vendetta.Core.Tests;

public class VendettaEngineTests
{
    private const string Kings = "saltwater_kings";

    private static VendettaEngine NewEngine(ulong seed = 21UL, Action<BalanceSettings>? tweak = null, int day = 10)
    {
        GameData data = TestData.Load();
        BalanceSettings balance = data.Balance.Resolve();
        tweak?.Invoke(balance);
        return new VendettaEngine(data, balance, new WorldState { MasterSeed = seed, CurrentDay = day });
    }

    private static Rival AddRival(VendettaEngine engine, int rank, int renown = 0, double hateP1 = 60) =>
        TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, rank, renown, hateP1, 0);

    /// <summary>Updates every 10 seconds until an encounter starts, at most for two real hours.</summary>
    private static ActiveEncounter RunUntilEncounter(VendettaEngine engine, FakeGameBridge bridge)
    {
        for (int i = 0; i < 720 && engine.Director.Current == null; i++)
        {
            bridge.AdvanceSeconds(10);
            engine.Update(bridge);
        }

        Assert.NotNull(engine.Director.Current);
        return engine.Director.Current!;
    }

    [Fact]
    public void A_new_game_starts_with_one_boss_per_gang()
    {
        GameData data = TestData.Load();
        VendettaEngine engine = VendettaEngine.NewGame(data, data.Balance.Resolve(), 99UL, 0);

        List<RivalCreated> created = engine.DrainOutbox().OfType<RivalCreated>().ToList();

        Assert.Equal(data.Gangs.Count(), created.Count);
        Assert.All(created, c => Assert.Equal(GenesisPath.OpeningBoss, c.Result.Path));
        Assert.Empty(engine.DrainOutbox());
    }

    [Fact]
    public void New_game_and_rival_cards_respect_english_language()
    {
        GameData data = TestData.Load();
        VendettaEngine engine = VendettaEngine.NewGame(data, data.Balance.Resolve(), 99UL, 0, "en");

        Assert.Equal("en", engine.Genesis.Language);
        Assert.Equal("en", engine.Taunts.Language);
        Assert.Equal("en", engine.Cards.Language);

        List<RivalCreated> created = engine.DrainOutbox().OfType<RivalCreated>().ToList();
        foreach (RivalCreated item in created)
        {
            Rival boss = item.Result.Rival;
            NamePool pool = data.Names.PoolFor(boss.FactionId)!;
            Assert.Contains(boss.Name.Nickname, pool.NicknamesFor("en"));
            Assert.DoesNotContain(boss.Name.Nickname, pool.NicknamesFor("fr"));

            RivalCard card = engine.Cards.Build(boss, 0);
            Assert.Equal("Boss", card.RankName);
        }

        Rival cop = new Rival { Id = 999, FactionId = "law", Rank = 3, Name = new RivalName { First = "Ray", Nickname = "Radar", Last = "Hale" } };
        RivalCard copCard = engine.Cards.Build(cop, 0);
        Assert.Equal("Detective", copCard.RankName);
        Assert.Equal("Law Enforcement", copCard.FactionName);
    }

    [Fact]
    public void The_first_update_starts_the_warmup()
    {
        VendettaEngine engine = NewEngine();
        AddRival(engine, 1);
        var bridge = new FakeGameBridge { RealMilliseconds = 60 * 60_000 };

        engine.Update(bridge);
        bridge.AdvanceMinutes(14);
        engine.Update(bridge);
        Assert.Null(engine.Director.Current);

        bridge.AdvanceMinutes(1.5);
        engine.Update(bridge);
        Assert.NotNull(engine.Director.Current);
        Assert.Single(engine.DrainOutbox().OfType<EncounterStarted>());
    }

    [Fact]
    public void The_daily_tick_runs_when_the_day_changes()
    {
        VendettaEngine engine = NewEngine(day: 10);
        Rival rival = AddRival(engine, 1, hateP1: 50);
        var bridge = new FakeGameBridge { Day = 12 };

        engine.Update(bridge);

        Assert.Equal(12, engine.State.CurrentDay);
        Assert.Equal(50 - (2 * engine.Balance.HateDecayPerDay), rival.Hate.P1, 6);
    }

    [Fact]
    public void The_daily_tick_waits_for_the_active_encounter_to_end()
    {
        VendettaEngine engine = NewEngine(day: 10);
        Rival rival = AddRival(engine, 1, hateP1: 60);
        var bridge = new FakeGameBridge { Day = 10 };
        ActiveEncounter encounter = RunUntilEncounter(engine, bridge);

        bridge.Day = 12;
        engine.Update(bridge);
        Assert.Equal(10, engine.State.CurrentDay);

        engine.Director.OnCombatResolved(bridge, new CombatResolved
        {
            At = bridge.Now,
            Protagonist = ProtagonistSlot.P1,
            Participants = new List<CombatParticipant>
            {
                new CombatParticipant { Ped = encounter.RivalPed, Outcome = CombatOutcome.Alive, HealthRatio = 1f },
            },
        });
        engine.Update(bridge);
        Assert.Equal(12, engine.State.CurrentDay);
    }

    [Fact]
    public void Game_loaded_stops_updating_the_old_engine_immediately()
    {
        VendettaEngine engine = NewEngine(day: 10);
        AddRival(engine, 1, hateP1: 60);
        var bridge = new FakeGameBridge { Day = 20, WantedLevel = 3 };
        bridge.Push(new GameLoaded { SlotKey = "slot2" });

        engine.Update(bridge);

        Assert.Equal(10, engine.State.CurrentDay);
        Assert.Equal(-1, engine.State.LastPursuitDay);
        Assert.Single(engine.DrainOutbox().OfType<LoadRequested>());
    }

    [Fact]
    public void A_surviving_rival_is_never_turned_into_a_second_rival()
    {
        VendettaEngine engine = NewEngine(tweak: b =>
        {
            b.SurvivorChance = 1.0;
            b.NearlyFullFactionMultiplier = 1.0;
        });
        Rival rival = AddRival(engine, 1);
        var bridge = new FakeGameBridge();
        ActiveEncounter encounter = RunUntilEncounter(engine, bridge);
        engine.DrainOutbox();

        bridge.Push(new CombatResolved
        {
            Protagonist = ProtagonistSlot.P1,
            Participants = new List<CombatParticipant>
            {
                new CombatParticipant { Ped = encounter.RivalPed, Outcome = CombatOutcome.Fled, HealthRatio = 0.1f, WorstDamage = DamageCause.Bullet },
                new CombatParticipant { Ped = encounter.Escort[0], Outcome = CombatOutcome.Fled, HealthRatio = 0.3f, WorstDamage = DamageCause.Blade },
            },
        });
        engine.Update(bridge);
        IReadOnlyList<EngineEvent> events = engine.DrainOutbox();

        RivalCreated created = events.OfType<RivalCreated>().Single();
        Assert.Equal(FakeGameBridge.EscortModel, created.Result.Rival.Appearance.ModelKey);
        Assert.Equal(EncounterOutcome.RivalFled, events.OfType<EncounterEnded>().Single().Report.Outcome);
        Assert.Equal(RivalStatus.Wounded, rival.Status);
        Assert.Empty(bridge.Peds);
    }

    [Fact]
    public void Dying_to_a_rival_moves_the_world_on_at_once()
    {
        VendettaEngine engine = NewEngine();
        Rival rival = AddRival(engine, 1, renown: 100);
        var bridge = new FakeGameBridge();
        ActiveEncounter encounter = RunUntilEncounter(engine, bridge);
        engine.DrainOutbox();

        bridge.Push(new CombatResolved
        {
            Protagonist = ProtagonistSlot.P1,
            PlayerDied = true,
            Killer = encounter.RivalPed,
            Participants = new List<CombatParticipant>
            {
                new CombatParticipant { Ped = encounter.RivalPed, Outcome = CombatOutcome.Alive, HealthRatio = 0.9f },
            },
        });
        bridge.Push(new PlayerDied { Responsible = encounter.RivalPed });
        engine.Update(bridge);
        IReadOnlyList<EngineEvent> events = engine.DrainOutbox();

        Assert.Equal(2, rival.Rank);
        WorldNews news = events.OfType<WorldNews>().Single();
        Assert.True(news.FromPartialTick);
        Assert.Equal(NarrativeKind.Promotion, news.News.Kind);

        AbsenceRecap recap = events.OfType<AbsenceRecap>().Single();
        Assert.False(recap.Busted);
        Assert.Equal(EncounterOutcome.RivalKilledPlayer, recap.Encounter!.Outcome);
        Assert.Equal(rival.Id, recap.News.Single().RivalId);
    }

    [Fact]
    public void An_arrest_without_an_encounter_still_gives_a_recap()
    {
        VendettaEngine engine = NewEngine();
        var bridge = new FakeGameBridge();
        engine.Update(bridge);

        bridge.Push(new PlayerBusted());
        engine.Update(bridge);

        AbsenceRecap recap = engine.DrainOutbox().OfType<AbsenceRecap>().Single();
        Assert.True(recap.Busted);
        Assert.Null(recap.Encounter);
    }

    [Fact]
    public void Story_content_cancels_the_encounter_through_its_event()
    {
        VendettaEngine engine = NewEngine();
        AddRival(engine, 1);
        var bridge = new FakeGameBridge();
        RunUntilEncounter(engine, bridge);

        bridge.Push(new StoryContentChanged { Active = true });
        engine.Update(bridge);

        EncounterEnded ended = engine.DrainOutbox().OfType<EncounterEnded>().Single();
        Assert.Equal(AbandonReason.StoryContent, ended.Report.AbandonReason);
        Assert.Empty(bridge.Peds);
    }

    [Fact]
    public void Switching_character_cancels_the_encounter()
    {
        VendettaEngine engine = NewEngine();
        AddRival(engine, 1);
        var bridge = new FakeGameBridge();
        RunUntilEncounter(engine, bridge);

        bridge.ActiveCharacter = ProtagonistSlot.P2;
        bridge.Push(new CharacterSwitched { NewCharacter = ProtagonistSlot.P2 });
        engine.Update(bridge);

        Assert.Equal(AbandonReason.CharacterSwitched, engine.DrainOutbox().OfType<EncounterEnded>().Single().Report.AbandonReason);
    }

    [Fact]
    public void A_wanted_level_keeps_the_police_rival_around()
    {
        VendettaEngine engine = NewEngine();
        var bridge = new FakeGameBridge { Day = 14 };

        bridge.Push(new WantedLevelChanged { OldLevel = 0, NewLevel = 2 });
        engine.Update(bridge);

        Assert.Equal(14, engine.State.LastPursuitDay);
    }

    [Fact]
    public void Escaping_a_big_pursuit_can_create_the_police_rival()
    {
        VendettaEngine engine = NewEngine(tweak: b => b.EscapeChance = 1.0);
        var bridge = new FakeGameBridge();

        bridge.Push(new WantedLevelChanged { OldLevel = 4, NewLevel = 0, PeakLevel = 4, Escaped = true });
        engine.Update(bridge);

        RivalCreated created = engine.DrainOutbox().OfType<RivalCreated>().Single();
        Assert.Equal(GenesisPath.PoliceEscape, created.Result.Path);
    }

    [Fact]
    public void Shutdown_removes_every_mod_ped()
    {
        VendettaEngine engine = NewEngine();
        AddRival(engine, 1);
        var bridge = new FakeGameBridge();
        RunUntilEncounter(engine, bridge);
        Assert.NotEmpty(bridge.Peds);

        engine.Shutdown(bridge);

        Assert.Empty(bridge.Peds);
        Assert.Null(engine.Director.Current);
        Assert.Equal(AbandonReason.Shutdown, engine.DrainOutbox().OfType<EncounterEnded>().Single().Report.AbandonReason);
    }

    [Fact]
    public void Disabled_genesis_creates_nobody()
    {
        VendettaEngine engine = NewEngine(tweak: b => b.EscapeChance = 1.0);
        engine.GenesisEnabled = false;
        var bridge = new FakeGameBridge();

        bridge.Push(new WantedLevelChanged { OldLevel = 4, NewLevel = 0, PeakLevel = 4, Escaped = true });
        engine.Update(bridge);

        Assert.Empty(engine.DrainOutbox().OfType<RivalCreated>());
    }

    [Fact]
    public void Same_seed_and_same_inputs_give_the_same_world()
    {
        string first = Play(77UL, out List<EncounterReport> reports);
        string second = Play(77UL, out _);

        Assert.Equal(first, second);
        Assert.True(reports.Count >= 3, "expected several encounters, got " + reports.Count);
    }

    [Fact]
    public void Pacing_holds_over_a_long_session()
    {
        Play(5UL, out List<EncounterReport> reports);
        BalanceSettings balance = TestData.Load().Balance.Resolve();

        for (int i = 1; i < reports.Count; i++)
        {
            double gapMinutes = (reports[i].StartedMilliseconds - reports[i - 1].EndedMilliseconds) / 60_000.0;
            Assert.True(gapMinutes >= balance.GlobalCooldownMinutes, "gap of " + gapMinutes + " min");
        }

        foreach (EncounterReport report in reports)
        {
            int inHour = reports.Count(r => r.StartedMilliseconds <= report.StartedMilliseconds
                && report.StartedMilliseconds - r.StartedMilliseconds < 3_600_000);
            Assert.True(inHour <= balance.MaxEncountersPerHour);
            Assert.Equal(0, report.Orphans);
        }
    }

    /// <summary>
    /// Six real hours with three soldiers: the player wins every fight two minutes in,
    /// and a game day passes every 48 minutes. Returns the final state as JSON.
    /// </summary>
    private static string Play(ulong seed, out List<EncounterReport> reports)
    {
        VendettaEngine engine = NewEngine(seed, day: 0);
        for (int i = 0; i < 3; i++)
        {
            TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 0, 90, -10);
        }

        var bridge = new FakeGameBridge { Day = 0 };
        reports = new List<EncounterReport>();
        long startedAt = 0;
        for (long t = 0; t < 6 * 3_600_000; t += 10_000)
        {
            bridge.RealMilliseconds = t;
            bridge.Day = (int)(t / (48 * 60_000));
            ActiveEncounter? current = engine.Director.Current;
            if (current != null && t - startedAt >= 120_000)
            {
                bridge.Push(new CombatResolved
                {
                    Protagonist = ProtagonistSlot.P1,
                    Participants = new List<CombatParticipant>
                    {
                        new CombatParticipant { Ped = current.RivalPed, Outcome = CombatOutcome.Fled, HealthRatio = 0.6f },
                    },
                });
            }

            engine.Update(bridge);
            foreach (EngineEvent e in engine.DrainOutbox())
            {
                if (e is EncounterStarted)
                {
                    startedAt = t;
                }
                else if (e is EncounterEnded ended)
                {
                    reports.Add(ended.Report);
                }
            }
        }

        return JsonConvert.SerializeObject(engine.CaptureState());
    }
}

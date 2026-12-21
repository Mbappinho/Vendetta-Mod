using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.World;
using Xunit;

namespace Vendetta.Core.Tests;

public class OffscreenSimulationTests
{
    private const string Kings = "saltwater_kings";
    private const string Gators = "gator_hollow";

    private static SimulationFixture Calm(ulong seed = 7UL, System.Action<BalanceSettings>? more = null) =>
        new SimulationFixture(seed, b =>
        {
            b.PowerStruggleChancePerFactionPerDay = 0.0;

            // The tests below describe the mechanism with round numbers, not the current tuning.
            b.HateDecayPerDay = 1.0;
            b.RetireAfterDaysWithoutEncounter = 30;
            b.RetireMinFactionShare = 0.0;
            more?.Invoke(b);
        });

    [Fact]
    public void Wounded_rivals_recover_when_their_convalescence_ends()
    {
        SimulationFixture f = Calm();
        Rival rival = f.AddRival(Kings, 1, hateP1: 50);
        rival.Status = RivalStatus.Wounded;
        rival.AvailableFromDay = 3;

        f.Offscreen.AdvanceTo(2);
        Assert.Equal(RivalStatus.Wounded, rival.Status);

        f.Offscreen.AdvanceTo(3);
        Assert.Equal(RivalStatus.Active, rival.Status);
    }

    [Fact]
    public void Hate_fades_one_point_a_day_and_slower_for_grudging_rivals()
    {
        SimulationFixture f = Calm();
        Rival plain = f.AddRival(Kings, 1, hateP1: 50, traits: "cautious");
        Rival grudging = f.AddRival(Kings, 1, hateP1: 50, traits: "grudging");

        f.Offscreen.AdvanceTo(10);

        Assert.Equal(40, plain.Hate.P1, 6);
        Assert.Equal(45, grudging.Hate.P1, 6);
    }

    [Fact]
    public void Forgotten_soldiers_retire_after_thirty_days()
    {
        SimulationFixture f = Calm();
        Rival rival = f.AddRival(Kings, 1, hateP1: 12, traits: "cautious");

        f.Offscreen.AdvanceTo(29);
        Assert.Equal(RivalStatus.Active, rival.Status);

        List<NarrativeEvent> events = f.Offscreen.AdvanceTo(30);
        Assert.Equal(RivalStatus.Retired, rival.Status);
        Assert.Contains(events, e => e.Kind == NarrativeKind.Retirement && e.RivalId == rival.Id);
    }

    [Fact]
    public void A_thin_gang_keeps_its_forgotten_soldiers()
    {
        SimulationFixture f = Calm(more: b => b.RetireMinFactionShare = 0.5);
        Rival lonely = f.AddRival(Kings, 1, hateP1: 12, traits: "cautious");

        f.Offscreen.AdvanceTo(40);
        Assert.Equal(RivalStatus.Active, lonely.Status);

        for (int i = 0; i < 4; i++)
        {
            f.AddRival(Kings, 1, hateP1: 80, lastEncounterDay: 40);
        }

        f.Offscreen.AdvanceTo(41);
        Assert.Equal(RivalStatus.Retired, lonely.Status);
    }

    [Fact]
    public void A_boss_never_retires()
    {
        SimulationFixture f = Calm();
        f.Genesis.CreateOpeningBosses(0);

        f.Offscreen.AdvanceTo(30);
        f.Offscreen.AdvanceTo(60);

        Assert.Equal(2, f.Registry.LivingCount);
    }

    [Fact]
    public void A_vacant_lieutenant_post_goes_to_the_most_renowned_eligible_soldier()
    {
        SimulationFixture f = Calm();
        Rival weak = f.AddRival(Kings, 1, renown: 100, hateP1: 50);
        Rival strong = f.AddRival(Kings, 1, renown: 220, hateP1: 50);
        Rival eligible = f.AddRival(Kings, 1, renown: 160, hateP1: 50);

        List<NarrativeEvent> events = f.Offscreen.Tick(1);

        Assert.Equal(2, strong.Rank);
        Assert.Equal(1, eligible.Rank);
        Assert.Equal(1, weak.Rank);
        Assert.Contains(strong.Memory, m => m.Kind == MemoryKind.Promoted);
        Assert.Single(events, e => e.Kind == NarrativeKind.Promotion && e.FactionId == Kings);

        f.Offscreen.Tick(2);
        Assert.Equal(2, eligible.Rank);
        Assert.Equal(1, weak.Rank);
    }

    [Fact]
    public void No_more_than_two_narrative_events_a_day()
    {
        SimulationFixture f = Calm();
        for (int i = 0; i < 3; i++)
        {
            f.AddRival(Kings, 1, renown: 300, hateP1: 50);
            f.AddRival(Gators, 1, renown: 300, hateP1: 50);
        }

        f.AddRival(Kings, 1, hateP1: 5, traits: "cautious").LastEncounterDay = -40;

        List<NarrativeEvent> events = f.Offscreen.Tick(1);

        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void A_dead_boss_is_replaced_by_a_renowned_lieutenant()
    {
        SimulationFixture f = Calm();
        f.Genesis.CreateOpeningBosses(0);
        Rival boss = f.Registry.AtRank(Kings, 3).Single();
        Rival lieutenant = f.AddRival(Kings, 2, renown: 450, hateP1: 50);

        boss.Status = RivalStatus.Dead;
        f.Offscreen.Tick(1);

        Assert.Equal(3, lieutenant.Rank);
        Assert.Null(f.State.FactionStateFor(Kings).BossVacantSinceDay);
    }

    [Fact]
    public void A_boss_slot_left_empty_for_seven_days_brings_a_new_boss()
    {
        SimulationFixture f = Calm();
        f.Genesis.CreateOpeningBosses(0);
        f.Registry.AtRank(Kings, 3).Single().Status = RivalStatus.Dead;

        f.Offscreen.AdvanceTo(7);
        Assert.Equal(0, f.Registry.CountAtRank(Kings, 3));

        List<NarrativeEvent> events = f.Offscreen.AdvanceTo(8);
        Assert.Equal(1, f.Registry.CountAtRank(Kings, 3));
        Assert.Contains(events, e => e.Kind == NarrativeKind.NewBoss && e.FactionId == Kings);
        Assert.True(f.Registry.AtRank(Kings, 3).Single().IsOpeningBoss);
    }

    [Fact]
    public void Police_rival_climbs_with_escapes()
    {
        SimulationFixture f = Calm();
        Rival cop = f.AddRival("law", 1, hateP1: 60);
        cop.EscapeCount = 4;

        f.Offscreen.Tick(1);

        Assert.Equal(3, cop.Rank);
    }

    [Fact]
    public void Police_rival_stays_while_the_player_keeps_being_wanted()
    {
        SimulationFixture f = Calm();
        Rival cop = f.AddRival("law", 1, hateP1: 5);
        f.State.LastPursuitDay = 0;

        for (int day = 1; day <= 40; day++)
        {
            if (day % 5 == 0)
            {
                f.State.LastPursuitDay = day;
            }

            f.Offscreen.Tick(day);
        }

        Assert.Equal(RivalStatus.Active, cop.Status);
    }

    [Fact]
    public void Catch_up_is_limited_after_a_long_absence()
    {
        SimulationFixture f = Calm();
        Rival rival = f.AddRival(Kings, 1, hateP1: 90, traits: "cautious");

        f.Offscreen.AdvanceTo(500);

        Assert.Equal(500, f.State.CurrentDay);
        Assert.Equal(90 - f.Balance.MaxCatchUpDays, rival.Hate.P1, 6);
    }

    [Fact]
    public void Power_struggles_keep_the_hierarchy_consistent()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var f = new SimulationFixture(seed, b => b.PowerStruggleChancePerFactionPerDay = 1.0);
            f.Genesis.CreateOpeningBosses(0);
            foreach (string gang in new[] { Kings, Gators })
            {
                f.AddRival(gang, 2, renown: 200, hateP1: 60);
                f.AddRival(gang, 2, renown: 120, hateP1: 60);
                for (int i = 0; i < 4; i++)
                {
                    f.AddRival(gang, 1, renown: 40 * i, hateP1: 60);
                }
            }

            for (int day = 1; day <= 60; day++)
            {
                f.Offscreen.Tick(day);
                foreach (FactionDefinition gang in f.Data.Gangs)
                {
                    for (int rank = 1; rank <= gang.Ranks.Count; rank++)
                    {
                        Assert.True(f.Registry.CountAtRank(gang.Id, rank) <= gang.RankAt(rank).Slots);
                    }

                    Assert.True(f.Registry.CountAtRank(gang.Id, 3) <= 1);
                }

                Assert.DoesNotContain(f.Registry.Living, r => r.Status == RivalStatus.Dead || r.Status == RivalStatus.Retired);
            }
        }
    }

    [Fact]
    public void A_power_struggle_has_one_winner_who_gains_renown()
    {
        var f = new SimulationFixture(3UL, b => b.PowerStruggleChancePerFactionPerDay = 1.0);
        Rival lieutenant = f.AddRival(Kings, 2, renown: 150, hateP1: 60);
        Rival soldier = f.AddRival(Kings, 1, renown: 0, hateP1: 60);

        List<NarrativeEvent> events = f.Offscreen.Tick(1);

        NarrativeEvent struggle = Assert.Single(events, e => e.Kind == NarrativeKind.PowerStruggle);
        Rival winner = f.Registry.Find(struggle.RivalId)!;
        Rival loser = f.Registry.Find(struggle.OtherRivalId)!;
        Assert.NotEqual(winner.Id, loser.Id);
        Assert.Contains(winner.Memory, m => m.Kind == MemoryKind.RivalryWon);
        Assert.Equal(struggle.LoserDied, loser.Status == RivalStatus.Dead);
        Assert.Equal(2, winner.Rank);
        Assert.True(lieutenant.Id == winner.Id || soldier.Id == winner.Id);
    }

    [Fact]
    public void Rumors_are_queued_only_about_rivals_the_player_knows()
    {
        SimulationFixture f = Calm();
        f.Genesis.CreateOpeningBosses(0);
        f.Registry.AtRank(Kings, 3).Single().Status = RivalStatus.Dead;
        f.Registry.AtRank(Gators, 3).Single().Status = RivalStatus.Dead;
        f.AddRival(Kings, 2, renown: 450, hateP1: 50);
        Rival stranger = f.AddRival(Gators, 2, renown: 450);

        f.Offscreen.Tick(1);

        Rumor rumor = Assert.Single(f.State.PendingRumors);
        Assert.Equal(Kings, rumor.Event.FactionId);
        Assert.Equal(3, stranger.Rank);
    }

    [Fact]
    public void Same_seed_same_world()
    {
        string Run()
        {
            var f = new SimulationFixture(99UL, b => b.PowerStruggleChancePerFactionPerDay = 0.3);
            f.Genesis.CreateOpeningBosses(0);
            for (int i = 0; i < 5; i++)
            {
                f.AddRival(Kings, 1, renown: 60 * i, hateP1: 40);
                f.AddRival(Gators, 1, renown: 70 * i, hateP1: 40);
            }

            f.Offscreen.AdvanceTo(100);
            return string.Join(";", f.State.Rivals.Select(r => r.Id + ":" + r.Rank + ":" + r.Status + ":" + r.Renown + ":" + r.Hate.P1));
        }

        Assert.Equal(Run(), Run());
    }
}

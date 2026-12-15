using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Core.Tests;

public class EncounterDirectorTests
{
    private const string Kings = "saltwater_kings";
    private const string Police = "law";

    private static (SimulationFixture F, FakeGameBridge Bridge) Setup(ulong seed = 7UL, Action<BalanceSettings>? tweak = null)
    {
        var f = new SimulationFixture(seed, tweak);
        var bridge = new FakeGameBridge();
        f.Director.StartSession(0);
        return (f, bridge);
    }

    /// <summary>Moves the clock past the warm-up and starts an encounter, which must succeed.</summary>
    private static ActiveEncounter Start(SimulationFixture f, FakeGameBridge bridge)
    {
        if (bridge.RealMilliseconds < 15 * 60_000)
        {
            bridge.RealMilliseconds = 15 * 60_000;
        }

        ActiveEncounter? encounter = f.Director.Evaluate(bridge, bridge.Now);
        Assert.NotNull(encounter);
        return encounter!;
    }

    private static CombatResolved Fight(FakeGameBridge bridge, ActiveEncounter e, CombatOutcome outcome, float health = 1f, bool playerDied = false, PedHandle killer = default, DamageCause damage = DamageCause.Bullet) =>
        new CombatResolved
        {
            At = bridge.Now,
            Protagonist = ProtagonistSlot.P1,
            PlayerDied = playerDied,
            Killer = killer,
            Zone = "vice_city",
            WeaponCategory = "pistol",
            Participants = new List<CombatParticipant>
            {
                new CombatParticipant { Ped = e.RivalPed, Outcome = outcome, HealthRatio = health, WorstDamage = damage },
            },
        };

    [Fact]
    public void Nothing_starts_during_the_warmup_then_a_rival_comes_back()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);

        bridge.RealMilliseconds = 14 * 60_000;
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.Warmup, f.Director.LastDecision!.BlockedBy);

        bridge.RealMilliseconds = 15 * 60_000;
        ActiveEncounter? encounter = f.Director.Evaluate(bridge, bridge.Now);

        Assert.NotNull(encounter);
        Assert.True(f.Director.LastDecision!.Started);
        Assert.Equal(rival.Id, encounter!.RivalId);
        Assert.Equal(ProtagonistSlot.P1, encounter.Target);
        Assert.Single(bridge.SpawnRequests);
        Assert.Equal(rival.Id, bridge.MarkedCards.Single().RivalId);
        Assert.Equal(encounter.PedCount, bridge.Behaviors.Count);
        Assert.Equal(rival.Id, f.State.Director.LastRivalId);
        Assert.Equal(1, f.State.Director.EncountersStarted);
    }

    [Fact]
    public void Nothing_starts_while_a_rival_is_not_ready_or_hates_too_little()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60, lastEncounterDay: bridge.Day - 1);
        f.AddRival(Kings, 1, hateP1: 10);

        bridge.RealMilliseconds = 15 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.NoCandidate, f.Director.LastDecision!.BlockedBy);
    }

    [Fact]
    public void Story_content_blocks_new_encounters_and_cancels_the_current_one()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, renown: 10, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        bridge.IsStoryContentActive = true;
        EncounterReport? report = f.Director.Monitor(bridge, bridge.Now);

        Assert.NotNull(report);
        Assert.Equal(EncounterOutcome.Abandoned, report!.Outcome);
        Assert.Equal(AbandonReason.StoryContent, report!.AbandonReason);
        Assert.Equal(encounter.PedCount, report!.PedsReleased);
        Assert.Equal(0, report!.Orphans);
        Assert.Empty(bridge.Peds);
        Assert.Equal(10, rival.Renown);

        bridge.AdvanceMinutes(60);
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.Story, f.Director.LastDecision!.BlockedBy);
        Assert.Equal(0, bridge.CallsDuringStory);
    }

    [Fact]
    public void Encounters_respect_the_global_cooldown_and_the_hourly_budget()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        f.AddRival(Kings, 1, hateP1: 60);
        f.AddRival(Kings, 1, hateP1: 60);

        Start(f, bridge);                                   // 15 min
        bridge.RealMilliseconds = 16 * 60_000;
        f.Director.Abandon(bridge, AbandonReason.NoContact, bridge.Now);

        bridge.RealMilliseconds = 30 * 60_000;
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.Cooldown, f.Director.LastDecision!.BlockedBy);

        bridge.RealMilliseconds = 36 * 60_000;
        Assert.NotNull(f.Director.Evaluate(bridge, bridge.Now)); // 36 min: second of the hour
        bridge.RealMilliseconds = 37 * 60_000;
        f.Director.Abandon(bridge, AbandonReason.NoContact, bridge.Now);

        bridge.RealMilliseconds = 57 * 60_000;
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.HourlyBudget, f.Director.LastDecision!.BlockedBy);

        bridge.RealMilliseconds = (75 * 60_000) + 30_000;
        Assert.NotNull(f.Director.Evaluate(bridge, bridge.Now));
    }

    [Fact]
    public void Only_one_encounter_at_a_time()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        f.AddRival(Kings, 1, hateP1: 60);
        Start(f, bridge);

        bridge.AdvanceMinutes(30);
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.Busy, f.Director.LastDecision!.BlockedBy);
    }

    [Theory]
    [InlineData(PlayerTravelMode.Aircraft, false)]
    [InlineData(PlayerTravelMode.Boat, false)]
    [InlineData(PlayerTravelMode.OnFoot, true)]
    [InlineData(PlayerTravelMode.OnFoot, false, true)]
    [InlineData(PlayerTravelMode.LandVehicle, true)]
    public void Encounters_only_start_on_foot_or_on_land_outside_safe_areas(PlayerTravelMode travel, bool expected, bool safeArea = false)
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        bridge.PlayerTravel = travel;
        bridge.IsPlayerInSafeArea = safeArea;
        bridge.RealMilliseconds = 15 * 60_000;

        ActiveEncounter? encounter = f.Director.Evaluate(bridge, bridge.Now);

        Assert.Equal(expected, encounter != null);
        if (!expected)
        {
            Assert.Equal(DirectorGate.Location, f.Director.LastDecision!.BlockedBy);
        }
    }

    [Fact]
    public void Gangs_hold_back_from_three_stars_and_the_police_rival_needs_a_pursuit()
    {
        var (f, bridge) = Setup();
        Rival gang = f.AddRival(Kings, 1, hateP1: 60);
        Rival cop = f.AddRival(Police, 1, hateP1: 60);
        bridge.RealMilliseconds = 15 * 60_000;

        bridge.WantedLevel = 0;
        ActiveEncounter? calm = f.Director.Evaluate(bridge, bridge.Now);
        Assert.Equal(gang.Id, calm!.RivalId);
        Assert.Equal(1, f.Director.LastDecision!.CandidateCount);
        f.Director.Abandon(bridge, AbandonReason.NoContact, bridge.Now);
        f.State.Director.LastRivalId = 0;

        bridge.AdvanceMinutes(30);
        bridge.WantedLevel = 3;
        ActiveEncounter? pursuit = f.Director.Evaluate(bridge, bridge.Now);
        Assert.Equal(cop.Id, pursuit!.RivalId);
        Assert.Equal(ReturnKind.Pursuit, pursuit!.Kind);
        Assert.True(bridge.SpawnRequests.Last().WithVehicle);
        Assert.All(bridge.Behaviors.Skip(bridge.Behaviors.Count - pursuit!.PedCount), b => Assert.Equal(BehaviorKind.Hunt, b.Behavior));
    }

    [Fact]
    public void The_police_rival_never_comes_for_a_player_who_is_not_wanted()
    {
        var (f, bridge) = Setup();
        f.AddRival(Police, 1, hateP1: 80);
        bridge.RealMilliseconds = 15 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.NoCandidate, f.Director.LastDecision!.BlockedBy);
    }

    [Fact]
    public void The_boss_waits_until_a_lieutenant_falls()
    {
        var (f, bridge) = Setup();
        Rival boss = f.AddRival(Kings, 3, hateP1: 60);
        bridge.RealMilliseconds = 15 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.NoCandidate, f.Director.LastDecision!.BlockedBy);

        Rival lieutenant = f.AddRival(Kings, 2, hateP1: 60, lastEncounterDay: bridge.Day);
        Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(lieutenant, bridge.Day, ProtagonistSlot.P1, DamageCause.Bullet, null, null));
        Assert.Equal(1, f.State.FactionStateFor(Kings).LieutenantsDefeated);

        Assert.Equal(boss.Id, f.Director.Evaluate(bridge, bridge.Now)!.RivalId);
    }

    [Fact]
    public void The_same_rival_does_not_come_back_twice_in_a_row()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (f, bridge) = Setup(seed);
            Rival first = f.AddRival(Kings, 1, hateP1: 90);
            Rival second = f.AddRival(Kings, 1, hateP1: 31);
            f.State.Director.LastRivalId = first.Id;

            Assert.Equal(second.Id, Start(f, bridge).RivalId);
        }
    }

    [Fact]
    public void A_lone_candidate_may_come_back_twice_in_a_row()
    {
        var (f, bridge) = Setup();
        Rival only = f.AddRival(Kings, 1, hateP1: 60);
        f.State.Director.LastRivalId = only.Id;

        Assert.Equal(only.Id, Start(f, bridge).RivalId);
    }

    [Fact]
    public void Spawn_failures_postpone_the_encounter()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        bridge.SpawnPointFailures = f.Balance.SpawnRetryLimit;
        bridge.RealMilliseconds = 15 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.NoSpawnPoint, f.Director.LastDecision!.BlockedBy);
        Assert.Empty(bridge.SpawnRequests);

        bridge.AdvanceMinutes(1);
        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.SpawnDelay, f.Director.LastDecision!.BlockedBy);

        bridge.AdvanceMinutes(4);
        Assert.NotNull(f.Director.Evaluate(bridge, bridge.Now));
    }

    [Fact]
    public void A_refused_spawn_postpones_the_encounter_too()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        bridge.RefuseSpawn = true;
        bridge.RealMilliseconds = 15 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.SpawnRefused, f.Director.LastDecision!.BlockedBy);
        Assert.Null(f.Director.Current);
    }

    [Fact]
    public void The_escort_never_exceeds_the_ped_cap()
    {
        var (f, bridge) = Setup(tweak: b => b.MaxModPeds = 3);
        f.State.FactionStateFor(Kings).LieutenantsDefeated = 1;
        f.AddRival(Kings, 3, hateP1: 60, traits: new[] { "paranoid" });

        ActiveEncounter encounter = Start(f, bridge);

        Assert.Equal(2, bridge.SpawnRequests.Single().EscortCount);
        Assert.Equal(3, encounter.PedCount);
        Assert.True(bridge.MaxSimultaneousPeds <= 3);
    }

    [Fact]
    public void A_paranoid_rival_brings_one_more_bodyguard()
    {
        var (f, bridge) = Setup();
        f.State.FactionStateFor(Kings).LieutenantsDefeated = 1;
        f.AddRival(Kings, 3, hateP1: 60, traits: new[] { "paranoid" });

        Start(f, bridge);

        Assert.Equal(5, bridge.SpawnRequests.Single().EscortCount);
        Assert.True(bridge.SpawnRequests.Single().WithVehicle);
    }

    [Fact]
    public void A_rival_runs_at_the_default_threshold_unless_a_trait_says_otherwise()
    {
        var (f, _) = Setup();
        Rival plain = f.AddRival(Kings, 1, hateP1: 60);
        Rival hothead = f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "hothead" });
        Rival afraid = f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "hothead", "fear_fire" });

        Assert.Equal(f.Balance.DefaultFleeHealthRatio, f.Director.FleeHealthRatioOf(plain)!.Value, 6);
        Assert.Null(f.Director.FleeHealthRatioOf(hothead));
        Assert.Equal(0.6, f.Director.FleeHealthRatioOf(afraid)!.Value, 6);
    }

    [Fact]
    public void A_rival_seen_too_often_lately_waits_for_the_others()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        for (int i = 0; i < f.Balance.MaxRecentAppearances; i++)
        {
            f.State.Director.Remember(rival.Id);
        }

        f.State.Director.LastRivalId = 0;
        Assert.Equal(0, f.Director.EligibleCount(ProtagonistSlot.P1, false, bridge.Day, 0));

        f.State.Director.Remember(999);
        f.State.Director.RecentRivalIds.Remove(rival.Id);
        Assert.Equal(1, f.Director.EligibleCount(ProtagonistSlot.P1, false, bridge.Day, 0));
    }

    [Fact]
    public void The_squad_carries_the_traits_that_change_the_fight()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "cautious", "marksman" });

        Start(f, bridge);
        SquadRequest request = bridge.SpawnRequests.Single();

        Assert.Equal(0.4, request.FleeHealthRatio!.Value, 6);
        Assert.Equal(0.2, request.AccuracyBonus, 6);
        Assert.Equal(f.Registry.PowerOf(rival), request.Power);
        Assert.Equal(new[] { "pistol", "smg" }, request.WeaponCategories);
        Assert.True(request.Position.DistanceTo(bridge.PlayerPosition) >= f.Balance.MinSpawnDistance);
    }

    [Fact]
    public void Killing_the_rival_is_final_and_cleans_up_the_squad()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        EncounterReport? report = f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Dead));

        Assert.Equal(EncounterOutcome.RivalKilled, report!.Outcome);
        Assert.Equal(RivalStatus.Dead, rival.Status);
        Assert.Null(f.Director.Current);
        Assert.Empty(bridge.Peds);
        Assert.Equal(0, report!.Orphans);
        Assert.True(f.Director.IsRivalPed(encounter.RivalPed));
    }

    [Fact]
    public void A_fight_without_the_rival_does_not_end_the_encounter()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        Start(f, bridge);

        var other = new CombatResolved
        {
            At = bridge.Now,
            Participants = new List<CombatParticipant> { new CombatParticipant { Ped = new PedHandle(1), Outcome = CombatOutcome.Dead } },
        };

        Assert.Null(f.Director.OnCombatResolved(bridge, other));
        Assert.NotNull(f.Director.Current);
    }

    [Fact]
    public void The_rival_ped_dying_resolves_the_encounter_at_once()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        EncounterReport? report = f.Director.OnPedDied(bridge, new PedDied { At = bridge.Now, Ped = encounter.RivalPed, Cause = DamageCause.Fire });

        Assert.Equal(EncounterOutcome.RivalKilled, report!.Outcome);
        Assert.Equal(RivalStatus.Dead, rival.Status);
    }

    [Fact]
    public void A_survivor_comes_back_stronger_after_resting()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, renown: 10, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        EncounterReport? report = f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Fled, 0.3f));

        Assert.Equal(EncounterOutcome.RivalFled, report!.Outcome);
        Assert.Equal(10 + f.Balance.RenownWhenRivalSurvives, rival.Renown);
        Assert.Equal(60 + f.Balance.HateWhenRivalSurvives, rival.Hate.P1, 6);
        Assert.Equal(MemoryKind.Fled, rival.Memory.Last().Kind);
        Assert.Equal(ScarCause.Bullet, rival.Scars.Single().Cause);
        Assert.Equal(RivalStatus.Wounded, rival.Status);
        Assert.InRange(rival.AvailableFromDay, bridge.Day + f.Balance.WoundedDaysMin, bridge.Day + f.Balance.WoundedDaysMax);
        Assert.Equal(bridge.Day, rival.LastEncounterDay);
    }

    [Fact]
    public void A_light_wound_leaves_no_scar()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Alive, 0.9f));

        Assert.Empty(rival.Scars);
        Assert.Equal(MemoryKind.Fought, rival.Memory.Last().Kind);
    }

    [Fact]
    public void A_grudging_rival_gains_more_hate()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "grudging" });
        ActiveEncounter encounter = Start(f, bridge);

        f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Alive, 0.9f));

        Assert.Equal(60 + (f.Balance.HateWhenRivalSurvives * 1.5), rival.Hate.P1, 6);
    }

    [Fact]
    public void Contact_reveals_a_hidden_trait()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "cautious", "marksman" });
        ActiveEncounter encounter = Start(f, bridge);

        f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Alive, 0.9f));

        Assert.Single(rival.RevealedTraits);
        Assert.Contains(rival.RevealedTraits[0], rival.Traits);
    }

    [Fact]
    public void The_squad_that_kills_the_player_earns_the_glory()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        Rival rival = f.Registry.Living.Single();
        ActiveEncounter encounter = Start(f, bridge);
        PedHandle killer = encounter.Escort.First();

        EncounterReport? report = f.Director.OnCombatResolved(bridge, Fight(bridge, encounter, CombatOutcome.Alive, 0.8f, playerDied: true, killer: killer));

        Assert.Equal(EncounterOutcome.RivalKilledPlayer, report!.Outcome);
        Assert.Equal(f.Balance.RenownWhenRivalKillsPlayer, rival.Renown);
        Assert.Equal(60 + f.Balance.HateWhenRivalKillsPlayer, rival.Hate.P1, 6);
        Assert.Equal(MemoryKind.KilledPlayer, rival.Memory.Last().Kind);
        Assert.Equal(RivalStatus.Active, rival.Status);
    }

    [Fact]
    public void Dying_to_the_rival_without_a_combat_report_still_counts()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        EncounterReport? report = f.Director.OnPlayerDown(bridge, encounter.RivalPed, busted: false, bridge.Now);

        Assert.Equal(EncounterOutcome.RivalKilledPlayer, report!.Outcome);
        Assert.Equal(MemoryKind.KilledPlayer, rival.Memory.Last().Kind);
    }

    [Fact]
    public void Dying_to_someone_else_cancels_the_encounter()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        Start(f, bridge);

        EncounterReport? report = f.Director.OnPlayerDown(bridge, new PedHandle(5), busted: false, bridge.Now);

        Assert.Equal(EncounterOutcome.Abandoned, report!.Outcome);
        Assert.Equal(AbandonReason.PlayerDown, report!.AbandonReason);
        Assert.Equal(0, rival.Renown);
    }

    [Fact]
    public void Running_away_after_contact_counts_as_fleeing()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        bridge.Place(encounter.RivalPed, 50f);
        Assert.Null(f.Director.Monitor(bridge, bridge.Now));
        Assert.True(encounter.ContactMade);
        Assert.Single(bridge.IntroCards);

        bridge.PlayerPosition = new Vec3(0f, 700f, 0f);
        EncounterReport? report = f.Director.Monitor(bridge, bridge.Now);

        Assert.Equal(EncounterOutcome.PlayerFled, report!.Outcome);
        Assert.Equal(f.Balance.RenownWhenPlayerFlees, rival.Renown);
        Assert.Equal(60 + f.Balance.HateWhenPlayerFlees, rival.Hate.P1, 6);
    }

    [Fact]
    public void Leaving_before_any_contact_cancels_without_gain()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        Start(f, bridge);

        bridge.PlayerPosition = new Vec3(0f, 900f, 0f);
        EncounterReport? report = f.Director.Monitor(bridge, bridge.Now);

        Assert.Equal(EncounterOutcome.Abandoned, report!.Outcome);
        Assert.Equal(AbandonReason.TooFar, report!.AbandonReason);
        Assert.Equal(0, rival.Renown);
    }

    [Fact]
    public void Five_minutes_without_contact_cancel_with_half_the_cooldown()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, renown: 5, hateP1: 60);
        Start(f, bridge);

        bridge.AdvanceMinutes(4);
        Assert.Null(f.Director.Monitor(bridge, bridge.Now));
        bridge.AdvanceSeconds(61);
        EncounterReport? report = f.Director.Monitor(bridge, bridge.Now);

        Assert.Equal(AbandonReason.NoContact, report!.AbandonReason);
        Assert.Equal(5, rival.Renown);
        Assert.Equal(60, rival.Hate.P1, 6);
        Assert.Equal(bridge.Day + 1, rival.AvailableFromDay); // soldier cooldown 2 days, halved
        Assert.Equal(RivalStatus.Active, rival.Status);
    }

    [Fact]
    public void A_vanished_rival_ped_cancels_the_encounter()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        bridge.Peds.Remove(encounter.RivalPed.Value);

        Assert.Equal(AbandonReason.RivalLost, f.Director.Monitor(bridge, bridge.Now)!.AbandonReason);
        Assert.Empty(bridge.Peds);
    }

    [Fact]
    public void A_dead_rival_ped_seen_while_monitoring_is_resolved()
    {
        var (f, bridge) = Setup();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        bridge.Kill(encounter.RivalPed);

        Assert.Equal(EncounterOutcome.RivalKilled, f.Director.Monitor(bridge, bridge.Now)!.Outcome);
        Assert.Equal(RivalStatus.Dead, rival.Status);
    }

    [Fact]
    public void The_intro_card_waits_for_the_rival_to_get_close()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        ActiveEncounter encounter = Start(f, bridge);

        bridge.Place(encounter.RivalPed, 140f);
        f.Director.Monitor(bridge, bridge.Now);
        Assert.Empty(bridge.IntroCards);

        bridge.Place(encounter.RivalPed, 55f);
        f.Director.Monitor(bridge, bridge.Now);
        f.Director.Monitor(bridge, bridge.Now);
        Assert.Single(bridge.IntroCards);
        Assert.Equal(MemoryKind.Fought, bridge.IntroCards[0].ContextKind);
        Assert.Equal(bridge.Day, bridge.IntroCards[0].ContextDaysAgo);
    }

    [Fact]
    public void A_braggart_shows_up_from_further_away()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60, traits: new[] { "braggart" });
        ActiveEncounter encounter = Start(f, bridge);

        bridge.Place(encounter.RivalPed, 140f);
        f.Director.Monitor(bridge, bridge.Now);

        Assert.Single(bridge.IntroCards);
    }

    [Fact]
    public void Escaping_the_police_rival_adds_to_his_record()
    {
        var (f, bridge) = Setup();
        Rival cop = f.AddRival(Police, 1, hateP1: 60);
        bridge.WantedLevel = 3;
        ActiveEncounter encounter = Start(f, bridge);
        Assert.Equal(ReturnKind.Pursuit, encounter.Kind);

        bridge.WantedLevel = 0;
        EncounterReport? report = f.Director.OnWantedLevelChanged(bridge, new WantedLevelChanged { At = bridge.Now, OldLevel = 3, NewLevel = 0, PeakLevel = 4, Escaped = true });

        Assert.Equal(EncounterOutcome.PlayerEscaped, report!.Outcome);
        Assert.Equal(1, cop.EscapeCount);
        Assert.Equal(f.Balance.RenownPerEscape, cop.Renown);
        Assert.Equal(60 + f.Balance.HatePerEscape, cop.Hate.P1, 6);
        Assert.Equal("wanted:4", cop.Memory.Last().Detail);
    }

    [Fact]
    public void The_police_rival_gets_the_arrest()
    {
        var (f, bridge) = Setup();
        Rival cop = f.AddRival(Police, 1, hateP1: 60);
        bridge.WantedLevel = 2;
        Start(f, bridge);

        EncounterReport? report = f.Director.OnPlayerDown(bridge, PedHandle.None, busted: true, bridge.Now);

        Assert.Equal(EncounterOutcome.RivalArrestedPlayer, report!.Outcome);
        Assert.Equal(f.Balance.RenownPerArrest, cop.Renown);
        Assert.Equal(MemoryKind.ArrestedPlayer, cop.Memory.Last().Kind);
    }

    [Fact]
    public void A_pursuit_that_ends_otherwise_is_cancelled()
    {
        var (f, bridge) = Setup();
        Rival cop = f.AddRival(Police, 1, hateP1: 60);
        bridge.WantedLevel = 2;
        Start(f, bridge);

        Assert.Null(f.Director.OnWantedLevelChanged(bridge, new WantedLevelChanged { At = bridge.Now, OldLevel = 2, NewLevel = 0, PeakLevel = 2, Escaped = false }));
        bridge.WantedLevel = 0;
        EncounterReport? report = f.Director.Monitor(bridge, bridge.Now);

        Assert.Equal(AbandonReason.PursuitEnded, report!.AbandonReason);
        Assert.Equal(0, cop.EscapeCount);
    }

    [Fact]
    public void A_masked_player_only_meets_rivals_who_hate_the_mask()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 80);
        Rival maskHater = f.AddRival(Kings, 1);
        maskHater.Hate.Masked = 60;
        maskHater.AddMemory(new MemoryEntry { Day = 0, Kind = MemoryKind.Fought, Protagonist = ProtagonistSlot.Masked, Weight = 2 }, 12);
        bridge.IsPlayerMasked = true;

        ActiveEncounter encounter = Start(f, bridge);

        Assert.Equal(maskHater.Id, encounter.RivalId);
        Assert.Equal(ProtagonistSlot.Masked, encounter.Target);
    }

    [Fact]
    public void Disabled_director_does_nothing()
    {
        var (f, bridge) = Setup();
        f.AddRival(Kings, 1, hateP1: 60);
        f.Director.Enabled = false;
        bridge.RealMilliseconds = 30 * 60_000;

        Assert.Null(f.Director.Evaluate(bridge, bridge.Now));
        Assert.Equal(DirectorGate.Disabled, f.Director.LastDecision!.BlockedBy);
    }

    [Fact]
    public void The_squad_faces_the_player()
    {
        Assert.Equal(90f, EncounterDirector.HeadingToward(new Vec3(100f, 0f, 0f), new Vec3(0f, 0f, 0f)), 3);
        Assert.Equal(0f, EncounterDirector.HeadingToward(new Vec3(0f, -50f, 0f), new Vec3(0f, 0f, 0f)), 3);
        Assert.Equal(180f, EncounterDirector.HeadingToward(new Vec3(0f, 50f, 0f), new Vec3(0f, 0f, 0f)), 3);
    }
}

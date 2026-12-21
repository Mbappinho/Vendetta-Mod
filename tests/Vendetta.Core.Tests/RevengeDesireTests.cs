using System.Collections.Generic;
using Vendetta.Core.Model;
using Vendetta.Core.Simulation;
using Xunit;

namespace Vendetta.Core.Tests;

public class RevengeDesireTests
{
    private const string Kings = "saltwater_kings";

    [Fact]
    public void Readiness_is_zero_during_the_cooldown_then_ramps_up()
    {
        var f = new SimulationFixture();
        Rival soldier = f.AddRival(Kings, 1, hateP1: 60, lastEncounterDay: 10);

        Assert.Equal(0.0, f.Desire.Readiness(soldier, 11));
        Assert.Equal(1.0 / 3.0, f.Desire.Readiness(soldier, 12), 6);
        Assert.Equal(2.0 / 3.0, f.Desire.Readiness(soldier, 13), 6);
        Assert.Equal(1.0, f.Desire.Readiness(soldier, 14), 6);
        Assert.Equal(1.0, f.Desire.Readiness(soldier, 40), 6);
    }

    [Fact]
    public void Wounded_or_unavailable_rivals_have_no_desire()
    {
        var f = new SimulationFixture();
        Rival wounded = f.AddRival(Kings, 1, hateP1: 60);
        wounded.Status = RivalStatus.Wounded;
        Rival waiting = f.AddRival(Kings, 1, hateP1: 60);
        waiting.AvailableFromDay = 50;

        Assert.Equal(0.0, f.Desire.Readiness(wounded, 20));
        Assert.Equal(0.0, f.Desire.Readiness(waiting, 20));
    }

    [Fact]
    public void Queue_keeps_rivals_above_the_threshold_for_the_active_protagonist()
    {
        var f = new SimulationFixture();
        Rival angry = f.AddRival(Kings, 1, hateP1: 80, traits: "cautious");
        Rival mild = f.AddRival(Kings, 1, hateP1: 20, traits: "cautious");
        Rival other = f.AddRival(Kings, 1, traits: "cautious");
        other.Hate.P2 = 90;

        List<RevengeCandidate> queue = f.Desire.Queue(f.Registry.Living, ProtagonistSlot.P1, masked: false, day: 20);

        RevengeCandidate only = Assert.Single(queue);
        Assert.Equal(angry.Id, only.Rival.Id);
        Assert.DoesNotContain(queue, c => c.Rival.Id == mild.Id);
    }

    [Fact]
    public void A_vindictive_rival_may_go_after_the_other_protagonist_at_half_weight()
    {
        var f = new SimulationFixture();
        Rival vindictive = f.AddRival(Kings, 1, traits: "vindictive");
        vindictive.Hate.P2 = 80;

        RevengeCandidate? candidate = f.Desire.Evaluate(vindictive, ProtagonistSlot.P1, 20);

        Assert.NotNull(candidate);
        Assert.True(candidate!.TargetsOtherProtagonist);
        Assert.Equal(80 * 0.5 * 1.2, candidate.Desire, 6);
    }

    [Fact]
    public void Masked_player_only_attracts_grudges_against_the_mask()
    {
        var f = new SimulationFixture();
        Rival knowsP1 = f.AddRival(Kings, 1, hateP1: 90, traits: "cautious");
        Rival knowsMask = f.AddRival(Kings, 1, traits: "cautious");
        knowsMask.Hate.Masked = 90;

        List<RevengeCandidate> queue = f.Desire.Queue(f.Registry.Living, ProtagonistSlot.P1, masked: true, day: 20);

        RevengeCandidate only = Assert.Single(queue);
        Assert.Equal(knowsMask.Id, only.Rival.Id);
        Assert.NotEqual(knowsP1.Id, only.Rival.Id);
    }

    [Fact]
    public void Light_preset_allows_a_plain_new_rival_to_return_after_cooldown()
    {
        var data = TestData.Load();
        var light = data.Balance.Resolve("light");
        var state = new Vendetta.Core.World.WorldState { MasterSeed = 1UL };
        var registry = new Vendetta.Core.World.RivalRegistry(data, light, state);
        var desire = new RevengeDesire(data, light);
        Rival rival = TestRivals.Add(data, light, registry, Kings, 1, hateP1: light.InitialHate - (2 * light.HateDecayPerDay), lastEncounterDay: 0, traits: "cautious");

        List<RevengeCandidate> queue = desire.Queue(registry.Living, ProtagonistSlot.P1, masked: false, day: 5);

        Assert.Contains(queue, c => c.Rival.Id == rival.Id);
    }
}

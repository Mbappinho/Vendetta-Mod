using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Encounters;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Core.Tests;

public class EncounterResolverTests
{
    private const string Kings = "saltwater_kings";

    [Fact]
    public void An_unkillable_rival_cheats_death_at_the_trait_rate_even_in_flames()
    {
        var f = new SimulationFixture(11UL);
        double rate = f.Data.Trait("unkillable")!.Effects.CheatDeathChance;
        int cheated = 0;
        for (int i = 0; i < 200; i++)
        {
            Rival rival = f.AddRival(Kings, 1, hateP1: 50, traits: new[] { "unkillable" });
            if (f.Resolver.RivalDied(rival, 5, ProtagonistSlot.P1, DamageCause.Fire, "vice_city", "molotov") == EncounterOutcome.RivalCheatedDeath)
            {
                cheated++;
                Assert.Equal(RivalStatus.Wounded, rival.Status);
                Assert.Equal(1, rival.CheatDeathUses);
                Assert.Equal(MemoryKind.SurvivedDeath, rival.Memory.Last().Kind);
                Assert.Equal(ScarCause.Burn, rival.Scars.Single().Cause);
            }
            else
            {
                Assert.Equal(RivalStatus.Dead, rival.Status);
            }
        }

        Assert.InRange(cheated, (int)((rate - 0.12) * 200), (int)((rate + 0.12) * 200));
    }

    [Fact]
    public void Death_can_only_be_cheated_once()
    {
        var f = new SimulationFixture(3UL);
        Rival? survivor = null;
        for (int i = 0; i < 100 && survivor == null; i++)
        {
            Rival rival = f.AddRival(Kings, 1, hateP1: 50, traits: new[] { "unkillable" });
            if (f.Resolver.RivalDied(rival, 5, ProtagonistSlot.P1, DamageCause.Bullet, null, null) == EncounterOutcome.RivalCheatedDeath)
            {
                survivor = rival;
            }
        }

        Assert.NotNull(survivor);
        for (int i = 0; i < 20; i++)
        {
            survivor!.Status = RivalStatus.Active;
            Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(survivor, 9, ProtagonistSlot.P1, DamageCause.Bullet, null, null));
        }
    }

    [Fact]
    public void Without_the_base_chance_a_rival_without_the_trait_stays_dead()
    {
        var f = new SimulationFixture(5UL);
        for (int i = 0; i < 50; i++)
        {
            Rival rival = f.AddRival(Kings, 1, hateP1: 50);
            Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(rival, 5, ProtagonistSlot.P1, DamageCause.Bullet, null, null));
        }
    }

    [Fact]
    public void Any_rival_may_turn_up_again_once_but_not_after_fire_or_an_explosion()
    {
        var f = new SimulationFixture(8UL, b => b.BaseCheatDeathChance = 0.2);
        int cheated = 0;
        for (int i = 0; i < 400; i++)
        {
            Rival rival = f.AddRival(Kings, 1, hateP1: 50);
            if (f.Resolver.RivalDied(rival, 5, ProtagonistSlot.P1, DamageCause.Bullet, null, null) == EncounterOutcome.RivalCheatedDeath)
            {
                cheated++;
                rival.Status = RivalStatus.Active;
                Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(rival, 9, ProtagonistSlot.P1, DamageCause.Bullet, null, null));
            }

            Rival burned = f.AddRival(Kings, 1, hateP1: 50);
            Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(burned, 5, ProtagonistSlot.P1, DamageCause.Fire, null, null));
            Rival blown = f.AddRival(Kings, 1, hateP1: 50);
            Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(blown, 5, ProtagonistSlot.P1, DamageCause.Explosion, null, null));
        }

        double expected = f.Balance.BaseCheatDeathChance * 400;
        Assert.InRange(cheated, (int)(expected * 0.6), (int)(expected * 1.4));
    }

    [Fact]
    public void Hate_from_a_masked_fight_goes_to_the_mask()
    {
        var f = new SimulationFixture();
        Rival rival = f.AddRival(Kings, 1, hateP1: 50);

        f.Resolver.RivalKilledPlayer(rival, 5, ProtagonistSlot.Masked, null, null);

        Assert.Equal(50, rival.Hate.P1, 6);
        Assert.Equal(f.Balance.HateWhenRivalKillsPlayer, rival.Hate.Masked, 6);
        Assert.Equal(ProtagonistSlot.Masked, rival.Memory.Last().Protagonist);
    }

    [Fact]
    public void Only_lieutenants_who_flee_or_die_count_as_defeated()
    {
        var f = new SimulationFixture();
        Rival soldier = f.AddRival(Kings, 1, hateP1: 50);
        Rival lieutenant = f.AddRival(Kings, 2, hateP1: 50);

        f.Resolver.RivalDied(soldier, 5, ProtagonistSlot.P1, DamageCause.Bullet, null, null);
        f.Resolver.RivalSurvived(lieutenant, 5, ProtagonistSlot.P1, new CombatParticipant { Outcome = CombatOutcome.Alive, HealthRatio = 0.9f }, null, null);
        Assert.Equal(0, f.State.FactionStateFor(Kings).LieutenantsDefeated);

        lieutenant.Status = RivalStatus.Active;
        f.Resolver.RivalSurvived(lieutenant, 6, ProtagonistSlot.P1, new CombatParticipant { Outcome = CombatOutcome.Fled, HealthRatio = 0.9f }, null, null);
        Assert.Equal(1, f.State.FactionStateFor(Kings).LieutenantsDefeated);
    }

    [Fact]
    public void Revealed_traits_come_one_at_a_time_and_run_out()
    {
        var f = new SimulationFixture();
        Rival rival = f.AddRival(Kings, 1, traits: new[] { "cautious", "marksman" });

        Assert.NotNull(f.Resolver.RevealTrait(rival));
        Assert.NotNull(f.Resolver.RevealTrait(rival));
        Assert.Null(f.Resolver.RevealTrait(rival));
        Assert.Equal(rival.Traits.OrderBy(t => t), rival.RevealedTraits.OrderBy(t => t));
    }

    [Fact]
    public void Defeating_a_lieutenant_gives_the_boss_a_grudge()
    {
        var f = new SimulationFixture();
        Rival boss = f.AddRival(Kings, 3, hateP1: 0);
        Rival lieutenant = f.AddRival(Kings, 2, hateP1: 50);

        Assert.Equal(EncounterOutcome.RivalKilled, f.Resolver.RivalDied(lieutenant, 5, ProtagonistSlot.P1, DamageCause.Bullet, null, null));

        Assert.True(boss.Hate.P1 >= f.Balance.InitialHate * 0.5);
        Assert.Contains(boss.Memory, m => m.Kind == MemoryKind.Fought && m.Detail == "lieutenant:" + lieutenant.Id);
    }

    [Fact]
    public void An_unscathed_surviving_rival_stays_active_with_cooldown()
    {
        var f = new SimulationFixture();
        Rival rival = f.AddRival(Kings, 1, hateP1: 60);

        EncounterOutcome outcome = f.Resolver.RivalSurvived(rival, 5, ProtagonistSlot.P1, new CombatParticipant { Outcome = CombatOutcome.Alive, HealthRatio = 1.0f }, null, null);

        Assert.Equal(EncounterOutcome.RivalSurvived, outcome);
        Assert.Equal(RivalStatus.Active, rival.Status);
        Assert.Equal(5 + f.Data.Faction(Kings)!.RankAt(1).ReturnCooldownDays, rival.AvailableFromDay);
        Assert.Empty(rival.Scars);
    }
}

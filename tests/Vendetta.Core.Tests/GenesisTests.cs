using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;
using Xunit;

namespace Vendetta.Core.Tests;

public class GenesisTests
{
    private const string Kings = "saltwater_kings";
    private const string Gators = "gator_hollow";

    private sealed class Fixture
    {
        public Fixture(ulong seed = 42UL, Action<BalanceSettings>? tweak = null)
        {
            Data = TestData.Load();
            Balance = Data.Balance.Resolve();
            tweak?.Invoke(Balance);
            State = new WorldState { MasterSeed = seed };
            Rng = new RngSet(seed);
            Registry = new RivalRegistry(Data, Balance, State);
            Genesis = new GenesisService(Data, Balance, Registry, Rng);
        }

        public GameData Data { get; }

        public BalanceSettings Balance { get; }

        public WorldState State { get; }

        public RngSet Rng { get; }

        public RivalRegistry Registry { get; }

        public GenesisService Genesis { get; }

        public Dictionary<long, PedInfo> Peds { get; } = new Dictionary<long, PedInfo>();

        public PedHandle Ped(long id, string? faction, bool story = false, string model = "model_a")
        {
            Peds[id] = new PedInfo { Handle = new PedHandle(id), FactionId = faction, IsStoryEntity = story, ModelKey = model, IsAlive = true };
            return new PedHandle(id);
        }

        public PedInfo? Inspect(PedHandle handle) => Peds.TryGetValue(handle.Value, out PedInfo? info) ? info : null;

        public List<GenesisResult> Fight(CombatResolved fight, bool story = false) => Genesis.OnCombatResolved(fight, Inspect, story);
    }

    private static CombatResolved Fight(int day, params CombatParticipant[] participants) => new CombatResolved
    {
        At = new GameClock(day, 600, 0),
        Participants = participants.ToList(),
        Protagonist = ProtagonistSlot.P1,
        Zone = "vice_city",
        WeaponCategory = "pistol",
    };

    private static CombatParticipant Survivor(PedHandle ped, float health = 0.2f, DamageCause damage = DamageCause.Bullet) =>
        new CombatParticipant { Ped = ped, Outcome = CombatOutcome.Fled, HealthRatio = health, WorstDamage = damage };

    private static Action<BalanceSettings> Always => b =>
    {
        b.SurvivorChance = 1.0;
        b.NearlyFullFactionMultiplier = 1.0;
    };

    [Fact]
    public void Each_gang_gets_one_opening_boss()
    {
        var f = new Fixture();

        List<GenesisResult> bosses = f.Genesis.CreateOpeningBosses(0);

        Assert.Equal(2, bosses.Count);
        Assert.All(bosses, b =>
        {
            Assert.Equal(GenesisPath.OpeningBoss, b.Path);
            Assert.True(b.Rival.IsOpeningBoss);
            Assert.Equal(3, b.Rival.Rank);
            Assert.False(b.Rival.KnowsPlayer);
            Assert.Equal(0, b.Rival.Hate.Highest);
            Assert.Equal(3, b.Rival.Traits.Count);
        });
        Assert.Equal(new[] { 1, 2 }, f.State.Rivals.Select(r => r.Id));
    }

    [Fact]
    public void Opening_bosses_are_not_duplicated()
    {
        var f = new Fixture();
        f.Genesis.CreateOpeningBosses(0);

        Assert.Empty(f.Genesis.CreateOpeningBosses(1));
        Assert.Equal(2, f.Registry.LivingCount);
    }

    [Fact]
    public void The_enemy_who_kills_the_player_becomes_a_rival()
    {
        var f = new Fixture();
        PedHandle killer = f.Ped(10, Kings);
        CombatResolved fight = Fight(4, new CombatParticipant { Ped = killer, Outcome = CombatOutcome.Alive, HealthRatio = 0.9f });
        fight.PlayerDied = true;
        fight.Killer = killer;

        GenesisResult result = Assert.Single(f.Fight(fight));

        Assert.Equal(GenesisPath.PlayerKiller, result.Path);
        Assert.Equal(killer, result.SourcePed);
        Rival rival = result.Rival;
        Assert.Equal(Kings, rival.FactionId);
        Assert.Equal(2, rival.Rank);
        Assert.Equal(RivalStatus.Active, rival.Status);
        Assert.Equal(MemoryKind.KilledPlayer, rival.Memory[0].Kind);
        Assert.Equal(ProtagonistSlot.P1, rival.Memory[0].Protagonist);
        Assert.Equal("vice_city", rival.Memory[0].Zone);
        Assert.True(rival.Hate.P1 >= f.Balance.InitialHate * 0.8);
        Assert.Equal(0, rival.Hate.P2);
        Assert.Equal("model_a", rival.Appearance.ModelKey);
        Assert.Equal(4 + 3, rival.AvailableFromDay);
    }

    [Fact]
    public void A_masked_player_is_not_identified()
    {
        var f = new Fixture(tweak: Always);
        CombatResolved fight = Fight(2, Survivor(f.Ped(10, Gators)));
        fight.PlayerWasMasked = true;

        Rival rival = Assert.Single(f.Fight(fight)).Rival;

        Assert.Equal(0, rival.Hate.P1);
        Assert.True(rival.Hate.Masked > 0);
        Assert.Equal(ProtagonistSlot.Masked, rival.Memory[0].Protagonist);
    }

    [Fact]
    public void A_wounded_survivor_becomes_a_wounded_soldier_with_a_scar()
    {
        var f = new Fixture(tweak: Always);

        Rival rival = Assert.Single(f.Fight(Fight(5, Survivor(f.Ped(10, Kings), damage: DamageCause.Fire)))).Rival;

        Assert.Equal(1, rival.Rank);
        Assert.Equal(RivalStatus.Wounded, rival.Status);
        Assert.InRange(rival.AvailableFromDay, 5 + f.Balance.WoundedDaysMin, 5 + f.Balance.WoundedDaysMax);
        Assert.Equal(MemoryKind.WoundedBy, rival.Memory[0].Kind);
        Scar scar = Assert.Single(rival.Scars);
        Assert.Equal(ScarCause.Burn, scar.Cause);
    }

    [Fact]
    public void Healthy_or_dead_enemies_do_not_become_rivals()
    {
        var f = new Fixture(tweak: Always);
        var healthy = Survivor(f.Ped(10, Kings), health: 0.9f);
        var dead = new CombatParticipant { Ped = f.Ped(11, Kings), Outcome = CombatOutcome.Dead, HealthRatio = 0f };

        Assert.Empty(f.Fight(Fight(1, healthy, dead)));
    }

    [Fact]
    public void Story_entities_and_unknown_factions_are_never_used()
    {
        var f = new Fixture(tweak: Always);
        CombatResolved fight = Fight(1, Survivor(f.Ped(10, Kings, story: true)), Survivor(f.Ped(11, null)), Survivor(f.Ped(12, "not_a_faction")), Survivor(new PedHandle(99)));

        Assert.Empty(f.Fight(fight));
    }

    [Fact]
    public void Police_peds_do_not_become_rivals_through_combat()
    {
        var f = new Fixture(tweak: Always);

        Assert.Empty(f.Fight(Fight(1, Survivor(f.Ped(10, "law")))));
    }

    [Fact]
    public void Nothing_is_created_during_story_content()
    {
        var f = new Fixture(tweak: Always);

        Assert.Empty(f.Fight(Fight(1, Survivor(f.Ped(10, Kings))), story: true));
    }

    [Fact]
    public void At_most_one_rival_per_fight_and_the_most_wounded_first()
    {
        var f = new Fixture(tweak: Always);
        CombatResolved fight = Fight(1, Survivor(f.Ped(10, Kings), 0.4f), Survivor(f.Ped(11, Kings, model: "model_b"), 0.1f));

        Rival rival = Assert.Single(f.Fight(fight)).Rival;

        Assert.Equal("model_b", rival.Appearance.ModelKey);
    }

    [Fact]
    public void At_most_three_rivals_per_day()
    {
        var f = new Fixture(tweak: b =>
        {
            Always(b);
            b.MaxGenesisPerWindow = 1000;
        });
        int created = 0;
        for (int i = 0; i < 6; i++)
        {
            created += f.Fight(Fight(7, Survivor(f.Ped(100 + i, i % 2 == 0 ? Kings : Gators)))).Count;
        }

        Assert.Equal(3, created);
        Assert.Single(f.Fight(Fight(8, Survivor(f.Ped(200, Kings)))));
    }

    [Fact]
    public void A_full_faction_refuses_new_rivals()
    {
        var f = new Fixture(tweak: b =>
        {
            b.SurvivorChance = 1.0;
            b.NearlyFullFactionMultiplier = 1.0;
            b.MaxGenesisPerDay = 1000;
            b.MaxGenesisPerWindow = 1000;
        });
        int created = 0;
        for (int i = 0; i < 20; i++)
        {
            created += f.Fight(Fight(1, Survivor(f.Ped(100 + i, Kings)))).Count;
        }

        Assert.Equal(6, created);
        Assert.Equal(6, f.Registry.CountAtRank(Kings, 1));
    }

    [Fact]
    public void The_global_cap_is_respected()
    {
        var f = new Fixture(tweak: b =>
        {
            b.SurvivorChance = 1.0;
            b.NearlyFullFactionMultiplier = 1.0;
            b.MaxGenesisPerDay = 1000;
            b.MaxGenesisPerWindow = 1000;
            b.MaxActiveRivals = 4;
        });
        for (int i = 0; i < 20; i++)
        {
            f.Fight(Fight(1, Survivor(f.Ped(100 + i, i % 2 == 0 ? Kings : Gators))));
        }

        Assert.Equal(4, f.Registry.LivingCount);
    }

    [Fact]
    public void Capacity_multiplier_falls_as_the_faction_fills()
    {
        var f = new Fixture(tweak: b =>
        {
            b.SurvivorChance = 1.0;
            b.NearlyFullFactionMultiplier = 1.0;
            b.EmptyFactionMultiplier = 1.0;
            b.MaxGenesisPerDay = 1000;
            b.MaxGenesisPerWindow = 1000;
        });
        FactionDefinition kings = f.Data.Faction(Kings)!;
        Assert.Equal(1.0, f.Genesis.CapacityMultiplier(kings));

        f.Genesis.CreateOpeningBosses(0);
        for (int i = 0; i < 8; i++)
        {
            f.Fight(Fight(1, Survivor(f.Ped(100 + i, Kings))));
        }

        // Boss + 6 soldiers (lieutenant slots are reached by promotion only): 3 places left out of 10.
        Assert.Equal(7, f.Registry.CountInFaction(Kings));
        var defaults = new Fixture();
        defaults.Genesis.CreateOpeningBosses(0);
        double empty = defaults.Genesis.CapacityMultiplier(kings);
        Assert.True(empty < defaults.Balance.EmptyFactionMultiplier && empty > defaults.Balance.NearlyFullFactionMultiplier);
    }

    [Fact]
    public void Survivor_chance_is_close_to_the_balance_value()
    {
        int created = 0;
        const int trials = 2000;
        double expected = 0.0;
        for (int seed = 0; seed < trials; seed++)
        {
            var f = new Fixture((ulong)seed);
            expected = Math.Min(1.0, f.Balance.SurvivorChance * f.Balance.EmptyFactionMultiplier);
            created += f.Fight(Fight(1, Survivor(f.Ped(10, Kings)))).Count;
        }

        // survivorChance of the default preset, boosted on an empty faction.
        Assert.InRange(created / (double)trials, expected - 0.04, expected + 0.04);
    }

    [Fact]
    public void No_more_births_than_the_window_allows()
    {
        var f = new Fixture(tweak: b =>
        {
            Always(b);
            b.GenesisWindowDays = 10;
            b.MaxGenesisPerWindow = 3;
        });

        int created = 0;
        for (int day = 1; day <= 30; day++)
        {
            created += f.Fight(Fight(day, Survivor(f.Ped(100 + day, day % 2 == 0 ? Kings : Gators)))).Count;
        }

        Assert.Equal(9, created);
        Assert.All(f.State.RecentGenesisDays, d => Assert.True(d > 30 - 10));
    }

    [Fact]
    public void Names_stay_unique_among_living_rivals()
    {
        var f = new Fixture(tweak: b =>
        {
            b.SurvivorChance = 1.0;
            b.NearlyFullFactionMultiplier = 1.0;
            b.MaxGenesisPerDay = 1000;
            b.MaxGenesisPerWindow = 1000;
        });
        f.Genesis.CreateOpeningBosses(0);
        for (int i = 0; i < 30; i++)
        {
            f.Fight(Fight(1, Survivor(f.Ped(100 + i, i % 2 == 0 ? Kings : Gators))));
        }

        List<string> names = f.Registry.Living.Select(r => r.Name.Key).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Traits_never_share_a_group()
    {
        var f = new Fixture();
        var picker = new TraitPicker(f.Data.Traits);
        for (int i = 0; i < 200; i++)
        {
            List<string> traits = picker.Pick(RivalKind.Gang, 3, f.Rng[RngStream.Genesis]);
            List<string> groups = traits.Select(t => f.Data.Trait(t)!.Group).ToList();

            Assert.Equal(3, traits.Count);
            Assert.Equal(groups.Count, groups.Distinct().Count());
            Assert.DoesNotContain(GenesisService.FearOfFireTrait, traits);
        }
    }

    [Fact]
    public void Escaping_a_high_wanted_level_creates_one_police_rival()
    {
        var f = new Fixture(tweak: b => b.EscapeChance = 1.0);
        var escape = new WantedLevelChanged { At = new GameClock(3, 100, 0), OldLevel = 4, NewLevel = 0, PeakLevel = 4, Escaped = true };

        GenesisResult? first = f.Genesis.OnWantedLevelChanged(escape, ProtagonistSlot.P2, masked: false, storyContentActive: false);
        GenesisResult? second = f.Genesis.OnWantedLevelChanged(escape, ProtagonistSlot.P2, masked: false, storyContentActive: false);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Equal(GenesisPath.PoliceEscape, first!.Path);
        Assert.Equal(RivalKind.Police, first.Rival.Kind);
        Assert.Equal(1, first.Rival.Rank);
        Assert.Equal(MemoryKind.PlayerEscaped, first.Rival.Memory[0].Kind);
        Assert.True(first.Rival.Hate.P2 > 0);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public void Low_wanted_levels_and_arrests_do_not_create_police_rivals(int peak, bool escaped)
    {
        var f = new Fixture(tweak: b => b.EscapeChance = 1.0);
        var change = new WantedLevelChanged { At = new GameClock(3, 100, 0), OldLevel = peak, NewLevel = 0, PeakLevel = peak, Escaped = escaped };

        Assert.Null(f.Genesis.OnWantedLevelChanged(change, ProtagonistSlot.P1, masked: false, storyContentActive: false));
    }

    [Fact]
    public void Same_seed_same_rivals()
    {
        string Run()
        {
            var f = new Fixture(2026UL, Always);
            f.Genesis.CreateOpeningBosses(0);
            for (int i = 0; i < 6; i++)
            {
                f.Fight(Fight(1 + i, Survivor(f.Ped(10 + i, i % 2 == 0 ? Kings : Gators), damage: DamageCause.Explosion)));
            }

            return string.Join(";", f.State.Rivals.Select(r => r.Id + ":" + r.Name + ":" + string.Join(",", r.Traits) + ":" + r.AvailableFromDay + ":" + r.Appearance.Seed));
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Power_grows_with_rank_traits_and_scars()
    {
        var f = new Fixture();
        var soldier = new Rival { FactionId = Kings, Rank = 1 };
        var scarredBoss = new Rival { FactionId = Kings, Rank = 3, Traits = { "hothead" }, Scars = { new Scar(), new Scar() } };

        Assert.Equal(4, f.Registry.PowerOf(soldier));
        Assert.Equal(13 + 1 + 2, f.Registry.PowerOf(scarredBoss));
    }

    [Theory]
    [InlineData(DamageCause.Fire, ScarCause.Burn)]
    [InlineData(DamageCause.Explosion, ScarCause.Burn)]
    [InlineData(DamageCause.Bullet, ScarCause.Bullet)]
    [InlineData(DamageCause.Blade, ScarCause.Blade)]
    [InlineData(DamageCause.Vehicle, ScarCause.Impact)]
    public void Scars_follow_the_cause_of_the_wound(DamageCause cause, ScarCause expected)
    {
        Assert.Equal(expected, GenesisService.ScarFrom(cause));
    }

    [Fact]
    public void Unknown_damage_leaves_no_scar()
    {
        Assert.Null(GenesisService.ScarFrom(DamageCause.Unknown));
    }

    [Fact]
    public void A_dead_player_killer_does_not_become_a_living_rival()
    {
        var f = new Fixture();
        PedHandle killer = f.Ped(10, Kings);
        f.Peds[10].IsAlive = false;
        CombatResolved fight = Fight(4, new CombatParticipant { Ped = killer, Outcome = CombatOutcome.Dead, HealthRatio = 0f });
        fight.PlayerDied = true;
        fight.Killer = killer;

        Assert.Empty(f.Fight(fight));
    }

    [Fact]
    public void An_unharmed_player_killer_receives_no_scar()
    {
        var f = new Fixture();
        PedHandle killer = f.Ped(10, Kings);
        CombatResolved fight = Fight(4, new CombatParticipant { Ped = killer, Outcome = CombatOutcome.Alive, HealthRatio = 1.0f, WorstDamage = DamageCause.Bullet });
        fight.PlayerDied = true;
        fight.Killer = killer;

        Rival rival = Assert.Single(f.Fight(fight)).Rival;

        Assert.Empty(rival.Scars);
    }
}

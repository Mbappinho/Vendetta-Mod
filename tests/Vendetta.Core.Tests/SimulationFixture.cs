using System;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Encounters;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.Simulation;
using Vendetta.Core.World;

namespace Vendetta.Core.Tests;

/// <summary>A world with the repository data, a seed and every service wired together.</summary>
internal sealed class SimulationFixture
{
    public SimulationFixture(ulong seed = 7UL, Action<BalanceSettings>? tweak = null)
    {
        Data = TestData.Load();
        Balance = Data.Balance.Resolve();

        // A killed rival stays dead in these tests unless one asks for the base chance to come back.
        Balance.BaseCheatDeathChance = 0.0;
        tweak?.Invoke(Balance);
        State = new WorldState { MasterSeed = seed };
        Rng = new RngSet(seed);
        Registry = new RivalRegistry(Data, Balance, State);
        Genesis = new GenesisService(Data, Balance, Registry, Rng);
        Offscreen = new OffscreenSimulation(Data, Balance, Registry, Genesis, Rng);
        Desire = new RevengeDesire(Data, Balance);
        Resolver = new EncounterResolver(Data, Balance, Registry, Genesis, Rng);
        Cards = new RivalCardBuilder(Data);
        Taunts = new TauntDirector(Data.Taunts, Rng);
        Director = new EncounterDirector(Data, Balance, Registry, Desire, Resolver, Cards, Rng) { Taunts = Taunts };
    }

    public TauntDirector Taunts { get; }

    public GameData Data { get; }

    public BalanceSettings Balance { get; }

    public WorldState State { get; }

    public RngSet Rng { get; }

    public RivalRegistry Registry { get; }

    public GenesisService Genesis { get; }

    public OffscreenSimulation Offscreen { get; }

    public RevengeDesire Desire { get; }

    public EncounterResolver Resolver { get; }

    public RivalCardBuilder Cards { get; }

    public EncounterDirector Director { get; }

    /// <summary>Adds a rival directly, bypassing genesis, for focused tests.</summary>
    public Rival AddRival(string factionId, int rank, int renown = 0, double hateP1 = 0, int lastEncounterDay = 0, params string[] traits) =>
        TestRivals.Add(Data, Balance, Registry, factionId, rank, renown, hateP1, lastEncounterDay, traits);
}

/// <summary>Builds rivals by hand, outside genesis.</summary>
internal static class TestRivals
{
    public static Rival Add(GameData data, BalanceSettings balance, RivalRegistry registry, string factionId, int rank, int renown = 0, double hateP1 = 0, int lastEncounterDay = 0, params string[] traits)
    {
        FactionDefinition faction = data.Faction(factionId)!;
        var rival = new Rival
        {
            Name = new RivalName { First = "Test", Nickname = "N" + registry.State.NextRivalId, Last = factionId },
            Kind = faction.Kind,
            FactionId = factionId,
            Rank = rank,
            Renown = renown,
            LastEncounterDay = lastEncounterDay,
            CreatedDay = lastEncounterDay,
        };
        rival.Traits.AddRange(traits);
        rival.Hate.P1 = hateP1;
        if (hateP1 > 0)
        {
            rival.AddMemory(new MemoryEntry { Day = lastEncounterDay, Kind = MemoryKind.Fought, Protagonist = ProtagonistSlot.P1, Weight = 2 }, balance.MaxMemoryEntries);
        }

        return registry.Add(rival);
    }
}

namespace Vendetta.Core.Engine;

/// <summary>Runtime subsystem toggles (gta6.json modules). Turning one off keeps the saved state intact.</summary>
public sealed class EngineOptions
{
    public bool Genesis { get; set; } = true;

    public bool Simulation { get; set; } = true;

    public bool Encounters { get; set; } = true;

    public bool PoliceRival { get; set; } = true;

    /// <summary>Rivals talk (taunts.json).</summary>
    public bool Taunts { get; set; } = true;

    /// <summary>Gameplay notifications (intro cards, births, outcomes, ready notice).</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>In-game rival journal UI toggle (Phase 3).</summary>
    public bool Journal { get; set; } = true;

    /// <summary>Language of what the player reads from the core (taunts, trait, faction, rank, nickname): fr or en.</summary>
    public string Language { get; set; } = "fr";

    public void ApplyTo(VendettaEngine engine)
    {
        engine.GenesisEnabled = Genesis;
        engine.SimulationEnabled = Simulation;
        engine.Director.Enabled = Encounters;
        engine.Director.PoliceRivalEnabled = PoliceRival;
        engine.Genesis.Language = Language;
        engine.Taunts.Enabled = Taunts;
        engine.Taunts.Language = Language;
        engine.Cards.Language = Language;
    }
}

namespace Vendetta.Core.Engine;

/// <summary>The subsystems of vendetta.ini. Turning one off keeps the saved state intact.</summary>
public sealed class EngineOptions
{
    public bool Genesis { get; set; } = true;

    public bool Simulation { get; set; } = true;

    public bool Encounters { get; set; } = true;

    public bool PoliceRival { get; set; } = true;

    /// <summary>Rivals talk (taunts.json).</summary>
    public bool Taunts { get; set; } = true;

    /// <summary>Language of what the player reads from the core (taunts, trait names): fr or en.</summary>
    public string Language { get; set; } = "fr";

    public void ApplyTo(VendettaEngine engine)
    {
        engine.GenesisEnabled = Genesis;
        engine.SimulationEnabled = Simulation;
        engine.Director.Enabled = Encounters;
        engine.Director.PoliceRivalEnabled = PoliceRival;
        engine.Taunts.Enabled = Taunts;
        engine.Taunts.Language = Language;
        engine.Cards.Language = Language;
    }
}

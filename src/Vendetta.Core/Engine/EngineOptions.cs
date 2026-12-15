namespace Vendetta.Core.Engine;

/// <summary>The subsystems of vendetta.ini. Turning one off keeps the saved state intact.</summary>
public sealed class EngineOptions
{
    public bool Genesis { get; set; } = true;

    public bool Simulation { get; set; } = true;

    public bool Encounters { get; set; } = true;

    public bool PoliceRival { get; set; } = true;

    public void ApplyTo(VendettaEngine engine)
    {
        engine.GenesisEnabled = Genesis;
        engine.SimulationEnabled = Simulation;
        engine.Director.Enabled = Encounters;
        engine.Director.PoliceRivalEnabled = PoliceRival;
    }
}

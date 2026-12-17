namespace Vendetta.Core.Randomness;

/// <summary>
/// One independent random stream per subsystem. Adding a draw in one subsystem never
/// shifts the sequence of another, which keeps old bug reports reproducible.
/// </summary>
public enum RngStream : ulong
{
    Genesis = 1,
    Names = 2,
    DailyTick = 3,
    Director = 4,
    Resolution = 5,
    Dialogue = 6,
    Simulation = 100,
}

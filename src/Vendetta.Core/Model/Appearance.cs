namespace Vendetta.Core.Model;

/// <summary>Lets the adapter rebuild the same face and outfit at every encounter.</summary>
public sealed class Appearance
{
    /// <summary>Adapter-specific model key, chosen by the adapter at genesis.</summary>
    public string ModelKey { get; set; } = string.Empty;

    public int Seed { get; set; }
}

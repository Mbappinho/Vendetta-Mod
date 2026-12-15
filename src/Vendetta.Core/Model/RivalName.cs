using Newtonsoft.Json;

namespace Vendetta.Core.Model;

/// <summary>Generated, fictional name. Unique among living rivals.</summary>
public sealed class RivalName
{
    public string First { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public string Last { get; set; } = string.Empty;

    /// <summary>Key used to check uniqueness.</summary>
    [JsonIgnore]
    public string Key => First + "|" + Nickname + "|" + Last;

    public override string ToString() =>
        string.IsNullOrEmpty(Nickname) ? First + " " + Last : First + " \"" + Nickname + "\" " + Last;
}

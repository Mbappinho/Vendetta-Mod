using Vendetta.Core.World;

namespace Vendetta.Core.Persistence;

/// <summary>
/// One save slot: Vendetta/saves/&lt;slot&gt;.vendetta.json, next to the mod, never inside the game's save.
/// </summary>
public sealed class SaveFile
{
    public const string FileFormat = "vendetta-save";

    /// <summary>Bumped at each change of the saved shape; every bump comes with a tested migration.</summary>
    public const int CurrentSchemaVersion = WorldState.CurrentSchemaVersion;

    public string Format { get; set; } = FileFormat;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string ModVersion { get; set; } = string.Empty;

    /// <summary>gtav or gta6.</summary>
    public string GameId { get; set; } = string.Empty;

    public string SlotKey { get; set; } = string.Empty;

    /// <summary>The game's own day counter when the file was written (without <see cref="DayOffset"/>).</summary>
    public int GameDay { get; set; }

    public int MinuteOfDay { get; set; }

    /// <summary>Player coordinates when the save was written, used to recognise which slot the game loaded.</summary>
    public float? PlayerX { get; set; }

    public float? PlayerY { get; set; }

    public float? PlayerZ { get; set; }

    /// <summary>
    /// Added to the game's day so that the mod's calendar never goes back, even when the player
    /// loads an older game save.
    /// </summary>
    public int DayOffset { get; set; }

    public WorldState World { get; set; } = new WorldState();
}

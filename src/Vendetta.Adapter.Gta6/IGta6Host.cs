namespace Vendetta.Adapter.Gta6;

/// <summary>
/// The ScriptHook VI plugin as the adapter sees it. The plugin reads the game on its script fiber and
/// publishes a snapshot; the adapter runs on its own thread and never calls a native itself.
/// Every member may be called from the adapter's thread.
/// </summary>
public interface IGta6Host
{
    /// <summary>The latest snapshot, or null until the plugin wrote one. Keys pressed are reported once.</summary>
    WorldSnapshot? ReadSnapshot();

    /// <summary>
    /// Queues an order for the script fiber. With a timeout, waits for its result (the fiber handles orders
    /// once a frame); with 0, returns <see cref="HostStatus.Queued"/> at once.
    /// </summary>
    HostResult Send(HostCommand command, int timeoutMilliseconds);

    void Log(string message);

    /// <summary>A short message in a corner of the screen.</summary>
    void Notify(string message, int durationMilliseconds);

    /// <summary>A line in the game's own subtitles ("Name: line"); the plugin shows it as a message when it cannot.</summary>
    void Subtitle(string line, int durationMilliseconds);

    /// <summary>True once the plugin is being unloaded: the adapter stops.</summary>
    bool ShouldStop { get; }
}

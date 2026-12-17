using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Vendetta.Adapter.Gta6;

namespace Vendetta.Replay;

/// <summary>
/// Plays a trace recorded in game (plugins\vendetta\traces\*.jsonl) through today's adapter and core, and prints
/// what the adapter writes, to fix what it reads from the game without playing the scene again.
///   dotnet run --project src/Vendetta.Replay -- trace.jsonl [--data folder] [--original] [--grep text]
/// --original also prints the lines written during the recording; --grep keeps the lines that contain a text.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        string? trace = null;
        string data = Path.Combine(AppContext.BaseDirectory, "data");
        bool original = false;
        string? grep = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data":
                    data = args[++i];
                    break;
                case "--original":
                    original = true;
                    break;
                case "--grep":
                    grep = args[++i];
                    break;
                default:
                    trace = args[i];
                    break;
            }
        }

        if (trace == null || !File.Exists(trace))
        {
            Console.Error.WriteLine("usage: Vendetta.Replay <trace.jsonl> [--data folder] [--original] [--grep text]");
            return 2;
        }

        string saves = Path.Combine(Path.GetTempPath(), "vendetta-replay-" + Guid.NewGuid().ToString("N"));
        try
        {
            ReplayHost host = Gta6Replay.Run(trace, data, saves);
            Console.WriteLine("replayed " + host.SnapshotCount + " snapshots from " + Path.GetFileName(trace));
            if (original)
            {
                Console.WriteLine("== recorded in game");
                foreach (TraceEntry e in host.OriginalLog.Where(e => Keep(e.Log!, grep)))
                {
                    Console.WriteLine(Time(e.Milliseconds) + "  " + e.Log);
                }

                Console.WriteLine("== replayed now");
            }

            foreach ((long ms, string text) in host.Logs.Where(l => Keep(l.Text, grep)))
            {
                Console.WriteLine(Time(ms) + "  " + text);
            }

            return 0;
        }
        finally
        {
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }

    private static bool Keep(string text, string? grep) => grep == null || text.IndexOf(grep, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string Time(long ms) =>
        (ms / 60000).ToString("00", CultureInfo.InvariantCulture) + ":" + (ms / 1000 % 60).ToString("00", CultureInfo.InvariantCulture)
        + "." + (ms / 100 % 10).ToString(CultureInfo.InvariantCulture);
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Bridge;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Recording of a play session (gta6.json recordTrace), to replay it offline (<see cref="Gta6Replay"/>) and fix
/// what the mod reads from the game (the end of a fight, a ped's faction...) without playing the scene again.
/// One JSON object per line, in plugins\vendetta\traces\trace-YYYYMMDD-HHMMSS.jsonl:
///   snapshot  {"s":seq,"t":ms,"d":[y,mo,d,h,mi],"w":wanted,"p":[x,y,z,heading,health],"f":flags,"m":[model,weapon],
///              "x":[deathCause,killer],"k":keys,"sc":[scripts],"kt":[kits],"pd":[[id,x,y,z,health,model,group,
///              deathCause,killer,flags],...]}  ("sc" and "kt" only when they changed)
///   command   {"t":ms,"c":kind,"ped":id,"r":status,"rp":resultPed}
///   log line  {"t":ms,"l":"text"}
/// A snapshot is kept when it shows peds or the player's state changed, otherwise every 10 s.
/// </summary>
public sealed class TraceRecorder : IDisposable
{
    public const string FolderName = "traces";

    /// <summary>A trace stops growing past this size; the oldest traces beyond <see cref="KeepFiles"/> are deleted.</summary>
    public const long MaxBytes = 20L * 1024 * 1024;

    public const int KeepFiles = 3;

    public const long IdleIntervalMilliseconds = 10000;

    private readonly StreamWriter? _writer;
    private readonly Action<string> _log;
    private long _bytes;
    private bool _full;
    private uint _lastSequence;
    private long _lastWrittenMs = long.MinValue / 2;
    private PlayerFlags _lastFlags;
    private int _lastWanted = -1;
    private uint[]? _lastScripts;
    private uint[]? _lastKits;
    private long _now;

    /// <summary>Opens a new trace in <paramref name="modFolder"/>\traces (and drops the oldest ones).</summary>
    public TraceRecorder(string modFolder, Action<string> log)
    {
        _log = log ?? (_ => { });
        try
        {
            string folder = Path.Combine(modFolder, FolderName);
            Directory.CreateDirectory(folder);
            List<string> old = Directory.GetFiles(folder, "trace-*.jsonl").OrderBy(f => f, StringComparer.Ordinal).ToList();
            for (int i = 0; i <= old.Count - KeepFiles; i++)
            {
                File.Delete(old[i]);
            }

            FilePath = Path.Combine(folder, "trace-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".jsonl");
            _writer = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            _log("trace: recording to " + FilePath);
        }
        catch (Exception ex)
        {
            _log("trace: not recorded (" + ex.Message + ")");
            _writer = null;
        }
    }

    public string? FilePath { get; }

    public bool Recording => _writer != null && !_full;

    public void Snapshot(WorldSnapshot s)
    {
        if (!Recording || s == null || s.Sequence == _lastSequence)
        {
            return;
        }

        _lastSequence = s.Sequence;
        _now = s.RealMilliseconds;
        bool changed = s.Flags != _lastFlags || s.WantedLevel != _lastWanted || s.Keys != HostKeys.None;
        if (s.Peds.Count == 0 && !changed && s.RealMilliseconds - _lastWrittenMs < IdleIntervalMilliseconds)
        {
            return;
        }

        _lastWrittenMs = s.RealMilliseconds;
        _lastFlags = s.Flags;
        _lastWanted = s.WantedLevel;
        var b = new StringBuilder(256);
        b.Append("{\"s\":").Append(s.Sequence).Append(",\"t\":").Append(s.RealMilliseconds)
            .Append(",\"d\":[").Append(s.Year).Append(',').Append(s.Month).Append(',').Append(s.DayOfMonth).Append(',')
            .Append(s.Hour).Append(',').Append(s.Minute).Append("],\"w\":").Append(s.WantedLevel)
            .Append(",\"p\":[").Append(F(s.Player.X)).Append(',').Append(F(s.Player.Y)).Append(',').Append(F(s.Player.Z)).Append(',')
            .Append(F(s.Heading)).Append(',').Append(F(s.Health)).Append("],\"f\":").Append((uint)s.Flags)
            .Append(",\"m\":[").Append(s.PlayerModel).Append(',').Append(s.PlayerWeapon).Append("],\"x\":[")
            .Append(s.DeathCause).Append(',').Append(s.Killer).Append("],\"k\":").Append((uint)s.Keys);
        if (_lastScripts == null || !s.Scripts.SequenceEqual(_lastScripts))
        {
            _lastScripts = s.Scripts;
            b.Append(",\"sc\":[").Append(string.Join(",", s.Scripts)).Append(']');
        }

        if (_lastKits == null || !s.Kits.SequenceEqual(_lastKits))
        {
            _lastKits = s.Kits;
            b.Append(",\"kt\":[").Append(string.Join(",", s.Kits)).Append(']');
        }

        b.Append(",\"pd\":[");
        for (int i = 0; i < s.Peds.Count; i++)
        {
            PedSnapshot p = s.Peds[i];
            b.Append(i == 0 ? "[" : ",[").Append(p.Id).Append(',').Append(F(p.Position.X)).Append(',').Append(F(p.Position.Y)).Append(',')
                .Append(F(p.Position.Z)).Append(',').Append(F(p.Health)).Append(',').Append(p.Model).Append(',').Append(p.Group).Append(',')
                .Append(p.DeathCause).Append(',').Append(p.Killer).Append(',').Append((uint)p.Flags);
            if (p.ModelKey != 0)
            {
                // The whole model key, as 16 hex digits in a string (too big for some JSON readers as a number).
                b.Append(",\"").Append(Gta6Config.FormatWholeKey(p.ModelKey)).Append('"');
            }

            b.Append(']');
        }

        b.Append("]}");
        Write(b.ToString());
    }

    public void Command(HostCommand command, HostResult result)
    {
        if (!Recording || command == null || result == null)
        {
            return;
        }

        Write("{\"t\":" + _now + ",\"c\":" + (int)command.Kind + ",\"ped\":" + command.Ped + ",\"r\":" + result.Status + ",\"rp\":" + result.Ped + "}");
    }

    public void LogLine(string text)
    {
        if (Recording && text != null)
        {
            Write("{\"t\":" + _now + ",\"l\":" + JsonConvertString(text) + "}");
        }
    }

    public void Dispose()
    {
        try
        {
            _writer?.Dispose();
        }
        catch (IOException)
        {
            // The game is closing: what was written stays.
        }
    }

    private void Write(string line)
    {
        try
        {
            _writer!.WriteLine(line);
            _writer.Flush();
            _bytes += line.Length + 1;
            if (_bytes >= MaxBytes)
            {
                _full = true;
                _log("trace: " + (MaxBytes / (1024 * 1024)) + " MB reached, recording stopped");
            }
        }
        catch (IOException ex)
        {
            _full = true;
            _log("trace: write failed, recording stopped (" + ex.Message + ")");
        }
    }

    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string JsonConvertString(string text)
    {
        var b = new StringBuilder(text.Length + 2);
        b.Append('"');
        foreach (char c in text)
        {
            switch (c)
            {
                case '"':
                    b.Append("\\\"");
                    break;
                case '\\':
                    b.Append("\\\\");
                    break;
                case '\n':
                    b.Append("\\n");
                    break;
                case '\r':
                    b.Append("\\r");
                    break;
                case '\t':
                    b.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        b.Append(c);
                    }

                    break;
            }
        }

        return b.Append('"').ToString();
    }
}

/// <summary>The plugin, with everything that goes through it written to a trace.</summary>
public sealed class TracingHost : IGta6Host
{
    private readonly IGta6Host _inner;
    private readonly TraceRecorder _trace;

    public TracingHost(IGta6Host inner, TraceRecorder trace)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _trace = trace ?? throw new ArgumentNullException(nameof(trace));
    }

    public bool ShouldStop => _inner.ShouldStop;

    public WorldSnapshot? ReadSnapshot()
    {
        WorldSnapshot? s = _inner.ReadSnapshot();
        if (s != null)
        {
            _trace.Snapshot(s);
        }

        return s;
    }

    public HostResult Send(HostCommand command, int timeoutMilliseconds)
    {
        HostResult result = _inner.Send(command, timeoutMilliseconds);
        _trace.Command(command, result);
        return result;
    }

    public void Log(string message)
    {
        _trace.LogLine(message);
        _inner.Log(message);
    }

    public void Notify(string message, int durationMilliseconds) => _inner.Notify(message, durationMilliseconds);

    public void Subtitle(string line, int durationMilliseconds) => _inner.Subtitle(line, durationMilliseconds);
}

/// <summary>One line of a trace.</summary>
public sealed class TraceEntry
{
    public long Milliseconds { get; set; }

    public WorldSnapshot? Snapshot { get; set; }

    public CommandKind? Command { get; set; }

    public long CommandPed { get; set; }

    public int CommandStatus { get; set; }

    public long CommandResultPed { get; set; }

    public string? Log { get; set; }

    /// <summary>Reads a trace; a damaged line (the game closed while writing) is skipped.</summary>
    public static List<TraceEntry> Load(string path)
    {
        var entries = new List<TraceEntry>();
        uint[] scripts = Array.Empty<uint>();
        uint[] kits = Array.Empty<uint>();
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0)
            {
                continue;
            }

            JObject o;
            try
            {
                o = JObject.Parse(line);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                continue;
            }

            var e = new TraceEntry { Milliseconds = (long?)o["t"] ?? 0 };
            if (o["l"] != null)
            {
                e.Log = (string?)o["l"];
            }
            else if (o["c"] != null)
            {
                e.Command = (CommandKind)(int)o["c"]!;
                e.CommandPed = (long?)o["ped"] ?? 0;
                e.CommandStatus = (int?)o["r"] ?? 0;
                e.CommandResultPed = (long?)o["rp"] ?? 0;
            }
            else if (o["s"] != null)
            {
                if (o["sc"] is JArray sc)
                {
                    scripts = sc.Select(v => (uint)v).ToArray();
                }

                if (o["kt"] is JArray kt)
                {
                    kits = kt.Select(v => (uint)v).ToArray();
                }

                JArray d = (JArray)o["d"]!;
                JArray p = (JArray)o["p"]!;
                JArray m = (JArray)o["m"]!;
                JArray x = (JArray)o["x"]!;
                var s = new WorldSnapshot
                {
                    Sequence = (uint)o["s"]!,
                    RealMilliseconds = e.Milliseconds,
                    Year = (int)d[0],
                    Month = (int)d[1],
                    DayOfMonth = (int)d[2],
                    Hour = (int)d[3],
                    Minute = (int)d[4],
                    WantedLevel = (int)o["w"]!,
                    Player = new Vec3((float)p[0], (float)p[1], (float)p[2]),
                    Heading = (float)p[3],
                    Health = (float)p[4],
                    Flags = (PlayerFlags)(uint)o["f"]!,
                    PlayerModel = (uint)m[0],
                    PlayerWeapon = (uint)m[1],
                    DeathCause = (uint)x[0],
                    Killer = (long)x[1],
                    Keys = (HostKeys)(uint)o["k"]!,
                    Scripts = scripts,
                    Kits = kits,
                };
                foreach (JToken ped in (JArray)o["pd"]!)
                {
                    var a = (JArray)ped;
                    s.Peds.Add(new PedSnapshot
                    {
                        Id = (long)a[0],
                        Position = new Vec3((float)a[1], (float)a[2], (float)a[3]),
                        Health = (float)a[4],
                        Model = (uint)a[5],
                        Group = (uint)a[6],
                        DeathCause = (uint)a[7],
                        Killer = (long)a[8],
                        Flags = (PedFlags)(uint)a[9],
                        ModelKey = a.Count > 10 ? Gta6Config.ParseWholeKey((string?)a[10]) ?? 0 : 0,
                    });
                }

                e.Snapshot = s;
            }
            else
            {
                continue;
            }

            entries.Add(e);
        }

        return entries;
    }
}

/// <summary>
/// A trace played back as the plugin: one recorded snapshot per read, commands answered as they were in the
/// recording when the same kind comes next, otherwise accepted (a spawn the recording never saw fails).
/// </summary>
public sealed class ReplayHost : IGta6Host
{
    private readonly List<TraceEntry> _snapshots;
    private readonly Queue<TraceEntry> _commands;
    private int _next;

    public ReplayHost(IEnumerable<TraceEntry> entries)
    {
        List<TraceEntry> all = (entries ?? throw new ArgumentNullException(nameof(entries))).ToList();
        _snapshots = all.Where(e => e.Snapshot != null).ToList();
        _commands = new Queue<TraceEntry>(all.Where(e => e.Command.HasValue));
        OriginalLog = all.Where(e => e.Log != null).ToList();
    }

    /// <summary>The log lines written during the recording, with their time.</summary>
    public List<TraceEntry> OriginalLog { get; }

    public List<(long Milliseconds, string Text)> Logs { get; } = new List<(long, string)>();

    public int SnapshotCount => _snapshots.Count;

    public long Now { get; private set; }

    public bool ShouldStop => _next >= _snapshots.Count;

    public WorldSnapshot? ReadSnapshot()
    {
        if (_next >= _snapshots.Count)
        {
            return _snapshots.Count == 0 ? null : _snapshots[_snapshots.Count - 1].Snapshot;
        }

        WorldSnapshot s = _snapshots[_next++].Snapshot!;
        Now = s.RealMilliseconds;
        return s;
    }

    public HostResult Send(HostCommand command, int timeoutMilliseconds)
    {
        // Recorded commands older than now were answered in a past the replay already left.
        while (_commands.Count > 0 && _commands.Peek().Milliseconds < Now - 1000)
        {
            _commands.Dequeue();
        }

        if (_commands.Count > 0 && _commands.Peek().Command == command.Kind)
        {
            TraceEntry recorded = _commands.Dequeue();
            return new HostResult { Status = recorded.CommandStatus, Ped = recorded.CommandResultPed };
        }

        return command.Kind == CommandKind.Spawn || command.Kind == CommandKind.SpawnAmbient || command.Kind == CommandKind.Bring
            ? HostResult.Of(HostStatus.Failed)
            : HostResult.Of(timeoutMilliseconds > 0 ? HostStatus.Ok : HostStatus.Queued);
    }

    public void Log(string message) => Logs.Add((Now, message));

    public void Notify(string message, int durationMilliseconds) => Logs.Add((Now, "message: " + message));

    public void Subtitle(string line, int durationMilliseconds) => Logs.Add((Now, "subtitle: " + line));
}

/// <summary>Plays a trace through today's adapter and core, with a throwaway save folder.</summary>
public static class Gta6Replay
{
    /// <summary>Returns the replay host: its <see cref="ReplayHost.Logs"/> are what the adapter wrote.</summary>
    public static ReplayHost Run(string tracePath, string dataDirectory, string saveDirectory)
    {
        var host = new ReplayHost(TraceEntry.Load(tracePath));
        var runtime = new Gta6Runtime(host, dataDirectory, saveDirectory, new RuntimeOptions { FixedSlot = "replay", Seed = SelfTest.Seed });
        while (!host.ShouldStop)
        {
            runtime.Tick();
        }

        runtime.Stop();
        return host;
    }
}

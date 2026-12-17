using System;
using System.IO;
using System.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>A session recorded through <see cref="TracingHost"/> and played back by <see cref="Gta6Replay"/>.</summary>
public class TraceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vendetta-trace-" + Guid.NewGuid().ToString("N"));

    public TraceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_recorded_fight_replays_to_the_same_rival()
    {
        string trace = RecordFight();
        ReplayHost replay = Gta6Replay.Run(trace, TestData.Folder, Path.Combine(_root, "replay-saves"));

        Assert.True(replay.SnapshotCount > 10);
        Assert.Contains(replay.OriginalLog, e => e.Log!.StartsWith("fight over after", StringComparison.Ordinal));
        Assert.Contains(replay.Logs, l => l.Text.StartsWith("fight over after", StringComparison.Ordinal));
        string born = replay.OriginalLog.Select(e => e.Log!).First(l => l.StartsWith("rival created:", StringComparison.Ordinal) && l.Contains("WoundedSurvivor"));
        Assert.Contains(replay.Logs, l => l.Text == born);
    }

    [Fact]
    public void A_whole_model_key_is_recorded_and_read_back()
    {
        var host = new ScriptedHost();
        host.AddPed(1, new Vec3(10, 0, 0), model: 0xF75B1144).ModelKey = 0x964E50D3F75B1144;
        host.AddPed(2, new Vec3(12, 0, 0));
        string path;
        using (var recorder = new TraceRecorder(_root, _ => { }))
        {
            path = recorder.FilePath!;
            new TracingHost(host, recorder).ReadSnapshot();
        }

        WorldSnapshot read = TraceEntry.Load(path).First(e => e.Snapshot != null).Snapshot!;
        Assert.Equal(0x964E50D3F75B1144UL, read.Peds.Single(p => p.Id == 1).ModelKey);
        Assert.Equal(0UL, read.Peds.Single(p => p.Id == 2).ModelKey);
    }

    [Fact]
    public void Quiet_snapshots_are_thinned_out()
    {
        var host = new ScriptedHost();
        string path;
        using (var recorder = new TraceRecorder(_root, _ => { }))
        {
            path = recorder.FilePath!;
            var tracing = new TracingHost(host, recorder);
            for (int i = 0; i < 100; i++)
            {
                host.Advance(250);
                tracing.ReadSnapshot();
            }
        }

        int kept = TraceEntry.Load(path).Count(e => e.Snapshot != null);
        Assert.InRange(kept, 2, 4); // 25 s with nothing going on: about one every 10 s
    }

    [Fact]
    public void Keeps_the_last_three_traces_and_skips_a_cut_line()
    {
        string folder = Path.Combine(_root, TraceRecorder.FolderName);
        Directory.CreateDirectory(folder);
        for (int i = 1; i <= 4; i++)
        {
            File.WriteAllText(Path.Combine(folder, "trace-2026010" + i + "-120000.jsonl"), "{\"t\":5,\"l\":\"old\"}\n{\"t\":6,\"l\":\"cut");
        }

        using (new TraceRecorder(_root, _ => { }))
        {
        }

        string[] left = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
        Assert.Equal(3, left.Length);
        Assert.DoesNotContain("trace-20260101-120000.jsonl", left);
        Assert.DoesNotContain("trace-20260102-120000.jsonl", left);
        var entries = TraceEntry.Load(Path.Combine(folder, "trace-20260104-120000.jsonl"));
        Assert.Single(entries);
        Assert.Equal("old", entries[0].Log);
    }

    /// <summary>The self-test's street fight, recorded: an enemy fights, is wounded, stops; a rival is born.</summary>
    private string RecordFight()
    {
        var host = new ScriptedHost();
        string path;
        using (var recorder = new TraceRecorder(_root, _ => { }))
        {
            path = recorder.FilePath!;
            var tracing = new TracingHost(host, recorder);
            var runtime = new Gta6Runtime(tracing, TestData.Folder, Path.Combine(_root, "saves"), new RuntimeOptions { Seed = SelfTest.Seed, FixedSlot = "replay" });
            Step(host, runtime);
            PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
            Step(host, runtime);
            enemy.Health = 0.3f;
            enemy.Flags = PedFlags.Alive | PedFlags.Armed;
            for (int i = 0; i < 15; i++)
            {
                Step(host, runtime);
            }

            runtime.Stop();
        }

        Assert.Contains(host.Logs, l => l.StartsWith("rival created:", StringComparison.Ordinal) && l.Contains("WoundedSurvivor"));
        return path;
    }

    private static void Step(ScriptedHost host, Gta6Runtime runtime)
    {
        host.Advance(1000);
        runtime.Tick();
    }
}

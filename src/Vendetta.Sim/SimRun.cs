using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Vendetta.Core.Data;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;
using Vendetta.Core.Randomness;

namespace Vendetta.Sim;

public sealed class RunResult
{
    public string Profile { get; set; } = string.Empty;

    public ulong Seed { get; set; }

    public int Days { get; set; }

    public bool Passed { get; set; }

    public List<InvariantResult> Invariants { get; set; } = new List<InvariantResult>();

    public string StateHash { get; set; } = string.Empty;

    public double ElapsedSeconds { get; set; }

    public int FinalLiving { get; set; }

    public int[] FinalByRank { get; set; } = new int[3];

    public int RivalsCreated { get; set; }

    public int Encounters { get; set; }

    public double FreePlayHours { get; set; }

    public double MeanGapMinutes { get; set; }

    public int StreetFights { get; set; }

    public int PlayerDeaths { get; set; }

    public Dictionary<string, int> Outcomes { get; set; } = new Dictionary<string, int>();

    /// <summary>Births by path and off-screen news by kind, to see where the population comes from and goes.</summary>
    public Dictionary<string, int> WorldEvents { get; set; } = new Dictionary<string, int>();

    /// <summary>Living rivals every <see cref="SimRun.CheckpointDays"/> days.</summary>
    public List<int> LivingAt { get; set; } = new List<int>();

    public List<string> Chronicle { get; set; } = new List<string>();
}

/// <summary>One playthrough of one profile, from day 0 to the last day, against the real engine.</summary>
public static class SimRun
{
    public const long StepMs = 10_000;

    public const int CheckpointDays = 50;

    public static RunResult Run(GameData data, BalanceSettings balance, PlayerProfile profile, ulong seed, int days, bool keepChronicle)
    {
        var watch = Stopwatch.StartNew();
        VendettaEngine engine = VendettaEngine.NewGame(data, balance, seed, 0);
        var rng = new Pcg32(seed, (ulong)RngStream.Simulation + (ulong)ProfileIndex(profile));
        var bridge = new SimGameBridge(balance.RealMinutesPerGameDay, balance.GameMinutesPerSimDay, rng);
        var player = new PlayerSimulator(profile, bridge, engine, rng);
        var monitor = new InvariantMonitor(data, balance, profile, days);
        var chronicle = new Chronicle(data);
        var outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
        var worldEvents = new Dictionary<string, int>(StringComparer.Ordinal);
        var livingAt = new List<int>();

        long end = (long)(days * bridge.MillisecondsPerDay);
        int lastDay = -1;
        double freeMs = 0;
        int stepsPerMinute = (int)(60_000 / StepMs);
        int step = 0;

        IReadOnlyList<EngineEvent> opening = engine.DrainOutbox();
        chronicle.Record(engine, opening);
        monitor.AfterUpdate(engine, bridge, opening, 0);

        for (long t = 0; t < end; t += StepMs, step++)
        {
            bridge.RealMilliseconds = t;
            player.BeforeStep();
            player.Step(StepMs);
            engine.Update(bridge);

            int day = bridge.Now.Day;
            IReadOnlyList<EngineEvent> events = engine.DrainOutbox();
            monitor.AfterUpdate(engine, bridge, events, day);
            if (keepChronicle)
            {
                chronicle.Record(engine, events);
            }

            foreach (EngineEvent e in events)
            {
                switch (e)
                {
                    case EncounterEnded ended:
                        Count(outcomes, ended.Report.Outcome.ToString());
                        break;
                    case RivalCreated created:
                        Count(worldEvents, "Genesis." + created.Result.Path);
                        break;
                    case WorldNews news:
                        Count(worldEvents, "News." + news.News.Kind + (news.News.LoserDied ? ".Death" : string.Empty));
                        break;
                }
            }

            bool free = player.IsFreePlay;
            if (free)
            {
                freeMs += StepMs;
            }

            if (step % stepsPerMinute == 0)
            {
                monitor.EveryMinute(engine, bridge, free, day);
            }

            if (day != lastDay)
            {
                lastDay = day;
                monitor.EveryDay(engine, day);
                if (day % CheckpointDays == 0)
                {
                    livingAt.Add(engine.Registry.LivingCount);
                }
            }
        }

        engine.Shutdown(bridge);
        monitor.AfterUpdate(engine, bridge, engine.DrainOutbox(), lastDay);
        monitor.Finish(engine, bridge, lastDay);
        watch.Stop();

        var byRank = new int[3];
        foreach (Rival rival in engine.Registry.Living.Where(r => r.Kind == RivalKind.Gang))
        {
            byRank[Math.Min(3, Math.Max(1, rival.Rank)) - 1]++;
        }

        return new RunResult
        {
            Profile = profile.Id,
            Seed = seed,
            Days = days,
            Passed = monitor.Results.All(r => r.Passed),
            Invariants = monitor.Results.ToList(),
            StateHash = Hash(engine),
            ElapsedSeconds = watch.Elapsed.TotalSeconds,
            FinalLiving = engine.Registry.LivingCount,
            FinalByRank = byRank,
            RivalsCreated = monitor.RivalsCreated,
            Encounters = monitor.EncountersStarted,
            FreePlayHours = freeMs / 3_600_000.0,
            MeanGapMinutes = monitor.EncounterGapsMs.Count == 0 ? 0 : monitor.EncounterGapsMs.Average() / 60_000.0,
            StreetFights = player.StreetFights,
            PlayerDeaths = player.PlayerDeaths,
            Outcomes = outcomes,
            WorldEvents = worldEvents,
            LivingAt = livingAt,
            Chronicle = keepChronicle ? chronicle.Lines.ToList() : new List<string>(),
        };
    }

    private static void Count(Dictionary<string, int> counts, string key)
    {
        counts.TryGetValue(key, out int n);
        counts[key] = n + 1;
    }

    public static int ProfileIndex(PlayerProfile profile)
    {
        for (int i = 0; i < PlayerProfile.All.Count; i++)
        {
            if (PlayerProfile.All[i].Id == profile.Id)
            {
                return i;
            }
        }

        return 0;
    }

    private static string Hash(VendettaEngine engine)
    {
        string json = new SaveSerializer().Serialize(new SaveFile { World = engine.CaptureState() });
        using (var sha = SHA256.Create())
        {
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(json));
            return BitConverter.ToString(digest).Replace("-", string.Empty).Substring(0, 16);
        }
    }
}

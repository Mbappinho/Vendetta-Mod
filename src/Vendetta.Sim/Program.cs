using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Sim;

/// <summary>
/// Vendetta.Sim: runs the real core against simulated players and checks the 16 invariants.
/// Usage: Vendetta.Sim [--seeds 50] [--days 200] [--profiles aggressive,balanced,fleeing]
///        [--preset normal] [--out sim-out] [--chronicles 1] [--data folder]
/// Exit code 0 when every invariant holds, 1 otherwise, 2 on bad arguments.
/// </summary>
public static class Program
{
    public const double MaxTickMs = 5.0;
    public const double MaxDirectorMs = 0.5;
    public const int DeterminismSeeds = 5;

    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is OverflowException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        GameData data = DataLoader.LoadFromDirectory(options.DataFolder);
        BalanceSettings balance = data.Balance.Resolve(options.Preset);
        Directory.CreateDirectory(options.OutFolder);

        var jobs = new List<(PlayerProfile Profile, ulong Seed)>();
        foreach (PlayerProfile profile in options.Profiles)
        {
            for (ulong seed = 1; seed <= (ulong)options.Seeds; seed++)
            {
                jobs.Add((profile, seed));
            }
        }

        Console.WriteLine("Vendetta.Sim: " + jobs.Count + " runs of " + options.Days + " days, preset " + (options.Preset ?? data.Balance.DefaultPreset) + ".");
        var watch = Stopwatch.StartNew();
        var results = new RunResult[jobs.Count];
        Parallel.For(0, jobs.Count, i =>
        {
            (PlayerProfile profile, ulong seed) = jobs[i];
            bool chronicle = seed <= (ulong)options.Chronicles;
            results[i] = SimRun.Run(data, data.Balance.Resolve(options.Preset), profile, seed, options.Days, chronicle);
        });

        // INV-09: the same seed twice gives the same world.
        var determinism = new InvariantResult("INV-09", "Determinism");
        foreach (RunResult first in results.Where(r => r.Seed <= DeterminismSeeds))
        {
            PlayerProfile profile = PlayerProfile.All.First(p => p.Id == first.Profile);
            RunResult again = SimRun.Run(data, data.Balance.Resolve(options.Preset), profile, first.Seed, options.Days, false);
            if (again.StateHash != first.StateHash)
            {
                determinism.Fail(options.Days, first.Profile + " seed " + first.Seed + ": " + first.StateHash + " then " + again.StateHash);
            }
        }

        // INV-16: performance with 30 rivals.
        Performance perf = Performance.Measure(data, balance);
        var performance = new InvariantResult("INV-16", "Performance");
        if (perf.TickMeanMs > MaxTickMs)
        {
            performance.Fail(0, "mean daily tick " + perf.TickMeanMs.ToString("0.000") + " ms");
        }

        if (perf.DirectorMeanMs > MaxDirectorMs)
        {
            performance.Fail(0, "mean director evaluation " + perf.DirectorMeanMs.ToString("0.000") + " ms");
        }

        // INV-02: the median of the balanced runs; each run is also checked against a floor.
        var population = new InvariantResult("INV-02", "Population");
        List<int> balancedLiving = results.Where(r => r.Profile == PlayerProfile.Balanced.Id).Select(r => r.FinalLiving).OrderBy(v => v).ToList();
        if (options.Days >= 200 && balancedLiving.Count > 0)
        {
            int median = balancedLiving[balancedLiving.Count / 2];
            if (median < InvariantMonitor.MinMedianLiving || median > InvariantMonitor.MaxLiving)
            {
                population.Fail(options.Days, "median of " + median + " active rivals at D" + options.Days + " (balanced profile)");
            }
        }

        watch.Stop();
        foreach (RunResult result in results)
        {
            result.Invariants.RemoveAll(r => r.Id == "INV-09" || r.Id == "INV-16");
        }

        bool passed = results.All(r => r.Passed) && determinism.Passed && performance.Passed && population.Passed;
        Report.Write(options, balance, results, determinism, performance, population, perf, watch.Elapsed.TotalSeconds);
        Console.WriteLine(Report.ConsoleSummary(results, determinism, performance, population));
        Console.WriteLine(passed ? "All invariants hold." : "Some invariants fail: see " + Path.Combine(options.OutFolder, "summary.md"));
        return passed ? 0 : 1;
    }
}

public sealed class Options
{
    public int Seeds { get; private set; } = 50;

    public int Days { get; private set; } = 200;

    public List<PlayerProfile> Profiles { get; private set; } = PlayerProfile.All.ToList();

    public string? Preset { get; private set; }

    public string OutFolder { get; private set; } = "sim-out";

    public int Chronicles { get; private set; } = 1;

    public string DataFolder { get; private set; } = Path.Combine(AppContext.BaseDirectory, "data");

    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException("Missing value after " + args[i]);
            switch (args[i])
            {
                case "--seeds":
                    options.Seeds = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "--days":
                    options.Days = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "--profiles":
                    options.Profiles = value.Split(',').Select(id => PlayerProfile.All.FirstOrDefault(p => p.Id == id.Trim())
                        ?? throw new ArgumentException("Unknown profile: " + id)).ToList();
                    break;
                case "--preset":
                    options.Preset = value;
                    break;
                case "--out":
                    options.OutFolder = value;
                    break;
                case "--chronicles":
                    options.Chronicles = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "--data":
                    options.DataFolder = value;
                    break;
                default:
                    throw new ArgumentException("Unknown option: " + args[i]);
            }

            i++;
        }

        if (options.Seeds < 1 || options.Days < 1)
        {
            throw new ArgumentException("--seeds and --days must be positive.");
        }

        return options;
    }
}

/// <summary>INV-16: daily tick and director evaluation with 30 rivals.</summary>
public sealed class Performance
{
    public const int Rivals = 30;

    public double TickMeanMs { get; set; }

    public double TickMaxMs { get; set; }

    public double DirectorMeanMs { get; set; }

    public double DirectorMaxMs { get; set; }

    public static Performance Measure(GameData data, BalanceSettings balance)
    {
        var result = new Performance();
        for (int round = 0; round < 2; round++)
        {
            // The first round only warms the JIT up.
            VendettaEngine engine = Populate(data, balance);
            var ticks = new List<double>();
            for (int day = 1; day <= 200; day++)
            {
                long start = Stopwatch.GetTimestamp();
                engine.Offscreen.Tick(day);
                ticks.Add(Elapsed(start));
            }

            engine = Populate(data, balance);
            var bridge = new SimGameBridge(balance.RealMinutesPerGameDay, balance.GameMinutesPerSimDay, new Pcg32(9, 9)) { RealMilliseconds = 10 * 3_600_000L };
            var evaluations = new List<double>();
            for (int i = 0; i < 200; i++)
            {
                engine.Director.StartSession(bridge.RealMilliseconds - (long)((balance.WarmupMinutes + 1) * 60_000));
                long start = Stopwatch.GetTimestamp();
                engine.Director.Evaluate(bridge, bridge.Now);
                evaluations.Add(Elapsed(start));
                engine.Director.Abandon(bridge, Vendetta.Core.Encounters.AbandonReason.Shutdown, bridge.Now);
            }

            result.TickMeanMs = ticks.Average();
            result.TickMaxMs = ticks.Max();
            result.DirectorMeanMs = evaluations.Average();
            result.DirectorMaxMs = evaluations.Max();
        }

        return result;
    }

    private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

    private static VendettaEngine Populate(GameData data, BalanceSettings balance)
    {
        VendettaEngine engine = VendettaEngine.NewGame(data, balance, 1, 0);
        var rng = new Pcg32(3, 3);
        List<string> traits = data.Traits.Traits.Where(t => t.Weight > 0).Select(t => t.Id).ToList();
        while (engine.State.Rivals.Count < Rivals)
        {
            FactionDefinition faction = data.Gangs.ElementAt(rng.NextInt(data.Gangs.Count()));
            var rival = new Rival
            {
                Name = new RivalName { First = "Bench", Nickname = "N" + engine.State.NextRivalId, Last = faction.Id },
                Kind = faction.Kind,
                FactionId = faction.Id,
                Rank = rng.NextInt(1, 3),
                Renown = rng.NextInt(0, 300),
                LastEncounterDay = -10,
            };
            rival.Traits.Add(traits[rng.NextInt(traits.Count)]);
            rival.Hate.P1 = 40 + rng.NextInt(0, 60);
            for (int m = 0; m < 12; m++)
            {
                rival.AddMemory(new MemoryEntry { Day = -m, Kind = MemoryKind.Fought, Protagonist = ProtagonistSlot.P1, Weight = 1 + (m % 5) }, balance.MaxMemoryEntries);
            }

            engine.Registry.Add(rival);
        }

        return engine;
    }
}

public static class Report
{
    public static void Write(Options options, BalanceSettings balance, RunResult[] results, InvariantResult determinism, InvariantResult performance, InvariantResult population, Performance perf, double seconds)
    {
        var report = new
        {
            preset = options.Preset ?? "normal",
            seeds = options.Seeds,
            days = options.Days,
            elapsedSeconds = Math.Round(seconds, 1),
            passed = results.All(r => r.Passed) && determinism.Passed && performance.Passed && population.Passed,
            population = new { passed = population.Passed, detail = population.Detail },
            determinism = new { passed = determinism.Passed, detail = determinism.Detail },
            performance = new { passed = performance.Passed, perf.TickMeanMs, perf.TickMaxMs, perf.DirectorMeanMs, perf.DirectorMaxMs, detail = performance.Detail },
            profiles = results.GroupBy(r => r.Profile).Select(g => new
            {
                profile = g.Key,
                runsPassed = g.Count(r => r.Passed),
                runs = g.Select(r => new
                {
                    seed = r.Seed,
                    passed = r.Passed,
                    seconds = Math.Round(r.ElapsedSeconds, 2),
                    living = r.FinalLiving,
                    created = r.RivalsCreated,
                    encounters = r.Encounters,
                    failures = r.Invariants.Where(i => !i.Passed).Select(i => new { id = i.Id, firstDay = i.FirstFailDay, count = i.Failures, detail = i.Detail }),
                }),
            }),
        };
        File.WriteAllText(Path.Combine(options.OutFolder, "report.json"), JsonConvert.SerializeObject(report, Formatting.Indented));
        File.WriteAllText(Path.Combine(options.OutFolder, "summary.md"), Summary(options, balance, results, determinism, performance, population, perf, seconds));
        foreach (RunResult run in results.Where(r => r.Chronicle.Count > 0))
        {
            string name = "chronicle-" + run.Profile + "-" + run.Seed + ".md";
            var text = new StringBuilder();
            text.AppendLine("# Chronicle, profile " + run.Profile + ", seed " + run.Seed);
            text.AppendLine();
            foreach (string line in run.Chronicle)
            {
                text.AppendLine("- " + line);
            }

            File.WriteAllText(Path.Combine(options.OutFolder, name), text.ToString());
        }
    }

    public static string ConsoleSummary(RunResult[] results, InvariantResult determinism, InvariantResult performance, InvariantResult population)
    {
        var text = new StringBuilder();
        foreach ((string id, string label) in InvariantMonitor.Labels)
        {
            int failed = id == "INV-09" ? (determinism.Passed ? 0 : 1)
                : id == "INV-16" ? (performance.Passed ? 0 : 1)
                : results.Count(r => r.Invariants.Any(i => i.Id == id && !i.Passed)) + (id == "INV-02" && !population.Passed ? 1 : 0);
            InvariantResult? example = id == "INV-09" ? determinism : id == "INV-16" ? performance
                : id == "INV-02" && !population.Passed ? population
                : results.SelectMany(r => r.Invariants).FirstOrDefault(i => i.Id == id && !i.Passed);
            text.AppendLine((failed == 0 ? "OK    " : "FAIL  ") + id + " " + label
                + (failed == 0 ? string.Empty : ": " + failed + " run(s), e.g. " + example?.Detail));
        }

        return text.ToString();
    }

    private static string Summary(Options options, BalanceSettings balance, RunResult[] results, InvariantResult determinism, InvariantResult performance, InvariantResult population, Performance perf, double seconds)
    {
        var md = new StringBuilder();
        md.AppendLine("# Vendetta.Sim: summary");
        md.AppendLine();
        md.AppendLine(results.Length + " runs of " + options.Days + " days, preset " + (options.Preset ?? "normal") + ", in " + seconds.ToString("0.0") + " s.");
        md.AppendLine();
        md.AppendLine("## Invariants");
        md.AppendLine();
        md.AppendLine("```");
        md.Append(ConsoleSummary(results, determinism, performance, population));
        md.AppendLine("```");
        md.AppendLine();
        md.AppendLine("## By profile");
        md.AppendLine();
        md.AppendLine("| Profile | Runs OK | Rivals alive at the end (min / median / max) | Created (min / median / max) | Encounters per hour of free play | Mean gap (min) | Soldiers / Lieutenants / Bosses | Run time (s) |");
        md.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (IGrouping<string, RunResult> group in results.GroupBy(r => r.Profile))
        {
            List<RunResult> runs = group.ToList();
            md.AppendLine("| " + group.Key
                + " | " + runs.Count(r => r.Passed) + " / " + runs.Count
                + " | " + Spread(runs.Select(r => r.FinalLiving))
                + " | " + Spread(runs.Select(r => r.RivalsCreated))
                + " | " + runs.Average(r => r.FreePlayHours > 0 ? r.Encounters / r.FreePlayHours : 0).ToString("0.00")
                + " | " + runs.Average(r => r.MeanGapMinutes).ToString("0.0")
                + " | " + runs.Average(r => r.FinalByRank[0]).ToString("0.0") + " / " + runs.Average(r => r.FinalByRank[1]).ToString("0.0") + " / " + runs.Average(r => r.FinalByRank[2]).ToString("0.0")
                + " | " + runs.Average(r => r.ElapsedSeconds).ToString("0.00") + " |");
        }

        md.AppendLine();
        md.AppendLine("## Population over the days (mean, every " + SimRun.CheckpointDays + " days)");
        md.AppendLine();
        foreach (IGrouping<string, RunResult> group in results.GroupBy(r => r.Profile))
        {
            int points = group.Min(r => r.LivingAt.Count);
            md.AppendLine("- " + group.Key + ": " + string.Join(" → ", Enumerable.Range(0, points).Select(i => group.Average(r => r.LivingAt[i]).ToString("0.0"))));
        }

        md.AppendLine();
        md.AppendLine("## Encounter outcomes (mean per run)");
        md.AppendLine();
        foreach (IGrouping<string, RunResult> group in results.GroupBy(r => r.Profile))
        {
            md.AppendLine("- " + group.Key + ": " + Averages(group.ToList(), r => r.Outcomes));
        }

        md.AppendLine();
        md.AppendLine("## Births and underworld news (mean per run)");
        md.AppendLine();
        foreach (IGrouping<string, RunResult> group in results.GroupBy(r => r.Profile))
        {
            md.AppendLine("- " + group.Key + ": " + Averages(group.ToList(), r => r.WorldEvents));
        }

        md.AppendLine();
        md.AppendLine("## Performance (30 rivals)");
        md.AppendLine();
        md.AppendLine("Daily tick: " + perf.TickMeanMs.ToString("0.000") + " ms mean, " + perf.TickMaxMs.ToString("0.000") + " ms worst. Director: "
            + perf.DirectorMeanMs.ToString("0.0000") + " ms mean, " + perf.DirectorMaxMs.ToString("0.0000") + " ms worst.");
        md.AppendLine();
        md.AppendLine("## The 5 worst runs");
        md.AppendLine();
        foreach (RunResult run in results.OrderByDescending(r => r.Invariants.Sum(i => i.Failures)).ThenBy(r => r.Profile, StringComparer.Ordinal).ThenBy(r => r.Seed).Take(5))
        {
            int failures = run.Invariants.Sum(i => i.Failures);
            md.AppendLine("- " + run.Profile + " seed " + run.Seed + ": " + failures + " failure(s)"
                + string.Concat(run.Invariants.Where(i => !i.Passed).Select(i => "; " + i.Id + " from D" + i.FirstFailDay + " (" + i.Detail + ")")));
        }

        return md.ToString();
    }

    private static string Averages(List<RunResult> runs, Func<RunResult, Dictionary<string, int>> counts)
    {
        var totals = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (RunResult run in runs)
        {
            foreach (KeyValuePair<string, int> pair in counts(run))
            {
                totals.TryGetValue(pair.Key, out int n);
                totals[pair.Key] = n + pair.Value;
            }
        }

        return string.Join(", ", totals.Select(p => p.Key + " " + ((double)p.Value / runs.Count).ToString("0.0")));
    }

    private static string Spread(IEnumerable<int> values)
    {
        List<int> sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? "-" : sorted[0] + " / " + sorted[sorted.Count / 2] + " / " + sorted[sorted.Count - 1];
    }
}

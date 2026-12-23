using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vendetta.Core.Bridge;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// A whole playthrough on <see cref="ScriptedHost"/>, with the real data: a street fight makes a rival, he
/// comes back, attacks, is introduced and dies, the game saves, then a new session loads the save. Run by
/// the tests and, compiled to native code, by vd_selftest in CI: it proves that reading the data and the
/// saves works once trimmed and compiled ahead of time. The in-game test (<see cref="InGameTest"/>) is then
/// played on the same scripted game.
/// </summary>
public static class SelfTest
{
    /// <summary>
    /// The story is drawn from a fixed seed: with a random one, a survivor born "forgetful" loses his hate
    /// before his cooldown ends and never comes back (by design), and the test would fail now and then.
    /// </summary>
    public const ulong Seed = 1;

    /// <summary>Preset the self-test plays with, whatever gta6.json says: rivals come back within minutes.</summary>
    public const string TestPreset = "test";

    /// <summary>Returns the failures (empty when everything worked). Writes its saves under <paramref name="saveDirectory"/>.</summary>
    public static List<string> Run(string dataDirectory, string saveDirectory, Action<string>? log = null, ulong seed = Seed)
    {
        var failures = new List<string>();
        void Check(bool condition, string what)
        {
            log?.Invoke((condition ? "ok: " : "FAIL: ") + what);
            if (!condition)
            {
                failures.Add(what);
            }
        }

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDirectory, saveDirectory, new RuntimeOptions { Seed = seed, Preset = TestPreset, ForceAllModules = true });
        Step(host, runtime);
        Check(runtime.Started, "starts on the first game snapshot");
        Check(runtime.Vendetta.Engine?.Registry.LivingCount == 2, "two opening bosses");

        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Armed;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Check(host.Notifications.Any(n => n.Contains("a survécu")), "a wounded enemy who survives becomes a rival");
        host.Peds.Remove(1);

        for (int i = 0; i < 1200 && !host.Of(CommandKind.Spawn).Any(); i++)
        {
            Step(host, runtime, gameMinutes: 1);
        }

        long rival = runtime.Vendetta.Engine?.Director.Current?.RivalPed.Value ?? 0;
        var decision = runtime.Vendetta.Engine?.Director.LastDecision;
        Check(rival != 0 && host.Of(CommandKind.Attack).Any(c => c.Ped == rival), "the rival comes back and attacks"
            + (rival != 0 ? string.Empty : " (last decision: " + (decision == null ? "none" : decision.BlockedBy + ", " + decision.CandidateCount + " candidate(s)") + ", day " + runtime.Bridge.Now.Day + ", " + string.Join(" ; ", (runtime.Vendetta.Engine?.Registry.State.Rivals ?? new List<Vendetta.Core.Model.Rival>()).Select(r => r.Id + " " + r.Status + " hate " + r.Hate.Get(Vendetta.Core.Model.ProtagonistSlot.P1).ToString("0.0") + " available " + r.AvailableFromDay + " last " + r.LastEncounterDay + " created " + r.CreatedDay + " [" + string.Join(",", r.Traits) + "]")) + ")"));
        if (rival != 0 && host.Peds.ContainsKey(rival))
        {
            host.Peds[rival].Position = new Vec3(20, 0, 0);
            Step(host, runtime);
            Check(host.Notifications.Any(n => n.Contains("Tu l'as blessé")), "intro card on approach");
            host.Peds[rival].Flags = PedFlags.Mod;
            host.Peds[rival].Killer = WorldSnapshot.PlayerKiller;
            Step(host, runtime);
            Check(runtime.Vendetta.Engine?.Director.Current == null, "the rival's death ends the encounter");
        }

        int rivals = runtime.Vendetta.Engine?.Registry.State.Rivals.Count ?? 0;
        runtime.Bridge.Push(new GameSaved { SlotKey = "SARC0003" });
        Step(host, runtime);
        runtime.Stop();
        Check(File.Exists(Path.Combine(saveDirectory, "SARC0003.vendetta.json")), "save of slot SARC0003");

        // A new session on the same slot reads the save back.
        var host2 = new ScriptedHost { RealMs = 0 };
        var runtime2 = new Gta6Runtime(host2, dataDirectory, saveDirectory, new RuntimeOptions { Seed = seed, Preset = TestPreset, ForceAllModules = true });
        Step(host2, runtime2);
        runtime2.Bridge.Push(new GameLoaded { SlotKey = "SARC0003" });
        Step(host2, runtime2);
        Check(runtime2.Vendetta.SlotKey == "SARC0003", "load of slot SARC0003");
        Check((runtime2.Vendetta.Engine?.Registry.State.Rivals.Count ?? -1) == rivals, "the rivals read back are the same (" + rivals + ")");
        runtime2.Stop();

        // The in-game test (test.on), on the scripted game whose peds answer orders.
        var host3 = new ScriptedHost { ReactToOrders = true };
        var test = new InGameTest(host3, dataDirectory, Path.Combine(saveDirectory, "ingame"));
        for (int i = 0; i < 4000 && !test.Finished; i++)
        {
            host3.Advance(500);
            if (i % 2 == 0)
            {
                Step(host3, test.Runtime, gameMinutes: 1, tick: false);
            }

            test.Tick();
        }

        Check(test.Finished && test.Failures == 0, "the in-game test passes on the scripted game ("
            + (test.Steps.Count - test.Failures) + "/" + test.Steps.Count + ")");
        if (test.Failures > 0 && log != null)
        {
            log(test.Report());
        }

        if (failures.Count > 0 && log != null)
        {
            // What the adapter itself wrote, to find the cause without a debugger.
            foreach (string line in host.Logs)
            {
                log("log 1: " + line);
            }

            foreach (string line in host2.Logs)
            {
                log("log 2: " + line);
            }
        }

        return failures;
    }

    private static void Step(ScriptedHost host, Gta6Runtime runtime, int gameMinutes = 0, bool tick = true)
    {
        if (tick)
        {
            host.Advance(1000);
        }

        host.Minute += gameMinutes;
        while (host.Minute >= 60)
        {
            host.Minute -= 60;
            host.Hour++;
        }

        while (host.Hour >= 24)
        {
            host.Hour -= 24;
            host.Day++;
        }

        if (tick)
        {
            runtime.Tick();
        }
    }
}

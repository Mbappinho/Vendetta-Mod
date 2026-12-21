using System;
using System.IO;
using System.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>
/// The whole chain on the fake plugin, with the real core and data (preset "test"): a street fight makes a
/// rival, the rival comes back, attacks, is introduced, dies, and the slot is saved.
/// </summary>
public class RuntimeTests : IDisposable
{
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "vendetta-runtime-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
        {
            Directory.Delete(_saves, recursive: true);
        }
    }

    [Fact]
    public void The_preset_option_wins_over_gta6_json()
    {
        var plain = new Gta6Runtime(new ScriptedHost(), TestData.Folder, _saves);
        Assert.Equal(Gta6Config.Load(TestData.Folder).Preset, plain.Config.Preset);

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Preset = "light" });
        Assert.Equal("light", runtime.Config.Preset);
        runtime.Tick();
        Assert.Contains(host.Logs, l => l.Contains("preset light"));
    }

    [Fact]
    public void Waits_for_the_first_snapshot_then_starts_a_story()
    {
        var host = new ScriptedHost { Published = false };
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        runtime.Tick();
        Assert.False(runtime.Started);

        host.Published = true;
        runtime.Tick();
        Assert.True(runtime.Started);
        Assert.Equal("default", runtime.Vendetta.SlotKey);
        Assert.Contains(host.Notifications, n => n.Contains("nouvelle histoire"));
        Assert.Equal(2, runtime.Vendetta.Engine!.Registry.LivingCount);
    }

    [Fact]
    public void Ready_is_announced_once_the_player_has_been_in_control_for_a_moment()
    {
        var host = new ScriptedHost();
        host.Flags |= PlayerFlags.Loading;
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        for (int i = 0; i < 5; i++)
        {
            Step(host, runtime);
        }

        Assert.False(runtime.Started);
        Assert.DoesNotContain(host.Notifications, n => n.StartsWith("Vendetta prêt", StringComparison.Ordinal));

        host.Flags &= ~PlayerFlags.Loading;
        Step(host, runtime);
        Assert.True(runtime.Started);
        Step(host, runtime);
        Assert.DoesNotContain(host.Notifications, n => n.StartsWith("Vendetta prêt", StringComparison.Ordinal));
        Step(host, runtime);
        Step(host, runtime);
        Step(host, runtime);
        Assert.Single(host.Notifications, n => n.StartsWith("Vendetta prêt", StringComparison.Ordinal));
        Step(host, runtime);
        Assert.Single(host.Notifications, n => n.StartsWith("Vendetta prêt", StringComparison.Ordinal));
    }

    [Fact]
    public void A_survivor_who_ran_out_of_sight_still_becomes_a_rival()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Fleeing;
        Step(host, runtime);

        // He runs off: the plugin stops reporting him before the fight ends.
        host.Peds.Remove(1);
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Notifications, n => n.Contains("a survécu"));
        Assert.Equal(3, runtime.Vendetta.Engine!.Registry.LivingCount);
        Assert.Contains(host.Logs, l => l.Contains("fight over") && l.Contains("ped 1 fled at 30%"));
    }

    [Fact]
    public void A_fight_that_goes_on_says_who_keeps_it_open()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        // Down and out of the fight, but bleeding: his health keeps falling.
        PedSnapshot down = host.AddPed(1, new Vec3(12, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.OnScreen);
        down.Health = 0.5f;
        Step(host, runtime);
        down.Flags = PedFlags.Alive | PedFlags.OnScreen;
        for (int i = 0; i < 16; i++)
        {
            down.Health -= 0.02f;
            Step(host, runtime);
        }

        Assert.Contains(host.Logs, l => l.Contains("fight going on for") && l.Contains("ped 1 health dropping") && l.Contains("12 m away"));
        Assert.DoesNotContain(host.Logs, l => l.Contains("fight over"));
    }

    [Fact]
    public void A_fight_without_rival_says_why_in_the_log()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        PedSnapshot dead = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        PedSnapshot unhurt = host.AddPed(3, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        Step(host, runtime);
        dead.Flags = PedFlags.None;
        dead.Health = 0f;
        dead.Killer = WorldSnapshot.PlayerKiller;
        unhurt.Health = 0.9f;
        unhurt.Flags = PedFlags.Alive;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Equal(2, runtime.Vendetta.Engine!.Registry.LivingCount);
        Assert.Contains(host.Logs, l => l.StartsWith("no rival: ", StringComparison.Ordinal)
            && l.Contains("ped 1 dead") && l.Contains("ped 3 not hurt enough (90%)"));
    }

    [Fact]
    public void A_gang_hideout_guard_marked_mission_by_the_game_can_become_a_rival()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        // Open-world activity: the game flags its peds as mission peds, but no mission is running.
        PedSnapshot guard = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed | PedFlags.Mission);
        Step(host, runtime);
        guard.Health = 0.25f;
        guard.Flags = PedFlags.Alive | PedFlags.Mission;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Notifications, n => n.Contains("a survécu"));
        Assert.Equal(3, runtime.Vendetta.Engine!.Registry.LivingCount);
    }

    [Fact]
    public void A_mission_ped_fought_during_a_mission_does_not_become_a_rival()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        host.Flags |= PlayerFlags.ScriptedCamera;
        PedSnapshot goon = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed | PedFlags.Mission);
        Step(host, runtime);
        goon.Health = 0.25f;
        goon.Flags = PedFlags.Alive | PedFlags.Mission;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Equal(2, runtime.Vendetta.Engine!.Registry.LivingCount);
        Assert.Contains(host.Logs, l => l.StartsWith("no rival: mission or scene in progress", StringComparison.Ordinal));
    }

    [Fact]
    public void A_wounded_survivor_comes_back_attacks_and_dies()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        // A street fight: the enemy is hurt, then stops fighting and stays alive.
        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Armed;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Notifications, n => n.Contains("a survécu"));
        Assert.Equal(3, runtime.Vendetta.Engine!.Registry.LivingCount);
        host.Peds.Remove(1);

        // Time passes until he comes back (preset "test": a mod day is 10 game minutes).
        for (int i = 0; i < 1200 && !host.Of(CommandKind.Spawn).Any(); i++)
        {
            Step(host, runtime, gameMinutes: 1);
        }

        Assert.NotEmpty(host.Of(CommandKind.Spawn));
        Assert.NotNull(runtime.Vendetta.Engine!.Director.Current);
        long rival = runtime.Vendetta.Engine.Director.Current!.RivalPed.Value;
        Assert.Contains(host.Of(CommandKind.Attack), c => c.Ped == rival);

        // He walks up to the player: the intro card shows.
        host.Peds[rival].Position = new Vec3(20, 0, 0);
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.Contains("Tu l'as blessé"));

        // The player kills him.
        host.Peds[rival].Flags = PedFlags.Mod;
        host.Peds[rival].Killer = WorldSnapshot.PlayerKiller;
        Step(host, runtime);
        Assert.Null(runtime.Vendetta.Engine.Director.Current);
        Assert.Contains(host.Notifications, n => n.Contains("est mort") || n.Contains("pas retrouvé le corps"));
        Assert.Contains(host.Of(CommandKind.Delete), c => c.Ped == rival);

        // The game saves slot 3: the mod writes its own file for that slot.
        runtime.Bridge.Push(new GameSaved { SlotKey = "SARC0003" });
        Step(host, runtime);
        runtime.Stop();
        Assert.True(File.Exists(Path.Combine(_saves, "SARC0003.vendetta.json")));
    }

    [Fact]
    public void The_status_key_reports_the_director()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);
        host.PendingKeys = HostKeys.Status;
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.StartsWith("Vendetta : 2 rivaux", StringComparison.Ordinal));
        Assert.Contains(host.Commands, c => c.Kind == CommandKind.SetStatusKey && c.I0 == 0x76);
    }

    [Fact]
    public void Police_rival_is_disabled_when_law_has_no_spawn_models()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        Assert.False(runtime.Vendetta.Options.PoliceRival);
        Assert.False(runtime.Vendetta.Engine!.Director.PoliceRivalEnabled);
    }

    [Fact]
    public void Waiting_past_loading_avoids_learning_wrong_character_and_fake_day_offset()
    {
        var host = new ScriptedHost { Year = 0, Month = 0, Day = 0, PlayerModel = 0xDEADBEEF };
        host.Flags = PlayerFlags.Loading;
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);
        Assert.False(runtime.Started);
        Assert.False(File.Exists(Path.Combine(_saves, CharacterMap.LearnedFileName)));

        host.Year = 2019;
        host.Month = 7;
        host.Day = 3;
        host.PlayerModel = 0x11111111;
        host.Flags = PlayerFlags.Playing | PlayerFlags.HasDate | PlayerFlags.KitsRead;
        Step(host, runtime);

        Assert.True(runtime.Started);
        Assert.Equal(0, runtime.Vendetta.DayOffset);
        Assert.True(runtime.Bridge.Now.Day > 100000);
    }

    [Fact]
    public void Status_key_shows_the_offset_mod_day()
    {
        var host = new ScriptedHost();
        var first = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, first);
        first.Bridge.Push(new GameSaved { SlotKey = "default" });
        Step(host, first);
        first.Stop();

        var older = new ScriptedHost { Year = host.Year - 1, Month = host.Month, Day = host.Day };
        var second = new Gta6Runtime(older, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(older, second);
        Assert.True(second.Vendetta.DayOffset > 0);
        int expectedDay = second.Bridge.Now.Day + second.Vendetta.DayOffset;
        older.PendingKeys = HostKeys.Status;
        Step(older, second);

        Assert.Contains(older.Notifications, n => n.Contains("jour " + expectedDay + ","));
    }

    private static void Step(ScriptedHost host, Gta6Runtime runtime, int gameMinutes = 0)
    {
        host.Advance(1000);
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

        runtime.Tick();
    }
}

public class SelfTestTests
{
    [Fact]
    public void The_self_test_passes_in_managed_code()
    {
        string saves = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vendetta-selftest-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Empty(SelfTest.Run(TestData.Folder, saves));
        }
        finally
        {
            if (System.IO.Directory.Exists(saves))
            {
                System.IO.Directory.Delete(saves, recursive: true);
            }
        }
    }
}

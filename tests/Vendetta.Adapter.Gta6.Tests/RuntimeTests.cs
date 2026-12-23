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

    [Fact]
    public void Status_key_is_handled_even_on_a_repeated_snapshot_sequence()
    {
        var inner = new ScriptedHost();
        var host = new RepeatedSequenceHost(inner, 1);
        var runtime = new Gta6Runtime(host, TestData.Folder, _saves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        runtime.Tick();
        Assert.True(runtime.Started);

        host.NextKeys = HostKeys.Status;
        runtime.Tick();

        Assert.Contains(inner.Notifications, n => n.Contains("2 disponibles"));
    }

    private sealed class RepeatedSequenceHost : IGta6Host
    {
        private readonly ScriptedHost _inner;
        private readonly uint _sequence;

        public RepeatedSequenceHost(ScriptedHost inner, uint sequence)
        {
            _inner = inner;
            _sequence = sequence;
        }

        public HostKeys NextKeys { get; set; }

        public bool ShouldStop => _inner.ShouldStop;

        public WorldSnapshot? ReadSnapshot()
        {
            WorldSnapshot? s = _inner.ReadSnapshot();
            if (s != null)
            {
                s.Sequence = _sequence;
                s.Keys = NextKeys;
                NextKeys = HostKeys.None;
            }

            return s;
        }

        public HostResult Send(HostCommand command, int timeoutMilliseconds) => _inner.Send(command, timeoutMilliseconds);

        public void Log(string message) => _inner.Log(message);

        public void Notify(string message, int durationMilliseconds) => _inner.Notify(message, durationMilliseconds);

        public void Subtitle(string line, int durationMilliseconds) => _inner.Subtitle(line, durationMilliseconds);
    }

    [Fact]
    public void Reloading_an_older_save_slot_switches_to_the_matching_story_by_clock_and_position()
    {
        string gameSaves = Path.Combine(_saves, "game-saves");
        string dataDir = Path.Combine(_saves, "data");
        Directory.CreateDirectory(gameSaves);
        Directory.CreateDirectory(dataDir);
        foreach (string src in Directory.GetFiles(TestData.Folder, "*.json"))
        {
            File.Copy(src, Path.Combine(dataDir, Path.GetFileName(src)), overwrite: true);
        }

        string gta6Json = File.ReadAllText(Path.Combine(dataDir, "gta6.json"));
        string escapedGameSaves = gameSaves.Replace("\\", "/");
        gta6Json = gta6Json.Replace("\"savesFolder\": \"\"", "\"savesFolder\": \"" + escapedGameSaves + "\"");
        File.WriteAllText(Path.Combine(dataDir, "gta6.json"), gta6Json);

        string slot1Dir = Path.Combine(gameSaves, "SARC0001~aaa");
        string slot15Dir = Path.Combine(gameSaves, "SARC0015~bbb");
        Directory.CreateDirectory(slot1Dir);
        Directory.CreateDirectory(slot15Dir);
        File.WriteAllText(Path.Combine(slot1Dir, "save.bin"), "1");
        File.WriteAllText(Path.Combine(slot15Dir, "save.bin"), "15");
        File.SetLastWriteTimeUtc(Path.Combine(slot1Dir, "save.bin"), DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(Path.Combine(slot15Dir, "save.bin"), DateTime.UtcNow);
        Directory.SetLastWriteTimeUtc(slot1Dir, DateTime.UtcNow.AddHours(-2));
        Directory.SetLastWriteTimeUtc(slot15Dir, DateTime.UtcNow);

        string vdSaves = Path.Combine(_saves, "vd-saves");
        var host = new ScriptedHost { Year = 2026, Month = 5, Day = 10, Hour = 8, Minute = 30, Player = new Vec3(100f, 200f, 10f) };
        var runtime = new Gta6Runtime(host, dataDir, vdSaves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);
        // Save SARC0001 at 2026-05-10 08:30 (100, 200, 10)
        runtime.Bridge.Push(new GameSaved { SlotKey = "SARC0001" });
        Step(host, runtime);

        // Switch to SARC0015 at 2026-05-20 15:00 (2500, -900, 30) and save it as the newest slot.
        host.Day = 20;
        host.Hour = 15;
        host.Minute = 0;
        host.Player = new Vec3(2500f, -900f, 30f);
        runtime.Bridge.Push(new GameLoaded { SlotKey = "SARC0015" });
        Step(host, runtime);
        runtime.Bridge.Push(new GameSaved { SlotKey = "SARC0015" });
        Step(host, runtime);
        Assert.Equal("SARC0015", runtime.Vendetta.SlotKey);

        // Loading screen ends back at SARC0001's clock and position: must select SARC0001, NOT SARC0015.
        host.Flags |= PlayerFlags.Loading;
        Step(host, runtime);
        host.Day = 10;
        host.Hour = 8;
        host.Minute = 31;
        host.Player = new Vec3(105f, 198f, 10f);
        host.Flags &= ~PlayerFlags.Loading;
        Step(host, runtime);

        Assert.Equal("SARC0001", runtime.Vendetta.SlotKey);
        Assert.Contains(host.Logs, l => l.Contains("matched slot SARC0001"));
        runtime.Stop();

        // A fresh startup directly at SARC0001's clock and position also picks SARC0001 over newer SARC0015.
        var host2 = new ScriptedHost { Year = 2026, Month = 5, Day = 10, Hour = 8, Minute = 30, Player = new Vec3(102f, 199f, 10f) };
        var runtime2 = new Gta6Runtime(host2, dataDir, vdSaves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host2, runtime2);
        Assert.Equal("SARC0001", runtime2.Vendetta.SlotKey);
        Assert.Contains(host2.Logs, l => l.Contains("startup save match: slot SARC0001"));
        runtime2.Stop();
    }

    [Fact]
    public void English_config_localizes_runtime_notifications_and_names()
    {
        string dataDir = Path.Combine(_saves, "data-en");
        string vdSaves = Path.Combine(_saves, "vd-en");
        Directory.CreateDirectory(dataDir);
        foreach (string src in Directory.GetFiles(TestData.Folder, "*.json"))
        {
            File.Copy(src, Path.Combine(dataDir, Path.GetFileName(src)), overwrite: true);
        }

        string gta6Json = File.ReadAllText(Path.Combine(dataDir, "gta6.json"));
        gta6Json = gta6Json.Replace("\"language\": \"fr\"", "\"language\": \"en\"");
        File.WriteAllText(Path.Combine(dataDir, "gta6.json"), gta6Json);

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDir, vdSaves, new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.Contains("new story on slot default"));

        foreach (Vendetta.Core.Model.Rival boss in runtime.Vendetta.Engine!.Registry.Living)
        {
            Vendetta.Core.Data.NamePool pool = runtime.Data.Names.PoolFor(boss.FactionId)!;
            Assert.Contains(boss.Name.Nickname, pool.NicknamesFor("en"));
        }

        for (int i = 0; i < 4; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Notifications, n => n.StartsWith("Vendetta ready (slot default, 2 rivals)", StringComparison.Ordinal));

        host.PendingKeys = HostKeys.Status;
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.StartsWith("Vendetta: 2 rivals (2 ready), day ", StringComparison.Ordinal));

        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Armed;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Notifications, n => n.Contains("survived. He will remember."));
        host.Peds.Remove(1);

        for (int i = 0; i < 1200 && !host.Of(CommandKind.Spawn).Any(); i++)
        {
            Step(host, runtime, gameMinutes: 1);
        }

        long rival = runtime.Vendetta.Engine.Director.Current!.RivalPed.Value;
        host.Peds[rival].Position = new Vec3(20, 0, 0);
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.Contains("You wounded him"));
        runtime.Stop();
    }

    [Fact]
    public void Disabled_genesis_and_encounters_stop_new_rivals_and_returns_without_losing_state()
    {
        string dataDir = CopyDataWithConfig("data-mod-off", json =>
            json.Replace("\"genesis\": true", "\"genesis\": false")
                .Replace("\"encounters\": true", "\"encounters\": false"));

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDir, Path.Combine(_saves, "saves-mod-off"), new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Assert.Contains(host.Logs, l => l.Contains("disabled: genesis, encounters"));
        Step(host, runtime);
        Assert.Equal(2, runtime.Vendetta.Engine!.Registry.LivingCount);

        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Armed;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Equal(2, runtime.Vendetta.Engine.Registry.LivingCount);
        Assert.Contains(host.Logs, l => l.Contains("no rival: genesis disabled"));
        Assert.Empty(host.Of(CommandKind.Spawn));

        host.PendingKeys = HostKeys.Status;
        Step(host, runtime);
        Assert.Contains(host.Notifications, n => n.Contains("désactivées"));
        runtime.Stop();

        string dataDirEn = CopyDataWithConfig("data-mod-off-en", json =>
            json.Replace("\"language\": \"fr\"", "\"language\": \"en\"")
                .Replace("\"encounters\": true", "\"encounters\": false"));
        var hostEn = new ScriptedHost();
        var runtimeEn = new Gta6Runtime(hostEn, dataDirEn, Path.Combine(_saves, "saves-mod-off-en"), new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        for (int i = 0; i < 12; i++)
        {
            Step(hostEn, runtimeEn);
        }

        hostEn.PendingKeys = HostKeys.Status;
        Step(hostEn, runtimeEn);
        Assert.Contains(hostEn.Notifications, n => n.Contains("next encounter: disabled"));
        runtimeEn.Stop();
    }

    [Fact]
    public void Disabled_simulation_skips_daily_tick_and_preserves_hate()
    {
        string dataDir = CopyDataWithConfig("data-sim-off", json =>
            json.Replace("\"simulation\": true", "\"simulation\": false")
                .Replace("\"encounters\": true", "\"encounters\": false"));

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDir, Path.Combine(_saves, "saves-sim-off"), new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        Step(host, runtime);

        Vendetta.Core.Model.Rival boss = runtime.Vendetta.Engine!.Registry.Living.First();
        boss.Hate.Add(Vendetta.Core.Model.ProtagonistSlot.P1, 50.0);
        double beforeHate = boss.Hate.P1;
        int startDay = runtime.Vendetta.Engine.State.CurrentDay;

        host.Day += 2;
        Step(host, runtime);

        Assert.True(runtime.Vendetta.Engine.State.CurrentDay > startDay);
        Assert.Equal(beforeHate, boss.Hate.P1, 6);
        runtime.Stop();
    }

    [Fact]
    public void Disabled_notifications_suppresses_gameplay_toasts_but_keeps_status()
    {
        string dataDir = CopyDataWithConfig("data-notif-off", json =>
            json.Replace("\"notifications\": true", "\"notifications\": false"));

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDir, Path.Combine(_saves, "saves-notif-off"), new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset });
        for (int i = 0; i < 5; i++)
        {
            Step(host, runtime);
        }

        PedSnapshot enemy = host.AddPed(1, new Vec3(15, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        Step(host, runtime);
        enemy.Health = 0.3f;
        enemy.Flags = PedFlags.Alive | PedFlags.Armed;
        for (int i = 0; i < 15; i++)
        {
            Step(host, runtime);
        }

        Assert.Contains(host.Logs, l => l.Contains("rival created:"));
        host.Peds.Remove(1);

        for (int i = 0; i < 1200 && !host.Of(CommandKind.Spawn).Any(); i++)
        {
            Step(host, runtime, gameMinutes: 1);
        }

        long rival = runtime.Vendetta.Engine!.Director.Current!.RivalPed.Value;
        host.Peds[rival].Position = new Vec3(20, 0, 0);
        Step(host, runtime);
        host.Peds[rival].Flags = PedFlags.Mod;
        host.Peds[rival].Killer = WorldSnapshot.PlayerKiller;
        Step(host, runtime);

        Assert.Contains(host.Logs, l => l.Contains("encounter ended:"));
        Assert.Empty(host.Notifications);

        host.PendingKeys = HostKeys.Status;
        Step(host, runtime);
        Assert.Single(host.Notifications, n => n.StartsWith("Vendetta : ", StringComparison.Ordinal));
        runtime.Stop();
    }

    [Fact]
    public void Force_all_modules_overrides_disabled_config_for_tests()
    {
        string dataDir = CopyDataWithConfig("data-all-off", json =>
            json.Replace("\"taunts\": true", "\"taunts\": false")
                .Replace("\"genesis\": true", "\"genesis\": false")
                .Replace("\"simulation\": true", "\"simulation\": false")
                .Replace("\"encounters\": true", "\"encounters\": false")
                .Replace("\"policeRival\": true", "\"policeRival\": false")
                .Replace("\"notifications\": true", "\"notifications\": false")
                .Replace("\"journal\": true", "\"journal\": false"));

        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, dataDir, Path.Combine(_saves, "saves-forced"), new RuntimeOptions { Seed = SelfTest.Seed, Preset = SelfTest.TestPreset, ForceAllModules = true });
        Assert.Empty(runtime.Config.Modules.DisabledNames());
        Assert.True(runtime.Config.Taunts);
        Assert.True(runtime.Vendetta.Options.Genesis);
        Assert.True(runtime.Vendetta.Options.Simulation);
        Assert.True(runtime.Vendetta.Options.Encounters);
        Assert.True(runtime.Vendetta.Options.Notifications);
        Assert.True(runtime.Vendetta.Options.Journal);
        Assert.True(runtime.Vendetta.Options.Taunts);
        runtime.Stop();

        Assert.Empty(SelfTest.Run(dataDir, Path.Combine(_saves, "selftest-forced")));
    }

    private string CopyDataWithConfig(string folderName, Func<string, string> editGta6Json)
    {
        string dataDir = Path.Combine(_saves, folderName);
        Directory.CreateDirectory(dataDir);
        foreach (string src in Directory.GetFiles(TestData.Folder, "*.json"))
        {
            File.Copy(src, Path.Combine(dataDir, Path.GetFileName(src)), overwrite: true);
        }

        string path = Path.Combine(dataDir, "gta6.json");
        File.WriteAllText(path, editGta6Json(File.ReadAllText(path)));
        return dataDir;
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

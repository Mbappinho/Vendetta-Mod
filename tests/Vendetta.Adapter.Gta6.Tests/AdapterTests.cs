using System;
using System.IO;
using System.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

internal static class TestData
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "data");

    public static GameData Load() => DataLoader.LoadFromDirectory(Folder);

    public static Gta6Config Config(string? json = null) =>
        json == null ? Gta6Config.Load(Folder) : Gta6Config.Parse(json);
}

/// <summary>Tracker, matcher and bridge wired on a fake plugin, without the core.</summary>
internal sealed class Rig
{
    public Rig(Gta6Config? config = null)
    {
        Host = new ScriptedHost();
        Config = config ?? TestData.Config();
        Matcher = new FactionMatcher(TestData.Load(), Config);
        Tracker = new EventTracker(Config, Matcher, new CharacterMap(Config, null));
        Bridge = new Gta6Bridge(Host, Config, Matcher, Tracker, new ClockReader(480));
    }

    public ScriptedHost Host { get; }

    public Gta6Config Config { get; }

    public FactionMatcher Matcher { get; }

    public EventTracker Tracker { get; }

    public Gta6Bridge Bridge { get; }

    /// <summary>Advances the fake world, applies a snapshot and returns the events it produced.</summary>
    public GameEvent[] Step(long milliseconds = 250)
    {
        Host.Advance(milliseconds);
        Bridge.Apply(Host.ReadSnapshot()!);
        Bridge.Tend();
        return Bridge.DrainEvents().ToArray();
    }
}

public class ModelKeyTests
{
    [Fact]
    public void Model_keys_match_the_game()
    {
        Assert.Equal(0x43824AC80C07459EUL, ModelKey.Of("ie_gange_m_00"));
        Assert.Equal(0x0C07459Eu, ModelKey.Short(ModelKey.Of("IE_GANGE_M_00")));
        Assert.Equal(0x58130CFE9073CD8AUL, ModelKey.Of("a_f_x_aa_activewear_casual_mixed_low_00"));
    }
}

public class ConfigTests
{
    [Fact]
    public void Shipped_config_and_faction_keys_load()
    {
        Gta6Config config = TestData.Config();
        var matcher = new FactionMatcher(TestData.Load(), config);
        Assert.Equal("saltwater_kings", matcher.UnknownEnemyFaction);
        Assert.Contains("ie_gange_m_00", matcher.SpawnModels("saltwater_kings"));
        Assert.Empty(matcher.SpawnModels("law"));
        Assert.NotNull(TestData.Load().Balance.Resolve(config.Preset));
    }

    [Fact]
    public void Bad_hashes_and_unknown_fields_are_refused()
    {
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"maskKits\": [\"XYZ\"]}"));
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"maskKit\": []}"));
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"characters\": {\"P3\": []}}"));
        Assert.Equal(0x0C07459Eu, Gta6Config.ParseHash("0x0c07459e"));
        Assert.Null(Gta6Config.ParseHash("123456789"));
    }

    [Fact]
    public void Rivals_talk_in_french_unless_told_otherwise()
    {
        Assert.Equal("fr", TestData.Config().Language);
        Assert.True(TestData.Config().Taunts);
        Assert.Equal("en", Gta6Config.Parse("{\"language\": \"en\"}").Language);
        Assert.False(Gta6Config.Parse("{\"taunts\": false}").Taunts);
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"language\": \"de\"}"));
    }

    [Fact]
    public void A_rival_line_goes_to_the_game_subtitles()
    {
        var host = new ScriptedHost();
        var runtime = new Gta6Runtime(host, TestData.Folder, Path.Combine(Path.GetTempPath(), "vd-sub-" + Guid.NewGuid().ToString("N")));

        runtime.Bridge.Subtitle("Abel Duarte: Surprise. Je suis toujours là.", 500);

        Assert.Equal("Abel Duarte: Surprise. Je suis toujours là.", host.Subtitles.Single());
        Assert.Empty(host.Notifications);
    }

    [Fact]
    public void Status_key_is_an_f_key_or_a_virtual_key_code()
    {
        Assert.Equal(0x76u, TestData.Config().StatusKeyCode);
        Assert.Equal(0x76u, Gta6Config.Parse("{}").StatusKeyCode);
        Assert.Equal(0x7Au, Gta6Config.ParseKey("f11"));
        Assert.Equal(0x87u, Gta6Config.ParseKey("F24"));
        Assert.Equal(0x24u, Gta6Config.ParseKey("0x24"));
        Assert.Equal(0u, Gta6Config.ParseKey("F25"));
        Assert.Equal(0u, Gta6Config.ParseKey("Home"));
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"statusKey\": \"F0\"}"));
    }

    [Fact]
    public void Unknown_enemy_faction_must_be_a_gang()
    {
        Assert.Throws<DataValidationException>(() => new FactionMatcher(TestData.Load(), Gta6Config.Parse("{\"unknownEnemyFaction\": \"law\"}")));
    }

    [Fact]
    public void Record_trace_defaults_to_false_and_null_characters_are_rejected()
    {
        Assert.False(Gta6Config.Parse("{}").RecordTrace);
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"characters\": {\"P1\": null}}"));
    }

    [Fact]
    public void Modules_default_to_true_and_validate_strictly()
    {
        Gta6Config shipped = TestData.Config();
        Assert.Empty(shipped.Modules.DisabledNames());
        Assert.True(shipped.Modules.Genesis);
        Assert.True(shipped.Modules.Simulation);
        Assert.True(shipped.Modules.Encounters);
        Assert.True(shipped.Modules.PoliceRival);
        Assert.True(shipped.Modules.Notifications);
        Assert.True(shipped.Modules.Journal);

        Gta6Config empty = Gta6Config.Parse("{}");
        Assert.Empty(empty.Modules.DisabledNames());

        Gta6Config partial = Gta6Config.Parse("{\"modules\": {\"genesis\": false, \"notifications\": false}}");
        Assert.Equal(new[] { "genesis", "notifications" }, partial.Modules.DisabledNames());
        Assert.True(partial.Modules.Simulation);
        Assert.True(partial.Modules.Encounters);
        Assert.True(partial.Modules.PoliceRival);
        Assert.True(partial.Modules.Journal);

        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"modules\": null}"));
        Assert.Throws<DataValidationException>(() => Gta6Config.Parse("{\"modules\": {\"unknown\": false}}"));
    }
}

public class FactionMatcherTests
{
    [Fact]
    public void Keys_win_and_the_stopgap_only_covers_enemies_without_wanted_level()
    {
        Gta6Config config = Gta6Config.Parse("{\"unknownEnemyFaction\": \"saltwater_kings\", \"policeGroups\": [\"C0FFEE00\"]}");
        var matcher = new FactionMatcher(TestData.Load(), config);
        var stranger = new PedSnapshot { Group = 0x12345678, Model = 0x1 };
        var cop = new PedSnapshot { Group = 0xC0FFEE00, Model = 0x1 };

        Assert.Equal("saltwater_kings", matcher.FactionOf(stranger, noWantedLevel: true));
        Assert.Null(matcher.FactionOf(stranger, noWantedLevel: false));
        Assert.Null(matcher.FactionOf(cop, noWantedLevel: true));
        Assert.Equal("ie_gange_m_00", matcher.ModelKeyOf(0x0C07459E));
        Assert.Equal("00000001", matcher.ModelKeyOf(1));
        Assert.Equal("cmp_kdock_m_00", matcher.ModelKeyOf(0xF3F8DDFF));
        Assert.True(GameModels.Count > 1000);
        Assert.Equal("cmp_kdock_m_00", matcher.SpawnableName("F3F8DDFF"));
        Assert.Equal("ie_gange_m_00", matcher.SpawnableName("ie_gange_m_00"));
        Assert.Null(matcher.SpawnableName("84676162"));
        Assert.Null(matcher.SpawnableName(""));
        Assert.True(FactionMatcher.IsSpawnable("ie_gange_m_00"));
        Assert.False(FactionMatcher.IsSpawnable("0C07459E"));
    }

    [Fact]
    public void A_whole_model_key_names_a_model_nobody_knows_and_can_be_spawned()
    {
        var matcher = new FactionMatcher(TestData.Load(), Gta6Config.Parse("{}"));

        // A passer-by seen in game on 2026-12-17: no name in any table, whole key read by the plugin.
        Assert.Equal("964E50D3F75B1144", matcher.ModelKeyOf(0xF75B1144, 0x964E50D3F75B1144));
        Assert.Equal("F75B1144", matcher.ModelKeyOf(0xF75B1144));
        Assert.Equal("F75B1144", matcher.ModelKeyOf(0xF75B1144, 0x964E50D312345678)); // not this model's key
        Assert.Equal("ie_gange_m_00", matcher.ModelKeyOf(0x0C07459E, ModelKey.Of("ie_gange_m_00"))); // the name wins
        Assert.Equal("964E50D3F75B1144", matcher.SpawnableName("964E50D3F75B1144"));
        Assert.True(FactionMatcher.IsSpawnable("964E50D3F75B1144"));
        Assert.Equal(0x964E50D3F75B1144UL, FactionMatcher.SpawnKey("964E50D3F75B1144"));
        Assert.Equal(0x964E50D3F75B1144UL, FactionMatcher.SpawnKey("0x964E50D3F75B1144"));
        Assert.Equal(ModelKey.Of("ie_gange_m_00"), FactionMatcher.SpawnKey("ie_gange_m_00"));
        Assert.Null(Gta6Config.ParseWholeKey("00000000F75B1144"));
        Assert.Null(Gta6Config.ParseWholeKey("F75B1144"));
    }
}

public class ClockReaderTests
{
    [Fact]
    public void Mod_days_follow_game_time()
    {
        var clock = new ClockReader(480);
        var s = new WorldSnapshot { Flags = PlayerFlags.HasDate, Year = 2020, Month = 0, DayOfMonth = 1, Hour = 7, Minute = 59 };
        int start = clock.Read(s).Day;
        Assert.True(start > 0);
        Assert.False(clock.SessionOnly);
        s.Hour = 8;
        s.Minute = 0;
        Assert.Equal(start + 1, clock.Read(s).Day);
        s.DayOfMonth = 2;
        s.Hour = 0;
        Assert.Equal(start + 3, clock.Read(s).Day);
        Assert.Equal(0, clock.Read(s).MinuteOfDay);
    }

    [Fact]
    public void A_game_year_before_2020_still_moves_the_calendar()
    {
        // First games in GTA 6: the calendar stayed at day 0 because the game's year came before the old epoch.
        var clock = new ClockReader(10);
        var s = new WorldSnapshot { Flags = PlayerFlags.HasDate, Year = 2011, Month = 4, DayOfMonth = 12, Hour = 22, Minute = 0 };
        int start = clock.Read(s).Day;
        s.Minute = 30;
        Assert.Equal(start + 3, clock.Read(s).Day);
        Assert.False(clock.SessionOnly);
    }

    [Fact]
    public void A_year_too_old_to_be_a_date_falls_back_to_the_session_count()
    {
        var clock = new ClockReader(10);
        var s = new WorldSnapshot { Flags = PlayerFlags.HasDate, Year = 1, Month = 0, DayOfMonth = 1, Hour = 10, Minute = 0 };
        Assert.Equal(0, clock.Read(s).Day);
        s.Minute = 25;
        Assert.Equal(2, clock.Read(s).Day);
        Assert.True(clock.SessionOnly);
        Assert.Contains("year too early", ClockReader.Describe(s));
    }

    [Fact]
    public void Without_a_date_the_session_counts_minutes()
    {
        var clock = new ClockReader(10);
        var s = new WorldSnapshot { Hour = 23, Minute = 55 };
        Assert.Equal(0, clock.Read(s).Day);
        s.Hour = 0;
        s.Minute = 10;
        Assert.Equal(1, clock.Read(s).Day);
        Assert.True(clock.SessionOnly);
    }

    [Fact]
    public void A_transient_snapshot_without_date_keeps_the_last_valid_day()
    {
        var clock = new ClockReader(480);
        var dated = new WorldSnapshot { Flags = PlayerFlags.HasDate, Year = 2020, Month = 0, DayOfMonth = 1, Hour = 12, Minute = 0 };
        int day = clock.Read(dated).Day;
        Assert.True(day > 0);

        var glitch = new WorldSnapshot { Flags = PlayerFlags.None, Hour = 12, Minute = 1 };
        Assert.Equal(day, clock.Read(glitch).Day);
        Assert.False(clock.SessionOnly);
    }
}

public class EventTrackerTests
{
    [Fact]
    public void Stars_turning_red_is_an_escape_unless_the_player_went_down()
    {
        var rig = new Rig();
        rig.Step();
        rig.Host.Wanted = 3;
        rig.Step();
        rig.Host.Wanted = 0;
        WantedLevelChanged escape = rig.Step().OfType<WantedLevelChanged>().Single();
        Assert.True(escape.Escaped);
        Assert.Equal(3, escape.PeakLevel);

        rig.Host.Wanted = 4;
        rig.Step();
        rig.Host.Flags |= PlayerFlags.Dead;
        GameEvent[] death = rig.Step();
        Assert.Single(death.OfType<PlayerDied>());
        rig.Host.Wanted = 0;
        WantedLevelChanged after = rig.Step().OfType<WantedLevelChanged>().Single();
        Assert.False(after.Escaped);
    }

    [Fact]
    public void A_fight_ends_after_a_quiet_spell_with_each_outcome()
    {
        var rig = new Rig();
        rig.Step();
        PedSnapshot wounded = rig.Host.AddPed(1, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Armed);
        PedSnapshot victim = rig.Host.AddPed(2, new Vec3(12, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        PedSnapshot runner = rig.Host.AddPed(3, new Vec3(14, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        rig.Step();
        Assert.True(rig.Tracker.InFight);

        wounded.Health = 0.4f;
        wounded.Flags = PedFlags.Alive;
        victim.Flags = PedFlags.None;
        victim.Killer = WorldSnapshot.PlayerKiller;
        runner.Position = new Vec3(200, 0, 0);
        runner.Flags = PedFlags.Alive | PedFlags.Fleeing;
        rig.Step();

        GameEvent[] events = Array.Empty<GameEvent>();
        for (int i = 0; i < 60 && !events.OfType<CombatResolved>().Any(); i++)
        {
            events = rig.Step();
        }

        CombatResolved fight = events.OfType<CombatResolved>().Single();
        Assert.False(fight.PlayerDied);
        Assert.Equal(CombatOutcome.Alive, fight.Participants.Single(p => p.Ped.Value == 1).Outcome);
        Assert.Equal(0.4f, fight.Participants.Single(p => p.Ped.Value == 1).HealthRatio, 3);
        Assert.Equal(CombatOutcome.Dead, fight.Participants.Single(p => p.Ped.Value == 2).Outcome);
        Assert.Equal(CombatOutcome.Fled, fight.Participants.Single(p => p.Ped.Value == 3).Outcome);
        Assert.Equal("saltwater_kings", rig.Bridge.Inspect(new PedHandle(1))!.FactionId);
        Assert.False(rig.Tracker.InFight);
    }

    [Fact]
    public void A_game_ped_knocked_down_ends_the_fight_alive_even_flagged_in_combat()
    {
        // As recorded in game (16/12): GTA 6 leaves a knocked-down gang member "in combat" and bleeding, 10 m away.
        var rig = new Rig();
        rig.Step();
        PedSnapshot enemy = rig.Host.AddPed(1, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Mission);
        rig.Step();
        Assert.True(rig.Tracker.InFight);

        enemy.Flags = PedFlags.Alive | PedFlags.InCombat | PedFlags.Fleeing | PedFlags.Damaged | PedFlags.Mission;
        var events = new System.Collections.Generic.List<GameEvent>();
        for (int i = 0; i < 80; i++)
        {
            enemy.Health = Math.Max(0.01f, 0.1f - (i * 0.002f));
            enemy.Position = new Vec3(10f + (i % 3) * 0.1f, 0, i < 40 ? 0f : -0.8f);
            events.AddRange(rig.Step());
        }

        CombatResolved fight = events.OfType<CombatResolved>().Single();
        Assert.Equal(CombatOutcome.Alive, fight.Participants.Single().Outcome);
        Assert.True(fight.Participants.Single().HealthRatio < 0.1f);
        Assert.False(rig.Tracker.InFight);

        // Still down and still "in combat": no second fight with the same ped.
        for (int i = 0; i < 80; i++)
        {
            Assert.Empty(rig.Step().OfType<CombatResolved>());
        }

        Assert.False(rig.Tracker.InFight);

        // Up and walking off: it can fight again.
        enemy.Position = new Vec3(20, 0, 0);
        enemy.Health = 0.5f;
        rig.Step();
        Assert.True(rig.Tracker.InFight);
    }

    [Fact]
    public void A_mod_ped_on_the_ground_keeps_the_fight_open()
    {
        var rig = new Rig();
        rig.Step();
        PedSnapshot rival = rig.Host.AddPed(1, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat | PedFlags.Mod);
        rival.Health = 0.05f;
        for (int i = 0; i < 120; i++)
        {
            Assert.Empty(rig.Step().OfType<CombatResolved>());
        }

        Assert.True(rig.Tracker.InFight);
    }

    [Fact]
    public void Death_in_a_fight_names_the_killer_first()
    {
        var rig = new Rig();
        rig.Step();
        rig.Host.AddPed(7, new Vec3(5, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        rig.Step();
        rig.Host.Flags |= PlayerFlags.Dead;
        rig.Host.Killer = 7;
        GameEvent[] events = rig.Step();

        Assert.IsType<CombatResolved>(events[0]);
        var fight = (CombatResolved)events[0];
        Assert.True(fight.PlayerDied);
        Assert.Equal(7, fight.Killer.Value);
        Assert.Equal(7, events.OfType<PlayerDied>().Single().Responsible.Value);
    }

    [Fact]
    public void Player_death_does_not_open_a_phantom_fight_and_one_shot_kill_respects_mask()
    {
        var rig = new Rig();
        rig.Step();
        rig.Host.Kits.Add(0xCB02BF1C);
        rig.Step();
        Assert.True(rig.Bridge.IsPlayerMasked);

        // One-shot kill with no prior fight while masked.
        rig.Host.Flags |= PlayerFlags.Dead;
        rig.Host.Killer = 7;
        rig.Host.AddPed(7, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        GameEvent[] death = rig.Step();
        CombatResolved fight = death.OfType<CombatResolved>().Single();
        Assert.True(fight.PlayerDied);
        Assert.True(fight.PlayerWasMasked);
        Assert.False(rig.Tracker.InFight);

        // Still dead with enemy still in combat: no phantom fight starts.
        for (int i = 0; i < 5; i++)
        {
            Assert.Empty(rig.Step().OfType<CombatResolved>());
            Assert.False(rig.Tracker.InFight);
        }
    }

    [Fact]
    public void Reset_fight_clears_an_active_fight_on_game_load()
    {
        var rig = new Rig();
        rig.Step();
        rig.Host.AddPed(1, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.InCombat);
        rig.Step();
        Assert.True(rig.Tracker.InFight);

        rig.Bridge.Push(new GameLoaded { SlotKey = "SARC0001" });
        Assert.False(rig.Tracker.InFight);
    }

    [Fact]
    public void Story_content_mask_and_character_are_read()
    {
        var rig = new Rig();
        rig.Step();
        rig.Host.Flags |= PlayerFlags.ScriptedCamera;
        Assert.True(rig.Step().OfType<StoryContentChanged>().Single().Active);
        rig.Host.Flags &= ~PlayerFlags.ScriptedCamera;
        Assert.Empty(rig.Step(1000).OfType<StoryContentChanged>());
        Assert.False(rig.Step(3000).OfType<StoryContentChanged>().Single().Active);

        rig.Host.Scripts.Add(0xEF4199F8);
        rig.Step();
        Assert.True(rig.Bridge.IsStoryContentActive);
        rig.Host.Scripts.Clear();

        rig.Host.Kits.Add(0xCB02BF1C);
        rig.Step();
        Assert.True(rig.Bridge.IsPlayerMasked);

        Assert.Equal(ProtagonistSlot.P1, rig.Bridge.ActiveCharacter);
        rig.Host.PlayerModel = 0x22222222;
        Assert.Equal(ProtagonistSlot.P2, rig.Step().OfType<CharacterSwitched>().Single().NewCharacter);
    }
}

public class BridgeTests
{
    [Fact]
    public void Spawn_uses_the_faction_model_and_the_ped_is_known_at_once()
    {
        var rig = new Rig();
        rig.Step();
        SpawnedSquad? squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", EscortCount = 2, Position = new Vec3(90, 0, 0), FleeHealthRatio = 0.3 });

        Assert.NotNull(squad);
        Assert.Equal(2, squad!.Escort.Count);
        Assert.All(rig.Host.Of(CommandKind.Spawn), c => Assert.Equal(ModelKey.Of("ie_gange_m_00"), c.Model));
        PedInfo? info = rig.Bridge.Inspect(squad.Rival);
        Assert.NotNull(info);
        Assert.Equal("saltwater_kings", info!.FactionId);
        Assert.Equal("ie_gange_m_00", info.ModelKey);
        Assert.Equal(3, rig.Bridge.ModPedCount);
    }

    [Fact]
    public void A_rival_comes_back_with_the_model_he_was_born_with()
    {
        var rig = new Rig();
        rig.Step();

        // Born before names were known: only the short key of cmp_kdock_m_00 was saved.
        var appearance = new Appearance { ModelKey = "F3F8DDFF", Seed = 3 };
        SpawnedSquad? squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", EscortCount = 1, Position = new Vec3(90, 0, 0), RivalAppearance = appearance });

        Assert.NotNull(squad);
        HostCommand[] spawns = rig.Host.Of(CommandKind.Spawn).ToArray();
        Assert.Equal(ModelKey.Of("cmp_kdock_m_00"), spawns[0].Model);
        Assert.Equal(ModelKey.Of("ie_gange_m_00"), spawns[1].Model);
        Assert.Equal("cmp_kdock_m_00", rig.Bridge.Inspect(squad!.Rival)!.ModelKey);
    }

    [Fact]
    public void A_passer_by_of_unknown_name_is_known_by_his_whole_model_key()
    {
        var rig = new Rig();
        PedSnapshot passerBy = rig.Host.AddPed(1, new Vec3(10, 0, 0), model: 0xF75B1144, flags: PedFlags.Alive | PedFlags.InCombat);
        passerBy.ModelKey = 0x964E50D3F75B1144;
        rig.Step();

        Assert.Equal("964E50D3F75B1144", rig.Bridge.Inspect(new PedHandle(1))!.ModelKey);
    }

    [Fact]
    public void A_rival_born_from_a_passer_by_of_unknown_name_comes_back_with_that_model()
    {
        var rig = new Rig();
        rig.Step();
        var appearance = new Appearance { ModelKey = "964E50D3F75B1144", Seed = 3 };
        SpawnedSquad? squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", Position = new Vec3(90, 0, 0), RivalAppearance = appearance });

        Assert.NotNull(squad);
        Assert.Equal(0x964E50D3F75B1144UL, rig.Host.Of(CommandKind.Spawn).Single().Model);
        Assert.Equal("964E50D3F75B1144", rig.Bridge.Inspect(squad!.Rival)!.ModelKey);
        Assert.DoesNotContain(rig.Host.Logs, l => l.Contains("birth model unknown"));
    }

    [Fact]
    public void An_unknown_birth_model_falls_back_to_the_faction_model()
    {
        var rig = new Rig();
        rig.Step();
        var appearance = new Appearance { ModelKey = "84676162" };
        Assert.NotNull(rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", Position = new Vec3(90, 0, 0), RivalAppearance = appearance }));

        Assert.Equal(ModelKey.Of("ie_gange_m_00"), rig.Host.Of(CommandKind.Spawn).Single().Model);
        Assert.Contains(rig.Host.Logs, l => l.Contains("rival's birth model unknown (84676162)"));
    }

    [Fact]
    public void No_spawn_model_refuses_the_squad()
    {
        var rig = new Rig();
        rig.Step();
        Assert.Null(rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "law", Position = new Vec3(90, 0, 0) }));
        Assert.Empty(rig.Host.Of(CommandKind.Spawn));
    }

    [Fact]
    public void A_living_ped_is_deleted_only_off_screen_and_far_a_corpse_at_once()
    {
        var rig = new Rig();
        rig.Step();
        SpawnedSquad squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", EscortCount = 1, Position = new Vec3(30, 0, 0) })!;
        rig.Step();
        long rival = squad.Rival.Value;
        long guard = squad.Escort[0].Value;

        rig.Host.Peds[guard].Flags = PedFlags.Mod;
        rig.Step();
        rig.Bridge.Despawn(squad.Rival, onlyWhenOffscreen: false);
        rig.Bridge.Despawn(squad.Escort[0], onlyWhenOffscreen: true);
        rig.Step();
        Assert.Contains(rig.Host.Of(CommandKind.Release), c => c.Ped == rival);
        Assert.DoesNotContain(rig.Host.Of(CommandKind.Release), c => c.Ped == guard);
        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == guard);
        Assert.DoesNotContain(rig.Host.Of(CommandKind.Delete), c => c.Ped == rival);

        rig.Host.Peds[rival].Flags = PedFlags.Alive | PedFlags.Mod;
        rig.Step();
        Assert.DoesNotContain(rig.Host.Of(CommandKind.Delete), c => c.Ped == rival);

        rig.Host.Peds[rival].Position = new Vec3(150, 0, 0);
        rig.Step();
        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == rival);
        rig.Step();
        Assert.Equal(0, rig.Bridge.ModPedCount);
    }

    [Fact]
    public void A_wounded_mod_ped_flees_below_its_threshold()
    {
        var rig = new Rig();
        rig.Step();
        SpawnedSquad squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", Position = new Vec3(30, 0, 0), FleeHealthRatio = 0.3 })!;
        rig.Step();
        rig.Host.Peds[squad.Rival.Value].Health = 0.25f;
        rig.Step();
        rig.Step();
        Assert.Single(rig.Host.Of(CommandKind.Flee));
    }

    [Fact]
    public void A_mod_ped_dying_is_reported()
    {
        var rig = new Rig();
        rig.Step();
        SpawnedSquad squad = rig.Bridge.SpawnSquad(new SquadRequest { RivalId = 1, FactionId = "saltwater_kings", Position = new Vec3(30, 0, 0) })!;
        rig.Step();
        rig.Host.Peds[squad.Rival.Value].Flags = PedFlags.Mod;
        rig.Host.Peds[squad.Rival.Value].Killer = WorldSnapshot.PlayerKiller;
        PedDied death = rig.Step().OfType<PedDied>().Single();
        Assert.Equal(squad.Rival, death.Ped);
    }
}

public class SaveSlotWatcherTests
{
    [Fact]
    public void A_slot_folder_that_changes_is_a_save()
    {
        string root = Path.Combine(Path.GetTempPath(), "vendetta-saves-" + Guid.NewGuid().ToString("N"));
        try
        {
            string slot3 = Path.Combine(root, "0009", "guid", "SARC0003~f3a9b3e1a0576ae3", "v1");
            string slot15 = Path.Combine(root, "0009", "guid", "SARC0015~aaaa", "v1");
            Directory.CreateDirectory(slot3);
            Directory.CreateDirectory(slot15);
            File.WriteAllText(Path.Combine(slot3, "data"), "a");
            File.WriteAllText(Path.Combine(slot15, "data"), "b");
            File.SetLastWriteTimeUtc(Path.Combine(slot3, "data"), DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(Path.Combine(slot15, "data"), DateTime.UtcNow.AddMinutes(-5));
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
            {
                Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow.AddMinutes(-20));
            }

            var watcher = new SaveSlotWatcher(root);
            Assert.Empty(watcher.Poll());
            Assert.Equal("SARC0015", watcher.NewestSlot);

            File.SetLastWriteTimeUtc(Path.Combine(slot3, "data"), DateTime.UtcNow);
            Assert.Equal(new[] { "SARC0003" }, watcher.Poll());
            Assert.Equal("SARC0003", watcher.NewestSlot);
            Assert.Empty(watcher.Poll());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void No_folder_means_no_slots()
    {
        var watcher = new SaveSlotWatcher(string.Empty);
        Assert.False(watcher.Enabled);
        Assert.Empty(watcher.Poll());
        Assert.Null(watcher.NewestSlot);
    }
}

public class TextsTests
{
    [Fact]
    public void Notifications_cards_status_and_gates_are_localized_in_french_and_english()
    {
        var card = new RivalCard
        {
            RivalId = 1,
            Name = "Abel Duarte",
            RankName = "Boss",
            FactionName = "Saltwater Kings",
            ContextKind = MemoryKind.WoundedBy,
            ContextDaysAgo = 3,
            KnownTraits = { "Grudging" },
            Scars = { ScarCause.Burn, ScarCause.Bullet },
        };

        string frCard = Texts.IntroCard(card, "fr");
        string enCard = Texts.IntroCard(card, "en");
        Assert.Contains("Tu l'as blessé il y a 3 jours.", frCard);
        Assert.Contains("Cicatrices : brûlure, balle", frCard);
        Assert.Contains("You wounded him 3 days ago.", enCard);
        Assert.Contains("Scars: burn, bullet", enCard);

        Assert.Equal("Vendetta prêt (emplacement SARC0001, 1 rival)", Texts.Ready("SARC0001", 1, "fr"));
        Assert.Equal("Vendetta ready (slot SARC0001, 1 rival)", Texts.Ready("SARC0001", 1, "en"));
        Assert.Equal("Vendetta ready (slot SARC0001, 2 rivals)", Texts.Ready("SARC0001", 2, "en"));

        var rival = new Rival { Id = 1, Name = new RivalName { First = "Abel", Nickname = "Salt", Last = "Duarte" } };
        foreach (Vendetta.Core.Genesis.GenesisPath path in new[]
                 {
                     Vendetta.Core.Genesis.GenesisPath.WoundedSurvivor,
                     Vendetta.Core.Genesis.GenesisPath.PlayerKiller,
                     Vendetta.Core.Genesis.GenesisPath.PoliceEscape,
                 })
        {
            var created = new Vendetta.Core.Engine.RivalCreated(new Vendetta.Core.Genesis.GenesisResult(rival, path));
            Assert.NotNull(Texts.RivalCreated(created, "Saltwater Kings", "fr"));
            Assert.NotNull(Texts.RivalCreated(created, "Saltwater Kings", "en"));
        }

        foreach (Vendetta.Core.Encounters.EncounterOutcome outcome in new[]
                 {
                     Vendetta.Core.Encounters.EncounterOutcome.RivalKilled,
                     Vendetta.Core.Encounters.EncounterOutcome.RivalCheatedDeath,
                     Vendetta.Core.Encounters.EncounterOutcome.RivalSurvived,
                     Vendetta.Core.Encounters.EncounterOutcome.RivalFled,
                     Vendetta.Core.Encounters.EncounterOutcome.RivalKilledPlayer,
                     Vendetta.Core.Encounters.EncounterOutcome.RivalArrestedPlayer,
                     Vendetta.Core.Encounters.EncounterOutcome.PlayerEscaped,
                     Vendetta.Core.Encounters.EncounterOutcome.PlayerFled,
                 })
        {
            var report = new Vendetta.Core.Encounters.EncounterReport { Outcome = outcome };
            Assert.NotNull(Texts.EncounterEnded(report, "Abel Duarte", "fr"));
            Assert.NotNull(Texts.EncounterEnded(report, "Abel Duarte", "en"));
        }

        foreach (Vendetta.Core.Engine.NoticeKind kind in Enum.GetValues(typeof(Vendetta.Core.Engine.NoticeKind)))
        {
            var notice = new Vendetta.Core.Engine.PersistenceNotice(kind, "msg");
            string? fr = Texts.Notice(notice, "SARC0001", "fr");
            string? en = Texts.Notice(notice, "SARC0001", "en");
            Assert.NotNull(fr);
            Assert.NotNull(en);
            Assert.DoesNotContain("shvi.log", fr);
            Assert.DoesNotContain("shvi.log", en);
        }

        string enStatus = Texts.Status(2, 1, 5, null, Vendetta.Core.Encounters.DirectorGate.Cooldown, true, true, ProtagonistSlot.P1, "en");
        Assert.Equal("Vendetta: 2 rivals (1 ready), day 5, next encounter: cooldown, story active, masked, P1", enStatus);
        Assert.Contains("next encounter: cooldown", enStatus);
        Assert.Contains("pas encore évaluée", Texts.Gate(null, "fr"));
        Assert.Contains("not evaluated yet", Texts.Gate(null, "en"));
        Assert.Equal("désactivées", Texts.Gate(Vendetta.Core.Encounters.DirectorGate.Disabled, "fr"));
        Assert.Equal("disabled", Texts.Gate(Vendetta.Core.Encounters.DirectorGate.Disabled, "en"));
        Assert.Equal("rencontre en cours", Texts.Gate(Vendetta.Core.Encounters.DirectorGate.Busy, "fr"));
        Assert.Equal("encounter active", Texts.Gate(Vendetta.Core.Encounters.DirectorGate.Busy, "en"));
        Assert.Contains("see log", Texts.StartupFailed("en"));
        Assert.Contains("voir le journal", Texts.StartupFailed("fr"));
        Assert.Contains("see log", Texts.StoppedAfterErrors("en"));
        Assert.Contains("voir le journal", Texts.StoppedAfterErrors("fr"));
        Assert.Equal("your rival", Texts.FallbackRivalName("en"));
        Assert.Equal("ton rival", Texts.FallbackRivalName("fr"));
    }
}

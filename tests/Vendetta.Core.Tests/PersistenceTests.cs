using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;
using Vendetta.Core.World;
using Xunit;

namespace Vendetta.Core.Tests;

public sealed class PersistenceTests : IDisposable
{
    private const string Kings = "saltwater_kings";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vendetta-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static GameData Data => TestData.Load();

    private static BalanceSettings Balance => TestData.Load().Balance.Resolve();

    /// <summary>A playthrough with history: bosses, three soldiers and a few fights.</summary>
    private static VendettaEngine PlayedEngine(ulong seed, double hours = 3)
    {
        VendettaEngine engine = VendettaEngine.NewGame(Data, Balance, seed, 0);
        for (int i = 0; i < 3; i++)
        {
            TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 0, 90, -10);
        }

        Drive(engine, new FakeGameBridge { Day = 0 }, 0, (long)(hours * 3_600_000));
        engine.Shutdown(new FakeGameBridge { Day = engine.State.CurrentDay });
        return engine;
    }

    /// <summary>Same script as the engine tests: the player beats every rival two minutes in.</summary>
    private static void Drive(VendettaEngine engine, FakeGameBridge bridge, long from, long to)
    {
        long startedAt = from;
        for (long t = from; t < to; t += 10_000)
        {
            bridge.RealMilliseconds = t;
            bridge.Day = (int)(t / (48 * 60_000));
            if (engine.Director.Current != null && t - startedAt >= 120_000)
            {
                bridge.Push(new CombatResolved
                {
                    Protagonist = ProtagonistSlot.P1,
                    Participants = new List<CombatParticipant>
                    {
                        new CombatParticipant { Ped = engine.Director.Current.RivalPed, Outcome = CombatOutcome.Fled, HealthRatio = 0.3f, WorstDamage = DamageCause.Blade },
                    },
                });
            }

            engine.Update(bridge);
            if (engine.DrainOutbox().OfType<EncounterStarted>().Any())
            {
                startedAt = t;
            }
        }
    }

    private static SaveFile FileFor(VendettaEngine engine) => new SaveFile
    {
        ModVersion = "test",
        GameId = "gta6",
        SlotKey = "slot1",
        GameDay = engine.State.CurrentDay,
        World = engine.CaptureState(),
    };

    [Fact]
    public void Save_load_save_gives_the_same_text()
    {
        var serializer = new SaveSerializer();
        VendettaEngine engine = PlayedEngine(1234UL);
        Assert.Contains(engine.State.Rivals, r => r.Memory.Count > 1);

        string first = serializer.Serialize(FileFor(engine));
        LoadResult loaded = serializer.Deserialize(first);
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        string second = serializer.Serialize(loaded.File!);

        Assert.Equal(first, second);
    }

    [Fact]
    public void A_loaded_world_keeps_its_random_streams()
    {
        var serializer = new SaveSerializer();
        VendettaEngine engine = PlayedEngine(987654321987654321UL, hours: 1);
        string json = serializer.Serialize(FileFor(engine));

        var restored = new VendettaEngine(Data, Balance, serializer.Deserialize(json).File!.World);

        Assert.Equal(
            Newtonsoft.Json.JsonConvert.SerializeObject(engine.Rng.Capture()),
            Newtonsoft.Json.JsonConvert.SerializeObject(restored.Rng.Capture()));
        Assert.Equal(engine.State.MasterSeed, restored.State.MasterSeed);
    }

    [Fact]
    public void Two_loads_of_one_save_play_out_the_same()
    {
        var serializer = new SaveSerializer();
        string json = serializer.Serialize(FileFor(PlayedEngine(42UL, hours: 2)));

        string Continue()
        {
            var engine = new VendettaEngine(Data, Balance, serializer.Deserialize(json).File!.World);
            Drive(engine, new FakeGameBridge(), 2 * 3_600_000, 5 * 3_600_000);
            return serializer.Serialize(FileFor(engine));
        }

        Assert.Equal(Continue(), Continue());
    }

    [Fact]
    public void A_full_world_stays_well_under_one_megabyte()
    {
        VendettaEngine engine = VendettaEngine.NewGame(Data, Balance, 5UL, 0);
        while (engine.Registry.LivingCount < engine.Balance.MaxActiveRivals)
        {
            Rival rival = TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 0, 50, 0);
            for (int day = 0; day < 40; day++)
            {
                rival.AddMemory(new MemoryEntry { Day = day, Kind = (MemoryKind)(day % 9), Protagonist = ProtagonistSlot.P1, Zone = "vice_city", Detail = "pistol", Weight = 1 + (day % 5) }, engine.Balance.MaxMemoryEntries);
            }
        }

        string json = new SaveSerializer().Serialize(FileFor(engine));

        Assert.True(json.Length < 1_000_000, "save is " + json.Length + " characters");
        Assert.All(engine.State.Rivals, r => Assert.True(r.Memory.Count <= engine.Balance.MaxMemoryEntries));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"format\": \"something-else\", \"schemaVersion\": 1}")]
    [InlineData("{\"format\": \"vendetta-save\"}")]
    public void Damaged_files_are_reported_as_corrupt(string json)
    {
        Assert.Equal(LoadStatus.Corrupt, new SaveSerializer().Deserialize(json).Status);
    }

    [Fact]
    public void Null_world_sections_and_huge_schema_versions_are_rejected_as_corrupt()
    {
        var serializer = new SaveSerializer();
        JObject root = JObject.Parse(serializer.Serialize(FileFor(PlayedEngine(3UL, hours: 0.5))));
        root["world"]!["factions"] = null;
        Assert.Equal(LoadStatus.Corrupt, serializer.Deserialize(root.ToString()).Status);

        JObject huge = JObject.Parse(serializer.Serialize(FileFor(PlayedEngine(3UL, hours: 0.5))));
        huge["schemaVersion"] = 9999999999999999999L;
        Assert.Equal(LoadStatus.Corrupt, serializer.Deserialize(huge.ToString()).Status);
        Assert.Null(SaveSerializer.PeekVersion(huge.ToString()));
    }

    [Fact]
    public void Save_round_trip_is_identical_under_french_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var serializer = new SaveSerializer();
            VendettaEngine engine = PlayedEngine(1234UL);
            string first = serializer.Serialize(FileFor(engine));
            LoadResult loaded = serializer.Deserialize(first);
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            Assert.Equal(first, serializer.Serialize(loaded.File!));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Duplicate_rival_ids_are_reported_as_corrupt()
    {
        var serializer = new SaveSerializer();
        JObject root = JObject.Parse(serializer.Serialize(FileFor(PlayedEngine(3UL, hours: 0.5))));
        var rivals = (JArray)root["world"]!["rivals"]!;
        rivals.Add(rivals[0].DeepClone());

        Assert.Equal(LoadStatus.Corrupt, serializer.Deserialize(root.ToString()).Status);
    }

    [Fact]
    public void A_save_from_a_newer_version_is_never_loaded()
    {
        JObject root = JObject.Parse(new SaveSerializer().Serialize(FileFor(PlayedEngine(3UL, hours: 0.5))));
        root["schemaVersion"] = SaveFile.CurrentSchemaVersion + 1;

        LoadResult result = new SaveSerializer().Deserialize(root.ToString());

        Assert.Equal(LoadStatus.FutureVersion, result.Status);
        Assert.Null(result.File);
    }

    [Fact]
    public void Older_schemas_are_migrated_step_by_step()
    {
        string v1 = new SaveSerializer().Serialize(FileFor(PlayedEngine(3UL, hours: 0.5)));
        var migrations = new Dictionary<int, Action<JObject>>
        {
            [1] = root => root["gameId"] = "migrated-to-2",
            [2] = root => root["modVersion"] = "migrated-to-3",
        };

        LoadResult result = new SaveSerializer(migrations, 3).Deserialize(v1);

        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal(1, result.FileVersion);
        Assert.Equal("migrated-to-2", result.File!.GameId);
        Assert.Equal("migrated-to-3", result.File.ModVersion);
        Assert.Equal(3, result.File.SchemaVersion);
        Assert.Equal(3, result.File.World.SchemaVersion);
    }

    [Fact]
    public void A_missing_migration_is_an_error_not_a_guess()
    {
        string v1 = new SaveSerializer().Serialize(FileFor(PlayedEngine(3UL, hours: 0.5)));

        LoadResult result = new SaveSerializer(new Dictionary<int, Action<JObject>>(), 2).Deserialize(v1);

        Assert.Equal(LoadStatus.Corrupt, result.Status);
    }

    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("  ", "default")]
    [InlineData("SGTA60001", "SGTA60001")]
    [InlineData("../../evil", "______evil")]
    [InlineData("slot 3", "slot_3")]
    [InlineData("///", "default")]
    [InlineData("CON", "_CON")]
    [InlineData("nul", "_nul")]
    public void Slot_keys_become_safe_file_names(string? slot, string expected)
    {
        Assert.Equal(expected, SaveStore.SanitizeSlot(slot));
    }

    [Fact]
    public void Writes_keep_three_backups_newest_first()
    {
        var store = new SaveStore(_folder);
        for (int i = 1; i <= 5; i++)
        {
            store.Write("slot1", "{\"n\": " + i + "}");
        }

        Assert.Equal("{\"n\": 5}", File.ReadAllText(store.PathFor("slot1")));
        Assert.Equal("{\"n\": 4}", File.ReadAllText(store.BackupPath("slot1", 1)));
        Assert.Equal("{\"n\": 3}", File.ReadAllText(store.BackupPath("slot1", 2)));
        Assert.Equal("{\"n\": 2}", File.ReadAllText(store.BackupPath("slot1", 3)));
        Assert.False(File.Exists(store.BackupPath("slot1", 4)));
        Assert.False(File.Exists(store.PathFor("slot1") + ".tmp"));
    }

    [Fact]
    public void A_damaged_save_is_set_aside_and_the_newest_backup_is_used()
    {
        var store = new SaveStore(_folder);
        var serializer = new SaveSerializer();
        VendettaEngine engine = PlayedEngine(8UL, hours: 0.5);
        store.Write("slot1", serializer.Serialize(FileFor(engine)));
        store.Write("slot1", "{ truncated");

        StoreLoadResult result = store.Load("slot1", serializer);

        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal(LoadSource.Backup, result.Source);
        Assert.Equal(1, result.BackupIndex);
        Assert.Equal(engine.State.Rivals.Count, result.File!.World.Rivals.Count);
        Assert.True(File.Exists(store.CorruptPath("slot1")));
        Assert.False(File.Exists(store.PathFor("slot1")));
        Assert.Equal(2, result.Warnings.Count);
    }

    [Fact]
    public void No_file_means_missing()
    {
        StoreLoadResult result = new SaveStore(_folder).Load("nothing", new SaveSerializer());

        Assert.Equal(LoadStatus.Missing, result.Status);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void The_background_writer_finishes_before_shutdown()
    {
        var store = new SaveStore(_folder);
        var writer = new BackgroundSaveWriter(store);
        for (int i = 0; i < 10; i++)
        {
            writer.Enqueue("slot1", "{\"schemaVersion\": 1, \"n\": " + i + "}");
        }

        Assert.True(writer.Flush(TimeSpan.FromSeconds(10)));
        Assert.Equal(10, writer.Written);
        Assert.Contains("\"n\": 9", File.ReadAllText(store.PathFor("slot1")));
        Assert.Empty(writer.DrainErrors());
    }

    [Fact]
    public void The_writer_never_overwrites_a_newer_save()
    {
        var store = new SaveStore(_folder);
        store.Write("slot1", "{\"schemaVersion\": 99}");
        var writer = new BackgroundSaveWriter(store) { Synchronous = true };

        writer.Enqueue("slot1", "{\"schemaVersion\": 1}");

        Assert.Equal("{\"schemaVersion\": 99}", File.ReadAllText(store.PathFor("slot1")));
        Assert.Single(writer.DrainErrors());
    }

    private VendettaHost NewHost(ulong seed = 77UL)
    {
        var host = new VendettaHost(Data, Balance, new SaveStore(_folder), "gta6", () => seed);
        host.Writer.Synchronous = true;
        return host;
    }

    [Fact]
    public void A_slot_without_a_save_starts_a_new_story()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 3 };

        host.Start(bridge, "slot1");
        IReadOnlyList<EngineEvent> events = host.DrainOutbox();

        Assert.Equal(Data.Gangs.Count(), events.OfType<RivalCreated>().Count());
        Assert.Contains(events.OfType<PersistenceNotice>(), n => n.Kind == NoticeKind.NewPlaythrough);
        Assert.Equal("slot1", host.SlotKey);
        Assert.Equal(77UL, host.Engine!.State.MasterSeed);
    }

    [Fact]
    public void The_game_saving_writes_the_slot_and_loading_brings_it_back()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 3 };
        host.Start(bridge, "slot1");
        VendettaEngine engine = host.Engine!;
        TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 25, 60, 0);

        bridge.Push(new GameSaved { SlotKey = "slot1" });
        host.Update(bridge);
        Assert.True(File.Exists(new SaveStore(_folder).PathFor("slot1")));

        VendettaHost other = NewHost(seed: 1UL);
        other.Start(new FakeGameBridge { Day = 3 }, "slot1");
        VendettaEngine loaded = other.Engine!;

        Assert.Equal(77UL, loaded.State.MasterSeed);
        Assert.Equal(engine.State.Rivals.Select(r => r.Name.Key), loaded.State.Rivals.Select(r => r.Name.Key));
        Assert.Contains(loaded.State.Rivals, r => r.Renown == 25);
        Assert.DoesNotContain(other.DrainOutbox(), e => e is RivalCreated);
    }

    [Fact]
    public void Loading_another_slot_swaps_the_world()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 3 };
        host.Start(bridge, "slot1");
        VendettaEngine engine = host.Engine!;
        int firstBoss = engine.State.Rivals.First().Id;
        TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 0, 60, 0);
        host.Save(bridge);

        bridge.Push(new GameLoaded { SlotKey = "slot2" });
        host.Update(bridge);
        Assert.Equal("slot2", host.SlotKey);
        Assert.Equal(Data.Gangs.Count(), host.Engine!.State.Rivals.Count);

        bridge.Push(new GameLoaded { SlotKey = "slot1" });
        host.Update(bridge);
        Assert.Equal("slot1", host.SlotKey);
        VendettaEngine back = host.Engine!;
        Assert.Equal(Data.Gangs.Count() + 1, back.State.Rivals.Count);
        Assert.Equal(firstBoss, back.State.Rivals.First().Id);
    }

    [Fact]
    public void A_calendar_jump_at_load_moves_the_mod_at_most_the_catch_up_days()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 0 };
        host.Start(bridge, "slot1");
        host.Update(bridge);
        host.Save(bridge);

        VendettaHost later = NewHost();
        var jumped = new FakeGameBridge { Day = 6289772 };
        later.Start(jumped, "slot1");
        later.Update(jumped);

        int catchUp = Balance.MaxCatchUpDays;
        Assert.Equal(catchUp - 6289772, later.DayOffset);
        Assert.Equal(catchUp, later.Engine!.State.CurrentDay);

        jumped.Day++;
        later.Update(jumped);
        Assert.Equal(catchUp + 1, later.Engine!.State.CurrentDay);

        later.Save(jumped);
        VendettaHost again = NewHost();
        again.Start(new FakeGameBridge { Day = 6289773 }, "slot1");
        Assert.Equal(catchUp - 6289772, again.DayOffset);
    }

    [Fact]
    public void An_older_game_save_never_turns_the_mod_calendar_back()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 20 };
        host.Start(bridge, "slot1");
        host.Update(bridge);
        Assert.Equal(20, host.Engine!.State.CurrentDay);
        host.Save(bridge);

        VendettaHost later = NewHost();
        var older = new FakeGameBridge { Day = 5 };
        later.Start(older, "slot1");
        later.Update(older);

        VendettaEngine laterEngine = later.Engine!;
        Assert.Equal(15, later.DayOffset);
        Assert.Equal(20, laterEngine.State.CurrentDay);
        Assert.Single(later.DrainOutbox().OfType<PersistenceNotice>(), n => n.Kind == NoticeKind.OlderGameSave);

        older.Day = 6;
        later.Update(older);
        Assert.Equal(21, laterEngine.State.CurrentDay);

        later.Save(older);
        VendettaHost again = NewHost();
        again.Start(new FakeGameBridge { Day = 6 }, "slot1");
        Assert.Equal(15, again.DayOffset);
        Assert.DoesNotContain(again.DrainOutbox().OfType<PersistenceNotice>(), n => n.Kind == NoticeKind.OlderGameSave);
    }

    [Fact]
    public void A_newer_save_is_left_untouched_by_the_host()
    {
        var store = new SaveStore(_folder);
        store.Write("slot1", "{\"format\": \"vendetta-save\", \"schemaVersion\": 99}");
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge();

        host.Start(bridge, "slot1");
        host.Save(bridge);

        Assert.Contains("99", File.ReadAllText(store.PathFor("slot1")));
        IReadOnlyList<EngineEvent> events = host.DrainOutbox();
        Assert.Contains(events.OfType<PersistenceNotice>(), n => n.Kind == NoticeKind.NewerSave);
        Assert.NotNull(host.Engine);
    }

    [Fact]
    public void Shutdown_clears_the_peds_and_waits_for_the_writes()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge();
        host.Start(bridge, "slot1");
        VendettaEngine engine = host.Engine!;
        TestRivals.Add(engine.Data, engine.Balance, engine.Registry, Kings, 1, 0, 60, 0);
        for (int i = 0; i < 100 && engine.Director.Current == null; i++)
        {
            bridge.AdvanceMinutes(0.5);
            host.Update(bridge);
        }

        Assert.NotEmpty(bridge.Peds);
        Assert.True(host.Shutdown(bridge, TimeSpan.FromSeconds(5)));
        Assert.Empty(bridge.Peds);
    }

    [Fact]
    public void Async_save_is_flushed_before_loading_the_same_slot()
    {
        var host = new VendettaHost(Data, Balance, new SaveStore(_folder), "gta6", () => 77UL);
        var bridge = new FakeGameBridge { Day = 3 };
        host.Start(bridge, "slot1");
        TestRivals.Add(host.Engine!.Data, host.Engine.Balance, host.Engine.Registry, Kings, 1, 42, 60, 0);
        int expectedCount = host.Engine.State.Rivals.Count;

        host.Save(bridge, "slot1");
        bridge.Push(new GameLoaded { SlotKey = "slot1" });
        host.Update(bridge);

        Assert.Equal(expectedCount, host.Engine!.State.Rivals.Count);
        Assert.Contains(host.Engine.State.Rivals, r => r.Renown == 42);
    }

    [Fact]
    public void Older_save_notice_uses_the_new_day_offset()
    {
        VendettaHost host = NewHost();
        var bridge = new FakeGameBridge { Day = 20 };
        host.Start(bridge, "slot1");
        host.Update(bridge);
        host.Save(bridge);

        VendettaHost later = NewHost();
        later.Start(new FakeGameBridge { Day = 5 }, "slot1");
        PersistenceNotice notice = later.DrainOutbox().OfType<PersistenceNotice>().Single(n => n.Kind == NoticeKind.OlderGameSave);

        Assert.Equal(15, later.DayOffset);
        Assert.Equal(20, notice.At.Day);
    }

    [Fact]
    public void Save_records_player_coordinates_and_round_trips_identically()
    {
        var store = new SaveStore(_folder);
        var host = new VendettaHost(Data, Balance, store, "gta6", () => 77UL);
        var bridge = new FakeGameBridge { Day = 12, MinuteOfDay = 510, PlayerPosition = new Vec3(123.5f, -456.25f, 18.75f) };
        host.Start(bridge, "SARC0001");
        host.Save(bridge, "SARC0001");
        Assert.True(host.Writer.Flush(TimeSpan.FromSeconds(5)));

        SaveFingerprint fp = Assert.Single(store.ListFingerprints());
        Assert.Equal("SARC0001", fp.SlotKey);
        Assert.Equal(12, fp.GameDay);
        Assert.Equal(510, fp.MinuteOfDay);
        Assert.True(fp.HasPosition);
        Assert.Equal(123.5f, fp.PlayerX);
        Assert.Equal(-456.25f, fp.PlayerY);
        Assert.Equal(18.75f, fp.PlayerZ);

        var serializer = new SaveSerializer();
        string first = File.ReadAllText(store.PathFor("SARC0001"));
        LoadResult loaded = serializer.Deserialize(first);
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(first, serializer.Serialize(loaded.File!));
    }

    [Fact]
    public void Legacy_save_without_coordinates_loads_cleanly()
    {
        var serializer = new SaveSerializer();
        VendettaEngine engine = PlayedEngine(42UL);
        JObject root = JObject.Parse(serializer.Serialize(FileFor(engine)));
        root.Remove("playerX");
        root.Remove("playerY");
        root.Remove("playerZ");

        LoadResult loaded = serializer.Deserialize(root.ToString());
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Null(loaded.File!.PlayerX);
        Assert.Null(loaded.File.PlayerY);
        Assert.Null(loaded.File.PlayerZ);
    }

    [Fact]
    public void IdentifySlot_picks_older_slot_matching_clock_and_position()
    {
        var store = new SaveStore(_folder);
        var host = new VendettaHost(Data, Balance, store, "gta6", () => 77UL);

        var oldBridge = new FakeGameBridge { Day = 10, MinuteOfDay = 510, PlayerPosition = new Vec3(100f, 200f, 10f) };
        host.Start(oldBridge, "SARC0001");
        host.Save(oldBridge, "SARC0001");

        var newBridge = new FakeGameBridge { Day = 40, MinuteOfDay = 900, PlayerPosition = new Vec3(2500f, -900f, 30f) };
        host.Start(newBridge, "SARC0015");
        host.Save(newBridge, "SARC0015");

        var query = new FakeGameBridge { Day = 10, MinuteOfDay = 511, PlayerPosition = new Vec3(105f, 198f, 10f) };
        SlotMatch? match = host.IdentifySlot(query, new[] { "SARC0001", "SARC0015" }, "SARC0015");

        Assert.NotNull(match);
        Assert.Equal("SARC0001", match!.SlotKey);
        Assert.True(match.MatchedByPosition);
        Assert.Equal(1, match.ClockMinutesDiff);
        Assert.True(match.PositionDistance < 10f);
    }

    [Fact]
    public void IdentifySlot_handles_mod_day_boundary_and_rejects_other_days_or_far_positions()
    {
        var store = new SaveStore(_folder);
        var host = new VendettaHost(Data, Balance, store, "gta6", () => 77UL);

        var bridge = new FakeGameBridge { Day = 10, MinuteOfDay = 475, PlayerPosition = new Vec3(100f, 200f, 10f) };
        host.Start(bridge, "SARC0001");
        host.Save(bridge, "SARC0001");

        // Adjacent mod day (10 vs 11) with only 10 game minutes apart matches.
        var acrossBoundary = new FakeGameBridge { Day = 11, MinuteOfDay = 485, PlayerPosition = new Vec3(110f, 200f, 10f) };
        Assert.Equal("SARC0001", host.IdentifySlot(acrossBoundary)?.SlotKey);

        // 24 hours later (dayDiff = 3 with 480 min/day) is rejected.
        var nextDay = new FakeGameBridge { Day = 13, MinuteOfDay = 475, PlayerPosition = new Vec3(100f, 200f, 10f) };
        Assert.Null(host.IdentifySlot(nextDay));

        // Same clock but 200 m away (> SlotMatchMaxDistance) is rejected.
        var farAway = new FakeGameBridge { Day = 10, MinuteOfDay = 475, PlayerPosition = new Vec3(300f, 200f, 10f) };
        Assert.Null(host.IdentifySlot(farAway));
    }

    [Fact]
    public void IdentifySlot_handles_legacy_clock_only_and_candidate_filter_and_preferred_tiebreak()
    {
        var store = new SaveStore(_folder);
        var serializer = new SaveSerializer();
        VendettaEngine engine = PlayedEngine(55UL);

        // Write a legacy save (no coordinates) for SARC0002 at Day 15 / 600.
        SaveFile legacy = FileFor(engine);
        legacy.SlotKey = "SARC0002";
        legacy.GameDay = 15;
        legacy.MinuteOfDay = 600;
        legacy.PlayerX = null;
        legacy.PlayerY = null;
        legacy.PlayerZ = null;
        store.Write("SARC0002", serializer.Serialize(legacy));

        var host = new VendettaHost(Data, Balance, store, "gta6", () => 77UL);

        // Clock-only match within 5 min succeeds.
        Assert.False(host.IdentifySlot(new FakeGameBridge { Day = 15, MinuteOfDay = 604, PlayerPosition = new Vec3(999f, 999f, 0f) })!.MatchedByPosition);
        // Outside 5 min legacy window fails.
        Assert.Null(host.IdentifySlot(new FakeGameBridge { Day = 15, MinuteOfDay = 610, PlayerPosition = new Vec3(999f, 999f, 0f) }));
        // Candidate filter excludes SARC0002.
        Assert.Null(host.IdentifySlot(new FakeGameBridge { Day = 15, MinuteOfDay = 600 }, new[] { "SARC0015" }));

        // Positioned save beats legacy save even when clock diff is slightly larger.
        SaveFile positioned = FileFor(engine);
        positioned.SlotKey = "SARC0003";
        positioned.GameDay = 15;
        positioned.MinuteOfDay = 608;
        positioned.PlayerX = 500f;
        positioned.PlayerY = 500f;
        positioned.PlayerZ = 10f;
        store.Write("SARC0003", serializer.Serialize(positioned));

        SlotMatch? win = host.IdentifySlot(new FakeGameBridge { Day = 15, MinuteOfDay = 600, PlayerPosition = new Vec3(505f, 500f, 10f) });
        Assert.Equal("SARC0003", win!.SlotKey);
        Assert.True(win.MatchedByPosition);

        // Preferred slot breaks exact ties.
        SaveFile tie = FileFor(engine);
        tie.SlotKey = "SARC0004";
        tie.GameDay = 15;
        tie.MinuteOfDay = 608;
        tie.PlayerX = 500f;
        tie.PlayerY = 500f;
        tie.PlayerZ = 10f;
        store.Write("SARC0004", serializer.Serialize(tie));

        Assert.Equal("SARC0003", host.IdentifySlot(new FakeGameBridge { Day = 15, MinuteOfDay = 608, PlayerPosition = new Vec3(500f, 500f, 10f) }, preferredSlot: "SARC0003")!.SlotKey);
    }
}

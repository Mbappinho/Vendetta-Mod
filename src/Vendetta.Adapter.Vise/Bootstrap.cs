using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;

namespace Vendetta.Adapter.Vise;

/// <summary>
/// Entry points called from the native VISE loader (.asi).
/// </summary>
public static unsafe class Bootstrap
{
    private static ViseNative? _native;
    private static ViseGameBridge? _bridge;
    private static VendettaHost? _host;
    private static string _managedDirectory = string.Empty;
    private static double _accum;
    private static long _lastErrorLogMs;
    private static bool _started;
    private static bool _announcedReady;
    private static double _debugSpawnAfterSeconds;
    private static bool _debugSpawned;
    private static Vec3 _debugSpawnBase;
    private static string _debugFactionId = "saltwater_kings";
    private static string _debugModelKey = "ie_gange_m_00";
    private static List<string> _debugWeapons = new List<string> { "pistol" };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Start(IntPtr hostPointer, IntPtr pluginDirectoryUtf16, IntPtr loaderApiPointer)
    {
        try
        {
            if (_started)
            {
                return 0;
            }

            string pluginDirectory = Marshal.PtrToStringUni(pluginDirectoryUtf16) ?? string.Empty;
            _managedDirectory = ResolveManagedDirectory(pluginDirectory);
            _native = new ViseNative(hostPointer, loaderApiPointer);
            _native.Log(2, "Vendetta: starting adapter; dir=" + _managedDirectory);

            string dataDirectory = Path.Combine(_managedDirectory, "data");
            GameData data = DataLoader.LoadFromDirectory(dataDirectory);

            string preset = "normal";
            string? modelOverride = null;
            string gameId = "gta6";
            double debugSpawnAfterSeconds = 0;
            string configPath = Path.Combine(_managedDirectory, "adapter.json");
            if (File.Exists(configPath))
            {
                JObject config = JObject.Parse(File.ReadAllText(configPath));
                preset = config.Value<string>("balancePreset") ?? preset;
                modelOverride = config.Value<string>("spawnModel") ?? modelOverride;
                gameId = config.Value<string>("gameId") ?? gameId;
                debugSpawnAfterSeconds = config.Value<double?>("testSpawnAfterSeconds") ?? 0;
            }

            BalanceSettings balance = data.Balance.Resolve(preset);
            string modelKey = modelOverride ?? "ie_gange_m_00";
            _bridge = new ViseGameBridge(_native, data, modelKey);
            _bridge.SetClockDayLength(balance.GameMinutesPerSimDay);

            int despawnDistance = 80;
            string savesFolder = string.Empty;
            var storyScripts = new List<string>();
            string gameDataPath = Path.Combine(dataDirectory, gameId + ".json");
            if (File.Exists(gameDataPath))
            {
                JObject gameData = JObject.Parse(File.ReadAllText(gameDataPath));
                despawnDistance = gameData.Value<int?>("despawnDistance") ?? despawnDistance;
                savesFolder = gameData.Value<string>("savesFolder") ?? savesFolder;
                if (gameData["storyScripts"] is JArray scripts)
                {
                    foreach (JToken script in scripts)
                    {
                        storyScripts.Add(script.Value<string>() ?? string.Empty);
                    }
                }
            }

            _bridge.SetStoryScripts(storyScripts);
            _bridge.SetDespawnDistance(despawnDistance);
            _debugModelKey = modelKey;
            foreach (FactionDefinition faction in data.Factions.Factions)
            {
                if (faction.Kind == RivalKind.Gang)
                {
                    _debugFactionId = faction.Id;
                    _debugWeapons = new List<string>(faction.PreferredWeapons);
                    break;
                }
            }

            var saves = new SaveSlotWatcher(savesFolder);
            saves.Poll();
            string initialSlot = saves.NewestSlot ?? SaveStore.DefaultSlot;
            _bridge.SetSaveWatcher(saves, initialSlot);

            string saveDirectory = Path.Combine(_managedDirectory, "saves");
            Directory.CreateDirectory(saveDirectory);
            var store = new SaveStore(saveDirectory);
            _host = new VendettaHost(data, balance, store, gameId);

            _native.Log(2, "Vendetta: data loaded (preset=" + preset + ", model=" + modelKey + "); starting session in slot " + initialSlot
                + (saves.Enabled ? " (game saves watched in " + savesFolder + ")" : " (game saves not watched; savesFolder empty)"));
            _host.Start(_bridge, initialSlot);
            _announcedReady = false;
            _accum = 0;
            _debugSpawnAfterSeconds = debugSpawnAfterSeconds;
            _debugSpawned = false;
            _debugSpawnBase = new Vec3(0, 0, 0);
            _started = true;
            _native.Log(2, "Vendetta: adapter ready"
                + (debugSpawnAfterSeconds > 0 ? " (debug spawn after " + debugSpawnAfterSeconds + "s)" : string.Empty));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                _native?.Log(4, "Vendetta: start failed: " + ex);
            }
            catch
            {
                // ignored
            }

            return 1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void Tick(double dtSeconds)
    {
        if (!_started || _bridge == null || _host == null)
        {
            return;
        }

        try
        {
            if (double.IsNaN(dtSeconds) || dtSeconds < 0)
            {
                dtSeconds = 0;
            }

            _accum += dtSeconds;
            if (_accum > 0.5)
            {
                _accum = 0.5;
            }

            if (_accum < 0.1)
            {
                return;
            }

            double step = _accum;
            _accum = 0;
            _bridge.Poll(step);
            AnnounceReadyOnce();
            TryDebugSpawn();
            _host.Update(_bridge);

            foreach (EngineEvent evt in _host.DrainOutbox())
            {
                switch (evt)
                {
                    case PersistenceNotice notice:
                        LogNotice(notice);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            long now = Environment.TickCount64;
            if (now - _lastErrorLogMs > 5000)
            {
                _lastErrorLogMs = now;
                try
                {
                    _native?.Log(4, "Vendetta: tick error: " + ex);
                }
                catch
                {
                    // ignored
                }
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void Shutdown()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        try
        {
            if (_host != null && _bridge != null)
            {
                _host.Shutdown(_bridge, TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception ex)
        {
            _native?.Log(4, "Vendetta: shutdown error: " + ex);
        }
    }

    private static void AnnounceReadyOnce()
    {
        if (_announcedReady || _bridge == null || _host == null || !_bridge.IsGameplayActive)
        {
            return;
        }

        _announcedReady = true;
        int rivals = _host.Engine?.Registry.LivingCount ?? 0;
        _bridge.Notify(Texts.Ready(_host.SlotKey, rivals));
    }

    private static void TryDebugSpawn()
    {
        if (_debugSpawned || _debugSpawnAfterSeconds <= 0 || _bridge == null || _native == null)
        {
            return;
        }

        if (_bridge.Now.RealMilliseconds < (long)(_debugSpawnAfterSeconds * 1000.0))
        {
            return;
        }

        if (!_bridge.IsGameplayActive || _bridge.IsStoryContentActive)
        {
            return;
        }

        _debugSpawned = true;
        Vec3 p = _bridge.PlayerPosition;
        Vec3 spawnPos = _bridge.FindSpawnPoint(p, 6f, 12f) ?? new Vec3(p.X + 12f, p.Y, p.Z);
        var request = new SquadRequest
        {
            RivalId = 9001,
            FactionId = _debugFactionId,
            RivalAppearance = new Appearance { ModelKey = _debugModelKey },
            Power = 5,
            EscortCount = 0,
            WithVehicle = false,
            AccuracyBonus = 0,
            Position = spawnPos,
            Heading = 270f,
            WeaponCategories = new List<string>(_debugWeapons),
        };

        _native.Log(2, string.Format("Vendetta: [test] spawning dummy rival near player ({0:F1},{1:F1},{2:F1}) at ({3:F1},{4:F1},{5:F1})", p.X, p.Y, p.Z, spawnPos.X, spawnPos.Y, spawnPos.Z));
        SpawnedSquad? squad = _bridge.SpawnSquad(request);
        if (squad == null)
        {
            return;
        }

        _bridge.MarkRival(squad.Rival, new RivalCard
        {
            RivalId = 9001,
            Name = "Test Rival",
            RankName = "Soldier",
            FactionName = "Test Gang",
        });
        _bridge.AssignBehavior(squad.Rival, BehaviorKind.Hunt, PedHandle.None);
    }

    private static void LogNotice(PersistenceNotice notice)
    {
        if (notice == null)
        {
            return;
        }

        try
        {
            _native?.Log(2, "Vendetta: notice " + notice.Kind + ": " + notice.Message);
        }
        catch
        {
            // ignored
        }
    }

    private static string ResolveManagedDirectory(string pluginDirectory)
    {
        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir) && File.Exists(Path.Combine(baseDir, "Vendetta.Adapter.Vise.dll")))
        {
            return baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (!string.IsNullOrEmpty(pluginDirectory))
        {
            string candidate = Path.Combine(pluginDirectory, "Vendetta");
            if (File.Exists(Path.Combine(candidate, "Vendetta.Adapter.Vise.dll")))
            {
                return candidate;
            }

            return pluginDirectory;
        }

        return baseDir;
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Model;
using Vendetta.Core.Persistence;

namespace Vendetta.Adapter.Vise;

internal sealed unsafe class ViseGameBridge : IGameBridge
{
    private const long FightSilenceMilliseconds = 4000;
    private const long FightAllDoneMilliseconds = 2000;
    private const long ScanIntervalMilliseconds = 250;
    private const int MaxSpawnEscorts = 7;
    private const long RespawnGraceMilliseconds = 90000;
    private const long SavePollMilliseconds = 2000;
    internal const float LoadJumpDistance = 300f;

    private readonly ViseNative _api;
    private readonly GameData _data;
    private readonly string _defaultModelKey;
    private readonly ulong _defaultModelHash;
    private readonly ViseNativeCtx* _ctx;
    private readonly ulong* _outPed;
    private readonly float* _outZ;
    private readonly ulong* _outNormal;
    private readonly ulong* _guidBuf;
    private readonly ulong* _nearbyBuf;
    private readonly Dictionary<long, PedRecord> _records = new Dictionary<long, PedRecord>();
    private readonly List<GameEvent> _events = new List<GameEvent>();
    private readonly Stopwatch _mono = Stopwatch.StartNew();
    private readonly Dictionary<ulong, string> _modelFactions = new Dictionary<ulong, string>();
    private readonly Dictionary<string, List<string>> _factionSpawnModels = new Dictionary<string, List<string>>(StringComparer.Ordinal);
    private readonly Dictionary<string, RivalKind> _factionKinds = new Dictionary<string, RivalKind>(StringComparer.Ordinal);

    private readonly ulong _hCreatePed;
    private readonly ulong _hClosestPed;
    private readonly ulong _hEntityModel;
    private readonly ulong _hEntityCoords;
    private readonly ulong _hEntityHealth;
    private readonly ulong _hEntityDead;
    private readonly ulong _hEntityExists;
    private readonly ulong _hSetMissionEntity;
    private readonly ulong _hSetVisible;
    private readonly ulong _hSetAlpha;
    private readonly ulong _hPlaceOnGround;
    private readonly ulong _hPlayerPlaying;
    private readonly ulong _hScreenFadedIn;
    private readonly ulong _hCinematicCam;
    private readonly ulong _hInterpToScriptCam;
    private readonly ulong _hInterpFromScriptCam;
    private readonly ulong _hControlPressed;
    private readonly ulong _hDeletePed;
    private readonly ulong _hGetWanted;
    private readonly ulong _hPlayerPed;
    private readonly ulong _hPlayerId;
    private readonly ulong _hClockHours;
    private readonly ulong _hClockMinutes;
    private readonly ulong _hClockYear;
    private readonly ulong _hClockMonth;
    private readonly ulong _hClockDay;
    private readonly ulong _hGroundZ;
    private readonly ulong _hIsPedInAnyVehicle;
    private readonly ulong _hSetCombatAttributes;
    private readonly ulong _hSetPedAccuracy;
    private readonly ulong _hSetPedMaxHealth;
    private readonly ulong _hSetPedConfigFlag;
    private readonly ulong _hSetBlockingEvents;
    private readonly ulong _hGiveWeaponCollection;
    private readonly ulong _hTaskCombatPed;
    private readonly ulong _hGetPedMaxHealth;
    private readonly ulong _hModelLoaded;
    private readonly ulong _hRequestModel;
    private readonly ulong _hReleaseModel;
    private readonly ulong _hNearbyPeds;
    private readonly ulong _hIsPedInCombat;
    private readonly ulong _hIsPedFleeing;
    private readonly ulong _hIsPedDeadOrDying;
    private readonly ulong _hDamagedByEntity;
    private readonly ulong _hOnScreen;
    private readonly ulong _hShowHint;
    private readonly ulong _hClearLastDamage;
    private readonly ulong _hMissionEntity;
    private readonly ulong _hThreadIterReset;
    private readonly ulong _hThreadIterNext;
    private readonly ulong _hScriptName;

    private long _nextPlaceholder = -1;
    private long _nextSquad;
    private long _nextRecordId;
    private double _playedSeconds;
    private double _spawnCounter;
    private bool _playerValid;
    private bool _playerAlive;
    private bool _playerDeadReported;
    private ulong _playerLo;
    private ulong _playerHi;
    private Vec3 _playerPos;
    private int _wanted;
    private int _wantedPeak;
    private PlayerTravelMode _travel = PlayerTravelMode.OnFoot;
    private int _clockHours;
    private int _clockMinutes;
    private int _clockYear;
    private int _clockMonth;
    private int _clockDay;
    private int _gameMinutesPerSimDay = 480;
    private int _lastMinuteOfDay = -1;
    private long _sessionMinutes;
    private bool _hasGameDate;
    private long _dateMinutes;
    private float _lastPlayerHealthRatio = 1f;
    private bool _playerDamagedThisTick;
    private bool _loggedMissingPlayer;
    private bool _loggedPlayerReady;
    private bool _gameplayActive;
    private bool _safeLogged;
    private string _lastGateReason = string.Empty;
    private double _safeSeconds;
    private bool _controlSeen;
    private bool _loggedAwaitingControl;
    private long _nextAmbientId = 1_000_000;
    private long _scanSerial;
    private long _lastScanMs = -1;
    private readonly Dictionary<long, AmbientPed> _ambientById = new Dictionary<long, AmbientPed>();
    private readonly Dictionary<HandleKey, long> _ambientByHandle = new Dictionary<HandleKey, long>();
    private readonly List<HandleKey> _nearbyHandles = new List<HandleKey>();
    private readonly Dictionary<long, FighterState> _fighters = new Dictionary<long, FighterState>();
    private bool _inFight;
    private long _fightStartMs;
    private long _fightLastActiveMs;
    private bool _combatPlayerDied;
    private readonly HashSet<uint> _storyScripts = new HashSet<uint>();
    private readonly HashSet<HandleKey> _resolvedHandles = new HashSet<HandleKey>();
    private bool _storyContentActive;
    private SaveSlotWatcher? _savesWatcher;
    private string _slotKey = SaveStore.DefaultSlot;
    private long _lastSavePollMs = -1;
    private string? _lastSaveError;
    private bool _loadWatchArmed;
    private bool _resumeCheckPending;
    private bool _lastSafeValid;
    private Vec3 _lastSafePos;
    private int _lastSafeClock;
    private bool _lastSafeClockValid;
    private long _lastDeathMs = -1000000L;
    private float _despawnDistance = 80f;
    private long _lastStoryScanMs = -1;
    private bool _loggedStoryNoMissionNative;
    private static readonly DateTime ClockEpoch = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public bool IsGameplayActive => _gameplayActive;

    // JOAAT32 hashes of the movement input names (PAD::IS_CONTROL_PRESSED takes the u32 hash).
    private static readonly ulong[] MoveControls =
    {
        0x8795c4edUL, 0x95b605f9UL, 0xf1f1f91dUL, 0xb6334facUL,
        0x4d8fb4c1UL, 0xfda83190UL, 0x8fd015d8UL, 0xd27782e3UL,
        0x7065027dUL, 0xb4e465b4UL,
    };

    public ViseGameBridge(ViseNative api, GameData data, string defaultModelKey)
    {
        _api = api;
        _data = data;
        _defaultModelKey = string.IsNullOrWhiteSpace(defaultModelKey) ? "ie_gange_m_00" : defaultModelKey;
        _defaultModelHash = ModelHash64(_defaultModelKey);

        _ctx = (ViseNativeCtx*)NativeMemory.AllocZeroed((nuint)sizeof(ViseNativeCtx));
        _outPed = (ulong*)NativeMemory.AlignedAlloc(16, 16);
        _outZ = (float*)NativeMemory.AlignedAlloc(16, 16);
        _outNormal = (ulong*)NativeMemory.AlignedAlloc(16, 16);
        _guidBuf = (ulong*)NativeMemory.AlignedAlloc(16, 16);
        _nearbyBuf = (ulong*)NativeMemory.AlignedAlloc(16, 32);
        new Span<byte>(_nearbyBuf, 32).Clear();

        LoadFactionTables();

        // Native tables are resolved by name through the host. A name the host does not know stays 0 and
        // the feature using it is skipped rather than calling a guessed hash from another game build.
        _hCreatePed = _api.Resolve("VISE::_CREATE_PED");
        _hClosestPed = _api.Resolve("PED::GET_CLOSEST_PED");
        _hEntityModel = _api.Resolve("ENTITY::GET_ENTITY_MODEL");
        _hEntityCoords = _api.Resolve("ENTITY::GET_ENTITY_COORDS");
        _hEntityHealth = _api.Resolve("ENTITY::GET_ENTITY_HEALTH");
        _hEntityDead = _api.Resolve("ENTITY::IS_ENTITY_DEAD");
        _hEntityExists = _api.Resolve("ENTITY::DOES_ENTITY_EXIST");
        _hSetMissionEntity = _api.Resolve("ENTITY::SET_ENTITY_AS_MISSION_ENTITY");
        _hSetVisible = _api.Resolve("ENTITY::SET_ENTITY_VISIBLE");
        _hSetAlpha = _api.Resolve("ENTITY::SET_ENTITY_ALPHA");
        _hPlaceOnGround = _api.Resolve("ENTITY::PLACE_ENTITY_ON_GROUND_PROPERLY");
        _hPlayerPlaying = _api.Resolve("PLAYER::IS_PLAYER_PLAYING");
        _hScreenFadedIn = _api.Resolve("CAMERA::IS_SCREEN_FADED_IN");
        _hCinematicCam = _api.Resolve("CAMERA::IS_CINEMATIC_CAM_RENDERING");
        _hInterpToScriptCam = _api.Resolve("CAMERA::IS_INTERPOLATING_TO_SCRIPT_CAMS");
        _hInterpFromScriptCam = _api.Resolve("CAMERA::IS_INTERPOLATING_FROM_SCRIPT_CAMS");
        _hControlPressed = _api.Resolve("PAD::IS_CONTROL_PRESSED");
        _hDeletePed = _api.Resolve("PED::DELETE_PED");
        _hGetWanted = _api.Resolve("PLAYER::GET_PLAYER_WANTED_LEVEL");
        _hPlayerPed = _api.Resolve("PLAYER::GET_PLAYER_PED");
        _hPlayerId = _api.Resolve("PLAYER::PLAYER_PED_ID");
        _hClockHours = _api.Resolve("CLOCK::GET_CLOCK_HOURS");
        _hClockMinutes = _api.Resolve("CLOCK::GET_CLOCK_MINUTES");
        _hClockYear = _api.Resolve("CLOCK::GET_CLOCK_YEAR");
        _hClockMonth = _api.Resolve("CLOCK::GET_CLOCK_MONTH");
        _hClockDay = _api.Resolve("CLOCK::GET_CLOCK_DAY_OF_MONTH");
        _hGroundZ = _api.Resolve("MISC::GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD");
        _hIsPedInAnyVehicle = _api.Resolve("PED::IS_PED_IN_ANY_VEHICLE");
        _hSetCombatAttributes = _api.Resolve("PED::SET_PED_COMBAT_ATTRIBUTES");
        _hSetPedAccuracy = _api.Resolve("PED::SET_PED_ACCURACY");
        _hSetPedMaxHealth = _api.Resolve("PED::SET_PED_MAX_HEALTH");
        _hSetPedConfigFlag = _api.Resolve("PED::SET_PED_CONFIG_FLAG");
        _hSetBlockingEvents = _api.Resolve("PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS");
        _hGiveWeaponCollection = _api.Resolve("WEAPON::_GIVE_WEAPON_COLLECTION_TO_PED");
        _hTaskCombatPed = _api.Resolve("TASK::TASK_COMBAT_PED");
        _hGetPedMaxHealth = _api.Resolve("PED::GET_PED_MAX_HEALTH");
        _hModelLoaded = _api.Resolve("STREAMING::HAS_MODEL_LOADED");
        _hRequestModel = _api.Resolve("STREAMING::REQUEST_MODEL");
        _hReleaseModel = _api.Resolve("STREAMING::SET_MODEL_AS_NO_LONGER_NEEDED");
        _hNearbyPeds = _api.Resolve("PED::GET_PED_NEARBY_PEDS");
        _hIsPedInCombat = _api.Resolve("PED::IS_PED_IN_COMBAT");
        _hIsPedFleeing = _api.Resolve("PED::IS_PED_FLEEING");
        _hIsPedDeadOrDying = _api.Resolve("PED::IS_PED_DEAD_OR_DYING");
        _hDamagedByEntity = _api.Resolve("ENTITY::HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY");
        _hOnScreen = _api.Resolve("ENTITY::IS_ENTITY_ON_SCREEN");
        _hShowHint = _api.Resolve("VISE::_SHOW_HINT");
        _hClearLastDamage = _api.Resolve("ENTITY::CLEAR_ENTITY_LAST_DAMAGE_ENTITY");
        _hMissionEntity = _api.Resolve("ENTITY::IS_ENTITY_A_MISSION_ENTITY");
        _hThreadIterReset = _api.Resolve("SCRIPT::SCRIPT_THREAD_ITERATOR_RESET");
        _hThreadIterNext = _api.Resolve("SCRIPT::SCRIPT_THREAD_ITERATOR_GET_NEXT_THREAD_ID");
        _hScriptName = _api.Resolve("SCRIPT::GET_NAME_OF_SCRIPT_WITH_THIS_ID");

        if (_hCreatePed == 0)
        {
            Log(LogLevel.Error, "Vendetta: VISE::_CREATE_PED could not be resolved by name; spawning is disabled.");
        }
    }

    private void LoadFactionTables()
    {
        foreach (FactionDefinition faction in _data.Factions.Factions)
        {
            _factionKinds[faction.Id] = faction.Kind;
            var spawnModels = new List<string>();
            if (faction.AdapterKeys.TryGetValue("gta6", out JToken? token) && token is JObject obj)
            {
                if (obj["models"] is JArray models)
                {
                    foreach (JToken entry in models)
                    {
                        string? name = entry?.ToString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            _modelFactions[ModelHash64(name!)] = faction.Id;
                        }
                    }
                }

                if (obj["spawnModels"] is JArray spawns)
                {
                    foreach (JToken entry in spawns)
                    {
                        string? name = entry?.ToString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            spawnModels.Add(name!);
                        }
                    }
                }
            }

            _factionSpawnModels[faction.Id] = spawnModels;
        }
    }

    public void SetClockDayLength(int gameMinutesPerSimDay)
    {
        _gameMinutesPerSimDay = gameMinutesPerSimDay > 0 ? gameMinutesPerSimDay : 480;
    }

    public void SetStoryScripts(IEnumerable<string>? scripts)
    {
        _storyScripts.Clear();
        if (scripts == null)
        {
            return;
        }

        foreach (string script in scripts)
        {
            uint hash = ParseScriptHash(script);
            if (hash != 0)
            {
                _storyScripts.Add(hash);
            }
        }
    }

    public void SetDespawnDistance(float metres)
    {
        if (float.IsNaN(metres) || float.IsInfinity(metres) || metres < 0f)
        {
            return;
        }

        _despawnDistance = metres;
    }

    public void SetSaveWatcher(SaveSlotWatcher? watcher, string initialSlot)
    {
        _savesWatcher = watcher;
        _slotKey = string.IsNullOrEmpty(initialSlot) ? SaveStore.DefaultSlot : initialSlot;
    }

    internal static bool IsLoadJump(bool respawn, bool moved, bool clockBack)
    {
        return !respawn && (moved || clockBack);
    }

    /// <summary>Parses a story script hash written as 8 hex digits in gta6.json (JOAAT32).</summary>
    internal static uint ParseScriptHash(string? text)
    {
        string value = (text ?? string.Empty).Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value.Substring(2);
        }

        if (value.Length == 0 || value.Length > 8)
        {
            return 0;
        }

        return uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash) ? hash : 0;
    }

    /// <summary>True when a deferred despawn can delete the ped: dead, or offscreen and far enough away.</summary>
    internal static bool CanDeleteDeferred(bool alive, bool onScreen, float distance, float despawnDistance)
    {
        return !alive || (!onScreen && distance >= despawnDistance);
    }

    // ---------------------------------------------------------------- state

    public GameClock Now
    {
        get
        {
            int minuteOfDay = Math.Max(0, Math.Min(1439, (_clockHours * 60) + _clockMinutes));
            long minutes = _hasGameDate ? _dateMinutes + minuteOfDay : _sessionMinutes;
            int day = (int)Math.Max(0, Math.Min(int.MaxValue, minutes / Math.Max(1, _gameMinutesPerSimDay)));
            return new GameClock(day, minuteOfDay, (long)(_playedSeconds * 1000.0));
        }
    }

    public Vec3 PlayerPosition => _playerPos;

    public ProtagonistSlot ActiveCharacter => ProtagonistSlot.P1;

    public int WantedLevel => _wanted;

    public bool IsPlayerMasked => false;

    public bool IsStoryContentActive => !_playerValid || _storyContentActive;

    public bool IsPlayerInSafeArea => !_playerValid;

    public PlayerTravelMode PlayerTravel => _travel;

    public string? ZoneAt(Vec3 position) => "vice_city";

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance)
    {
        _spawnCounter += 1.0;
        return ComputeSpawnPoint(near, minDistance, maxDistance, _spawnCounter, GroundZ);
    }

    /// <summary>Golden-angle spawn point around <paramref name="near"/>, clamped to the ground probe.</summary>
    internal static Vec3? ComputeSpawnPoint(Vec3 near, float minDistance, float maxDistance, double counter, Func<float, float, float, float>? groundProbe)
    {
        if (minDistance < 0f)
        {
            minDistance = 0f;
        }

        if (maxDistance < minDistance)
        {
            maxDistance = minDistance;
        }

        double angle = counter * 2.399963229728653;
        double fraction = (counter * 0.6180339887498949) % 1.0;
        float radius = minDistance + ((maxDistance - minDistance) * (float)fraction);
        float x = near.X + ((float)Math.Cos(angle) * radius);
        float y = near.Y + ((float)Math.Sin(angle) * radius);
        float z = groundProbe != null ? groundProbe(x, y, near.Z) : near.Z;
        // On water the ground probe returns the seabed far below the player; keep
        // the spawn near the player's plane instead of underwater.
        if (float.IsNaN(z) || float.IsInfinity(z) || z < near.Z - 3f)
        {
            z = near.Z;
        }

        var point = new Vec3(x, y, z);
        return IsFinite(point) ? point : (Vec3?)null;
    }

    public bool IsSafeToSpawn(Vec3 position)
    {
        if (!IsFinite(position))
        {
            return false;
        }

        if (_playerValid && Math.Abs(position.Z - _playerPos.Z) > 150f)
        {
            return false;
        }

        return true;
    }

    public PedInfo? Inspect(PedHandle ped)
    {
        if (_ambientById.TryGetValue(ped.Value, out AmbientPed? ambient))
        {
            return new PedInfo
            {
                Handle = ped,
                IsAlive = ambient.Alive,
                IsStoryEntity = IsStoryEntity(ambient.Handle),
                FactionId = ambient.FactionId,
                HealthRatio = ambient.Alive ? Math.Max(0f, Math.Min(1f, ambient.HealthRatio)) : 0f,
                Position = ambient.Position,
                ModelKey = ambient.ModelKey,
            };
        }

        if (_records.TryGetValue(ped.Value, out PedRecord? rec))
        {
            if (!rec.Resolved)
            {
                if (rec.Failed || rec.DespawnRequested || !rec.Alive)
                {
                    return null;
                }

                if (_mono.ElapsedMilliseconds > rec.PendingUntilMs)
                {
                    rec.Failed = true;
                    ReleaseModel(rec);
                    Log(LogLevel.Warning, "Vendetta: spawn " + rec.Value + " timed out waiting for the ped.");
                    return null;
                }

                return new PedInfo
                {
                    Handle = ped,
                    IsAlive = true,
                    IsStoryEntity = false,
                    FactionId = rec.FactionId,
                    HealthRatio = 1f,
                    Position = rec.SpawnPos,
                    ModelKey = rec.ModelKey,
                };
            }

            if (rec.DespawnRequested)
            {
                return null;
            }

            RefreshPed(rec, force: false);
            return new PedInfo
            {
                Handle = ped,
                IsAlive = rec.Alive,
                IsStoryEntity = false,
                FactionId = rec.FactionId,
                HealthRatio = rec.Alive ? rec.HealthRatio : 0f,
                Position = rec.Position,
                ModelKey = rec.ModelKey,
            };
        }

        return null;
    }

    // -------------------------------------------------------------- actions

    public SpawnedSquad? SpawnSquad(SquadRequest request)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (_hCreatePed == 0 || !_playerValid)
        {
            Log(LogLevel.Warning, "Vendetta: SpawnSquad refused (create=" + (_hCreatePed != 0) + ", player=" + _playerValid + ").");
            return null;
        }

        int count = 1 + Math.Max(0, request.EscortCount);
        count = Math.Max(1, Math.Min(count, MaxSpawnEscorts));
        float headingRad = request.Heading * (float)(Math.PI / 180.0);
        long nowMs = _mono.ElapsedMilliseconds;
        int accuracy = ComputeAccuracy(request.Power, request.AccuracyBonus);
        string rivalModel = ChooseModel(request, 0, null);

        var squad = new SpawnedSquad { Handle = new SquadHandle(++_nextSquad) };
        int accepted = 0;
        for (int i = 0; i < count; i++)
        {
            string modelKey = i == 0 ? rivalModel : ChooseModel(request, i, rivalModel);
            ulong modelHash = ModelHash64(modelKey);
            Vec3 pos = OffsetSpawn(request.Position, request.Heading, i);
            long placeholder = _nextPlaceholder--;
            var rec = new PedRecord
            {
                Value = placeholder,
                Id = ++_nextRecordId,
                FactionId = request.FactionId ?? string.Empty,
                ModelKey = modelKey,
                ModelHash = modelHash,
                SpawnPos = pos,
                Position = pos,
                HeadingRad = headingRad,
                Alive = true,
                HealthRatio = 1f,
                Resolved = false,
                PendingUntilMs = nowMs + 15000,
                RequestedAccuracy = accuracy,
                Power = request.Power,
                IsPolice = _factionKinds.TryGetValue(request.FactionId ?? string.Empty, out RivalKind kind) && kind == RivalKind.Police,
                WeaponCategories = request.WeaponCategories != null ? new List<string>(request.WeaponCategories) : new List<string>(),
            };

            // Asynchronous model request; PollSpawns waits for HAS_MODEL_LOADED
            // before calling VISE::_CREATE_PED (an unloaded model spawn silently
            // never arrives).
            if (_hRequestModel != 0)
            {
                Begin();
                ArgU64(modelHash);
                Invoke(_hRequestModel);
                rec.ModelRequested = true;
            }

            rec.ModelDeadlineMs = nowMs + 8000;
            rec.PendingUntilMs = nowMs + 25000;
            _records[placeholder] = rec;
            accepted++;
            Log(LogLevel.Info, string.Format(
                CultureInfo.InvariantCulture,
                "Vendetta: spawn queued {0} model={1} 0x{2:X16} pos=({3:F1},{4:F1},{5:F1}) role={6}",
                placeholder, modelKey, modelHash, pos.X, pos.Y, pos.Z, i == 0 ? "rival" : "escort"));

            if (i == 0)
            {
                squad.Rival = new PedHandle(placeholder);
            }
            else
            {
                squad.Escort.Add(new PedHandle(placeholder));
            }
        }

        return accepted > 0 ? squad : null;
    }

    internal static int ComputeAccuracy(int power, double accuracyBonus)
    {
        double value = 25.0 + (Math.Max(1, power) * 2.0) + (Math.Max(0.0, accuracyBonus) * 30.0);
        return (int)Math.Round(Math.Max(10.0, Math.Min(90.0, value)));
    }

    public void AssignBehavior(PedHandle ped, BehaviorKind behavior, PedHandle target)
    {
        if (!_records.TryGetValue(ped.Value, out PedRecord? rec))
        {
            return;
        }

        rec.Behavior = behavior;
        rec.BehaviorTarget = target;
        rec.BehaviorSet = true;
        if (rec.Resolved && !rec.DeadReported)
        {
            ApplyBehavior(rec);
        }
    }

    public void MarkRival(PedHandle ped, RivalCard card)
    {
        if (_records.TryGetValue(ped.Value, out PedRecord? rec))
        {
            rec.Card = card;
            Log(LogLevel.Info, "Vendetta: rival " + card.Name + " (" + card.RankName + ", " + card.FactionName + ") for ped " + ped.Value);
        }
    }

    public void Despawn(PedHandle ped, bool onlyWhenOffscreen)
    {
        if (!_records.TryGetValue(ped.Value, out PedRecord? rec))
        {
            return;
        }

        if (!rec.Resolved)
        {
            rec.DespawnRequested = true;
            rec.Failed = true;
            ReleaseModel(rec);
            RemoveFighter(rec.Value);
            return;
        }

        if (onlyWhenOffscreen && !rec.Deleted && rec.Alive)
        {
            bool onScreen = IsOnScreen(rec.HandleLo, rec.HandleHi);
            float distance = FlatDistance(rec.Position, _playerPos);
            if (!CanDeleteDeferred(rec.Alive, onScreen, distance, _despawnDistance))
            {
                rec.DespawnRequested = true;
                rec.PendingOffscreenDespawn = true;
                Log(LogLevel.Info, string.Format(
                    CultureInfo.InvariantCulture,
                    "Vendetta: despawn {0} deferred until the ped is dead, offscreen and at least {1:F0} m away (onScreen={2}, distance={3:F1}).",
                    rec.Value, _despawnDistance, onScreen, distance));
                return;
            }
        }

        DeleteResolved(rec, onlyWhenOffscreen ? "despawn" : "despawn immediate");
    }
    public void Notify(string text)
    {
        Log(LogLevel.Info, "Vendetta: " + text);
        if (!TryShowHint("Vendetta", text, 5f))
        {
            Log(LogLevel.Info, "Vendetta: hint unavailable; notification only logged.");
        }
    }

    public void Subtitle(string text, int durationMilliseconds)
    {
        float seconds = Math.Max(0.5f, durationMilliseconds / 1000f);
        if (!TryShowHint(string.Empty, text, seconds))
        {
            Log(LogLevel.Info, "Vendetta [subtitle]: " + text);
        }
    }

    public void ShowIntroCard(RivalCard card)
    {
        string body = card.RankName + " - " + card.FactionName + (string.IsNullOrWhiteSpace(card.Context) ? string.Empty : ": " + card.Context);
        if (!TryShowHint(card.Name, body, 8f))
        {
            Log(LogLevel.Info, "Vendetta: intro card " + card.Name + " - " + body);
        }
    }

    private bool TryShowHint(string title, string body, float seconds)
    {
        if (_hShowHint == 0)
        {
            return false;
        }

        byte[] titleBytes = Encoding.UTF8.GetBytes((title ?? string.Empty) + "\0");
        byte[] bodyBytes = Encoding.UTF8.GetBytes((body ?? string.Empty) + "\0");
        fixed (byte* titlePtr = titleBytes)
        fixed (byte* bodyPtr = bodyBytes)
        {
            Begin();
            ArgPtr(titlePtr);
            ArgPtr(bodyPtr);
            ArgF32(seconds);
            ArgI32(0);
            ArgI32(0);
            ArgI32(0);
            ArgI32(0);
            return Invoke(_hShowHint);
        }
    }

    public void Log(LogLevel level, string message)
    {
        int viseLevel = level switch
        {
            LogLevel.Debug => 1,
            LogLevel.Info => 2,
            LogLevel.Warning => 3,
            LogLevel.Error => 4,
            _ => 2,
        };
        _api.Log(viseLevel, message);
    }

    public IReadOnlyList<GameEvent> DrainEvents()
    {
        if (_events.Count == 0)
        {
            return Array.Empty<GameEvent>();
        }

        var copy = new List<GameEvent>(_events);
        _events.Clear();
        return copy;
    }

    // ----------------------------------------------------------- tick polling

    public void Poll(double dt)
    {
        if (dt < 0)
        {
            dt = 0;
        }

        _playerDamagedThisTick = false;
        if (!UpdateGate(dt))
        {
            return;
        }

        UpdatePlayer(dt);
        if (!_gameplayActive)
        {
            return;
        }

        long nowMs = _mono.ElapsedMilliseconds;
        UpdateStoryStatus(nowMs);
        UpdateClock();
        FinishResumeAndRememberSafe(nowMs);
        PollSaveSlots(nowMs);
        PollSpawns(nowMs);
        PollResolvedPeds(nowMs);
        PollCombat(nowMs);
    }

    // Cheap, side-effect-free gate. No ped/world natives are called while this
    // returns false, so the plugin stays inert in menus, cutscenes and loading.
    private bool UpdateGate(double dt)
    {
        string reason = "safe";
        bool playing = true;
        if (_hPlayerPlaying != 0)
        {
            Begin();
            ArgI32(0);
            playing = Invoke(_hPlayerPlaying) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        bool fadedIn = true;
        if (_hScreenFadedIn != 0)
        {
            Begin();
            fadedIn = Invoke(_hScreenFadedIn) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        bool cinematic = false;
        if (_hCinematicCam != 0)
        {
            Begin();
            cinematic = Invoke(_hCinematicCam) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        bool interpTo = false;
        if (_hInterpToScriptCam != 0)
        {
            Begin();
            interpTo = Invoke(_hInterpToScriptCam) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        bool interpFrom = false;
        if (_hInterpFromScriptCam != 0)
        {
            Begin();
            interpFrom = Invoke(_hInterpFromScriptCam) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        if (!playing)
        {
            reason = "not playing";
        }
        else if (!fadedIn)
        {
            reason = "screen not faded in";
        }
        else if (cinematic)
        {
            reason = "cinematic camera active";
        }
        else if (interpTo || interpFrom)
        {
            reason = "script camera interpolating";
        }

        if (reason != "safe")
        {
            if (_safeSeconds > 0 || _lastGateReason != reason)
            {
                Log(LogLevel.Info, "Vendetta: holding (reason=" + reason + ", playing=" + playing + ", fadedIn=" + fadedIn + ", cinematic=" + cinematic + ", interpTo=" + interpTo + ", interpFrom=" + interpFrom + "); calling no entity natives.");
            }

            _lastGateReason = reason;
            _safeSeconds = 0;
            _safeLogged = false;
            _controlSeen = false;
            _loggedAwaitingControl = false;
            _gameplayActive = false;
            if (reason == "not playing" && _lastSafeValid)
            {
                _loadWatchArmed = true;
            }

            _lastSafeValid = false;
            _playerValid = false;
            _playerAlive = false;
            _storyContentActive = true;
            ClearFightState();
            return false;
        }

        _safeSeconds += dt;
        if (_lastGateReason != "safe")
        {
            _lastGateReason = "safe";
            _loggedAwaitingControl = false;
            Log(LogLevel.Info, "Vendetta: base gameplay state after " + _safeSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s (playing, faded in, cinematic=false, interpTo=" + interpTo + ", interpFrom=" + interpFrom + "); waiting for player control input.");
        }

        if (_safeSeconds < 1.0)
        {
            _gameplayActive = false;
            return false;
        }

        // A loading screen can briefly satisfy the camera flags. Require seeing a
        // real movement input from the player before touching any entity natives.
        if (!_controlSeen && _hControlPressed != 0)
        {
            bool anyMove = false;
            for (int i = 0; i < MoveControls.Length && !anyMove; i++)
            {
                Begin();
                ArgI32(0);
                ArgU64(MoveControls[i]);
                anyMove = Invoke(_hControlPressed) && (_ctx->Returns[0] & 0xFF) != 0;
            }

            if (anyMove)
            {
                _controlSeen = true;
                Log(LogLevel.Info, "Vendetta: player control input observed; opening gameplay gate.");
            }
        }

        if (!_controlSeen)
        {
            if (!_loggedAwaitingControl)
            {
                _loggedAwaitingControl = true;
                Log(LogLevel.Info, "Vendetta: waiting for player control input (no entity natives called).");
            }

            _gameplayActive = false;
            return false;
        }

        if (_loadWatchArmed)
        {
            _loadWatchArmed = false;
            _resumeCheckPending = true;
        }

        _gameplayActive = true;
        return true;
    }

    private void FinishResumeAndRememberSafe(long nowMs)
    {
        if (_resumeCheckPending)
        {
            _resumeCheckPending = false;
            bool respawn = nowMs - _lastDeathMs < RespawnGraceMilliseconds;
            bool moved = FlatDistance(_playerPos, _lastSafePos) >= LoadJumpDistance;
            int clockNow = ClockKey();
            bool clockBack = _lastSafeClockValid && _clockYear >= 1900 && clockNow < _lastSafeClock;
            if (IsLoadJump(respawn, moved, clockBack))
            {
                _savesWatcher?.Poll();
                string slot = _savesWatcher?.NewestSlot ?? _slotKey;
                _slotKey = slot;
                Log(LogLevel.Info, "Vendetta: game load seen (" + (moved ? "moved" : "clock went back") + "): slot " + slot + " assumed");
                _events.Add(new GameLoaded { SlotKey = slot });
            }
        }

        _lastSafePos = _playerPos;
        _lastSafeClock = ClockKey();
        _lastSafeClockValid = _clockYear >= 1900;
        _lastSafeValid = true;
    }

    private int ClockKey()
    {
        if (_clockYear < 1900)
        {
            return 0;
        }

        int minuteOfDay = Math.Max(0, Math.Min(1439, (_clockHours * 60) + _clockMinutes));
        long key = (((((long)_clockYear * 13) + _clockMonth) * 32) + _clockDay) * 1440L + minuteOfDay;
        return key > int.MaxValue ? int.MaxValue : (int)key;
    }

    private void PollSaveSlots(long nowMs)
    {
        if (_savesWatcher == null || !_savesWatcher.Enabled)
        {
            return;
        }

        if (_lastSavePollMs >= 0 && nowMs - _lastSavePollMs < SavePollMilliseconds)
        {
            return;
        }

        _lastSavePollMs = nowMs;
        foreach (string slot in _savesWatcher.Poll())
        {
            Log(LogLevel.Info, "Vendetta: the game saved slot " + slot);
            _events.Add(new GameSaved { SlotKey = slot });
        }

        string? error = _savesWatcher.LastError;
        if (error != _lastSaveError)
        {
            _lastSaveError = error;
            if (error != null)
            {
                Log(LogLevel.Warning, "Vendetta: saves folder unreadable: " + error);
            }
        }
    }

    /// <summary>
    /// Scans the game's active script threads for a configured story script. VISE's
    /// SCRIPT::GET_NAME_OF_SCRIPT_WITH_THIS_ID returns the script's JOAAT32 hash (not a name),
    /// so storyScripts entries are compared as hex hashes.
    /// </summary>
    private void UpdateStoryStatus(long nowMs)
    {
        if (nowMs - _lastStoryScanMs < 200)
        {
            return;
        }

        _lastStoryScanMs = nowMs;
        bool active = false;
        if (_storyScripts.Count > 0 && _hThreadIterReset != 0 && _hThreadIterNext != 0 && _hScriptName != 0)
        {
            Begin();
            Invoke(_hThreadIterReset);
            for (int i = 0; i < 4096; i++)
            {
                Begin();
                if (!Invoke(_hThreadIterNext))
                {
                    break;
                }

                int threadId = (int)(uint)_ctx->Returns[0];
                if (threadId <= 0)
                {
                    break;
                }

                Begin();
                ArgI32(threadId);
                if (Invoke(_hScriptName) && _storyScripts.Contains((uint)_ctx->Returns[0]))
                {
                    active = true;
                    break;
                }
            }
        }

        if (active != _storyContentActive)
        {
            _storyContentActive = active;
            Log(LogLevel.Info, active
                ? "Vendetta: story script active; mission peds are excluded."
                : "Vendetta: no story script active.");
        }
    }

    private void UpdatePlayer(double dt)
    {
        bool hadPlayer = _playerValid;
        bool wasAlive = _playerAlive;
        ulong lo = 0;
        ulong hi = 0;
        bool exists = false;

        if (_hPlayerPed != 0)
        {
            Begin();
            ArgI32(0);
            if (Invoke(_hPlayerPed))
            {
                lo = _ctx->Returns[0];
                hi = _ctx->Returns[1];
            }
        }

        if (lo == 0 && hi == 0 && _hPlayerId != 0)
        {
            Begin();
            if (Invoke(_hPlayerId))
            {
                lo = _ctx->Returns[0];
                hi = _ctx->Returns[1];
            }
        }

        if (lo != 0 || hi != 0)
        {
            if (_hEntityExists != 0)
            {
                Begin();
                ArgHandle(lo, hi);
                Invoke(_hEntityExists);
                exists = (_ctx->Returns[0] & 0xFF) != 0;
            }
            else
            {
                exists = true;
            }
        }

        _playerValid = exists;
        _playerLo = lo;
        _playerHi = hi;

        bool playing = false;
        if (_playerValid && _hPlayerPlaying != 0)
        {
            Begin();
            ArgI32(0);
            if (Invoke(_hPlayerPlaying))
            {
                playing = (_ctx->Returns[0] & 0xFF) != 0;
            }
        }
        else if (_playerValid && _hPlayerPlaying == 0)
        {
            playing = true;
        }

        _gameplayActive = _playerValid && playing;

        if (!_playerValid)
        {
            _playerAlive = false;
            if (!_loggedMissingPlayer)
            {
                _loggedMissingPlayer = true;
                Log(LogLevel.Info, "Vendetta: waiting for the player ped...");
            }

            return;
        }

        if (!_gameplayActive)
        {
            _playerAlive = false;
            if (!_safeLogged)
            {
                _safeLogged = true;
                Log(LogLevel.Warning, "Vendetta: IS_PLAYER_PLAYING false for a valid ped; holding bridge.");
            }

            return;
        }

        if (!_loggedPlayerReady)
        {
            _loggedPlayerReady = true;
            Log(LogLevel.Info, "Vendetta: player ped valid and IS_PLAYER_PLAYING; bridge active.");
        }

        _playedSeconds += Math.Max(0.0, dt);

        Vec3 pos = ReadCoords(lo, hi, true);
        if (IsFinite(pos))
        {
            _playerPos = pos;
        }

        int health = ReadInt(_hEntityHealth, lo, hi);
        int maxHealth = ReadInt(_hGetPedMaxHealth, lo, hi);
        bool dead = health <= 0;
        if (!dead && _hEntityDead != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            Invoke(_hEntityDead);
            dead = (_ctx->Returns[0] & 0xFF) != 0;
        }

        float ratio = maxHealth > 0 ? Math.Max(0f, Math.Min(1f, (float)health / maxHealth)) : (dead ? 0f : 1f);
        if (!dead && ratio < _lastPlayerHealthRatio - 0.01f)
        {
            _playerDamagedThisTick = true;
        }

        _lastPlayerHealthRatio = ratio;
        _playerAlive = !dead;
        if (wasAlive && dead && hadPlayer && !_playerDeadReported)
        {
            _playerDeadReported = true;
            _lastDeathMs = _mono.ElapsedMilliseconds;
            _events.Add(new PlayerDied { Responsible = PedHandle.None, At = Now });
            if (_inFight)
            {
                _combatPlayerDied = true;
                _fightLastActiveMs = _mono.ElapsedMilliseconds;
            }

            Log(LogLevel.Info, "Vendetta: player died (health=" + health + "/" + maxHealth + ").");
        }
        else if (!dead && _playerDeadReported)
        {
            _playerDeadReported = false;
            Log(LogLevel.Info, "Vendetta: player is alive again.");
        }

        // Travel mode.
        _travel = PlayerTravelMode.OnFoot;
        if (_hIsPedInAnyVehicle != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgBool(false);
            Invoke(_hIsPedInAnyVehicle);
            if ((_ctx->Returns[0] & 0xFF) != 0)
            {
                _travel = PlayerTravelMode.LandVehicle;
            }
        }

        // Wanted level.
        int wanted = _wanted;
        if (_hGetWanted != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            if (Invoke(_hGetWanted))
            {
                wanted = (int)_ctx->Returns[0];
            }
        }

        if (wanted < 0)
        {
            wanted = 0;
        }

        if (wanted != _wanted)
        {
            int old = _wanted;
            int newLevel = wanted;
            if (newLevel > _wantedPeak)
            {
                _wantedPeak = newLevel;
            }

            bool escaped = newLevel == 0 && old > 0;
            int peak = escaped ? _wantedPeak : Math.Max(old, newLevel);
            _wanted = newLevel;
            if (newLevel == 0)
            {
                _wantedPeak = 0;
            }

            _events.Add(new WantedLevelChanged
            {
                OldLevel = old,
                NewLevel = newLevel,
                PeakLevel = peak,
                Escaped = escaped,
                At = Now,
            });
            Log(LogLevel.Info, "Vendetta: wanted level " + old + " -> " + newLevel + (escaped ? " (escaped)" : string.Empty));
        }
    }

    private void UpdateClock()
    {
        if (_hClockHours != 0)
        {
            Begin();
            if (Invoke(_hClockHours))
            {
                _clockHours = (int)_ctx->Returns[0];
            }
        }

        if (_hClockMinutes != 0)
        {
            Begin();
            if (Invoke(_hClockMinutes))
            {
                _clockMinutes = (int)_ctx->Returns[0];
            }
        }

        if (_hClockYear != 0)
        {
            Begin();
            if (Invoke(_hClockYear))
            {
                _clockYear = (int)_ctx->Returns[0];
            }
        }

        if (_hClockMonth != 0)
        {
            Begin();
            if (Invoke(_hClockMonth))
            {
                _clockMonth = (int)_ctx->Returns[0];
            }
        }

        if (_hClockDay != 0)
        {
            Begin();
            if (Invoke(_hClockDay))
            {
                _clockDay = (int)_ctx->Returns[0];
            }
        }

        int minuteOfDay = Math.Max(0, Math.Min(1439, (_clockHours * 60) + _clockMinutes));
        long? dateMinutes = DateMinutesFrom1900(_clockYear, _clockMonth, _clockDay);
        if (dateMinutes.HasValue)
        {
            _hasGameDate = true;
            _dateMinutes = dateMinutes.Value;
        }
        else
        {
            _hasGameDate = false;
            if (_lastMinuteOfDay >= 0)
            {
                int delta = (minuteOfDay - _lastMinuteOfDay + 1440) % 1440;
                // More than half a day forward in one read is the clock going back (a checkpoint): not counted.
                if (delta <= 720)
                {
                    _sessionMinutes += delta;
                }
            }

            _lastMinuteOfDay = minuteOfDay;
        }
    }

    /// <summary>Minutes from 1900-01-01 00:00 to the start of the game's day, or null when the date is implausible.</summary>
    internal static long? DateMinutesFrom1900(int year, int month, int dayOfMonth)
    {
        if (year < 1900 || year > 9999)
        {
            return null;
        }

        int monthIndex = month >= 12 ? month - 1 : month;
        monthIndex = Math.Max(0, Math.Min(11, monthIndex));
        var date = new DateTime(year, monthIndex + 1, 1, 0, 0, 0, DateTimeKind.Utc)
            .AddDays(Math.Max(1, Math.Min(31, dayOfMonth)) - 1);
        return ((long)Math.Floor((date - ClockEpoch).TotalDays) * 1440L);
    }

    // --------------------------------------------------------------- spawning

    private void PollSpawns(long nowMs)
    {
        if (_records.Count == 0)
        {
            return;
        }

        foreach (PedRecord rec in new List<PedRecord>(_records.Values))
        {
            if (rec.Resolved || rec.Failed || rec.DespawnRequested)
            {
                continue;
            }

            if (nowMs - rec.LastFindMs < 250)
            {
                continue;
            }

            rec.LastFindMs = nowMs;

            if (!rec.CreateCalled)
            {
                if (rec.ModelRequested && nowMs > rec.ModelDeadlineMs)
                {
                    rec.Failed = true;
                    ReleaseModel(rec);
                    Log(LogLevel.Warning, "Vendetta: spawn " + rec.Value + " timed out waiting for model 0x" + rec.ModelHash.ToString("X16") + " to load.");
                    continue;
                }

                if (rec.ModelRequested && _hModelLoaded != 0)
                {
                    Begin();
                    ArgU64(rec.ModelHash);
                    bool loaded = Invoke(_hModelLoaded) && (_ctx->Returns[0] & 0xFF) != 0;
                    if (!loaded)
                    {
                        continue;
                    }
                }

                // Remember nearby peds before creation so an existing ambient ped of the same model is
                // never claimed as the freshly spawned one.
                rec.PreExistingHandles = CaptureNearbyHandles();
                Begin();
                ArgU64(rec.ModelHash);
                ArgVec3(rec.SpawnPos);
                ArgF32(rec.HeadingRad);
                bool createOk = Invoke(_hCreatePed);
                uint createResult = (uint)_ctx->Returns[0];
                if (createOk && createResult != 0)
                {
                    rec.CreateCalled = true;
                    rec.PendingUntilMs = nowMs + 15000;
                    Log(LogLevel.Info, "Vendetta: spawn create accepted " + rec.Value + " model=" + rec.ModelKey + " pos=(" + rec.SpawnPos.X.ToString("F1", CultureInfo.InvariantCulture) + "," + rec.SpawnPos.Y.ToString("F1", CultureInfo.InvariantCulture) + "," + rec.SpawnPos.Z.ToString("F1", CultureInfo.InvariantCulture) + ")");
                }
                else
                {
                    rec.Failed = true;
                    ReleaseModel(rec);
                    Log(LogLevel.Warning, "Vendetta: spawn refused model=" + rec.ModelKey + " pos=(" + rec.SpawnPos.X.ToString("F1", CultureInfo.InvariantCulture) + "," + rec.SpawnPos.Y.ToString("F1", CultureInfo.InvariantCulture) + "," + rec.SpawnPos.Z.ToString("F1", CultureInfo.InvariantCulture) + ") status=" + createOk + " result=" + createResult);
                }

                continue;
            }

            if (nowMs > rec.PendingUntilMs)
            {
                rec.Failed = true;
                ReleaseModel(rec);
                Log(LogLevel.Warning, "Vendetta: spawn " + rec.Value + " timed out waiting for the game ped.");
                continue;
            }

            if (!TryFindClosestPed(rec, out ulong foundLo, out ulong foundHi))
            {
                continue;
            }

            if (IsHandleClaimed(foundLo, foundHi, rec))
            {
                continue;
            }

            rec.Resolved = true;
            rec.HandleLo = foundLo;
            rec.HandleHi = foundHi;
            rec.FightHealthInitialized = false;
            ReleaseModel(rec);
            Log(LogLevel.Info, "Vendetta: spawn " + rec.Value + " resolved to ped 0x" + foundHi.ToString("X8") + ":" + foundLo.ToString("X8"));

            if (rec.DespawnRequested)
            {
                DeleteResolved(rec, "late despawn");
                continue;
            }

            ConfigureSpawnedPed(rec);
            if (rec.BehaviorSet)
            {
                ApplyBehavior(rec);
            }
        }
    }

    private HashSet<HandleKey>? CaptureNearbyHandles()
    {
        if (_hNearbyPeds == 0 || (_playerLo == 0 && _playerHi == 0))
        {
            return null;
        }

        _nearbyBuf[0] = 0;
        Begin();
        ArgHandle(_playerLo, _playerHi);
        ArgPtr(_nearbyBuf);
        ArgI32(-1);
        if (!Invoke(_hNearbyPeds))
        {
            return null;
        }

        var handles = new List<HandleKey>();
        if (!ViseMemory.TryReadEntityArray(_nearbyBuf[0], handles))
        {
            return null;
        }

        return new HashSet<HandleKey>(handles);
    }

    private bool TryFindClosestPed(PedRecord rec, out ulong lo, out ulong hi)
    {
        lo = 0;
        hi = 0;
        if (_hClosestPed == 0 || _hEntityModel == 0)
        {
            return false;
        }

        Vec3 pos = rec.SpawnPos;
        _outPed[0] = 0;
        _outPed[1] = 0;
        Begin();
        ArgVec3(pos);
        ArgF32(8.0f);
        ArgBool(true);
        ArgBool(true);
        ArgPtr(_outPed);
        ArgBool(false);
        ArgBool(false);
        ArgBool(false);
        ArgBool(false);
        if (!Invoke(_hClosestPed))
        {
            return false;
        }

        if ((_ctx->Returns[0] & 0xFF) == 0)
        {
            return false;
        }

        lo = _outPed[0];
        hi = _outPed[1];
        if (lo == 0 && hi == 0)
        {
            return false;
        }

        // Require a working model read and the exact model this request asked for.
        Begin();
        ArgHandle(lo, hi);
        if (!Invoke(_hEntityModel))
        {
            return false;
        }

        if (_ctx->Returns[0] != rec.ModelHash)
        {
            lo = 0;
            hi = 0;
            return false;
        }

        if (rec.PreExistingHandles != null && rec.PreExistingHandles.Contains(new HandleKey(lo, hi)))
        {
            lo = 0;
            hi = 0;
            return false;
        }

        return true;
    }

    private bool IsHandleClaimed(ulong lo, ulong hi, PedRecord self)
    {
        foreach (PedRecord other in _records.Values)
        {
            if (!ReferenceEquals(other, self) && other.Resolved && other.HandleLo == lo && other.HandleHi == hi)
            {
                return true;
            }
        }

        return false;
    }

    private void ConfigureSpawnedPed(PedRecord rec)
    {
        ulong lo = rec.HandleLo;
        ulong hi = rec.HandleHi;
        int maxHealth = 200 + (Math.Max(1, Math.Min(20, rec.Power)) * 25);

        // Match VISE's configure_spawned_ped hygiene for async-created peds.
        if (_hSetVisible != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgBool(true);
            Invoke(_hSetVisible);
        }

        if (_hSetAlpha != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgI32(255);
            ArgBool(false);
            Invoke(_hSetAlpha);
        }

        if (_hSetMissionEntity != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgBool(true);
            ArgBool(true);
            Invoke(_hSetMissionEntity);
        }

        if (_hPlaceOnGround != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgBool(false);
            Invoke(_hPlaceOnGround);
        }

        // Never let the ped leave the fight; critical hits stay off so its configured accuracy decides.
        CallSetConfigFlag(lo, hi, 222, true);
        CallSetConfigFlag(lo, hi, 209, true);
        CallSetBlocking(lo, hi, false);

        if (_hSetPedMaxHealth != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgI32(maxHealth);
            Invoke(_hSetPedMaxHealth);
        }

        if (_hSetCombatAttributes != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgI32(7); // AlwaysFight
            ArgBool(true);
            Invoke(_hSetCombatAttributes);

            Begin();
            ArgHandle(lo, hi);
            ArgI32(79); // PerfectAccuracy
            ArgBool(false);
            Invoke(_hSetCombatAttributes);

            Begin();
            ArgHandle(lo, hi);
            ArgI32(8); // AlwaysFlee
            ArgBool(false);
            Invoke(_hSetCombatAttributes);
        }

        if (_hSetPedAccuracy != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgI32(rec.RequestedAccuracy);
            Invoke(_hSetPedAccuracy);
        }

        if (_hGiveWeaponCollection != 0)
        {
            if (rec.IsPolice)
            {
                Begin();
                ArgHandle(lo, hi);
                ArgU64(0x00000000ADBC0C67UL); // lo_police_officer, the only collection verified on 1.0.2.1
                ArgU64(0x00000000066532DDUL); // LoadOut add-reason hash
                bool ok = Invoke(_hGiveWeaponCollection);
                if (!ok)
                {
                    Log(LogLevel.Warning, "Vendetta: police weapon collection failed for ped " + rec.Value);
                }
            }
            else
            {
                Log(LogLevel.Warning, "Vendetta: no verified weapon collection for faction " + rec.FactionId + " (categories=" + string.Join(",", rec.WeaponCategories) + "); ped " + rec.Value + " keeps the game's default loadout.");
            }
        }

        rec.HealthRatio = 1f;
        Log(LogLevel.Info, "Vendetta: configured ped " + rec.Value + " hp=" + maxHealth + " acc=" + rec.RequestedAccuracy + " faction=" + rec.FactionId + " model=" + rec.ModelKey);
    }

    private void CallSetConfigFlag(ulong lo, ulong hi, int flag, bool value)
    {
        if (_hSetPedConfigFlag == 0)
        {
            return;
        }

        Begin();
        ArgHandle(lo, hi);
        ArgI32(flag);
        ArgBool(value);
        Invoke(_hSetPedConfigFlag);
    }

    private void CallSetBlocking(ulong lo, ulong hi, bool value)
    {
        if (_hSetBlockingEvents == 0)
        {
            return;
        }

        Begin();
        ArgHandle(lo, hi);
        ArgBool(value);
        Invoke(_hSetBlockingEvents);
    }

    private void ApplyBehavior(PedRecord rec)
    {
        if (!rec.Resolved || rec.DeadReported || rec.DespawnRequested)
        {
            return;
        }

        if (rec.Behavior == BehaviorKind.Flee)
        {
            // No flee-task native verified on 1.0.2.1 yet; the ped stays passive and flees in outcome only.
            return;
        }

        ulong targetLo = _playerLo;
        ulong targetHi = _playerHi;
        if (!rec.BehaviorTarget.IsNone && _records.TryGetValue(rec.BehaviorTarget.Value, out PedRecord? targetRec) && targetRec.Resolved)
        {
            targetLo = targetRec.HandleLo;
            targetHi = targetRec.HandleHi;
        }

        if (_hTaskCombatPed == 0)
        {
            return;
        }

        CallSetBlocking(rec.HandleLo, rec.HandleHi, false);
        Begin();
        ArgHandle(rec.HandleLo, rec.HandleHi);
        ArgHandle(targetLo, targetHi);
        ArgI32(0);
        ArgI32(16);
        ArgI32(0);
        ArgI32(0);
        bool ok = Invoke(_hTaskCombatPed);
        Log(ok ? LogLevel.Info : LogLevel.Warning, "Vendetta: TaskCombatPed " + rec.Value.ToString(CultureInfo.InvariantCulture) + " -> target " + (ok ? "accepted" : "failed"));
    }

    // ----------------------------------------------------------- ped tracking

    private void PollResolvedPeds(long nowMs)
    {
        foreach (PedRecord rec in new List<PedRecord>(_records.Values))
        {
            if (!rec.Resolved || rec.Deleted)
            {
                continue;
            }

            RefreshPed(rec, force: false);

            if (rec.DespawnRequested)
            {
                // Deferred despawns wait until the ped is dead, or offscreen and far enough away.
                if (rec.PendingOffscreenDespawn)
                {
                    bool onScreen = rec.Alive && IsOnScreen(rec.HandleLo, rec.HandleHi);
                    float distance = FlatDistance(rec.Position, _playerPos);
                    if (!CanDeleteDeferred(rec.Alive, onScreen, distance, _despawnDistance))
                    {
                        continue;
                    }
                }

                DeleteResolved(rec, rec.PendingOffscreenDespawn ? "despawn offscreen/far" : "despawn");
                continue;
            }

            if (!rec.Alive && !rec.DeadReported)
            {
                rec.DeadReported = true;
                _events.Add(new PedDied
                {
                    Ped = new PedHandle(rec.Value),
                    Killer = PedHandle.None,
                    Cause = DamageCause.Unknown,
                    At = Now,
                });
                Log(LogLevel.Info, "Vendetta: ped " + rec.Value + " (rival) died.");
            }
        }
    }

    private void RefreshPed(PedRecord rec, bool force)
    {
        if (!rec.Resolved)
        {
            return;
        }

        long nowMs = _mono.ElapsedMilliseconds;
        if (!force && nowMs - rec.LastRefreshMs < 200)
        {
            return;
        }

        rec.LastRefreshMs = nowMs;
        ulong lo = rec.HandleLo;
        ulong hi = rec.HandleHi;

        Vec3 pos = ReadCoords(lo, hi, true);
        if (IsFinite(pos))
        {
            rec.Position = pos;
        }

        int health = ReadInt(_hEntityHealth, lo, hi);
        int max = Math.Max(1, ReadInt(_hGetPedMaxHealth, lo, hi));
        if (max <= 1)
        {
            max = 200 + (Math.Max(1, Math.Min(20, rec.Power)) * 25);
        }

        rec.HealthRatio = Math.Max(0f, Math.Min(1f, (float)health / max));

        bool dead = health <= 0;
        if (!dead && _hEntityDead != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            Invoke(_hEntityDead);
            dead = (_ctx->Returns[0] & 0xFF) != 0;
        }

        if (dead)
        {
            rec.Alive = false;
        }
    }

    private void ReleaseModel(PedRecord rec)
    {
        if (rec.ModelReleased || !rec.ModelRequested)
        {
            return;
        }

        rec.ModelReleased = true;
        if (_hReleaseModel != 0)
        {
            Begin();
            ArgU64(rec.ModelHash);
            Invoke(_hReleaseModel);
        }
    }

    private void DeleteResolved(PedRecord rec, string reason)
    {
        ReleaseModel(rec);
        rec.DespawnRequested = true;
        RemoveFighter(rec.Value);
        if (!rec.Resolved || rec.Deleted)
        {
            return;
        }

        rec.Deleted = true;

        ulong lo = rec.HandleLo;
        ulong hi = rec.HandleHi;
        _resolvedHandles.Remove(new HandleKey(lo, hi));
        if (_hSetMissionEntity != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgBool(true);
            ArgBool(true);
            Invoke(_hSetMissionEntity);
        }

        if (_hDeletePed != 0)
        {
            _guidBuf[0] = lo;
            _guidBuf[1] = hi;
            Begin();
            ArgPtr(_guidBuf);
            bool ok = Invoke(_hDeletePed);
            Log(ok ? LogLevel.Info : LogLevel.Warning, "Vendetta: delete ped " + rec.Value + " (" + reason + ") " + (ok ? "send" : "failed"));
        }

        _records.Remove(rec.Value);
    }

    // ---------------------------------------------------------- fights / world

    private void PollCombat(long nowMs)
    {
        if (_lastScanMs < 0 || nowMs - _lastScanMs >= ScanIntervalMilliseconds)
        {
            _lastScanMs = nowMs;
            ScanNearbyPeds(nowMs);
        }

        UpdateTrackedFighters(nowMs);

        if (_playerDamagedThisTick && _fighters.Count > 0)
        {
            _fightLastActiveMs = nowMs;
        }

        if (!_inFight)
        {
            return;
        }

        bool allDone = true;
        foreach (FighterState fighter in _fighters.Values)
        {
            if (fighter.Alive && !fighter.Missing && !fighter.Fleeing && fighter.InCombat)
            {
                allDone = false;
                break;
            }
        }

        long quiet = nowMs - _fightLastActiveMs;
        if (quiet >= FightSilenceMilliseconds || (allDone && quiet >= FightAllDoneMilliseconds))
        {
            ResolveFight(nowMs);
        }
    }

    private void ScanNearbyPeds(long nowMs)
    {
        if (_hNearbyPeds == 0 || (_playerLo == 0 && _playerHi == 0))
        {
            MarkUnseenAmbientMissing();
            return;
        }

        _nearbyBuf[0] = 0;
        Begin();
        ArgHandle(_playerLo, _playerHi);
        ArgPtr(_nearbyBuf);
        ArgI32(-1);
        if (!Invoke(_hNearbyPeds) || !ViseMemory.TryReadEntityArray(_nearbyBuf[0], _nearbyHandles))
        {
            MarkUnseenAmbientMissing();
            return;
        }

        _scanSerial++;
        var playerKey = new HandleKey(_playerLo, _playerHi);
        foreach (HandleKey handle in _nearbyHandles)
        {
            if (handle.Equals(playerKey) || FindTrackedByHandle(handle) != null)
            {
                continue;
            }

            // The supported adapter excludes mission entities while a mission or scripted
            // scene runs; open-world activity peds also carry the mission flag, so only
            // exclude them while story content is active.
            if (_storyContentActive)
            {
                if (_hMissionEntity == 0)
                {
                    if (!_loggedStoryNoMissionNative)
                    {
                        _loggedStoryNoMissionNative = true;
                        Log(LogLevel.Warning, "Vendetta: story content active and IS_ENTITY_A_MISSION_ENTITY is unavailable; pausing ambient ped scans.");
                    }

                    continue;
                }

                if (IsStoryEntity(handle))
                {
                    continue;
                }
            }

            if (!_ambientByHandle.TryGetValue(handle, out long id))
            {
                id = _nextAmbientId++;
                var created = new AmbientPed { Id = id, Handle = handle };
                ulong model = ReadEntityModel(handle);
                created.ModelHash = model;
                created.FactionId = model != 0 && _modelFactions.TryGetValue(model, out string? factionId) ? factionId : null;
                created.ModelKey = FormatModelKey(model);
                _ambientById[id] = created;
                _ambientByHandle[handle] = id;
            }

            AmbientPed ambient = _ambientById[id];
            ambient.SeenSerial = _scanSerial;
            ambient.Missing = false;
            UpdateAmbientPed(ambient, nowMs);
        }

        MarkUnseenAmbientMissing();
    }

    private void MarkUnseenAmbientMissing()
    {
        var remove = new List<long>();
        foreach (AmbientPed ambient in _ambientById.Values)
        {
            if (ambient.SeenSerial == _scanSerial)
            {
                continue;
            }

            ambient.Missing = true;
            if (_fighters.TryGetValue(ambient.Id, out FighterState? fighter))
            {
                fighter.Missing = true;
            }
            else
            {
                remove.Add(ambient.Id);
            }
        }

        foreach (long id in remove)
        {
            AmbientPed ambient = _ambientById[id];
            _ambientByHandle.Remove(ambient.Handle);
            _ambientById.Remove(id);
            _resolvedHandles.Remove(ambient.Handle);
        }
    }

    private void UpdateAmbientPed(AmbientPed ambient, long nowMs)
    {
        HandleKey handle = ambient.Handle;
        Vec3 pos = ReadCoords(handle.Lo, handle.Hi, true);
        if (IsFinite(pos))
        {
            ambient.Position = pos;
        }

        int health = ReadInt(_hEntityHealth, handle.Lo, handle.Hi);
        int max = Math.Max(1, ReadInt(_hGetPedMaxHealth, handle.Lo, handle.Hi));
        bool dead = health <= 0;
        if (!dead && _hIsPedDeadOrDying != 0)
        {
            Begin();
            ArgHandle(handle.Lo, handle.Hi);
            ArgBool(false);
            dead = Invoke(_hIsPedDeadOrDying) && (_ctx->Returns[0] & 0xFF) != 0;
        }

        float ratio = dead ? 0f : Math.Max(0f, Math.Min(1f, (float)health / max));
        bool healthDrop = ambient.HasHealth && ratio < ambient.PreviousHealthRatio - 0.01f;
        ambient.HasHealth = true;
        ambient.PreviousHealthRatio = ratio;
        ambient.Alive = !dead;
        ambient.HealthRatio = ratio;

        bool inCombat = !dead && IsPedInCombat(handle.Lo, handle.Hi);
        bool fleeing = !dead && InvokeEntityBool(_hIsPedFleeing, handle.Lo, handle.Hi);
        bool damagedByPlayer = InvokeDamagedBy(handle.Lo, handle.Hi);
        ambient.InCombat = inCombat;
        ambient.Fleeing = fleeing;
        ambient.DamagedByPlayer = damagedByPlayer;

        // A participant whose fight was just resolved must not immediately rejoin
        // on a stale damage flag. Wait until the game clears HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY.
        if (_resolvedHandles.Contains(handle))
        {
            // A survivor re-enters the fight at once if the game says he is fighting the player again;
            // otherwise he is ignored until the stale damage relation clears.
            if (damagedByPlayer && !inCombat)
            {
                return;
            }

            _resolvedHandles.Remove(handle);
        }

        ObserveFighter(ambient.Id, false, ambient.Alive, ratio, ambient.Position, fleeing, inCombat, damagedByPlayer, healthDrop, nowMs);
    }

    private void UpdateTrackedFighters(long nowMs)
    {
        foreach (PedRecord rec in new List<PedRecord>(_records.Values))
        {
            if (!rec.Resolved || rec.Deleted || rec.DespawnRequested)
            {
                continue;
            }

            bool inFight = _fighters.ContainsKey(rec.Value);
            if (!rec.Alive && !inFight)
            {
                continue;
            }

            var handle = new HandleKey(rec.HandleLo, rec.HandleHi);
            bool inCombat = rec.Alive && IsPedInCombat(rec.HandleLo, rec.HandleHi);
            if (_resolvedHandles.Contains(handle))
            {
                if (!inCombat && InvokeDamagedBy(rec.HandleLo, rec.HandleHi))
                {
                    continue;
                }

                _resolvedHandles.Remove(handle);
            }

            bool healthDrop = rec.FightHealthInitialized && rec.HealthRatio < rec.PreviousFightHealth - 0.01f;
            rec.FightHealthInitialized = true;
            rec.PreviousFightHealth = rec.HealthRatio;
            bool fleeing = rec.Behavior == BehaviorKind.Flee;
            ObserveFighter(rec.Value, true, rec.Alive, rec.HealthRatio, rec.Position, fleeing, inCombat, false, healthDrop, nowMs);
        }

        // A tracked fighter whose record was despawned/deleted is gone from the fight.
        foreach (FighterState fighter in _fighters.Values)
        {
            if (fighter.IsTracked && !_records.ContainsKey(fighter.Key))
            {
                fighter.Missing = true;
            }
        }
    }

    private void ObserveFighter(long key, bool tracked, bool alive, float health, Vec3 pos, bool fleeing, bool inCombat, bool damagedByPlayer, bool damagedNow, long nowMs)
    {
        bool existing = _fighters.TryGetValue(key, out FighterState? fighter);
        bool joins = (alive && (inCombat || damagedByPlayer || damagedNow)) || (!alive && (existing || damagedNow));
        if (!existing)
        {
            if (!joins)
            {
                return;
            }

            fighter = new FighterState { Key = key, IsTracked = tracked };
            _fighters[key] = fighter;
            if (!_inFight)
            {
                _inFight = true;
                _fightStartMs = nowMs;
                _fightLastActiveMs = nowMs;
                _combatPlayerDied = false;
                Log(LogLevel.Info, "Vendetta: fight starting (ped " + key + ").");
            }
        }

        FighterState f = fighter!;
        bool wasAlive = f.HasReading ? f.Alive : true;
        f.HasReading = true;
        f.IsTracked = tracked;
        f.Alive = alive;
        f.HealthRatio = health;
        f.Position = pos;
        f.Fleeing = fleeing;
        f.Missing = false;
        f.InCombat = inCombat;
        f.DamagedByPlayer = damagedByPlayer;

        if (alive && (inCombat || damagedNow || (!existing && damagedByPlayer)))
        {
            _fightLastActiveMs = nowMs;
        }
        else if (wasAlive && !alive)
        {
            _fightLastActiveMs = nowMs;
        }

        if (!existing)
        {
            Log(LogLevel.Info, "Vendetta: ped " + key + (tracked ? " (mod)" : string.Empty) + " joined the fight" + (inCombat ? " (in combat)" : damagedByPlayer ? " (damaged by player)" : string.Empty) + ".");
        }
    }

    private void ResolveFight(long nowMs)
    {
        var fight = new CombatResolved
        {
            At = Now,
            PlayerDied = _combatPlayerDied,
            Killer = PedHandle.None,
            Protagonist = ActiveCharacter,
            PlayerWasMasked = false,
            Zone = ZoneAt(_playerPos),
            Street = null,
            WeaponCategory = null,
        };

        var details = new List<string>();
        foreach (FighterState f in _fighters.Values)
        {
            CombatOutcome outcome;
            if (!f.Alive)
            {
                outcome = CombatOutcome.Dead;
            }
            else if (f.Fleeing || f.Missing || FlatDistance(f.Position, _playerPos) > 60f)
            {
                outcome = CombatOutcome.Fled;
            }
            else
            {
                outcome = CombatOutcome.Alive;
            }

            float ratio = f.Alive ? Math.Max(0f, Math.Min(1f, f.HealthRatio)) : 0f;
            fight.Participants.Add(new CombatParticipant
            {
                Ped = new PedHandle(f.Key),
                Outcome = outcome,
                HealthRatio = ratio,
                WorstDamage = DamageCause.Unknown,
            });
            details.Add(f.Key + " " + outcome + " at " + (int)Math.Round(ratio * 100f) + "%");

            if (f.Alive)
            {
                HandleKey? key = null;
                if (_records.TryGetValue(f.Key, out PedRecord? rec) && rec.Resolved)
                {
                    key = new HandleKey(rec.HandleLo, rec.HandleHi);
                }
                else if (_ambientById.TryGetValue(f.Key, out AmbientPed? ambient))
                {
                    key = ambient.Handle;
                }

                if (key.HasValue)
                {
                    ClearLastDamage(key.Value);
                    _resolvedHandles.Add(key.Value);
                }
            }
        }

        if (fight.Participants.Count > 0 || _combatPlayerDied)
        {
            _events.Add(fight);
            Log(LogLevel.Info, "Vendetta: fight over after " + ((nowMs - _fightStartMs) / 1000) + " s, " + fight.Participants.Count + " peds"
                + (_combatPlayerDied ? ", player dead" : string.Empty) + (details.Count > 0 ? " (" + string.Join(", ", details) + ")" : string.Empty));
        }

        _fighters.Clear();
        _inFight = false;
        _combatPlayerDied = false;
    }

    private void ClearFightState()
    {
        _fighters.Clear();
        _inFight = false;
        _combatPlayerDied = false;
    }

    private void RemoveFighter(long key)
    {
        if (_fighters.TryGetValue(key, out FighterState? fighter))
        {
            fighter.Missing = true;
        }
    }

    private PedRecord? FindTrackedByHandle(HandleKey handle)
    {
        foreach (PedRecord rec in _records.Values)
        {
            if (rec.Resolved && rec.HandleLo == handle.Lo && rec.HandleHi == handle.Hi)
            {
                return rec;
            }
        }

        return null;
    }

    private ulong ReadEntityModel(HandleKey handle)
    {
        if (_hEntityModel == 0)
        {
            return 0;
        }

        Begin();
        ArgHandle(handle.Lo, handle.Hi);
        return Invoke(_hEntityModel) ? _ctx->Returns[0] : 0;
    }

    private bool IsStoryEntity(HandleKey handle)
    {
        if (!_storyContentActive || _hMissionEntity == 0 || !handle.IsValid)
        {
            return false;
        }

        return InvokeEntityBool(_hMissionEntity, handle.Lo, handle.Hi);
    }

    private void ClearLastDamage(HandleKey handle)
    {
        if (_hClearLastDamage == 0 || !handle.IsValid)
        {
            return;
        }

        Begin();
        ArgHandle(handle.Lo, handle.Hi);
        Invoke(_hClearLastDamage);
    }

    private bool IsPedInCombat(ulong pedLo, ulong pedHi)
    {
        if (_hIsPedInCombat == 0 || (_playerLo == 0 && _playerHi == 0))
        {
            return false;
        }

        Begin();
        ArgHandle(pedLo, pedHi);
        ArgHandle(_playerLo, _playerHi);
        return Invoke(_hIsPedInCombat) && (_ctx->Returns[0] & 0xFF) != 0;
    }

    private bool InvokeEntityBool(ulong hash, ulong lo, ulong hi)
    {
        if (hash == 0)
        {
            return false;
        }

        Begin();
        ArgHandle(lo, hi);
        return Invoke(hash) && (_ctx->Returns[0] & 0xFF) != 0;
    }

    private bool InvokeDamagedBy(ulong pedLo, ulong pedHi)
    {
        if (_hDamagedByEntity == 0 || (_playerLo == 0 && _playerHi == 0))
        {
            return false;
        }

        Begin();
        ArgHandle(pedLo, pedHi);
        ArgHandle(_playerLo, _playerHi);
        ArgBool(true);
        ArgBool(false);
        return Invoke(_hDamagedByEntity) && (_ctx->Returns[0] & 0xFF) != 0;
    }

    private bool IsOnScreen(ulong lo, ulong hi)
    {
        if (_hOnScreen == 0)
        {
            return false;
        }

        Begin();
        ArgHandle(lo, hi);
        return Invoke(_hOnScreen) && (_ctx->Returns[0] & 0xFF) != 0;
    }

    private static float FlatDistance(Vec3 a, Vec3 b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return (float)Math.Sqrt((dx * dx) + (dy * dy));
    }

    // ----------------------------------------------------------- native helpers

    private Vec3 ReadCoords(ulong lo, ulong hi, bool alive)
    {
        if (_hEntityCoords == 0)
        {
            return default;
        }

        Begin();
        ArgHandle(lo, hi);
        ArgBool(alive);
        if (!Invoke(_hEntityCoords))
        {
            return default;
        }

        return ReadVec3Return();
    }

    private int ReadInt(ulong hash, ulong lo, ulong hi)
    {
        if (hash == 0)
        {
            return 0;
        }

        Begin();
        ArgHandle(lo, hi);
        if (!Invoke(hash))
        {
            return 0;
        }

        return (int)_ctx->Returns[0];
    }

    private float GroundZ(float x, float y, float fallbackZ)
    {
        if (_hGroundZ == 0)
        {
            return fallbackZ;
        }

        _outZ[0] = fallbackZ;
        _outNormal[0] = 0;
        _outNormal[1] = 0;
        Begin();
        ArgVec3(new Vec3(x, y, fallbackZ));
        ArgPtr(_outZ);
        ArgPtr(_outNormal);
        if (Invoke(_hGroundZ) && (_ctx->Returns[0] & 0xFF) != 0 && float.IsFinite(_outZ[0]))
        {
            return _outZ[0];
        }

        return fallbackZ;
    }

    private void Begin()
    {
        *_ctx = default;
        _ctx->Size = (uint)sizeof(ViseNativeCtx);
    }

    private void ArgU64(ulong value)
    {
        _ctx->Args[_ctx->ArgCount++] = value;
    }

    private void ArgI32(int value)
    {
        ArgU64((uint)value);
    }

    private void ArgF32(float value)
    {
        ArgU64(BitConverter.SingleToUInt32Bits(value));
    }

    private void ArgBool(bool value)
    {
        ArgU64(value ? 1UL : 0UL);
    }

    private void ArgPtr(void* ptr)
    {
        ArgU64((ulong)(nuint)ptr);
    }

    private void ArgHandle(ulong lo, ulong hi)
    {
        ArgU64(lo);
        ArgU64(hi);
    }

    private void ArgVec3(Vec3 p)
    {
        ulong xy = (ulong)BitConverter.SingleToUInt32Bits(p.X) | ((ulong)BitConverter.SingleToUInt32Bits(p.Y) << 32);
        ArgU64(xy);
        ArgU64(BitConverter.SingleToUInt32Bits(p.Z));
    }

    private bool Invoke(ulong hash)
    {
        return _api.Invoke(hash, _ctx);
    }

    private Vec3 ReadVec3Return()
    {
        ulong lo = _ctx->Returns[0];
        ulong hi = _ctx->Returns[1];
        float x = BitConverter.Int32BitsToSingle((int)(lo & 0xFFFFFFFFUL));
        float y = BitConverter.Int32BitsToSingle((int)(lo >> 32));
        float z = BitConverter.Int32BitsToSingle((int)(hi & 0xFFFFFFFFUL));
        return new Vec3(x, y, z);
    }

    private string ChooseModel(SquadRequest request, int index, string? rivalModel)
    {
        IReadOnlyList<string> models = _factionSpawnModels.TryGetValue(request.FactionId ?? string.Empty, out List<string>? list)
            ? list
            : (IReadOnlyList<string>)Array.Empty<string>();
        int seed = request.RivalAppearance != null ? request.RivalAppearance.Seed : 0;

        if (index == 0)
        {
            string? own = request.RivalAppearance != null ? request.RivalAppearance.ModelKey : null;
            if (!string.IsNullOrWhiteSpace(own) && IsSpawnableKey(own!))
            {
                return own!.Trim();
            }

            if (models.Count > 1)
            {
                return models[SeedIndex(seed, models.Count)];
            }

            if (models.Count == 1)
            {
                return models[0];
            }

            return _defaultModelKey;
        }

        if (models.Count > 1)
        {
            return models[SeedIndex(seed + index, models.Count)];
        }

        if (models.Count == 1)
        {
            return models[0];
        }

        return !string.IsNullOrEmpty(rivalModel) ? rivalModel! : _defaultModelKey;
    }

    private static int SeedIndex(int seed, int count)
    {
        if (count <= 1)
        {
            return 0;
        }

        return (int)((uint)seed % (uint)count);
    }

    private static bool IsSpawnableKey(string key)
    {
        string trimmed = key.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (trimmed.Length == 16)
        {
            bool allHex = true;
            for (int i = 0; i < trimmed.Length && allHex; i++)
            {
                char c = trimmed[i];
                allHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            }

            if (allHex)
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatModelKey(ulong model)
    {
        if (model == 0)
        {
            return string.Empty;
        }

        return "0x" + model.ToString("X16", CultureInfo.InvariantCulture);
    }

    internal static Vec3 OffsetSpawn(Vec3 center, float headingDeg, int index)
    {
        if (index <= 0)
        {
            return center;
        }

        // Spread escorts along the line perpendicular to the facing direction.
        double heading = headingDeg * (Math.PI / 180.0);
        double rightX = Math.Cos(heading + (Math.PI / 2.0));
        double rightY = Math.Sin(heading + (Math.PI / 2.0));
        int side = ((index + 1) / 2) * ((index % 2 == 1) ? 1 : -1);
        double distance = side * 1.6;
        return new Vec3(center.X + (float)(rightX * distance), center.Y + (float)(rightY * distance), center.Z);
    }

    internal static bool IsFinite(Vec3 p)
    {
        return float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    }

    /// <summary>Case-insensitive MurmurHash3_x64_128 (seed 0, low 64 bits) used by GTA VI model lookups.</summary>
    internal static ulong ModelHash64(string text)
    {
        const ulong c1 = 0x87c37b91114253d5UL;
        const ulong c2 = 0x4cf5ad432745937fUL;
        byte[] bytes = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\\')
            {
                ch = '/';
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                ch = (char)(ch + 32);
            }

            bytes[i] = (byte)ch;
        }

        int len = bytes.Length;
        int nblocks = len / 16;
        ulong h1 = 0;
        ulong h2 = 0;

        for (int i = 0; i < nblocks; i++)
        {
            int b = i * 16;
            ulong k1 = 0;
            ulong k2 = 0;
            for (int j = 0; j < 8; j++)
            {
                k1 |= ((ulong)bytes[b + j]) << (j * 8);
                k2 |= ((ulong)bytes[b + 8 + j]) << (j * 8);
            }

            k1 *= c1;
            k1 = Rotl64(k1, 31);
            k1 *= c2;
            h1 ^= k1;

            h1 = Rotl64(h1, 27);
            h1 += h2;
            h1 = (h1 * 5UL) + 0x52dce729UL;

            k2 *= c2;
            k2 = Rotl64(k2, 33);
            k2 *= c1;
            h2 ^= k2;

            h2 = Rotl64(h2, 31);
            h2 += h1;
            h2 = (h2 * 5UL) + 0x38495ab5UL;
        }

        int tail = nblocks * 16;
        ulong tk1 = 0;
        ulong tk2 = 0;
        int rem = len & 15;
        for (int i = rem - 1; i >= 8; i--)
        {
            tk2 ^= ((ulong)bytes[tail + i]) << ((i - 8) * 8);
        }

        if (rem > 8)
        {
            tk2 *= c2;
            tk2 = Rotl64(tk2, 33);
            tk2 *= c1;
            h2 ^= tk2;
        }

        for (int i = Math.Min(rem, 8) - 1; i >= 0; i--)
        {
            tk1 ^= ((ulong)bytes[tail + i]) << (i * 8);
        }

        if (rem > 0)
        {
            tk1 *= c1;
            tk1 = Rotl64(tk1, 31);
            tk1 *= c2;
            h1 ^= tk1;
        }

        h1 ^= (ulong)len;
        h2 ^= (ulong)len;
        h1 += h2;
        h2 += h1;
        h1 = Fmix64(h1);
        h2 = Fmix64(h2);
        h1 += h2;
        return h1;
    }

    private static ulong Rotl64(ulong x, int r) => (x << r) | (x >> (64 - r));

    private static ulong Fmix64(ulong k)
    {
        k ^= k >> 33;
        k *= 0xff51afd7ed558ccdUL;
        k ^= k >> 33;
        k *= 0xc4ceb9fe1a85ec53UL;
        k ^= k >> 33;
        return k;
    }

    private sealed class PedRecord
    {
        public long Value;
        public long Id;
        public string FactionId = string.Empty;
        public string ModelKey = string.Empty;
        public ulong ModelHash;
        public Vec3 SpawnPos;
        public Vec3 Position;
        public float HeadingRad;
        public int RequestedAccuracy;
        public int Power;
        public bool IsPolice;
        public List<string> WeaponCategories = new List<string>();
        public bool Resolved;
        public bool Failed;
        public bool Alive = true;
        public bool DeadReported;
        public bool DespawnRequested;
        public bool PendingOffscreenDespawn;
        public bool Deleted;
        public bool BehaviorSet;
        public BehaviorKind Behavior;
        public PedHandle BehaviorTarget;
        public ulong HandleLo;
        public ulong HandleHi;
        public float HealthRatio = 1f;
        public bool FightHealthInitialized;
        public float PreviousFightHealth = 1f;
        public long PendingUntilMs;
        public long ModelDeadlineMs;
        public bool ModelRequested;
        public bool ModelReleased;
        public bool CreateCalled;
        public HashSet<HandleKey>? PreExistingHandles;
        public long LastFindMs;
        public long LastRefreshMs;
        public RivalCard? Card;
    }

    private sealed class AmbientPed
    {
        public long Id;
        public HandleKey Handle;
        public ulong ModelHash;
        public string? FactionId;
        public string ModelKey = string.Empty;
        public Vec3 Position;
        public bool Alive = true;
        public float HealthRatio = 1f;
        public bool HasHealth;
        public float PreviousHealthRatio = 1f;
        public bool InCombat;
        public bool Fleeing;
        public bool DamagedByPlayer;
        public bool Missing;
        public long SeenSerial = -1;
    }

    private sealed class FighterState
    {
        public long Key;
        public bool IsTracked;
        public bool HasReading;
        public bool Alive = true;
        public float HealthRatio = 1f;
        public Vec3 Position;
        public bool Fleeing;
        public bool Missing;
        public bool InCombat;
        public bool DamagedByPlayer;
    }
}

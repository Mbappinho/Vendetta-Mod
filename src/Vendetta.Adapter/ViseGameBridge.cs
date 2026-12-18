using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Model;

namespace Vendetta.Adapter;

internal sealed unsafe class ViseGameBridge : IGameBridge
{
    private readonly ViseNative _api;
    private readonly GameData _data;
    private readonly string _defaultModelKey;
    private readonly ulong _defaultModelHash;
    private readonly ViseNativeCtx* _ctx;
    private readonly ulong* _outPed;
    private readonly float* _outZ;
    private readonly ulong* _outNormal;
    private readonly ulong* _guidBuf;
    private readonly Dictionary<long, PedRecord> _records = new Dictionary<long, PedRecord>();
    private readonly List<GameEvent> _events = new List<GameEvent>();
    private readonly Stopwatch _mono = Stopwatch.StartNew();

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
    private readonly ulong _hModelValid;
    private readonly ulong _hModelLoaded;
    private readonly ulong _hRequestModel;
    private readonly ulong _hReleaseModel;

    private long _nextPlaceholder = -1;
    private long _nextSquad = 0;
    private long _nextRecordId = 0;
    private double _playedSeconds;
    private long _frame;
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
    private bool _loggedMissingPlayer;
    private bool _loggedPlayerReady;
    private bool _gameplayActive;
    private bool _safeLogged;
    private string _lastGateReason = string.Empty;
    private double _safeSeconds;
    private bool _controlSeen;
    private bool _loggedAwaitingControl;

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

        _hCreatePed = _api.Resolve("VISE::_CREATE_PED", 0);
        _hClosestPed = _api.Resolve("PED::GET_CLOSEST_PED", 0x58807E9B3CC54789UL);
        _hEntityModel = _api.Resolve("ENTITY::GET_ENTITY_MODEL", 0x6DEF2C9A2589560CUL);
        _hEntityCoords = _api.Resolve("ENTITY::GET_ENTITY_COORDS", 0x6C660BB25792A0F9UL);
        _hEntityHealth = _api.Resolve("ENTITY::GET_ENTITY_HEALTH", 0x158C3F087DC97878UL);
        _hEntityDead = _api.Resolve("ENTITY::IS_ENTITY_DEAD", 0x18AFB44582A4E077UL);
        _hEntityExists = _api.Resolve("ENTITY::DOES_ENTITY_EXIST", 0xD1F0E9882BD42914UL);
        _hSetMissionEntity = _api.Resolve("ENTITY::SET_ENTITY_AS_MISSION_ENTITY", 0xF7D1A79123E63D77UL);
        _hSetVisible = _api.Resolve("ENTITY::SET_ENTITY_VISIBLE", 0x37B27ED0E86B4B03UL);
        _hSetAlpha = _api.Resolve("ENTITY::SET_ENTITY_ALPHA", 0xE2618458F20896D4UL);
        _hPlaceOnGround = _api.Resolve("ENTITY::PLACE_ENTITY_ON_GROUND_PROPERLY", 0x6188D2D66A786EC4UL);
        _hPlayerPlaying = _api.Resolve("PLAYER::IS_PLAYER_PLAYING", 0x93551A734004CA67UL);
        _hScreenFadedIn = _api.Resolve("CAM::IS_SCREEN_FADED_IN", 0x0430B50DC8065BD9UL);
        _hCinematicCam = _api.Resolve("CAM::IS_CINEMATIC_CAM_RENDERING", 0xCE552407408387F8UL);
        _hInterpToScriptCam = _api.Resolve("CAM::IS_INTERPOLATING_TO_SCRIPT_CAMS", 0x82BEAB87BC5462A5UL);
        _hInterpFromScriptCam = _api.Resolve("CAM::IS_INTERPOLATING_FROM_SCRIPT_CAMS", 0x138F8EF9DAEDBE35UL);
        _hControlPressed = _api.Resolve("PAD::IS_CONTROL_PRESSED", 0x6A8DA5B50C5DE432UL);
        _hDeletePed = _api.Resolve("PED::DELETE_PED", 0x066C9A3A33F10EBFUL);
        _hGetWanted = _api.Resolve("PLAYER::GET_PLAYER_WANTED_LEVEL", 0xF6740262543ACD06UL);
        _hPlayerPed = _api.Resolve("PLAYER::GET_PLAYER_PED", 0x2DFE46C8D8A0DAA1UL);
        _hPlayerId = _api.Resolve("PLAYER::PLAYER_PED_ID", 0x6471F11FF69D8A77UL);
        _hClockHours = _api.Resolve("CLOCK::GET_CLOCK_HOURS", 0x3D4E6E6637D30DF7UL);
        _hClockMinutes = _api.Resolve("CLOCK::GET_CLOCK_MINUTES", 0x47DC2440B1E9DDCEUL);
        _hGroundZ = _api.Resolve("MISC::GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD", 0x9CE61954D5D63565UL);
        _hIsPedInAnyVehicle = _api.Resolve("PED::IS_PED_IN_ANY_VEHICLE", 0xE2DA35F466854298UL);
        _hSetCombatAttributes = _api.Resolve("PED::SET_PED_COMBAT_ATTRIBUTES", 0xF86A1FE660886B8CUL);
        _hSetPedAccuracy = _api.Resolve("PED::SET_PED_ACCURACY", 0xE2B62149851047A3UL);
        _hSetPedMaxHealth = _api.Resolve("PED::SET_PED_MAX_HEALTH", 0xB0CBE62C0A09C873UL);
        _hSetPedConfigFlag = _api.Resolve("PED::SET_PED_CONFIG_FLAG", 0x40BE3B9CE6EC01B3UL);
        _hSetBlockingEvents = _api.Resolve("PED::SET_BLOCKING_OF_NON_TEMPORARY_EVENTS", 0x9268240B607556B2UL);
        _hGiveWeaponCollection = _api.Resolve("WEAPON::_GIVE_WEAPON_COLLECTION_TO_PED", 0x338DA2FB7665FB50UL);
        _hTaskCombatPed = _api.Resolve("TASK::TASK_COMBAT_PED", 0xF8453B7B0E991B7BUL);
        _hGetPedMaxHealth = _api.Resolve("PED::GET_PED_MAX_HEALTH", 0x17CDB10CB8FF5BE9UL);
        _hModelValid = _api.Resolve("STREAMING::IS_MODEL_VALID", 0xF848F103C6D37271UL);
        _hModelLoaded = _api.Resolve("STREAMING::HAS_MODEL_LOADED", 0x622A2E49ED7C4747UL);
        _hRequestModel = _api.Resolve("STREAMING::REQUEST_MODEL", 0x9DB903CF05D701C5UL);
        _hReleaseModel = _api.Resolve("STREAMING::SET_MODEL_AS_NO_LONGER_NEEDED", 0xD742B065B5269106UL);

        if (_hCreatePed == 0)
        {
            Log(LogLevel.Error, "Vendetta: VISE::_CREATE_PED could not be resolved; spawning is disabled.");
        }
    }

    public void SetClockDayLength(double realMinutesPerGameDay)
    {
        _realMinutesPerGameDay = realMinutesPerGameDay > 0 ? realMinutesPerGameDay : 144.0;
    }

    private double _realMinutesPerGameDay = 144.0;

    // ---------------------------------------------------------------- state

    public GameClock Now
    {
        get
        {
            double msPerDay = _realMinutesPerGameDay * 60_000.0;
            int day = 1 + (int)((_playedSeconds * 1000.0) / msPerDay);
            int minute = (_clockHours * 60) + _clockMinutes;
            if (minute < 0 || minute > 1439)
            {
                minute = 0;
            }

            return new GameClock(day, minute, (long)(_playedSeconds * 1000.0));
        }
    }

    public Vec3 PlayerPosition => _playerPos;

    public ProtagonistSlot ActiveCharacter => ProtagonistSlot.P1;

    public int WantedLevel => _wanted;

    public bool IsPlayerMasked => false;

    public bool IsStoryContentActive => !_playerValid;

    public bool IsPlayerInSafeArea => !_playerValid;

    public PlayerTravelMode PlayerTravel => _travel;

    public string? ZoneAt(Vec3 position) => "vice_city";

    public Vec3? FindSpawnPoint(Vec3 near, float minDistance, float maxDistance)
    {
        _spawnCounter += 1.0;
        double angle = _spawnCounter * 2.399963229728653;
        double fraction = (_spawnCounter * 0.6180339887498949) % 1.0;
        float radius = minDistance + ((maxDistance - minDistance) * (float)fraction);
        float x = near.X + ((float)Math.Cos(angle) * radius);
        float y = near.Y + ((float)Math.Sin(angle) * radius);
        float z = GroundZ(x, y, near.Z);
        // On water the ground probe returns the seabed far below the player; keep
        // the spawn near the player's plane instead of underwater.
        if (z < near.Z - 3f)
        {
            z = near.Z;
        }

        var point = new Vec3(x, y, z);
        if (!IsFinite(point))
        {
            return null;
        }

        return point;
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
            if (!rec.Alive && rec.DespawnRequested)
            {
                return null;
            }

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
        if (_hCreatePed == 0 || !_playerValid)
        {
            Log(LogLevel.Warning, "Vendetta: SpawnSquad refused (create=" + (_hCreatePed != 0) + ", player=" + _playerValid + ").");
            return null;
        }

        string modelKey = ChooseModel(request);
        ulong modelHash = modelKey == _defaultModelKey ? _defaultModelHash : ModelHash64(modelKey);
        int count = 1 + Math.Max(0, request.EscortCount);
        count = Math.Max(1, Math.Min(count, 8));
        float headingRad = request.Heading * (float)(Math.PI / 180.0);
        long nowMs = _mono.ElapsedMilliseconds;

        var squad = new SpawnedSquad { Handle = new SquadHandle(++_nextSquad) };
        int accepted = 0;
        for (int i = 0; i < count; i++)
        {
            Vec3 pos = OffsetSpawn(request.Position, request.Heading, i);
            long placeholder = _nextPlaceholder--;
            var rec = new PedRecord
            {
                Value = placeholder,
                Id = ++_nextRecordId,
                FactionId = request.FactionId,
                ModelKey = modelKey,
                ModelHash = modelHash,
                SpawnPos = pos,
                Position = pos,
                HeadingRad = headingRad,
                Alive = true,
                HealthRatio = 1f,
                Resolved = false,
                PendingUntilMs = nowMs + 15000,
                RequestedAccuracy = (int)(40.0 + (Math.Max(0.0, request.AccuracyBonus) * 40.0)),
                Power = request.Power,
            };

            // Asynchronous model request; PollSpawns waits for HAS_MODEL_LOADED
            // before calling VISE::_CREATE_PED (an unloaded model spawn silently
            // never arrives).
            if (_hRequestModel != 0)
            {
                Begin();
                ArgU64(modelHash);
                Invoke(_hRequestModel);
            }

            rec.ModelRequested = true;
            rec.ModelDeadlineMs = nowMs + 8000;
            rec.PendingUntilMs = nowMs + 25000;
            _records[placeholder] = rec;
            accepted++;
            Log(LogLevel.Info, string.Format(
                "Vendetta: spawn queued {0} model={1} 0x{2:X16} pos=({3:F1},{4:F1},{5:F1}) role={6}",
                placeholder, modelKey, modelHash, pos.X, pos.Y, pos.Z, i == 0 ? "rival" : "escort"));

            if (i == 0)
            {
                if (accepted == 0)
                {
                    return null;
                }

                squad.Rival = new PedHandle(placeholder);
            }
            else if (accepted > 0)
            {
                squad.Escort.Add(new PedHandle(placeholder));
            }
        }

        return accepted > 0 ? squad : null;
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
            return;
        }

        DeleteResolved(rec, "despawn");
    }

    public void Notify(string text)
    {
        Log(LogLevel.Info, "Vendetta: " + text);
    }

    public void Subtitle(string text, int durationMilliseconds)
    {
        Log(LogLevel.Info, "Vendetta [subtitle]: " + text);
    }

    public void ShowIntroCard(RivalCard card)
    {
        Log(LogLevel.Info, "Vendetta: intro card " + card.Name + " - " + card.RankName + " (" + card.FactionName + ") " + card.Context);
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
        _frame++;
        if (dt < 0)
        {
            dt = 0;
        }

        if (!UpdateGate(dt))
        {
            return;
        }

        UpdatePlayer(dt);
        if (!_gameplayActive)
        {
            return;
        }

        UpdateClock();

        long nowMs = _mono.ElapsedMilliseconds;
        PollSpawns(nowMs);
        PollResolvedPeds(nowMs);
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
            _playerValid = false;
            _playerAlive = false;
            return false;
        }

        _safeSeconds += dt;
        if (_lastGateReason != "safe")
        {
            _lastGateReason = "safe";
            _loggedAwaitingControl = false;
            Log(LogLevel.Info, "Vendetta: base gameplay state after " + _safeSeconds.ToString("F1") + "s (playing, faded in, cinematic=false, interpTo=" + interpTo + ", interpFrom=" + interpFrom + "); waiting for player control input.");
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

        _gameplayActive = true;
        return true;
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

        _playerAlive = !dead;
        if (wasAlive && dead && hadPlayer && !_playerDeadReported)
        {
            _playerDeadReported = true;
            _events.Add(new PlayerDied { Responsible = PedHandle.None, At = Now });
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
    }

    private void PollSpawns(long nowMs)
    {
        if (_records.Count == 0)
        {
            return;
        }

        foreach (PedRecord rec in new List<PedRecord>(_records.Values))
        {
            if (rec.Resolved || rec.Failed)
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
                if (nowMs > rec.ModelDeadlineMs)
                {
                    rec.Failed = true;
                    ReleaseModel(rec);
                    Log(LogLevel.Warning, "Vendetta: spawn " + rec.Value + " timed out waiting for model 0x" + rec.ModelHash.ToString("X16") + " to load.");
                    continue;
                }

                if (_hModelLoaded != 0)
                {
                    Begin();
                    ArgU64(rec.ModelHash);
                    bool loaded = Invoke(_hModelLoaded) && (_ctx->Returns[0] & 0xFF) != 0;
                    if (!loaded)
                    {
                        continue;
                    }
                }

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
                    Log(LogLevel.Info, "Vendetta: spawn create accepted " + rec.Value + " model=" + rec.ModelKey + " pos=(" + rec.SpawnPos.X.ToString("F1") + "," + rec.SpawnPos.Y.ToString("F1") + "," + rec.SpawnPos.Z.ToString("F1") + ")");
                }
                else
                {
                    rec.Failed = true;
                    ReleaseModel(rec);
                    Log(LogLevel.Warning, "Vendetta: spawn refused model=" + rec.ModelKey + " pos=(" + rec.SpawnPos.X.ToString("F1") + "," + rec.SpawnPos.Y.ToString("F1") + "," + rec.SpawnPos.Z.ToString("F1") + ") status=" + createOk + " result=" + createResult);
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

            ulong foundLo;
            ulong foundHi;
            if (!TryFindClosestPed(rec.SpawnPos, out foundLo, out foundHi))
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

    private bool TryFindClosestPed(Vec3 pos, out ulong lo, out ulong hi)
    {
        lo = 0;
        hi = 0;
        if (_hClosestPed == 0)
        {
            return false;
        }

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

        // Only accept a ped of the requested model when the native is available.
        if (_hEntityModel != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            if (Invoke(_hEntityModel))
            {
                ulong model = _ctx->Returns[0];
                bool matched = false;
                foreach (PedRecord rec in _records.Values)
                {
                    if (!rec.Resolved && rec.ModelHash == model)
                    {
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    // The closest ped belongs to another spawn request, retry next poll.
                    return false;
                }
            }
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
        int health = maxHealth;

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

        // Never let the ped leave the fight or score critical hits.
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
            ArgBool(true);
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
            ArgI32(Math.Max(10, Math.Min(95, rec.RequestedAccuracy)));
            Invoke(_hSetPedAccuracy);
        }

        if (_hGiveWeaponCollection != 0)
        {
            Begin();
            ArgHandle(lo, hi);
            ArgU64(0x00000000ADBC0C67UL); // lo_police_officer loadout
            ArgU64(0x00000000066532DDUL); // reason hash from VISE cookbook
            bool ok = Invoke(_hGiveWeaponCollection);
            if (!ok)
            {
                Log(LogLevel.Warning, "Vendetta: weapon collection native failed for ped " + rec.Value);
            }
        }

        rec.HealthRatio = 1f;
        Log(LogLevel.Info, "Vendetta: configured ped " + rec.Value + " hp=" + health + " acc=" + rec.RequestedAccuracy + " weapon=police_loadout");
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
            // No flee-task native verified yet; keep the ped passive for now.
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
        Log(ok ? LogLevel.Info : LogLevel.Warning, "Vendetta: TaskCombatPed " + rec.Value.ToString() + " -> player " + (ok ? "accepted" : "failed"));
    }

    private void PollResolvedPeds(long nowMs)
    {
        foreach (PedRecord rec in new List<PedRecord>(_records.Values))
        {
            if (!rec.Resolved || rec.DespawnRequested)
            {
                continue;
            }

            RefreshPed(rec, force: false);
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
        if (!rec.Resolved || rec.Deleted)
        {
            rec.DespawnRequested = true;
            return;
        }

        rec.Deleted = true;
        rec.DespawnRequested = true;

        ulong lo = rec.HandleLo;
        ulong hi = rec.HandleHi;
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

    private string ChooseModel(SquadRequest request)
    {
        string key = request.RivalAppearance.ModelKey;
        if (!string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        FactionDefinition? faction = _data.Faction(request.FactionId);
        if (faction != null)
        {
            // adapterKeys.gta6.spawnModels is adapter-specific JSON.
            if (faction.AdapterKeys.TryGetValue("gta6", out Newtonsoft.Json.Linq.JToken? token) && token is Newtonsoft.Json.Linq.JObject obj)
            {
                Newtonsoft.Json.Linq.JArray? list = obj["spawnModels"] as Newtonsoft.Json.Linq.JArray;
                if (list != null && list.Count > 0)
                {
                    string? candidate = list[0]?.ToString();
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        return candidate!;
                    }
                }
            }
        }

        return _defaultModelKey;
    }

    private static Vec3 OffsetSpawn(Vec3 center, float headingDeg, int index)
    {
        if (index == 0)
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

    private static bool IsFinite(Vec3 p)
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
        public bool Resolved;
        public bool Failed;
        public bool Alive = true;
        public bool DeadReported;
        public bool DespawnRequested;
        public bool Deleted;
        public bool BehaviorSet;
        public BehaviorKind Behavior;
        public PedHandle BehaviorTarget;
        public ulong HandleLo;
        public ulong HandleHi;
        public float HealthRatio = 1f;
        public long PendingUntilMs;
        public long ModelDeadlineMs;
        public bool ModelRequested;
        public bool ModelReleased;
        public bool CreateCalled;
        public long LastFindMs;
        public long LastRefreshMs;
        public RivalCard? Card;
    }
}

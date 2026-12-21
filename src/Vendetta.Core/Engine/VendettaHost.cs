using System;
using System.Collections.Generic;
using System.Reflection;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Persistence;
using Vendetta.Core.World;

namespace Vendetta.Core.Engine;

/// <summary>
/// What an adapter actually runs: the engine of the current save slot plus its persistence.
/// It writes the mod's state when the game saves, swaps in the right state when the game loads,
/// and never lets the mod's calendar go backwards.
/// </summary>
public sealed class VendettaHost
{
    private readonly GameData _data;
    private readonly BalanceSettings _balance;
    private readonly SaveStore _store;
    private readonly SaveSerializer _serializer;
    private readonly BackgroundSaveWriter _writer;
    private readonly Func<ulong> _seedSource;
    private readonly HashSet<string> _readOnlySlots = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<EngineEvent> _outbox = new List<EngineEvent>();
    private bool _olderSaveWarned;

    public VendettaHost(GameData data, BalanceSettings balance, SaveStore store, string gameId, Func<ulong>? seedSource = null, SaveSerializer? serializer = null)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        GameId = gameId ?? string.Empty;
        _serializer = serializer ?? new SaveSerializer();
        _writer = new BackgroundSaveWriter(store, _serializer.CurrentVersion);
        _seedSource = seedSource ?? NewSeed;
    }

    public string GameId { get; }

    public EngineOptions Options { get; } = new EngineOptions();

    public BackgroundSaveWriter Writer => _writer;

    /// <summary>The engine of the current slot, or null before <see cref="Start"/>.</summary>
    public VendettaEngine? Engine { get; private set; }

    public string SlotKey { get; private set; } = SaveStore.DefaultSlot;

    public int DayOffset { get; private set; }

    public static string ModVersion =>
        typeof(VendettaHost).GetTypeInfo().Assembly.GetName().Version?.ToString() ?? "0.0.0";

    /// <summary>Loads the slot the game is on, or starts a new playthrough if it has no Vendetta save.</summary>
    public void Start(IGameBridge bridge, string? slotKey)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        Load(bridge, slotKey);
    }

    public void Update(IGameBridge bridge)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        if (Engine == null)
        {
            Load(bridge, null);
        }

        VendettaEngine engine = Engine!;
        engine.Update(new DayShiftedBridge(bridge, DayOffset));
        foreach (EngineEvent e in engine.DrainOutbox())
        {
            switch (e)
            {
                case SaveRequested save:
                    Save(bridge, string.IsNullOrEmpty(save.SlotKey) ? SlotKey : save.SlotKey);
                    break;
                case LoadRequested load:
                    Load(bridge, load.SlotKey);
                    break;
                default:
                    _outbox.Add(e);
                    break;
            }
        }

        foreach (string error in _writer.DrainErrors())
        {
            Notice(NoticeKind.SaveFailed, error, bridge.Now);
        }
    }

    /// <summary>Writes the current state of a slot (the current one by default), off the script thread.</summary>
    public void Save(IGameBridge bridge, string? slotKey = null)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        VendettaEngine? engine = Engine;
        if (engine == null)
        {
            return;
        }

        string slot = SaveStore.SanitizeSlot(slotKey ?? SlotKey);
        if (_readOnlySlots.Contains(slot))
        {
            Notice(NoticeKind.NewerSave, "The Vendetta save of slot " + slot + " comes from a newer version: it is left untouched.", bridge.Now);
            return;
        }

        GameClock now = bridge.Now;
        var file = new SaveFile
        {
            ModVersion = ModVersion,
            GameId = GameId,
            SlotKey = slot,
            GameDay = now.Day,
            MinuteOfDay = now.MinuteOfDay,
            DayOffset = DayOffset,
            World = engine.CaptureState(),
        };
        _writer.Enqueue(slot, _serializer.Serialize(file));
        SlotKey = slot;
    }

    /// <summary>Everything the engines and the persistence reported, oldest first.</summary>
    public IReadOnlyList<EngineEvent> DrainOutbox()
    {
        var events = new List<EngineEvent>(_outbox);
        _outbox.Clear();
        return events;
    }

    /// <summary>The script stops: the mod's peds go away and pending saves get a short time to finish.</summary>
    public bool Shutdown(IGameBridge bridge, TimeSpan wait)
    {
        Engine?.Shutdown(new DayShiftedBridge(bridge, DayOffset));
        return _writer.Flush(wait);
    }

    private void Load(IGameBridge bridge, string? slotKey)
    {
        // Finish pending background writes before reading disk so a quick load right after a save never sees stale data.
        _writer.Flush(TimeSpan.FromSeconds(5));
        string slot = SaveStore.SanitizeSlot(slotKey);
        GameClock now = bridge.Now;
        StoreLoadResult result = _store.Load(slot, _serializer);
        int offset = 0;
        if (result.Status == LoadStatus.Loaded && result.File != null)
        {
            SaveFile file = result.File;
            WorldState state = file.World;
            offset = file.DayOffset;
            if (now.Day + offset < state.CurrentDay)
            {
                // An older game save: the mod keeps its most recent state, and its calendar goes on.
                offset = state.CurrentDay - now.Day;
                if (!_olderSaveWarned)
                {
                    _olderSaveWarned = true;
                    Notice(NoticeKind.OlderGameSave, "This game save is older than Vendetta's state: the rivals remember what happened since.", now, offset);
                }
            }
            else if (now.Day + offset > state.CurrentDay + _balance.MaxCatchUpDays)
            {
                // A long absence, or a game calendar that jumped: the mod lives at most MaxCatchUpDays of it,
                // so that its dates ("wounded 30 days ago") stay those of its own story.
                offset = state.CurrentDay + _balance.MaxCatchUpDays - now.Day;
            }

            Engine = new VendettaEngine(_data, _balance, state);
        }
        else
        {
            if (result.Status == LoadStatus.FutureVersion)
            {
                _readOnlySlots.Add(slot);
            }

            Engine = VendettaEngine.NewGame(_data, _balance, _seedSource(), now.Day);
            Notice(NoticeKind.NewPlaythrough, "Vendetta starts a new story on slot " + slot + ".", now, offset);
            foreach (EngineEvent e in Engine.DrainOutbox())
            {
                _outbox.Add(e);
            }
        }

        foreach (string warning in result.Warnings)
        {
            NoticeKind kind = result.Status == LoadStatus.FutureVersion ? NoticeKind.NewerSave
                : result.Source == LoadSource.Backup ? NoticeKind.BackupRestored
                : NoticeKind.SaveDamaged;
            Notice(kind, warning, now, offset);
        }

        Options.ApplyTo(Engine);
        SlotKey = slot;
        DayOffset = offset;
    }

    private void Notice(NoticeKind kind, string message, GameClock at, int? dayOffset = null) =>
        _outbox.Add(new PersistenceNotice(kind, message) { At = new GameClock(at.Day + (dayOffset ?? DayOffset), at.MinuteOfDay, at.RealMilliseconds) });

    private static ulong NewSeed()
    {
        byte[] bytes = Guid.NewGuid().ToByteArray();
        return BitConverter.ToUInt64(bytes, 0) ^ BitConverter.ToUInt64(bytes, 8);
    }
}

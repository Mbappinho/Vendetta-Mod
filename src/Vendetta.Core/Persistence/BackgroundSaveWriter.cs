using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Vendetta.Core.Persistence;

/// <summary>
/// Writes saves off the script thread, one after the other, so that a slow disk, OneDrive or an
/// antivirus never freezes the game. The JSON is built on the script thread (a consistent snapshot);
/// only the file work happens here. Failures are kept for the engine to report.
/// </summary>
public sealed class BackgroundSaveWriter
{
    private readonly SaveStore _store;
    private readonly int _currentVersion;
    private readonly object _gate = new object();
    private readonly ConcurrentQueue<string> _errors = new ConcurrentQueue<string>();
    private Task _tail = Task.CompletedTask;
    private int _written;

    public BackgroundSaveWriter(SaveStore store, int currentVersion = SaveFile.CurrentSchemaVersion)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _currentVersion = currentVersion;
    }

    /// <summary>Writes on the calling thread instead (tests, simulator).</summary>
    public bool Synchronous { get; set; }

    /// <summary>Saves written successfully so far.</summary>
    public int Written => Volatile.Read(ref _written);

    public void Enqueue(string slot, string json)
    {
        if (Synchronous)
        {
            Write(slot, json);
            return;
        }

        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ => Write(slot, json), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Waits for the pending writes. Returns false on timeout.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate)
        {
            tail = _tail;
        }

        return tail.Wait(timeout);
    }

    public IReadOnlyList<string> DrainErrors()
    {
        var errors = new List<string>();
        while (_errors.TryDequeue(out string? error))
        {
            errors.Add(error);
        }

        return errors;
    }

    private void Write(string slot, string json)
    {
        try
        {
            int? existing = _store.ExistingVersion(slot);
            if (existing.HasValue && existing.Value > _currentVersion)
            {
                _errors.Enqueue("The save of slot " + slot + " comes from a newer version of Vendetta: it was not overwritten.");
                return;
            }

            _store.Write(slot, json);
            Interlocked.Increment(ref _written);
        }
        catch (Exception ex)
        {
            _errors.Enqueue("Vendetta could not save slot " + slot + ": " + ex.Message);
        }
    }
}

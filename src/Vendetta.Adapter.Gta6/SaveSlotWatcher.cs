using System;
using System.Collections.Generic;
using System.IO;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Watches the game's save folder. GTA 6 writes each slot in its own folder named SARC00NN~&lt;id&gt;
/// (00 to 03 seen for manual saves, 15 for the autosave): a folder whose files changed is a slot that was
/// just saved. The game says nothing about which slot it loads, so a load is taken to be the slot saved last.
/// </summary>
public sealed class SaveSlotWatcher
{
    private const string Prefix = "SARC";
    private const int MaxDepth = 4;

    private readonly string _folder;
    private Dictionary<string, DateTime>? _known;

    public SaveSlotWatcher(string? folder)
    {
        _folder = folder?.Trim() ?? string.Empty;
    }

    public bool Enabled => _folder.Length > 0;

    /// <summary>The slot saved last, or null (no folder, or no save in it).</summary>
    public string? NewestSlot { get; private set; }

    /// <summary>Slots seen in the game's save folder during the latest scan.</summary>
    public IReadOnlyCollection<string> KnownSlots =>
        _known == null ? (IReadOnlyCollection<string>)Array.Empty<string>() : _known.Keys;

    public string? LastError { get; private set; }

    /// <summary>Slots saved since the previous call, oldest first. The first call only takes stock.</summary>
    public List<string> Poll()
    {
        var saved = new List<string>();
        if (!Enabled)
        {
            return saved;
        }

        Dictionary<string, DateTime> now;
        try
        {
            now = Scan();
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return saved;
        }

        DateTime newest = DateTime.MinValue;
        foreach (KeyValuePair<string, DateTime> pair in now)
        {
            if (pair.Value > newest)
            {
                newest = pair.Value;
                NewestSlot = pair.Key;
            }
        }

        if (_known != null)
        {
            var changed = new List<KeyValuePair<string, DateTime>>();
            foreach (KeyValuePair<string, DateTime> pair in now)
            {
                if (!_known.TryGetValue(pair.Key, out DateTime before) || pair.Value > before)
                {
                    changed.Add(pair);
                }
            }

            changed.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (KeyValuePair<string, DateTime> pair in changed)
            {
                saved.Add(pair.Key);
            }
        }

        _known = now;
        return saved;
    }

    /// <summary>"SARC0003~f3a9b3e1a0576ae3" gives "SARC0003".</summary>
    public static string SlotKeyOf(string folderName)
    {
        int tilde = folderName.IndexOf('~');
        string key = tilde > 0 ? folderName.Substring(0, tilde) : folderName;
        return key.ToUpperInvariant();
    }

    private Dictionary<string, DateTime> Scan()
    {
        var slots = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        if (!Directory.Exists(_folder))
        {
            return slots;
        }

        Visit(_folder, 0, slots);
        return slots;
    }

    private static void Visit(string folder, int depth, Dictionary<string, DateTime> slots)
    {
        foreach (string child in Directory.GetDirectories(folder))
        {
            string name = Path.GetFileName(child);
            if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                string key = SlotKeyOf(name);
                DateTime time = Newest(child, 0);
                if (!slots.TryGetValue(key, out DateTime before) || time > before)
                {
                    slots[key] = time;
                }
            }
            else if (depth < MaxDepth)
            {
                Visit(child, depth + 1, slots);
            }
        }
    }

    private static DateTime Newest(string folder, int depth)
    {
        DateTime newest = Directory.GetLastWriteTimeUtc(folder);
        foreach (string file in Directory.GetFiles(folder))
        {
            DateTime time = File.GetLastWriteTimeUtc(file);
            if (time > newest)
            {
                newest = time;
            }
        }

        if (depth < 2)
        {
            foreach (string child in Directory.GetDirectories(folder))
            {
                DateTime time = Newest(child, depth + 1);
                if (time > newest)
                {
                    newest = time;
                }
            }
        }

        return newest;
    }
}

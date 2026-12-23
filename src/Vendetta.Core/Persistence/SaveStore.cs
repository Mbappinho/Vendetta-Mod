using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Vendetta.Core.Persistence;

/// <summary>Lightweight header read from a Vendetta save file to identify which slot the game loaded.</summary>
public sealed class SaveFingerprint
{
    public string SlotKey { get; set; } = string.Empty;

    public int GameDay { get; set; }

    public int MinuteOfDay { get; set; }

    public float? PlayerX { get; set; }

    public float? PlayerY { get; set; }

    public float? PlayerZ { get; set; }

    public DateTime LastWriteUtc { get; set; }

    public bool HasPosition => PlayerX.HasValue && PlayerY.HasValue && PlayerZ.HasValue;
}

/// <summary>Result of matching the player's current clock and position against existing Vendetta saves.</summary>
public sealed class SlotMatch
{
    public string SlotKey { get; set; } = string.Empty;

    public bool MatchedByPosition { get; set; }

    public float PositionDistance { get; set; }

    public int ClockMinutesDiff { get; set; }
}

/// <summary>Where a load came from.</summary>
public enum LoadSource
{
    None,
    Main,
    Backup,
}

public sealed class StoreLoadResult
{
    public LoadStatus Status { get; set; } = LoadStatus.Missing;

    public SaveFile? File { get; set; }

    public LoadSource Source { get; set; }

    /// <summary>1 to <see cref="SaveStore.BackupCount"/> when loaded from a backup.</summary>
    public int BackupIndex { get; set; }

    /// <summary>Plain messages for the player and the log (file set aside, backup used...).</summary>
    public List<string> Warnings { get; } = new List<string>();
}

/// <summary>
/// The save files of one mod folder. Writes go to a temporary file that then replaces the save,
/// and the previous versions are kept as .bak1 (newest) to .bak3.
/// </summary>
public sealed class SaveStore
{
    public const string Extension = ".vendetta.json";
    public const string DefaultSlot = "default";
    public const int BackupCount = 3;

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public SaveStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("A save folder is required.", nameof(directory));
        }

        Directory = directory;
    }

    public string Directory { get; }

    private static readonly HashSet<string> ReservedWindowsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>A file-name-safe slot key; anything unusable becomes "default".</summary>
    public static string SanitizeSlot(string? slot)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            return DefaultSlot;
        }

        string value = slot!.Trim();
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            bool safe = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            builder.Append(safe ? c : '_');
        }

        string result = builder.ToString();
        if (result.Length > 64)
        {
            result = result.Substring(0, 64);
        }

        if (result.Trim('_').Length == 0)
        {
            return DefaultSlot;
        }

        return ReservedWindowsNames.Contains(result) ? "_" + result : result;
    }

    public string PathFor(string? slot) => Path.Combine(Directory, SanitizeSlot(slot) + Extension);

    public string BackupPath(string? slot, int index) => PathFor(slot) + ".bak" + index;

    public string CorruptPath(string? slot) => PathFor(slot) + ".corrupt";

    /// <summary>Writes a save atomically and rotates the backups. Runs on any thread.</summary>
    public void Write(string? slot, string json)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string path = PathFor(slot);
        string temp = path + ".tmp";

        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = Utf8.GetBytes(json);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(temp, path);
            return;
        }

        // Replace first into a staging backup so a transient File.Replace error never destroys .bak1..3.
        string incomingBackup = path + ".bak0";
        if (File.Exists(incomingBackup))
        {
            File.Delete(incomingBackup);
        }

        File.Replace(temp, path, incomingBackup);

        string oldest = BackupPath(slot, BackupCount);
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (int i = BackupCount - 1; i >= 1; i--)
        {
            string from = BackupPath(slot, i);
            if (File.Exists(from))
            {
                File.Move(from, BackupPath(slot, i + 1));
            }
        }

        File.Move(incomingBackup, BackupPath(slot, 1));
    }

    /// <summary>Schema version of the save in place, or null if there is none or it is unreadable.</summary>
    public int? ExistingVersion(string? slot)
    {
        string path = PathFor(slot);
        try
        {
            return File.Exists(path) ? SaveSerializer.PeekVersion(File.ReadAllText(path, Utf8)) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads lightweight clock/position fingerprints from valid main save files (*.vendetta.json).
    /// Backups, corrupt/temp files, wrong formats and newer schemas are skipped without throwing.
    /// </summary>
    public List<SaveFingerprint> ListFingerprints(int maxSchemaVersion = SaveFile.CurrentSchemaVersion)
    {
        var results = new List<SaveFingerprint>();
        if (!System.IO.Directory.Exists(Directory))
        {
            return results;
        }

        string[] files;
        try
        {
            files = System.IO.Directory.GetFiles(Directory, "*" + Extension);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return results;
        }

        foreach (string path in files)
        {
            string fileName = Path.GetFileName(path);
            if (!fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                string json = File.ReadAllText(path, Utf8);
                JObject? root;
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double })
                {
                    root = JToken.ReadFrom(reader) as JObject;
                }

                if (root == null || !string.Equals((string?)root["format"], SaveFile.FileFormat, StringComparison.Ordinal))
                {
                    continue;
                }

                JToken? versionToken = root["schemaVersion"];
                long rawVersion = versionToken?.Type == JTokenType.Integer ? (long)versionToken : 0;
                if (rawVersion < 1 || rawVersion > maxSchemaVersion)
                {
                    continue;
                }

                string stem = fileName.Substring(0, fileName.Length - Extension.Length);
                string slotKey = (string?)root["slotKey"] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(slotKey))
                {
                    slotKey = stem;
                }

                float? x = ReadFiniteFloat(root["playerX"]);
                float? y = ReadFiniteFloat(root["playerY"]);
                float? z = ReadFiniteFloat(root["playerZ"]);
                if (!x.HasValue || !y.HasValue || !z.HasValue)
                {
                    x = y = z = null;
                }

                results.Add(new SaveFingerprint
                {
                    SlotKey = SaveStore.SanitizeSlot(slotKey),
                    GameDay = ReadInt(root["gameDay"]),
                    MinuteOfDay = ReadInt(root["minuteOfDay"]),
                    PlayerX = x,
                    PlayerY = y,
                    PlayerZ = z,
                    LastWriteUtc = File.GetLastWriteTimeUtc(path),
                });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is FormatException || ex is OverflowException)
            {
                // Skip unreadable or damaged save files.
            }
        }

        return results;
    }

    private static int ReadInt(JToken? token) =>
        token != null && token.Type == JTokenType.Integer ? (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (long)token)) : 0;

    private static float? ReadFiniteFloat(JToken? token)
    {
        if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
        {
            return null;
        }

        double v = (double)token;
        if (double.IsNaN(v) || double.IsInfinity(v))
        {
            return null;
        }

        float f = (float)v;
        return float.IsNaN(f) || float.IsInfinity(f) ? (float?)null : f;
    }

    /// <summary>
    /// Reads the save, then the backups from newest to oldest. An unreadable main file is set aside
    /// as .corrupt and the newest valid backup is used. A file from a newer version stops the search.
    /// </summary>
    public StoreLoadResult Load(string? slot, SaveSerializer serializer)
    {
        if (serializer == null)
        {
            throw new ArgumentNullException(nameof(serializer));
        }

        var result = new StoreLoadResult();
        bool sawCorrupt = false;
        for (int index = 0; index <= BackupCount; index++)
        {
            string path = index == 0 ? PathFor(slot) : BackupPath(slot, index);
            if (!File.Exists(path))
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(path, Utf8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Warnings.Add(Path.GetFileName(path) + " could not be read (" + ex.Message + ").");
                continue;
            }

            LoadResult loaded = serializer.Deserialize(text);
            switch (loaded.Status)
            {
                case LoadStatus.Loaded:
                    result.Status = LoadStatus.Loaded;
                    result.File = loaded.File;
                    result.Source = index == 0 ? LoadSource.Main : LoadSource.Backup;
                    result.BackupIndex = index;
                    if (index > 0)
                    {
                        result.Warnings.Add("Vendetta restored its save from backup " + index + ".");
                    }

                    return result;

                case LoadStatus.FutureVersion:
                    result.Status = LoadStatus.FutureVersion;
                    result.Warnings.Add(Path.GetFileName(path) + " comes from a newer version of Vendetta; it will not be touched.");
                    return result;

                default:
                    sawCorrupt = true;
                    result.Warnings.Add(Path.GetFileName(path) + " is damaged (" + loaded.Error + ").");
                    if (index == 0)
                    {
                        SetAside(slot);
                    }

                    break;
            }
        }

        result.Status = sawCorrupt ? LoadStatus.Corrupt : LoadStatus.Missing;
        return result;
    }

    private void SetAside(string? slot)
    {
        try
        {
            string corrupt = CorruptPath(slot);
            if (File.Exists(corrupt))
            {
                File.Delete(corrupt);
            }

            File.Move(PathFor(slot), corrupt);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // Left in place: the next save replaces it, and its backups are still there.
        }
    }
}

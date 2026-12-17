using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Which protagonist the player is, from the player ped's model. Models listed in gta6.json win; a model
/// seen for the first time takes the first free slot (P1, then P2) and is remembered in a small file
/// next to the saves, so that the same character keeps the same slot from one session to the next.
/// </summary>
public sealed class CharacterMap
{
    public const string LearnedFileName = "gta6-characters.json";

    private readonly Dictionary<uint, ProtagonistSlot> _configured = new Dictionary<uint, ProtagonistSlot>();
    private readonly Dictionary<uint, ProtagonistSlot> _learned = new Dictionary<uint, ProtagonistSlot>();
    private readonly HashSet<uint> _warned = new HashSet<uint>();
    private readonly string? _learnedPath;

    public CharacterMap(Gta6Config config, string? learnedPath)
    {
        if (config == null)
        {
            throw new ArgumentNullException(nameof(config));
        }

        foreach (KeyValuePair<string, List<string>> pair in config.Characters)
        {
            ProtagonistSlot slot = pair.Key == "P2" ? ProtagonistSlot.P2 : ProtagonistSlot.P1;
            foreach (uint model in Gta6Config.Hashes(pair.Value))
            {
                _configured[model] = slot;
            }
        }

        _learnedPath = learnedPath;
        LoadLearned();
    }

    /// <summary>Messages for the log (a model learned, the file unreadable...).</summary>
    public List<string> Messages { get; } = new List<string>();

    public ProtagonistSlot SlotOf(uint model)
    {
        if (_configured.TryGetValue(model, out ProtagonistSlot slot) || _learned.TryGetValue(model, out slot))
        {
            return slot;
        }

        if (!Taken(ProtagonistSlot.P1))
        {
            return Learn(model, ProtagonistSlot.P1);
        }

        if (!Taken(ProtagonistSlot.P2))
        {
            return Learn(model, ProtagonistSlot.P2);
        }

        if (_warned.Add(model))
        {
            Messages.Add("character: model " + Gta6Config.FormatHash(model) + " unknown and P1, P2 already taken, counted as P1");
        }

        return ProtagonistSlot.P1;
    }

    private bool Taken(ProtagonistSlot slot) => _configured.ContainsValue(slot) || _learned.ContainsValue(slot);

    private ProtagonistSlot Learn(uint model, ProtagonistSlot slot)
    {
        _learned[model] = slot;
        Messages.Add("character: model " + Gta6Config.FormatHash(model) + " recorded as " + slot);
        if (_learnedPath != null)
        {
            try
            {
                var file = new Dictionary<string, string>();
                foreach (KeyValuePair<uint, ProtagonistSlot> pair in _learned)
                {
                    file[pair.Value.ToString()] = Gta6Config.FormatHash(pair.Key);
                }

                string? folder = Path.GetDirectoryName(_learnedPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(_learnedPath, JsonConvert.SerializeObject(file, Formatting.Indented), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Messages.Add("character: cannot write " + _learnedPath + " (" + ex.Message + ")");
            }
        }

        return slot;
    }

    private void LoadLearned()
    {
        if (_learnedPath == null || !File.Exists(_learnedPath))
        {
            return;
        }

        try
        {
            var file = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_learnedPath, Encoding.UTF8));
            if (file == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> pair in file)
            {
                uint? model = Gta6Config.ParseHash(pair.Value);
                if (model.HasValue && (pair.Key == "P1" || pair.Key == "P2") && !_configured.ContainsKey(model.Value))
                {
                    _learned[model.Value] = pair.Key == "P2" ? ProtagonistSlot.P2 : ProtagonistSlot.P1;
                }
            }
        }
        catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
        {
            Messages.Add("character: " + _learnedPath + " unreadable, ignored (" + ex.Message + ")");
        }
    }
}

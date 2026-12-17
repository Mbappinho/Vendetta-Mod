using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.World;

namespace Vendetta.Core.Dialogue;

/// <summary>A line picked for a rival, ready to show.</summary>
public sealed class SpokenTaunt
{
    public SpokenTaunt(string id, string speaker, string text, TauntTone tone)
    {
        Id = id;
        Speaker = speaker;
        Text = text;
        Tone = tone;
    }

    /// <summary>"Situation.Tone.N", kept in the recent list of the save.</summary>
    public string Id { get; }

    public string Speaker { get; }

    /// <summary>The line with its placeholders filled.</summary>
    public string Text { get; }

    public TauntTone Tone { get; }

    /// <summary>What the subtitle shows: the game's own "Name: line" form.</summary>
    public string Subtitle => Speaker + ": " + Text;

    /// <summary>Time on screen: long enough to read, from 3 to 8 seconds.</summary>
    public int DurationMilliseconds => Math.Max(3000, Math.Min(8000, 2500 + (55 * Text.Length)));
}

/// <summary>
/// Picks what a rival says (taunts.json): the tone comes from his traits, the line from the situation and,
/// when he comes back, from his heaviest memory of the player. A line does not come back before
/// <see cref="TauntFile.RepeatGap"/> other lines; one whose placeholder cannot be filled is not said.
/// </summary>
public sealed class TauntDirector
{
    private static readonly Regex Placeholder = new Regex(@"\{(jours|days|rue|street)\}", RegexOptions.CultureInvariant);
    private static readonly Regex OneDay = new Regex(@"\b1 (jours|days)\b", RegexOptions.CultureInvariant);

    private readonly TauntFile _file;
    private readonly RngSet _rng;

    public TauntDirector(TauntFile file, RngSet rng)
    {
        _file = file ?? throw new ArgumentNullException(nameof(file));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
    }

    /// <summary>Language of the lines shown: fr or en.</summary>
    public string Language { get; set; } = "fr";

    /// <summary>False: rivals say nothing (no lines loaded, or switched off).</summary>
    public bool Enabled { get; set; } = true;

    public double HurtHealth => _file.HurtHealth;

    public TauntTone ToneOf(Rival rival)
    {
        foreach (string trait in rival.Traits)
        {
            if (_file.TraitTones.TryGetValue(trait, out TauntTone tone))
            {
                return tone;
            }
        }

        return TauntTone.Neutral;
    }

    /// <summary>The return line that fits a memory of the player, or null for a memory without the player.</summary>
    public static TauntSituation? ReturnSituation(MemoryEntry? memory)
    {
        if (memory == null || !memory.Protagonist.HasValue)
        {
            return null;
        }

        switch (memory.Kind)
        {
            case MemoryKind.WoundedBy:
                return TauntSituation.ReturnWounded;
            case MemoryKind.Fled:
                return TauntSituation.ReturnFled;
            case MemoryKind.KilledPlayer:
                return TauntSituation.ReturnKilledPlayer;
            case MemoryKind.SurvivedDeath:
                return TauntSituation.ReturnLeftForDead;
            case MemoryKind.Fought:
            case MemoryKind.PlayerEscaped:
            case MemoryKind.ArrestedPlayer:
                return TauntSituation.ReturnFought;
            default:
                return null;
        }
    }

    /// <summary>The memory a rival talks about: his heaviest one involving the player (ties: the latest).</summary>
    public static MemoryEntry? Grievance(Rival rival) =>
        rival.Memory.Where(m => m.Protagonist.HasValue).OrderBy(m => m.Weight).ThenBy(m => m.Day).LastOrDefault();

    /// <summary>
    /// The line for a situation, or null when nothing can be said. <paramref name="memory"/> fills the
    /// placeholders ({jours}: days since it, {rue}: where it happened). Does not record anything.
    /// </summary>
    public SpokenTaunt? Pick(Rival rival, TauntSituation situation, MemoryEntry? memory, int day, DirectorMemory recent)
    {
        if (rival == null)
        {
            throw new ArgumentNullException(nameof(rival));
        }

        if (!Enabled)
        {
            return null;
        }

        TauntTone tone = ToneOf(rival);
        SpokenTaunt? line = PickFor(rival, situation, tone, memory, day, recent);
        if (line == null && _file.FallbackToNeutral && tone != TauntTone.Neutral)
        {
            line = PickFor(rival, situation, TauntTone.Neutral, memory, day, recent);
        }

        return line;
    }

    /// <summary>Picks, shows and remembers a line. Returns what was said, or null.</summary>
    public SpokenTaunt? Say(IGameBridge bridge, Rival rival, TauntSituation situation, MemoryEntry? memory, int day, DirectorMemory recent)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        if (recent == null)
        {
            throw new ArgumentNullException(nameof(recent));
        }

        SpokenTaunt? line = Pick(rival, situation, memory, day, recent);
        if (line == null)
        {
            bridge.Log(LogLevel.Debug, "Taunt: rival " + rival.Id + " says nothing (" + situation + ", " + ToneOf(rival) + ").");
            return null;
        }

        recent.RememberTaunt(line.Id, Math.Max(1, _file.RepeatGap));
        bridge.Subtitle(line.Subtitle, line.DurationMilliseconds);
        bridge.Log(LogLevel.Info, "Taunt: rival " + rival.Id + " says " + line.Id + ".");
        return line;
    }

    private SpokenTaunt? PickFor(Rival rival, TauntSituation situation, TauntTone tone, MemoryEntry? memory, int day, DirectorMemory recent)
    {
        var candidates = new List<SpokenTaunt>();
        int index = 0;
        foreach (TauntLine line in _file.Lines)
        {
            if (line.Situation != situation || line.Tone != tone)
            {
                continue;
            }

            string id = situation + "." + tone + "." + index;
            index++;
            if (recent.RecentTauntIds.Contains(id))
            {
                continue;
            }

            string? text = Fill(Text(line), memory, day);
            if (text != null)
            {
                candidates.Add(new SpokenTaunt(id, rival.Name.ToString(), text, tone));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates.Count == 1 ? candidates[0] : _rng[RngStream.Dialogue].Pick(candidates);
    }

    private string Text(TauntLine line)
    {
        bool english = string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase);
        string text = english ? line.En : line.Fr;
        return text.Length > 0 ? text : (english ? line.Fr : line.En);
    }

    /// <summary>The line with its placeholders filled, or null if one of them is unknown.</summary>
    private static string? Fill(string text, MemoryEntry? memory, int day)
    {
        bool unknown = false;
        string filled = Placeholder.Replace(text, match =>
        {
            string? value = null;
            switch (match.Groups[1].Value)
            {
                case "jours":
                case "days":
                    if (memory != null && day - memory.Day >= 1)
                    {
                        value = (day - memory.Day).ToString(CultureInfo.InvariantCulture);
                    }

                    break;
                default:
                    if (memory != null && !string.IsNullOrWhiteSpace(memory.Street))
                    {
                        value = memory.Street!.Trim();
                    }

                    break;
            }

            if (value == null)
            {
                unknown = true;
                return match.Value;
            }

            return value;
        });

        if (unknown)
        {
            return null;
        }

        // "il y a 1 jours": the singular.
        return OneDay.Replace(filled, m => m.Value.Substring(0, m.Value.Length - 1));
    }
}

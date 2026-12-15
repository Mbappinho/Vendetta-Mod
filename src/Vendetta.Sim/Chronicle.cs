using System.Collections.Generic;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;
using Vendetta.Core.World;

namespace Vendetta.Sim;

/// <summary>
/// The readable story of a run ("D34: Ricky "Deux-Doigts" Vasquez becomes Lieutenant"),
/// to judge whether the stories are interesting, not only correct.
/// </summary>
public sealed class Chronicle
{
    private readonly GameData _data;
    private readonly List<string> _lines = new List<string>();

    public Chronicle(GameData data)
    {
        _data = data;
    }

    public IReadOnlyList<string> Lines => _lines;

    public void Record(VendettaEngine engine, IEnumerable<EngineEvent> events)
    {
        foreach (EngineEvent e in events)
        {
            string? line = Describe(engine, e);
            if (line != null)
            {
                _lines.Add("D" + e.At.Day + ": " + line);
            }
        }
    }

    private string? Describe(VendettaEngine engine, EngineEvent e)
    {
        switch (e)
        {
            case RivalCreated created:
                return Who(engine, created.Result.Rival.Id) + " " + Genesis(created.Result.Path) + ".";

            case WorldNews news:
                return News(engine, news.News);

            case EncounterEnded ended:
                return Outcome(engine, ended.Report);

            case AbsenceRecap recap when recap.News.Count > 0:
                return "While you were away, " + recap.News.Count + " piece(s) of news from the underworld.";

            default:
                return null;
        }
    }

    private static string Genesis(GenesisPath path) => path switch
    {
        GenesisPath.OpeningBoss => "has run the gang from the start",
        GenesisPath.WoundedSurvivor => "survives their wounds and swears revenge",
        GenesisPath.PlayerKiller => "gunned down the player and makes a name for themselves",
        GenesisPath.PoliceEscape => "can't let the player's escape go and starts hunting them",
        _ => "enters the scene",
    };

    private string? News(VendettaEngine engine, NarrativeEvent news) => news.Kind switch
    {
        NarrativeKind.Promotion => Who(engine, news.RivalId) + " becomes " + RankName(news.FactionId, news.NewRank) + ".",
        NarrativeKind.NewBoss => Who(engine, news.RivalId) + " takes over the " + FactionName(news.FactionId) + ".",
        NarrativeKind.Retirement => Who(engine, news.RivalId) + " retires, the grudge gone.",
        NarrativeKind.PowerStruggle => Who(engine, news.RivalId) + " wins out over " + Who(engine, news.OtherRivalId)
            + (news.LoserDied ? ", who does not survive it." : ", who is demoted."),
        _ => null,
    };

    private string? Outcome(VendettaEngine engine, EncounterReport report)
    {
        string who = Who(engine, report.RivalId);
        return report.Outcome switch
        {
            EncounterOutcome.RivalKilled => who + " is shot down by " + Slot(report.Target) + ".",
            EncounterOutcome.RivalCheatedDeath => who + " should have died, but gets back up.",
            EncounterOutcome.RivalSurvived => who + " survives the fight with " + Slot(report.Target) + ".",
            EncounterOutcome.RivalFled => who + " flees, wounded, from " + Slot(report.Target) + ".",
            EncounterOutcome.RivalKilledPlayer => who + " kills " + Slot(report.Target) + ".",
            EncounterOutcome.RivalArrestedPlayer => who + " cuffs " + Slot(report.Target) + ".",
            EncounterOutcome.PlayerEscaped => Slot(report.Target) + " gets away from " + who + ".",
            EncounterOutcome.PlayerFled => Slot(report.Target) + " runs from " + who + ".",
            _ => null,
        };
    }

    private static string Slot(ProtagonistSlot slot) => slot switch
    {
        ProtagonistSlot.P1 => "P1",
        ProtagonistSlot.P2 => "P2",
        _ => "the masked stranger",
    };

    private string Who(VendettaEngine engine, int rivalId)
    {
        Rival? rival = engine.Registry.Find(rivalId);
        if (rival == null)
        {
            return "an unknown rival";
        }

        return rival.Name + " (" + RankName(rival.FactionId, rival.Rank) + ", " + FactionName(rival.FactionId) + ")";
    }

    private string RankName(string factionId, int rank)
    {
        FactionDefinition? faction = _data.Faction(factionId);
        return faction != null && rank >= 1 && rank <= faction.Ranks.Count ? faction.RankAt(rank).Name : "?";
    }

    private string FactionName(string factionId) => _data.Faction(factionId)?.DisplayName ?? factionId;
}

using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// What the player reads in game, in French. A stopgap until the dialogue module: short notifications
/// built from the core's data.
/// </summary>
public static class Texts
{
    public static string IntroCard(RivalCard card)
    {
        var parts = new List<string> { "Vendetta : " + card.Name };
        string who = card.RankName.Length > 0 ? card.RankName + ", " + card.FactionName : card.FactionName;
        if (who.Length > 0)
        {
            parts[0] += " (" + who + ")";
        }

        string? reason = Reason(card.ContextKind, card.ContextDaysAgo);
        if (reason != null)
        {
            parts.Add(reason);
        }

        if (card.KnownTraits.Count > 0)
        {
            parts.Add(string.Join(", ", card.KnownTraits));
        }

        if (card.Scars.Count > 0)
        {
            parts.Add(Scars(card.Scars));
        }

        return string.Join(" | ", parts);
    }

    public static string Ready(string slot, int rivals) =>
        "Vendetta prêt (emplacement " + slot + ", " + rivals + (rivals > 1 ? " rivaux)" : " rival)");

    public static string? RivalCreated(RivalCreated created, string factionName)
    {
        Rival rival = created.Result.Rival;
        switch (created.Result.Path)
        {
            case GenesisPath.WoundedSurvivor:
                return "Vendetta : " + rival.Name + " (" + factionName + ") a survécu. Il s'en souviendra.";
            case GenesisPath.PlayerKiller:
                return "Vendetta : " + rival.Name + " (" + factionName + ") t'a eu. Il va s'en vanter.";
            case GenesisPath.PoliceEscape:
                return "Vendetta : " + rival.Name + " (" + factionName + ") n'a pas digéré ta fuite.";
            default:
                return null;
        }
    }

    public static string? EncounterEnded(EncounterReport report, string rivalName)
    {
        switch (report.Outcome)
        {
            case EncounterOutcome.RivalKilled:
                return "Vendetta : " + rivalName + " est mort.";
            case EncounterOutcome.RivalCheatedDeath:
                return "Vendetta : " + rivalName + " est tombé... mais on n'a pas retrouvé le corps.";
            case EncounterOutcome.RivalSurvived:
                return "Vendetta : " + rivalName + " s'en est sorti.";
            case EncounterOutcome.RivalFled:
                return "Vendetta : " + rivalName + " a pris la fuite.";
            case EncounterOutcome.RivalKilledPlayer:
                return "Vendetta : " + rivalName + " a eu ta peau.";
            case EncounterOutcome.RivalArrestedPlayer:
                return "Vendetta : " + rivalName + " t'a passé les menottes.";
            case EncounterOutcome.PlayerEscaped:
                return "Vendetta : tu as semé " + rivalName + ".";
            case EncounterOutcome.PlayerFled:
                return "Vendetta : tu as fui devant " + rivalName + ".";
            default:
                return null;
        }
    }

    public static string? Notice(PersistenceNotice notice, string slot)
    {
        switch (notice.Kind)
        {
            case NoticeKind.NewPlaythrough:
                return "Vendetta : nouvelle histoire sur l'emplacement " + slot + ".";
            case NoticeKind.BackupRestored:
                return "Vendetta : sauvegarde abîmée, la copie de secours a été reprise.";
            case NoticeKind.SaveDamaged:
                return "Vendetta : sauvegarde illisible, mise de côté.";
            case NoticeKind.NewerSave:
                return "Vendetta : sauvegarde d'une version plus récente du mod, laissée intacte.";
            case NoticeKind.OlderGameSave:
                return "Vendetta : partie plus ancienne que l'état du mod, les rivaux se souviennent de la suite.";
            case NoticeKind.SaveFailed:
                return "Vendetta : échec de l'écriture de la sauvegarde (voir shvi.log).";
            default:
                return null;
        }
    }

    private static string? Reason(MemoryKind? kind, int daysAgo)
    {
        if (!kind.HasValue)
        {
            return null;
        }

        string when = daysAgo <= 0 ? "aujourd'hui" : daysAgo == 1 ? "hier" : "il y a " + daysAgo + " jours";
        switch (kind.Value)
        {
            case MemoryKind.WoundedBy:
                return "Tu l'as blessé " + when + ".";
            case MemoryKind.KilledPlayer:
                return "Il t'a tué " + when + ".";
            case MemoryKind.Fled:
                return "Il t'a fui " + when + ".";
            case MemoryKind.PlayerEscaped:
                return "Tu lui as échappé " + when + ".";
            case MemoryKind.ArrestedPlayer:
                return "Il t'a arrêté " + when + ".";
            case MemoryKind.Fought:
                return "Vous vous êtes battus " + when + ".";
            case MemoryKind.SurvivedDeath:
                return "Il a survécu à sa mort " + when + ".";
            default:
                return null;
        }
    }

    private static string Scars(List<ScarCause> scars)
    {
        var names = new List<string>();
        foreach (ScarCause scar in scars)
        {
            names.Add(scar switch
            {
                ScarCause.Burn => "brûlure",
                ScarCause.Bullet => "balle",
                ScarCause.Blade => "lame",
                _ => "choc",
            });
        }

        return "Cicatrices : " + string.Join(", ", names);
    }
}

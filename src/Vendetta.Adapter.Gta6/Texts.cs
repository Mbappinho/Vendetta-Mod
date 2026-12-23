using System;
using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Genesis;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// What the player reads in game, in French or English. Short notifications built from the core's data.
/// </summary>
public static class Texts
{
    public static bool IsEnglish(string? language) =>
        !string.IsNullOrWhiteSpace(language) && language!.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);

    public static string FallbackRivalName(string? language = "fr") =>
        IsEnglish(language) ? "your rival" : "ton rival";

    public static string StartupFailed(string? language = "fr") =>
        IsEnglish(language)
            ? "Vendetta: failed to start (see log)"
            : "Vendetta : démarrage impossible (voir le journal)";

    public static string StoppedAfterErrors(string? language = "fr") =>
        IsEnglish(language)
            ? "Vendetta stopped after too many errors (see log)"
            : "Vendetta s'arrête après trop d'erreurs (voir le journal)";

    public static string IntroCard(RivalCard card, string language = "fr")
    {
        bool en = IsEnglish(language);
        var parts = new List<string> { (en ? "Vendetta: " : "Vendetta : ") + card.Name };
        string who = card.RankName.Length > 0 ? card.RankName + ", " + card.FactionName : card.FactionName;
        if (who.Length > 0)
        {
            parts[0] += " (" + who + ")";
        }

        string? reason = Reason(card.ContextKind, card.ContextDaysAgo, en);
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
            parts.Add(Scars(card.Scars, en));
        }

        return string.Join(" | ", parts);
    }

    public static string Ready(string slot, int rivals, string language = "fr") =>
        IsEnglish(language)
            ? "Vendetta ready (slot " + slot + ", " + rivals + (rivals == 1 ? " rival)" : " rivals)")
            : "Vendetta prêt (emplacement " + slot + ", " + rivals + (rivals > 1 ? " rivaux)" : " rival)");

    public static string? RivalCreated(RivalCreated created, string factionName, string language = "fr")
    {
        Rival rival = created.Result.Rival;
        bool en = IsEnglish(language);
        switch (created.Result.Path)
        {
            case GenesisPath.WoundedSurvivor:
                return en
                    ? "Vendetta: " + rival.Name + " (" + factionName + ") survived. He will remember."
                    : "Vendetta : " + rival.Name + " (" + factionName + ") a survécu. Il s'en souviendra.";
            case GenesisPath.PlayerKiller:
                return en
                    ? "Vendetta: " + rival.Name + " (" + factionName + ") got you. He will brag about it."
                    : "Vendetta : " + rival.Name + " (" + factionName + ") t'a eu. Il va s'en vanter.";
            case GenesisPath.PoliceEscape:
                return en
                    ? "Vendetta: " + rival.Name + " (" + factionName + ") took your escape personally."
                    : "Vendetta : " + rival.Name + " (" + factionName + ") n'a pas digéré ta fuite.";
            default:
                return null;
        }
    }

    public static string? EncounterEnded(EncounterReport report, string rivalName, string language = "fr")
    {
        bool en = IsEnglish(language);
        switch (report.Outcome)
        {
            case EncounterOutcome.RivalKilled:
                return en ? "Vendetta: " + rivalName + " is dead." : "Vendetta : " + rivalName + " est mort.";
            case EncounterOutcome.RivalCheatedDeath:
                return en
                    ? "Vendetta: " + rivalName + " went down... but the body was never found."
                    : "Vendetta : " + rivalName + " est tombé... mais on n'a pas retrouvé le corps.";
            case EncounterOutcome.RivalSurvived:
                return en ? "Vendetta: " + rivalName + " got away alive." : "Vendetta : " + rivalName + " s'en est sorti.";
            case EncounterOutcome.RivalFled:
                return en ? "Vendetta: " + rivalName + " fled." : "Vendetta : " + rivalName + " a pris la fuite.";
            case EncounterOutcome.RivalKilledPlayer:
                return en ? "Vendetta: " + rivalName + " killed you." : "Vendetta : " + rivalName + " a eu ta peau.";
            case EncounterOutcome.RivalArrestedPlayer:
                return en ? "Vendetta: " + rivalName + " arrested you." : "Vendetta : " + rivalName + " t'a passé les menottes.";
            case EncounterOutcome.PlayerEscaped:
                return en ? "Vendetta: you lost " + rivalName + "." : "Vendetta : tu as semé " + rivalName + ".";
            case EncounterOutcome.PlayerFled:
                return en ? "Vendetta: you fled from " + rivalName + "." : "Vendetta : tu as fui devant " + rivalName + ".";
            default:
                return null;
        }
    }

    public static string? Notice(PersistenceNotice notice, string slot, string language = "fr")
    {
        bool en = IsEnglish(language);
        switch (notice.Kind)
        {
            case NoticeKind.NewPlaythrough:
                return en
                    ? "Vendetta: new story on slot " + slot + "."
                    : "Vendetta : nouvelle histoire sur l'emplacement " + slot + ".";
            case NoticeKind.BackupRestored:
                return en
                    ? "Vendetta: damaged save, backup restored."
                    : "Vendetta : sauvegarde abîmée, la copie de secours a été reprise.";
            case NoticeKind.SaveDamaged:
                return en
                    ? "Vendetta: unreadable save, moved aside."
                    : "Vendetta : sauvegarde illisible, mise de côté.";
            case NoticeKind.NewerSave:
                return en
                    ? "Vendetta: save from a newer mod version, left untouched."
                    : "Vendetta : sauvegarde d'une version plus récente du mod, laissée intacte.";
            case NoticeKind.OlderGameSave:
                return en
                    ? "Vendetta: game save is older than the mod state, rivals remember what happened since."
                    : "Vendetta : partie plus ancienne que l'état du mod, les rivaux se souviennent de la suite.";
            case NoticeKind.SaveFailed:
                return en
                    ? "Vendetta: failed to write the save file (see log)."
                    : "Vendetta : échec de l'écriture de la sauvegarde (voir le journal).";
            default:
                return null;
        }
    }

    public static string Status(
        int rivals,
        int ready,
        int modDay,
        string? activeRivalName,
        DirectorGate? gate,
        bool storyActive,
        bool masked,
        ProtagonistSlot character,
        string language = "fr")
    {
        bool en = IsEnglish(language);
        if (en)
        {
            string enEncounter = activeRivalName != null
                ? "encounter active with " + activeRivalName
                : "next encounter: " + Gate(gate, language);
            return "Vendetta: " + rivals + (rivals == 1 ? " rival (" : " rivals (") + ready + " ready), day " + modDay + ", " + enEncounter
                + (storyActive ? ", story active" : string.Empty)
                + (masked ? ", masked" : string.Empty)
                + ", " + character;
        }

        string encounter = activeRivalName != null
            ? "rencontre en cours avec " + activeRivalName
            : "prochaine rencontre : " + Gate(gate, language);
        return "Vendetta : " + rivals + " rivaux (" + ready + " disponibles), jour " + modDay + ", " + encounter
            + (storyActive ? ", histoire en cours" : string.Empty)
            + (masked ? ", masqué" : string.Empty)
            + ", " + character;
    }

    public static string Gate(DirectorGate? gate, string language = "fr")
    {
        bool en = IsEnglish(language);
        switch (gate)
        {
            case null:
                return en ? "not evaluated yet" : "pas encore évaluée";
            case DirectorGate.None:
                return en ? "started" : "lancée";
            case DirectorGate.Disabled:
                return en ? "disabled" : "désactivées";
            case DirectorGate.Busy:
                return en ? "encounter active" : "rencontre en cours";
            case DirectorGate.Story:
                return en ? "waiting for story content" : "attend la fin de l'histoire";
            case DirectorGate.Warmup:
                return en ? "warm-up" : "échauffement";
            case DirectorGate.Cooldown:
                return en ? "cooldown" : "pause entre deux rencontres";
            case DirectorGate.HourlyBudget:
                return en ? "hourly limit reached" : "assez de rencontres pour cette heure";
            case DirectorGate.Location:
                return en ? "excluded location or travel" : "lieu ou déplacement exclu";
            case DirectorGate.SpawnDelay:
            case DirectorGate.NoSpawnPoint:
                return en ? "no spawn point" : "pas de point d'apparition";
            case DirectorGate.NoCandidate:
                return en ? "no rival ready" : "aucun rival prêt";
            case DirectorGate.SpawnRefused:
                return en ? "spawn refused" : "apparition refusée";
            default:
                return gate.Value.ToString();
        }
    }

    private static string? Reason(MemoryKind? kind, int daysAgo, bool en)
    {
        if (!kind.HasValue)
        {
            return null;
        }

        string when = en
            ? (daysAgo <= 0 ? "today" : daysAgo == 1 ? "yesterday" : daysAgo + " days ago")
            : (daysAgo <= 0 ? "aujourd'hui" : daysAgo == 1 ? "hier" : "il y a " + daysAgo + " jours");
        switch (kind.Value)
        {
            case MemoryKind.WoundedBy:
                return en ? "You wounded him " + when + "." : "Tu l'as blessé " + when + ".";
            case MemoryKind.KilledPlayer:
                return en ? "He killed you " + when + "." : "Il t'a tué " + when + ".";
            case MemoryKind.Fled:
                return en ? "He fled from you " + when + "." : "Il t'a fui " + when + ".";
            case MemoryKind.PlayerEscaped:
                return en ? "You escaped him " + when + "." : "Tu lui as échappé " + when + ".";
            case MemoryKind.ArrestedPlayer:
                return en ? "He arrested you " + when + "." : "Il t'a arrêté " + when + ".";
            case MemoryKind.Fought:
                return en ? "You fought " + when + "." : "Vous vous êtes battus " + when + ".";
            case MemoryKind.SurvivedDeath:
                return en ? "He cheated death " + when + "." : "Il a survécu à sa mort " + when + ".";
            default:
                return null;
        }
    }

    private static string Scars(List<ScarCause> scars, bool en)
    {
        var names = new List<string>();
        foreach (ScarCause scar in scars)
        {
            names.Add(scar switch
            {
                ScarCause.Burn => en ? "burn" : "brûlure",
                ScarCause.Bullet => en ? "bullet" : "balle",
                ScarCause.Blade => en ? "blade" : "lame",
                _ => en ? "impact" : "choc",
            });
        }

        return (en ? "Scars: " : "Cicatrices : ") + string.Join(", ", names);
    }
}

using System;
using System.Globalization;
using System.Linq;

namespace SigMgr.Agent;

/// <summary>
/// Textes de l'icône de l'agent dans la zone de notification (à côté de l'horloge) : une ligne d'état courte, en français
/// simple, mise à jour à chaque vérification.
/// </summary>
public static class TrayStatus
{
    public const string Title = "Signature Manager";

    /// <summary>Longueur maximale de l'info-bulle d'une icône de la zone de notification (Windows).</summary>
    public const int TooltipLimit = 127;

    public const string Starting = "Vérification en cours…";

    /// <param name="report">Résultat de la dernière vérification.</param>
    /// <param name="consoleReached">
    /// Console jointe à la dernière vérification qui l'a contactée (une vérification locale, après une modification de la
    /// signature dans Outlook, ne la contacte pas).
    /// </param>
    /// <param name="nextAttempt">Délai avant la prochaine vérification.</param>
    public static string Describe(CycleReport report, bool consoleReached, TimeSpan nextAttempt)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.Refusal is not null)
        {
            return "Envoi de la console refusé : signature inchangée";
        }

        if (report.Accounts.Count == 0)
        {
            return "Aucun compte Outlook trouvé";
        }

        if (!consoleReached)
        {
            return "Console injoignable : nouvel essai dans " + Delay(nextAttempt);
        }

        if (report.Accounts.Any(a => a.Status == AgentAccountState.Installed))
        {
            return report.DayChoices.FirstOrDefault(c => c.IsChosen) is { } chosen
                ? "Aujourd'hui : « " + chosen.Name + " » (votre choix)"
                : "Signature à jour (envoi n° " + report.AppliedVersion.ToString(CultureInfo.InvariantCulture) + ")";
        }

        if (report.Accounts.All(a => a.Status == AgentAccountState.NoSignature))
        {
            return "Aucune signature prévue pour votre adresse";
        }

        if (report.Accounts.Any(a => a.Status == AgentAccountState.Unknown))
        {
            return "Votre adresse est inconnue de la console";
        }

        if (report.Accounts.Any(a => a.Status == AgentAccountState.Error))
        {
            return "Signature non installée : nouvel essai dans " + Delay(nextAttempt);
        }

        return "Connecté : signature à choisir dans la console";
    }

    /// <summary>Vérification interrompue par une erreur inattendue (détail dans le journal de l'agent).</summary>
    public static string Failure(TimeSpan nextAttempt) => "Vérification impossible : nouvel essai dans " + Delay(nextAttempt);

    /// <summary>« 10 secondes », « 1 minute », « 5 minutes ».</summary>
    public static string Delay(TimeSpan delay)
    {
        long seconds = Math.Max(1, (long)Math.Round(delay.TotalSeconds));
        if (seconds < 60)
        {
            return seconds == 1 ? "1 seconde" : seconds.ToString(CultureInfo.InvariantCulture) + " secondes";
        }

        long minutes = (long)Math.Round(seconds / 60.0);
        return minutes == 1 ? "1 minute" : minutes.ToString(CultureInfo.InvariantCulture) + " minutes";
    }

    /// <summary>Info-bulle : « Signature Manager », puis l'état sur une deuxième ligne (127 caractères au plus).</summary>
    public static string Tooltip(string? status)
    {
        string text = string.IsNullOrWhiteSpace(status) ? Title : Title + "\n" + status.Trim();
        return text.Length <= TooltipLimit ? text : text[..(TooltipLimit - 1)] + "…";
    }
}

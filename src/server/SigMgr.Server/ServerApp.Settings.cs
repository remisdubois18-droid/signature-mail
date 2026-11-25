using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>API : Paramètres de l'organisation (écran « Paramètres »).</summary>
public static partial class ServerApp
{
    public const int MaxOrganizationNameLength = 100;

    /// <summary>Nombre maximal de domaines ajoutés à la main (messages internes).</summary>
    public const int MaxInternalDomains = 50;

    /// <summary>Fuseaux proposés (identifiants IANA, reconnus par .NET sous Windows comme sous Linux) et leur libellé.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> TimeZoneChoices =
    [
        new("Europe/Paris", "France métropolitaine (Paris)"),
        new("Europe/Brussels", "Belgique (Bruxelles)"),
        new("Europe/Luxembourg", "Luxembourg"),
        new("Europe/Zurich", "Suisse (Zurich)"),
        new("Europe/Monaco", "Monaco"),
        new("Europe/London", "Royaume-Uni (Londres)"),
        new("America/Toronto", "Canada — Québec, Ontario (Toronto)"),
        new("America/Guadeloupe", "Guadeloupe"),
        new("America/Martinique", "Martinique"),
        new("America/Cayenne", "Guyane"),
        new("America/Miquelon", "Saint-Pierre-et-Miquelon"),
        new("Indian/Reunion", "La Réunion"),
        new("Indian/Mayotte", "Mayotte"),
        new("Pacific/Noumea", "Nouvelle-Calédonie"),
        new("Pacific/Tahiti", "Polynésie française (Tahiti)"),
        new("Africa/Casablanca", "Maroc (Casablanca)"),
        new("Africa/Algiers", "Algérie (Alger)"),
        new("Africa/Tunis", "Tunisie (Tunis)"),
        new("Africa/Dakar", "Sénégal (Dakar)"),
        new("Africa/Abidjan", "Côte d'Ivoire (Abidjan)"),
        new("UTC", "Temps universel (UTC)"),
    ];

    private static void MapSettingsApi(RouteGroupBuilder api)
    {
        api.MapGet("/settings", (WorkspaceStore store) => Results.Ok(SettingsResponse(store)));

        api.MapPut("/settings", async (SettingsRequest request, WorkspaceStore store) =>
        {
            if (!TryValidateSettings(request, out OrganizationSettings? settings, out string? error))
            {
                return Results.BadRequest(new { Message = error });
            }

            // Liste des domaines absente de la demande (écran qui ne la montre pas) : celle enregistrée est gardée.
            if (request.InternalDomains is null)
            {
                settings!.InternalDomains = store.GetSettings().InternalDomains ?? [];
            }

            await store.SaveSettingsAsync(settings!).ConfigureAwait(false);
            return Results.Ok(SettingsResponse(store));
        });
    }

    private static object SettingsResponse(WorkspaceStore store)
    {
        OrganizationSettings settings = store.GetSettings();
        return new
        {
            Settings = settings,
            DefaultableFields = WorkspaceStore.DefaultableFields,
            TimeZones = TimeZoneChoices.Select(z => new { Id = z.Key, Label = z.Value }),
            ComputerTimeZone = TimeZoneInfo.Local.DisplayName,
            Today = WorkspaceStore.TodayIn(WorkspaceStore.ResolveTimeZone(settings.TimeZone)),
            // Domaines de l'organisation trouvés dans l'annuaire (lecture seule) ; ceux ajoutés à la main sont dans « settings ».
            InternalDomainsAuto = WorkspaceStore.AutoInternalDomains(store.GetDirectory()),
            About = new { store.Info.InstallationId, store.Info.KeyId, Workspace = store.Root, store.Info.CreatedAtUtc },
        };
    }

    /// <summary>Validation stricte : longueurs bornées, aucun caractère de contrôle, champs et fuseaux connus.</summary>
    internal static bool TryValidateSettings(SettingsRequest? request, out OrganizationSettings? settings, out string? error)
    {
        settings = null;
        if (request is null)
        {
            error = "Paramètres absents.";
            return false;
        }

        string name = (request.OrganizationName ?? string.Empty).Trim();
        if (name.Length > MaxOrganizationNameLength || HasControlCharacters(name))
        {
            error = "Nom de l'organisation trop long (" + MaxOrganizationNameLength + " caractères au plus) ou caractères non autorisés.";
            return false;
        }

        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string? raw) in request.Defaults ?? [])
        {
            string? field = WorkspaceStore.DefaultableFields.FirstOrDefault(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                error = "Information par défaut inconnue : " + key + ".";
                return false;
            }

            string value = (raw ?? string.Empty).Trim();
            if (value.Length > WorkspaceStore.MaxSettingLength || HasControlCharacters(value))
            {
                error = "Information par défaut trop longue (" + WorkspaceStore.MaxSettingLength + " caractères au plus) ou caractères non autorisés.";
                return false;
            }

            if (field == SigMgr.Rendering.ProfileFields.Website && value.Length > 0 && value.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'' or '<' or '>'))
            {
                error = "Adresse du site web invalide : pas d'espace ni de guillemets (exemple : www.exemple.fr).";
                return false;
            }

            if (value.Length > 0)
            {
                defaults[field] = value;
            }
        }

        string zone = (request.TimeZone ?? string.Empty).Trim();
        if (zone.Length > 0 && !TimeZoneChoices.Any(z => string.Equals(z.Key, zone, StringComparison.Ordinal)))
        {
            error = "Fuseau horaire inconnu.";
            return false;
        }

        if (!TryValidateDomains(request.InternalDomains, out List<string> domains, out error))
        {
            return false;
        }

        settings = new OrganizationSettings
        {
            OrganizationName = name,
            Defaults = defaults,
            TimeZone = zone,
            ConfirmBeforePublish = request.ConfirmBeforePublish ?? true,
            RemindUnpublished = request.RemindUnpublished ?? true,
            InternalDomains = domains,
        };
        error = null;
        return true;
    }

    /// <summary>
    /// Domaines ajoutés à la main : nom de domaine (lettres, chiffres, tirets, au moins un point), mis en minuscules,
    /// sans doublon, triés ; « @ » en tête accepté ; 50 au plus.
    /// </summary>
    internal static bool TryValidateDomains(IReadOnlyList<string?>? input, out List<string> domains, out string? error)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string? raw in input ?? [])
        {
            string domain = (raw ?? string.Empty).Trim().TrimStart('@').TrimEnd('.').ToLowerInvariant();
            if (domain.Length == 0)
            {
                continue;
            }

            if (!IsDomainName(domain))
            {
                domains = [];
                error = "Domaine invalide : « " + (raw ?? string.Empty).Trim() + " » (exemple : mairie.example, sans « http » ni espace).";
                return false;
            }

            set.Add(domain);
        }

        if (set.Count > MaxInternalDomains)
        {
            domains = [];
            error = "Trop de domaines (" + MaxInternalDomains + " au plus).";
            return false;
        }

        domains = [.. set];
        error = null;
        return true;
    }

    private static bool IsDomainName(string domain)
    {
        string[] labels = domain.Split('.');
        return domain.Length <= 253 && labels.Length >= 2
            && labels.All(l => l.Length is > 0 and <= 63 && l[0] != '-' && l[^1] != '-' && l.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'));
    }

    private static bool HasControlCharacters(string value) => value.Any(char.IsControl);

    /// <param name="InternalDomains">Domaines ajoutés à la main ; absent : la liste enregistrée est gardée.</param>
    public sealed record SettingsRequest(
        string? OrganizationName,
        Dictionary<string, string?>? Defaults,
        string? TimeZone,
        bool? ConfirmBeforePublish,
        bool? RemindUnpublished,
        List<string?>? InternalDomains = null);
}

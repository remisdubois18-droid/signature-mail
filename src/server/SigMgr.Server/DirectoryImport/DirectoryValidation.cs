using System;
using System.Collections.Generic;
using System.Linq;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport;

/// <summary>Fiche saisie ou modifiée dans l'écran Annuaire (tous les champs).</summary>
/// <param name="Email">Adresse principale.</param>
/// <param name="Kind">Utilisateur, boîte partagée ou compte technique.</param>
/// <param name="Enabled">Faux : la personne ne reçoit aucune signature.</param>
/// <param name="Aliases">Adresses secondaires.</param>
/// <param name="Groups">Groupes (noms).</param>
/// <param name="Fields">Champs de signature ; valeur vide = champ retiré.</param>
public sealed record PersonEditRequest(
    string? Email,
    PersonKind? Kind,
    bool? Enabled,
    IReadOnlyList<string>? Aliases,
    IReadOnlyList<string>? Groups,
    IReadOnlyDictionary<string, string?>? Fields);

/// <summary>Règles de validation des fiches de l'annuaire (messages en français, pour l'écran).</summary>
public static class DirectoryValidation
{
    public const int MaxFieldLength = 256;
    public const int MaxGroupLength = 128;
    public const int MaxGroups = 300;
    public const int MaxAliases = 50;
    public const int MaxCustomFields = 30;
    public const int MaxPersons = CsvDirectoryImporter.MaxRows;

    /// <summary>Pseudo-champs gérés par un annuaire externe, en plus des champs de signature.</summary>
    public const string EmailKey = "email";
    public const string AliasesKey = "aliases";
    public const string GroupsKey = "groups";
    public const string EnabledKey = "enabled";

    /// <summary>Compte Windows (synchronisation Active Directory ; jamais saisi ni importé).</summary>
    public const string WindowsAccountKey = "windowsAccount";

    /// <summary>Boîtes utilisées par délégation (synchronisation Active Directory).</summary>
    public const string DelegatedKey = "delegatedMailboxes";

    /// <summary>Clé de <see cref="Exception.Data"/> : champ de la console concerné par une erreur de saisie.</summary>
    public const string FieldDataKey = "field";

    /// <summary>
    /// Donnée invalide : le message (en français) s'affiche à côté du champ <paramref name="field"/> de la console
    /// (<c>email</c>, <c>aliases</c>, <c>groups</c> ou nom d'un champ de signature), noté dans <see cref="Exception.Data"/>.
    /// </summary>
    public static ArgumentException FieldError(string message, string? field)
    {
        var error = new ArgumentException(message);
        if (field is not null)
        {
            error.Data[FieldDataKey] = field;
        }

        return error;
    }

    /// <summary>Nom de champ accepté : champ connu, ou champ personnalisé <c>ext.</c> + lettres/chiffres.</summary>
    public static bool IsAllowedField(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Equals(ProfileFields.Email, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ProfileFields.All.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!name.StartsWith(ProfileFields.CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string suffix = name[ProfileFields.CustomPrefix.Length..];
        return suffix.Length is > 0 and <= 40 && suffix.All(char.IsAsciiLetterOrDigit);
    }

    /// <summary>Nettoie une valeur (espaces multiples, retours à la ligne) ; refuse les caractères de contrôle et l'excès de longueur.</summary>
    /// <param name="field">Champ de la console concerné (message affiché à côté), facultatif.</param>
    public static string CleanValue(string? value, string label, int max = MaxFieldLength, string? field = null)
    {
        string text = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Any(char.IsControl))
        {
            throw FieldError(label + " : caractères non autorisés.", field);
        }

        if (text.Length > max)
        {
            throw FieldError(label + " : " + max + " caractères au plus.", field);
        }

        return text;
    }

    /// <summary>
    /// Construit une fiche validée à partir d'une demande de la console.
    /// </summary>
    /// <exception cref="ArgumentException">Donnée invalide (message en français).</exception>
    public static DirectoryRecord Build(PersonEditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (!CsvDirectoryImporter.LooksLikeEmail(email))
        {
            throw FieldError(email.Length == 0 ? "L'adresse e-mail est obligatoire." : "Adresse e-mail invalide : « " + email + " ».", EmailKey);
        }

        var record = new DirectoryRecord
        {
            Email = email,
            Kind = request.Kind is { } kind && Enum.IsDefined(kind) ? kind : PersonKind.User,
            Enabled = request.Enabled ?? true,
        };

        foreach (string alias in request.Aliases ?? [])
        {
            string a = (alias ?? string.Empty).Trim().ToLowerInvariant();
            if (a.Length == 0)
            {
                continue;
            }

            if (!CsvDirectoryImporter.LooksLikeEmail(a))
            {
                throw FieldError("Alias invalide : « " + a + " » (une adresse e-mail est attendue).", AliasesKey);
            }

            if (!a.Equals(email, StringComparison.Ordinal) && !record.Aliases.Contains(a, StringComparer.Ordinal))
            {
                record.Aliases.Add(a);
            }
        }

        if (record.Aliases.Count > MaxAliases)
        {
            throw FieldError("Trop d'alias (" + MaxAliases + " au plus).", AliasesKey);
        }

        foreach (string group in request.Groups ?? [])
        {
            string g = CleanValue(group, "Groupe", MaxGroupLength, GroupsKey);
            if (g.Length > 0 && !record.Groups.Contains(g, StringComparer.OrdinalIgnoreCase))
            {
                record.Groups.Add(g);
            }
        }

        if (record.Groups.Count > MaxGroups)
        {
            throw FieldError("Trop de groupes (" + MaxGroups + " au plus).", GroupsKey);
        }

        int custom = 0;
        foreach ((string key, string? value) in request.Fields ?? new Dictionary<string, string?>())
        {
            if (!IsAllowedField(key ?? string.Empty))
            {
                throw new ArgumentException("Champ inconnu : « " + key + " ».");
            }

            string canonical = ProfileFields.All.FirstOrDefault(f => f.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key!;
            string v = CleanValue(value, FieldLabel(canonical), MaxFieldLength, canonical);
            if (v.Length == 0)
            {
                continue;
            }

            if (canonical.StartsWith(ProfileFields.CustomPrefix, StringComparison.OrdinalIgnoreCase) && ++custom > MaxCustomFields)
            {
                throw new ArgumentException("Trop de champs personnalisés (" + MaxCustomFields + " au plus).");
            }

            record.Fields[canonical] = v;
        }

        if (!record.Fields.ContainsKey(ProfileFields.DisplayName))
        {
            string composed = string.Join(" ", new[] { Get(record, ProfileFields.GivenName), Get(record, ProfileFields.Surname) }.Where(s => s.Length > 0));
            if (composed.Length > 0)
            {
                record.Fields[ProfileFields.DisplayName] = composed;
            }
        }

        return record;
    }

    /// <summary>Adresses (principale et alias) déjà utilisées par une autre fiche que <paramref name="selfId"/>.</summary>
    public static string? FindAddressConflict(IEnumerable<DirectoryRecord> directory, DirectoryRecord candidate, string? selfId)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(candidate);
        var wanted = new HashSet<string>(candidate.Aliases.Append(candidate.Email), StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord other in directory)
        {
            if (selfId is not null && other.Id.Equals(selfId, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string address in other.Aliases.Append(other.Email))
            {
                if (wanted.Contains(address))
                {
                    return "L'adresse « " + address + " » est déjà utilisée par " + other.DisplayName + ".";
                }
            }
        }

        return null;
    }

    public static string FieldLabel(string field) => field switch
    {
        ProfileFields.DisplayName => "Nom affiché",
        ProfileFields.GivenName => "Prénom",
        ProfileFields.Surname => "Nom",
        ProfileFields.JobTitle => "Fonction",
        ProfileFields.Department => "Service",
        ProfileFields.Company => "Société",
        ProfileFields.Telephone => "Téléphone",
        ProfileFields.InternalPhone => "Téléphone interne",
        ProfileFields.Mobile => "Mobile",
        ProfileFields.Office => "Bureau",
        ProfileFields.Street => "Adresse",
        ProfileFields.PostalCode => "Code postal",
        ProfileFields.City => "Ville",
        ProfileFields.Country => "Pays",
        ProfileFields.Website => "Site web",
        EmailKey => "Adresse e-mail",
        AliasesKey => "Alias",
        GroupsKey => "Groupes",
        EnabledKey => "Actif",
        "kind" => "Type",
        WindowsAccountKey => "Compte Windows",
        DelegatedKey => "Boîtes en délégation",
        _ => field.StartsWith(ProfileFields.CustomPrefix, StringComparison.OrdinalIgnoreCase) ? field[ProfileFields.CustomPrefix.Length..] : field,
    };

    private static string Get(DirectoryRecord record, string field) => record.Fields.TryGetValue(field, out string? v) ? v : string.Empty;
}

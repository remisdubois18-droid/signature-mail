using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SigMgr.Rendering;

namespace SigMgr.Server.DirectoryImport.ActiveDirectory;

/// <summary>Type d'annuaire : Active Directory (Microsoft) ou annuaire LDAP générique (OpenLDAP…).</summary>
public enum LdapFlavor
{
    ActiveDirectory,
    OpenLdap,
}

/// <summary>Protection de la connexion.</summary>
public enum LdapSecurity
{
    /// <summary>LDAPS (port 636) : connexion chiffrée par TLS dès le départ. Recommandé.</summary>
    Ldaps,

    /// <summary>LDAP (port 389) puis StartTLS : chiffrement négocié.</summary>
    StartTls,

    /// <summary>
    /// Sans TLS. Sous Windows, l'authentification Negotiate (Kerberos / NTLM) avec signature et chiffrement protège alors
    /// l'échange ; ailleurs, refusé sauf vers la machine locale (tests).
    /// </summary>
    None,
}

/// <summary>Façon de s'identifier auprès de l'annuaire.</summary>
public enum LdapAuth
{
    /// <summary>Compte de lecture dédié (identifiant + mot de passe protégé).</summary>
    Account,

    /// <summary>Compte Windows sous lequel tourne la console (service sur une machine du domaine) : aucun mot de passe stocké.</summary>
    Windows,
}

/// <summary>
/// Réglages de la synchronisation Active Directory / LDAP. Le mot de passe n'en fait <b>jamais</b> partie :
/// il est conservé à part, chiffré (<see cref="AdSecretStore"/>), et n'est jamais renvoyé à la console.
/// </summary>
public sealed class AdSettings
{
    public bool Enabled { get; set; }

    public LdapFlavor Flavor { get; set; } = LdapFlavor.ActiveDirectory;

    /// <summary>Nom DNS (ou adresse IP) du contrôleur de domaine.</summary>
    public string Server { get; set; } = string.Empty;

    public int Port { get; set; } = 636;

    public LdapSecurity Security { get; set; } = LdapSecurity.Ldaps;

    public LdapAuth Auth { get; set; } = LdapAuth.Account;

    /// <summary>Compte de lecture : « lecture-signatures@exemple.fr », « EXEMPLE\lecture » ou nom distinctif.</summary>
    public string BindUser { get; set; } = string.Empty;

    /// <summary>Racine de l'annuaire, par exemple « DC=exemple,DC=fr ».</summary>
    public string BaseDn { get; set; } = string.Empty;

    /// <summary>Unités d'organisation où chercher les personnes (vide : toute la racine).</summary>
    public List<string> UserOus { get; set; } = [];

    /// <summary>Où chercher les groupes (vide : la racine).</summary>
    public string GroupBaseDn { get; set; } = string.Empty;

    /// <summary>Ne prendre que les membres de ce groupe (nom ou nom distinctif ; appartenance imbriquée comprise).</summary>
    public string RequiredGroup { get; set; } = string.Empty;

    /// <summary>Filtre LDAP supplémentaire (avancé), combiné au filtre des personnes. Exemple : « (company=Exemple SA) ».</summary>
    public string ExtraFilter { get; set; } = string.Empty;

    /// <summary>Ne pas reprendre les comptes désactivés dans l'Active Directory (ils sont désactivés dans la console).</summary>
    public bool IgnoreDisabledAccounts { get; set; } = true;

    /// <summary>Correspondance champ de signature → attribut LDAP. Attribut vide : champ non géré par l'annuaire.</summary>
    public Dictionary<string, string> Mapping { get; set; } = DefaultMapping(LdapFlavor.ActiveDirectory);

    /// <summary>Attribut de l'adresse principale.</summary>
    public string MailAttribute { get; set; } = "mail";

    /// <summary>Attribut des adresses secondaires (« proxyAddresses » : valeurs « smtp:… »). Vide : pas d'alias.</summary>
    public string AliasAttribute { get; set; } = "proxyAddresses";

    /// <summary>Attribut de l'identifiant stable (objectGUID pour l'AD, entryUUID pour OpenLDAP).</summary>
    public string IdAttribute { get; set; } = "objectGUID";

    /// <summary>Synchronisation automatique toutes les N heures (0 : manuelle uniquement).</summary>
    public int SyncIntervalHours { get; set; }

    /// <summary>Empreinte SHA-256 du certificat du serveur à accepter même s'il n'est pas reconnu (Windows uniquement).</summary>
    public string TrustedCertificateSha256 { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    public static readonly int[] AllowedIntervals = [0, 1, 2, 4, 6, 12, 24];

    public static Dictionary<string, string> DefaultMapping(LdapFlavor flavor)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProfileFields.DisplayName] = "displayName",
            [ProfileFields.GivenName] = "givenName",
            [ProfileFields.Surname] = "sn",
            [ProfileFields.JobTitle] = "title",
            [ProfileFields.Department] = flavor == LdapFlavor.ActiveDirectory ? "department" : "ou",
            [ProfileFields.Company] = flavor == LdapFlavor.ActiveDirectory ? "company" : "o",
            [ProfileFields.Telephone] = "telephoneNumber",
            [ProfileFields.InternalPhone] = flavor == LdapFlavor.ActiveDirectory ? "ipPhone" : string.Empty,
            [ProfileFields.Mobile] = "mobile",
            [ProfileFields.Office] = "physicalDeliveryOfficeName",
            [ProfileFields.Street] = flavor == LdapFlavor.ActiveDirectory ? "streetAddress" : "street",
            [ProfileFields.PostalCode] = "postalCode",
            [ProfileFields.City] = "l",
            [ProfileFields.Country] = flavor == LdapFlavor.ActiveDirectory ? "co" : "c",
            [ProfileFields.Website] = flavor == LdapFlavor.ActiveDirectory ? "wWWHomePage" : "labeledURI",
        };
        return map;
    }

    /// <summary>Filtre des personnes selon le type d'annuaire, combiné au filtre supplémentaire.</summary>
    public string UserFilter()
    {
        string baseFilter = Flavor == LdapFlavor.ActiveDirectory
            ? "(&(objectCategory=person)(objectClass=user))"
            : "(objectClass=inetOrgPerson)";
        return ExtraFilter.Length == 0 ? baseFilter : "(&" + baseFilter + ExtraFilter + ")";
    }

    public string GroupFilter() => Flavor == LdapFlavor.ActiveDirectory
        ? "(objectClass=group)"
        : "(|(objectClass=groupOfNames)(objectClass=groupOfUniqueNames))";

    /// <summary>Attributs de groupe portant les membres.</summary>
    public IReadOnlyList<string> MemberAttributes() => Flavor == LdapFlavor.ActiveDirectory ? ["member"] : ["member", "uniqueMember"];

    public AdSettings Copy()
    {
        AdSettings copy = (AdSettings)MemberwiseClone();
        copy.UserOus = [.. UserOus];
        copy.Mapping = new Dictionary<string, string>(Mapping, StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    /// <summary>Même serveur et même compte : sinon le mot de passe enregistré n'est pas réutilisé (il pourrait partir vers un autre serveur).</summary>
    public bool SameEndpoint(AdSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Server.Equals(other.Server, StringComparison.OrdinalIgnoreCase) && Port == other.Port && Security == other.Security
            && BindUser.Equals(other.BindUser, StringComparison.OrdinalIgnoreCase) && Auth == other.Auth;
    }
}

/// <summary>Contrôle des réglages saisis (messages en français).</summary>
public static partial class AdSettingsValidator
{
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,62})(?:\\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,62}))*$")]
    private static partial Regex HostName();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]{0,63}$")]
    private static partial Regex AttributeName();

    /// <returns>Liste des problèmes (vide si tout va bien).</returns>
    public static List<string> Validate(AdSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var problems = new List<string>();
        settings.Server = (settings.Server ?? string.Empty).Trim();
        settings.BindUser = (settings.BindUser ?? string.Empty).Trim();
        settings.BaseDn = (settings.BaseDn ?? string.Empty).Trim();
        settings.GroupBaseDn = (settings.GroupBaseDn ?? string.Empty).Trim();
        settings.RequiredGroup = (settings.RequiredGroup ?? string.Empty).Trim();
        settings.ExtraFilter = (settings.ExtraFilter ?? string.Empty).Trim();
        settings.TrustedCertificateSha256 = new string([.. (settings.TrustedCertificateSha256 ?? string.Empty).Where(char.IsAsciiHexDigit)]).ToUpperInvariant();
        settings.UserOus = [.. (settings.UserOus ?? []).Select(o => (o ?? string.Empty).Trim()).Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        settings.Mapping ??= [];
        settings.MailAttribute = (settings.MailAttribute ?? string.Empty).Trim();
        settings.AliasAttribute = (settings.AliasAttribute ?? string.Empty).Trim();
        settings.IdAttribute = (settings.IdAttribute ?? string.Empty).Trim();

        if (!Enum.IsDefined(settings.Flavor) || !Enum.IsDefined(settings.Security) || !Enum.IsDefined(settings.Auth))
        {
            problems.Add("Type d'annuaire, sécurité ou identification inconnus.");
        }

        if (settings.Server.Length == 0)
        {
            problems.Add("Indiquez le nom du serveur (contrôleur de domaine), par exemple « dc1.exemple.fr ».");
        }
        else if (settings.Server.Length > 253 || !(HostName().IsMatch(settings.Server) || System.Net.IPAddress.TryParse(settings.Server, out _)))
        {
            problems.Add("Nom de serveur invalide : indiquez seulement le nom (sans « ldap:// » ni port), par exemple « dc1.exemple.fr ».");
        }

        if (settings.Port is < 1 or > 65535)
        {
            problems.Add("Port invalide (636 pour LDAPS, 389 sinon).");
        }

        if (settings.Auth == LdapAuth.Account)
        {
            if (settings.BindUser.Length == 0)
            {
                problems.Add("Indiquez le compte de lecture, par exemple « lecture-signatures@exemple.fr ».");
            }
            else if (settings.BindUser.Length > 256 || settings.BindUser.Any(char.IsControl))
            {
                problems.Add("Compte de lecture invalide.");
            }
        }

        if (!LooksLikeDn(settings.BaseDn))
        {
            problems.Add("Racine de l'annuaire invalide : par exemple « DC=exemple,DC=fr ».");
        }

        foreach (string ou in settings.UserOus.Where(o => !LooksLikeDn(o)))
        {
            problems.Add("Unité d'organisation invalide : « " + ou + " » (par exemple « OU=Personnel,DC=exemple,DC=fr »).");
        }

        if (settings.UserOus.Count > 20)
        {
            problems.Add("20 unités d'organisation au plus.");
        }

        if (settings.GroupBaseDn.Length > 0 && !LooksLikeDn(settings.GroupBaseDn))
        {
            problems.Add("Emplacement des groupes invalide (nom distinctif attendu).");
        }

        if (settings.RequiredGroup.Length > 512 || settings.RequiredGroup.Any(char.IsControl))
        {
            problems.Add("Nom de groupe invalide.");
        }

        if (settings.ExtraFilter.Length > 0 && !LooksLikeFilter(settings.ExtraFilter))
        {
            problems.Add("Filtre supplémentaire invalide : il doit commencer par « ( » et ses parenthèses doivent être équilibrées.");
        }

        foreach ((string field, string attribute) in settings.Mapping.ToList())
        {
            string a = (attribute ?? string.Empty).Trim();
            settings.Mapping[field] = a;
            if (!DirectoryValidation.IsAllowedField(field))
            {
                problems.Add("Champ inconnu dans la correspondance : « " + field + " ».");
            }
            else if (a.Length > 0 && !AttributeName().IsMatch(a))
            {
                problems.Add("Attribut LDAP invalide pour « " + DirectoryValidation.FieldLabel(field) + " » : « " + a + " ».");
            }
        }

        if (settings.Mapping.Count > 40)
        {
            problems.Add("Trop de champs dans la correspondance (40 au plus).");
        }

        if (!AttributeName().IsMatch(settings.MailAttribute))
        {
            problems.Add("Attribut de l'adresse e-mail invalide.");
        }

        if (settings.AliasAttribute.Length > 0 && !AttributeName().IsMatch(settings.AliasAttribute))
        {
            problems.Add("Attribut des alias invalide.");
        }

        if (!AttributeName().IsMatch(settings.IdAttribute))
        {
            problems.Add("Attribut d'identifiant invalide.");
        }

        if (!AdSettings.AllowedIntervals.Contains(settings.SyncIntervalHours))
        {
            problems.Add("Fréquence de synchronisation invalide.");
        }

        if (settings.TrustedCertificateSha256.Length is not (0 or 64))
        {
            problems.Add("Empreinte du certificat invalide (64 caractères hexadécimaux, SHA-256).");
        }

        if (settings.TimeoutSeconds is < 5 or > 300)
        {
            settings.TimeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 5, 300);
        }

        return problems;
    }

    /// <summary>Contrôle léger d'un nom distinctif (« DC=exemple,DC=fr »).</summary>
    public static bool LooksLikeDn(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 1024 && value.Contains('=', StringComparison.Ordinal) && !value.Any(char.IsControl)
        && !value.Contains('(', StringComparison.Ordinal) && !value.Contains(')', StringComparison.Ordinal);

    /// <summary>Filtre RFC 4515 : commence par « ( », parenthèses équilibrées (hors échappements), longueur raisonnable.</summary>
    public static bool LooksLikeFilter(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2048 || value[0] != '(' || value[^1] != ')' || value.Any(char.IsControl))
        {
            return false;
        }

        int depth = 0;
        foreach (char c in value)
        {
            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            if (depth < 0)
            {
                return false;
            }
        }

        return depth == 0;
    }
}

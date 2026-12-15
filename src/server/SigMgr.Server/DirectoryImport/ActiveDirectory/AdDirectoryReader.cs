using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport.ActiveDirectory;

/// <summary>Entrée renvoyée par l'annuaire : nom distinctif et attributs (valeurs textuelles ; identifiants binaires déjà convertis).</summary>
public sealed record LdapEntry(string Dn, IReadOnlyDictionary<string, IReadOnlyList<string>> Attributes)
{
    public string? First(string attribute) =>
        Attributes.TryGetValue(attribute, out IReadOnlyList<string>? values) && values.Count > 0 ? values[0] : null;

    public IReadOnlyList<string> All(string attribute) =>
        Attributes.TryGetValue(attribute, out IReadOnlyList<string>? values) ? values : [];
}

/// <summary>
/// Accès en lecture seule à un annuaire LDAP. Implémentations : <see cref="LdapDirectoryClient"/> (réseau, System.DirectoryServices.Protocols)
/// et un annuaire simulé dans les tests.
/// </summary>
public interface ILdapDirectory : IDisposable
{
    /// <summary>Recherche en sous-arbre, paginée et limitée ; les attributs multivalués volumineux (member) sont lus en entier.</summary>
    Task<IReadOnlyList<LdapEntry>> SearchAsync(string baseDn, string filter, IReadOnlyList<string> attributes, int maxEntries, CancellationToken cancellationToken);
}

/// <summary>Annuaire lu et converti en fiches (avant comparaison avec l'annuaire de la console).</summary>
public sealed class AdReadResult
{
    public List<DirectoryRecord> People { get; } = [];

    public List<DirectoryWarning> Warnings { get; } = [];

    public int Entries { get; set; }

    public int Groups { get; set; }

    public int SkippedDisabled { get; set; }

    public int SkippedNotInGroup { get; set; }
}

/// <summary>
/// Lecture des personnes et des groupes, résolution des groupes imbriqués (en mémoire, valable pour l'AD comme pour OpenLDAP),
/// filtrage par groupe et conversion des attributs en champs de signature.
/// </summary>
public static class AdDirectoryReader
{
    public const int MaxUsers = CsvDirectoryImporter.MaxRows;
    public const int MaxGroups = 20_000;
    public const int MaxNesting = 32;

    /// <summary>Type de destinataire Exchange (attribut du schéma Exchange, absent sans Exchange).</summary>
    public const string RecipientTypeAttribute = "msExchRecipientTypeDetails";

    /// <summary>SID du compte (binaire, converti en « S-1-5-… » par le client LDAP).</summary>
    public const string SidAttribute = "objectSid";

    public const string LoginAttribute = "sAMAccountName";

    public const string UpnAttribute = "userPrincipalName";

    /// <summary>
    /// Liens inverses des délégations Exchange, lus sur la personne déléguée : accès complet avec ajout automatique
    /// (msExchDelegateListBL) et « envoyer de la part de » (publicDelegatesBL).
    /// </summary>
    public static readonly string[] DelegationAttributes = ["msExchDelegateListBL", "publicDelegatesBL"];

    private static readonly string[] WindowsAccountAttributes = [SidAttribute, LoginAttribute, UpnAttribute, .. DelegationAttributes];

    /// <summary>Valeur « boîte aux lettres partagée » de msExchRecipientTypeDetails.</summary>
    public const long SharedMailboxRecipientType = 4;

    /// <summary>Bit « compte désactivé » de userAccountControl (ACCOUNTDISABLE, 0x2).</summary>
    public const int AccountDisable = 0x2;

    public static async Task<AdReadResult> ReadAsync(ILdapDirectory ldap, AdSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ldap);
        ArgumentNullException.ThrowIfNull(settings);
        var result = new AdReadResult();

        // 1. Personnes (une recherche par unité d'organisation choisie, sinon toute la racine).
        List<string> userAttributes = [settings.MailAttribute, settings.IdAttribute];
        userAttributes.AddRange(settings.Mapping.Values.Where(a => a.Length > 0));
        if (settings.AliasAttribute.Length > 0)
        {
            userAttributes.Add(settings.AliasAttribute);
        }

        if (settings.Flavor == LdapFlavor.ActiveDirectory)
        {
            userAttributes.Add("userAccountControl");
            userAttributes.Add(RecipientTypeAttribute);
            userAttributes.AddRange(WindowsAccountAttributes);
        }

        string[] attributes = [.. userAttributes.Distinct(StringComparer.OrdinalIgnoreCase)];
        var users = new Dictionary<string, LdapEntry>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> bases = settings.UserOus.Count > 0 ? settings.UserOus : [settings.BaseDn];
        foreach (string baseDn in bases)
        {
            foreach (LdapEntry entry in await ldap.SearchAsync(baseDn, settings.UserFilter(), attributes, MaxUsers + 1, cancellationToken).ConfigureAwait(false))
            {
                users.TryAdd(NormalizeDn(entry.Dn), entry);
            }
        }

        if (users.Count > MaxUsers)
        {
            throw new AdSyncException("Plus de " + MaxUsers.ToString(CultureInfo.InvariantCulture)
                + " personnes renvoyées : limitez la recherche à des unités d'organisation ou à un groupe.");
        }

        result.Entries = users.Count;

        // 2. Groupes et appartenances (imbrication aplatie).
        string groupBase = settings.GroupBaseDn.Length > 0 ? settings.GroupBaseDn : settings.BaseDn;
        string[] groupAttributes = ["cn", .. settings.MemberAttributes()];
        IReadOnlyList<LdapEntry> groupEntries = await ldap.SearchAsync(groupBase, settings.GroupFilter(), groupAttributes, MaxGroups + 1, cancellationToken).ConfigureAwait(false);
        if (groupEntries.Count > MaxGroups)
        {
            result.Warnings.Add(new DirectoryWarning("Groupes", "Plus de " + MaxGroups.ToString(CultureInfo.InvariantCulture) + " groupes : les suivants sont ignorés."));
        }

        var groups = new Dictionary<string, (string Name, List<string> Members)>(StringComparer.OrdinalIgnoreCase);
        foreach (LdapEntry group in groupEntries.Take(MaxGroups))
        {
            string name = group.First("cn") ?? FirstRdnValue(group.Dn);
            var members = new List<string>();
            foreach (string attribute in settings.MemberAttributes())
            {
                members.AddRange(group.All(attribute).Select(NormalizeDn));
            }

            groups.TryAdd(NormalizeDn(group.Dn), (name, members));
        }

        result.Groups = groups.Count;
        Dictionary<string, List<string>> parents = BuildParents(groups);

        string? required = settings.RequiredGroup.Length == 0 ? null : settings.RequiredGroup;
        if (required is not null && !groups.Any(g => Matches(g.Key, g.Value.Name, required)))
        {
            throw new AdSyncException("Groupe « " + required + " » introuvable dans l'annuaire (vérifiez le nom ou l'emplacement des groupes).");
        }

        // 3. Conversion des personnes.
        string[] managed = BuildManagedFields(settings);
        var converted = new Dictionary<string, (LdapEntry Entry, DirectoryRecord Record)>(StringComparer.OrdinalIgnoreCase);
        foreach ((string dn, LdapEntry entry) in users.OrderBy(u => u.Key, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<string> memberOf = ResolveGroups(dn, parents);
            if (required is not null && !memberOf.Any(g => Matches(g, groups[g].Name, required)))
            {
                result.SkippedNotInGroup++;
                continue;
            }

            bool enabled = true;
            if (settings.Flavor == LdapFlavor.ActiveDirectory
                && int.TryParse(entry.First("userAccountControl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int uac))
            {
                enabled = (uac & AccountDisable) == 0;
            }

            // Exchange sur site : une boîte partagée est un compte utilisateur désactivé ; elle reçoit sa signature.
            bool shared = settings.Flavor == LdapFlavor.ActiveDirectory
                && long.TryParse(entry.First(RecipientTypeAttribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out long recipient)
                && recipient == SharedMailboxRecipientType;
            if (shared)
            {
                enabled = true;
            }

            if (!enabled && settings.IgnoreDisabledAccounts)
            {
                result.SkippedDisabled++;
                continue;
            }

            (string? email, List<string> aliases) = Addresses(entry, settings);
            if (email is null)
            {
                result.Warnings.Add(new DirectoryWarning(Shorten(entry.Dn), "Pas d'adresse e-mail (attribut « " + settings.MailAttribute + " ») : personne ignorée."));
                continue;
            }

            var record = new DirectoryRecord
            {
                Email = email,
                Aliases = aliases,
                Enabled = enabled,
                Groups = [.. memberOf.Select(g => groups[g].Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.InvariantCultureIgnoreCase)],
                ExternalId = entry.First(settings.IdAttribute) is { Length: > 0 } id ? id : NormalizeDn(entry.Dn),
                Source = DirectorySource.ActiveDirectory,
                ManagedFields = [.. managed],
                Kind = shared ? PersonKind.SharedMailbox : PersonKind.User,
            };

            foreach ((string field, string attribute) in settings.Mapping)
            {
                if (attribute.Length == 0)
                {
                    continue;
                }

                string value = Clean(entry.First(attribute));
                if (value.Length > 0)
                {
                    record.Fields[field] = value;
                }
            }

            if (!record.Fields.ContainsKey(SigMgr.Rendering.ProfileFields.DisplayName))
            {
                string composed = string.Join(" ", new[] { record.Fields.GetValueOrDefault(SigMgr.Rendering.ProfileFields.GivenName), record.Fields.GetValueOrDefault(SigMgr.Rendering.ProfileFields.Surname) }
                    .Where(s => !string.IsNullOrEmpty(s)));
                if (composed.Length > 0)
                {
                    record.Fields[SigMgr.Rendering.ProfileFields.DisplayName] = composed;
                }
            }

            if (settings.Flavor == LdapFlavor.ActiveDirectory)
            {
                record.WindowsSid = entry.First(SidAttribute) is { Length: > 0 } sid && sid.StartsWith("S-1-", StringComparison.Ordinal) ? sid : null;
                record.WindowsLogin = entry.First(LoginAttribute) is { Length: > 0 } login ? login.Trim().ToLowerInvariant() : null;
                record.WindowsUpn = entry.First(UpnAttribute) is { Length: > 0 } upn ? upn.Trim().ToLowerInvariant() : null;
            }

            result.People.Add(record);
            converted[dn] = (entry, record);
        }

        // 4. Délégations Exchange (liens inverses tenus par l'AD) : boîtes du périmètre synchronisé seulement.
        if (settings.Flavor == LdapFlavor.ActiveDirectory)
        {
            foreach ((LdapEntry entry, DirectoryRecord record) in converted.Values)
            {
                List<string> delegated = [.. DelegationAttributes.SelectMany(entry.All).Select(NormalizeDn)
                    .Select(mailbox => converted.TryGetValue(mailbox, out var target) && target.Record != record ? target.Record.Email : null)
                    .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
                record.DelegatedMailboxes = delegated.Count > 0 ? delegated : null;
            }
        }

        return result;
    }

    /// <summary>Données tenues par l'annuaire : champs dont l'attribut est renseigné, plus adresse, alias, groupes et état.</summary>
    public static string[] BuildManagedFields(AdSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        List<string> managed = [DirectoryValidation.EmailKey, DirectoryValidation.GroupsKey, DirectoryValidation.EnabledKey];
        if (settings.AliasAttribute.Length > 0)
        {
            managed.Add(DirectoryValidation.AliasesKey);
        }

        managed.AddRange(settings.Mapping.Where(m => m.Value.Length > 0).Select(m => m.Key));
        if (settings.Mapping.TryGetValue(SigMgr.Rendering.ProfileFields.GivenName, out string? given) && given.Length > 0
            && !managed.Contains(SigMgr.Rendering.ProfileFields.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            managed.Add(SigMgr.Rendering.ProfileFields.DisplayName);
        }

        return [.. managed.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Adresse principale (attribut mail, sinon « SMTP: » de proxyAddresses) et alias (« smtp: » en minuscules).</summary>
    internal static (string? Email, List<string> Aliases) Addresses(LdapEntry entry, AdSettings settings)
    {
        string? primary = Clean(entry.First(settings.MailAttribute)).ToLowerInvariant();
        var aliases = new List<string>();
        if (settings.AliasAttribute.Length > 0)
        {
            foreach (string raw in entry.All(settings.AliasAttribute))
            {
                string value = raw.Trim();
                string address;
                bool isPrimary = false;
                int colon = value.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    string type = value[..colon];
                    if (!type.Equals("smtp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // X500:, SIP:, etc.
                    }

                    isPrimary = type.Equals("SMTP", StringComparison.Ordinal);
                    address = value[(colon + 1)..].Trim().ToLowerInvariant();
                }
                else
                {
                    address = value.ToLowerInvariant();
                }

                if (!CsvDirectoryImporter.LooksLikeEmail(address))
                {
                    continue;
                }

                if (isPrimary && string.IsNullOrEmpty(primary))
                {
                    primary = address;
                }
                else
                {
                    aliases.Add(address);
                }
            }
        }

        if (string.IsNullOrEmpty(primary) || !CsvDirectoryImporter.LooksLikeEmail(primary))
        {
            return (null, aliases);
        }

        return (primary, [.. aliases.Where(a => !a.Equals(primary, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).Take(DirectoryValidation.MaxAliases)]);
    }

    /// <summary>Pour chaque objet (personne ou groupe), les groupes qui le contiennent directement.</summary>
    private static Dictionary<string, List<string>> BuildParents(Dictionary<string, (string Name, List<string> Members)> groups)
    {
        var parents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string groupDn, (string _, List<string> members)) in groups)
        {
            foreach (string member in members)
            {
                if (!parents.TryGetValue(member, out List<string>? list))
                {
                    parents[member] = list = [];
                }

                list.Add(groupDn);
            }
        }

        return parents;
    }

    /// <summary>Groupes directs et imbriqués (parcours en largeur, cycles et profondeur excessive sans effet).</summary>
    internal static List<string> ResolveGroups(string dn, Dictionary<string, List<string>> parents)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { dn };
        var frontier = new List<string> { dn };
        for (int depth = 0; depth < MaxNesting && frontier.Count > 0; depth++)
        {
            var next = new List<string>();
            foreach (string item in frontier)
            {
                if (!parents.TryGetValue(item, out List<string>? direct))
                {
                    continue;
                }

                foreach (string group in direct.Where(seen.Add))
                {
                    found.Add(group);
                    next.Add(group);
                }
            }

            frontier = next;
        }

        return found;
    }

    private static bool Matches(string groupDn, string groupName, string wanted) =>
        groupName.Equals(wanted, StringComparison.OrdinalIgnoreCase) || groupDn.Equals(NormalizeDn(wanted), StringComparison.OrdinalIgnoreCase);

    /// <summary>Forme comparable d'un nom distinctif : espaces autour des virgules et du « = » retirés.</summary>
    public static string NormalizeDn(string dn)
    {
        ArgumentNullException.ThrowIfNull(dn);
        string[] parts = dn.Split(',');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            parts[i] = eq > 0 ? part[..eq].Trim() + "=" + part[(eq + 1)..].Trim() : part;
        }

        return string.Join(',', parts);
    }

    private static string FirstRdnValue(string dn)
    {
        string first = dn.Split(',')[0];
        int eq = first.IndexOf('=', StringComparison.Ordinal);
        return eq > 0 ? first[(eq + 1)..].Trim() : first.Trim();
    }

    private static string Shorten(string dn) => dn.Length > 120 ? dn[..120] + "…" : dn;

    /// <summary>Valeur prête pour une signature : une ligne, sans caractère de contrôle, 256 caractères au plus.</summary>
    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string text = string.Join(' ', new string([.. value.Select(c => char.IsControl(c) ? ' ' : c)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length > DirectoryValidation.MaxFieldLength ? text[..DirectoryValidation.MaxFieldLength] : text;
    }
}

/// <summary>Erreur de synchronisation, avec un message compréhensible par l'administrateur.</summary>
public sealed class AdSyncException : Exception
{
    public AdSyncException()
    {
    }

    public AdSyncException(string message)
        : base(message)
    {
    }

    public AdSyncException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

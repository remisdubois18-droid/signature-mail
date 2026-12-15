using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Server.DirectoryImport.ActiveDirectory;

namespace SigMgr.Server.Tests;

/// <summary>
/// Annuaire Active Directory simulé (données fictives exemple.fr) : personnes et groupes en mémoire. Les recherches de
/// groupes sont reconnues au filtre (« group ») ; le reste renvoie les personnes situées sous l'emplacement demandé.
/// </summary>
internal sealed class FakeLdapDirectory : ILdapDirectory
{
    public List<LdapEntry> Users { get; } = [];

    public List<LdapEntry> Groups { get; } = [];

    public List<(string BaseDn, string Filter)> Searches { get; } = [];

    public bool Disposed { get; private set; }

    public static LdapEntry Entry(string dn, params (string Name, string[] Values)[] attributes) =>
        new(dn, attributes.ToDictionary(a => a.Name, a => (IReadOnlyList<string>)a.Values, StringComparer.OrdinalIgnoreCase));

    /// <summary>Personne de l'AD avec les attributs usuels.</summary>
    public FakeLdapDirectory User(string login, string given, string surname, string? title = null, string? department = null,
        string ou = "OU=Personnel,DC=exemple,DC=fr", int userAccountControl = 512, string[]? proxyAddresses = null, string? guid = null, string? mail = null, string? recipientType = null,
        (string Name, string[] Values)[]? extra = null)
    {
        var attributes = new List<(string, string[])>
        {
            ("objectGUID", [guid ?? Guid.NewGuid().ToString()]),
            ("givenName", [given]),
            ("sn", [surname]),
            ("displayName", [given + " " + surname]),
            ("userAccountControl", [userAccountControl.ToString(System.Globalization.CultureInfo.InvariantCulture)]),
            ("company", ["Exemple SA"]),
        };
        if (mail is not "")
        {
            attributes.Add(("mail", [mail ?? login + "@exemple.fr"]));
        }

        if (recipientType is not null)
        {
            attributes.Add(("msExchRecipientTypeDetails", [recipientType]));
        }

        if (title is not null)
        {
            attributes.Add(("title", [title]));
        }

        if (department is not null)
        {
            attributes.Add(("department", [department]));
        }

        if (proxyAddresses is not null)
        {
            attributes.Add(("proxyAddresses", proxyAddresses));
        }

        attributes.AddRange(extra ?? []);
        Users.Add(Entry("CN=" + given + " " + surname + "," + ou, [.. attributes]));
        return this;
    }

    public FakeLdapDirectory Group(string name, params string[] memberDns)
    {
        Groups.Add(Entry("CN=" + name + ",OU=Groupes,DC=exemple,DC=fr", ("cn", [name]), ("member", memberDns)));
        return this;
    }

    public string Dn(string given, string surname) => Users.Single(u => u.Dn.StartsWith("CN=" + given + " " + surname + ",", StringComparison.Ordinal)).Dn;

    public Task<IReadOnlyList<LdapEntry>> SearchAsync(string baseDn, string filter, IReadOnlyList<string> attributes, int maxEntries, CancellationToken cancellationToken)
    {
        Searches.Add((baseDn, filter));
        List<LdapEntry> source = filter.Contains("group", StringComparison.OrdinalIgnoreCase) ? Groups : Users;
        IReadOnlyList<LdapEntry> found = [.. source.Where(e => e.Dn.EndsWith(baseDn, StringComparison.OrdinalIgnoreCase)).Take(maxEntries)];
        return Task.FromResult(found);
    }

    public void Dispose() => Disposed = true;
}

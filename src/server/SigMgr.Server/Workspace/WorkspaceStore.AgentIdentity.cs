using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport.ActiveDirectory;

namespace SigMgr.Server.Workspace;

/// <summary>Origine des comptes d'un poste en console partagée.</summary>
public enum AgentAccountCheck
{
    /// <summary>Vérifiés par Windows quand la console tourne sous Windows et lit un Active Directory ; sinon déclarés.</summary>
    Automatic,

    /// <summary>
    /// Vérifiés par Windows : le poste prouve (Kerberos) qui a ouvert la session ; seuls les comptes de cette personne
    /// (fiche Active Directory), ses délégations Exchange et les boîtes partagées sont servis.
    /// </summary>
    Windows,

    /// <summary>Déclarés par le poste (comptes Outlook), sans preuve : annuaire sans Active Directory.</summary>
    Declared,
}

/// <summary>Session Windows prouvée par un poste (authentification Windows auprès de la console).</summary>
public sealed record AgentWindowsUser(string Name, string? Sid, DateTimeOffset VerifiedAtUtc);

/// <summary>Résultat de la vérification d'une session Windows.</summary>
public sealed record AgentIdentityOutcome(bool Known, DirectoryRecord? Person);

/// <summary>
/// Comptes vérifiés d'un poste (audit L1-02 et L1-03) : en console partagée avec un Active Directory, un poste ne reçoit
/// les signatures et n'ouvre « Mes coordonnées » que pour les personnes dont il a prouvé une session Windows (Kerberos),
/// pas pour les comptes qu'Outlook déclare. Une session prouvée vaut <see cref="WindowsUserDays"/> jours.
/// </summary>
public sealed partial class WorkspaceStore
{
    /// <summary>
    /// Durée de validité d'une session Windows prouvée par un poste. PC partagé : chaque utilisateur des
    /// <see cref="WindowsUserDays"/> derniers jours (au plus <see cref="MaxWindowsUsers"/>) garde sa signature.
    /// </summary>
    public const int WindowsUserDays = 30;

    /// <summary>Sessions Windows gardées par poste (les plus récentes).</summary>
    public const int MaxWindowsUsers = 10;

    /// <summary>
    /// Vrai si les comptes des postes sont vérifiés par Windows (console partagée seulement ; en mode poste, la console est
    /// sur le PC de la personne).
    /// </summary>
    public bool WindowsAccountCheck()
    {
        if (!MachineScopeSecrets)
        {
            return false;
        }

        return GetAgentSettings().AccountCheck switch
        {
            AgentAccountCheck.Windows => true,
            AgentAccountCheck.Declared => false,
            // Automatique : console sous Windows (SID fourni par Kerberos), Active Directory synchronisé, et comptes Windows
            // déjà lus (au moins une fiche avec son SID) : jamais avant que la synchronisation ait rapporté les comptes.
            _ => OperatingSystem.IsWindows() && GetAdSettings() is { Enabled: true, Flavor: LdapFlavor.ActiveDirectory }
                && GetDirectory().Any(p => p.WindowsSid is not null),
        };
    }

    /// <summary>
    /// Fiche Active Directory d'un compte Windows : par SID (console sous Windows) ; sans SID (console hors de Windows),
    /// par nom d'utilisateur principal, ou « login@ROYAUME » quand le royaume est le domaine du nom principal de la fiche
    /// (jamais un « DOMAINE\login » sans SID, ni un login seul : un homonyme d'un domaine approuvé serait pris pour la
    /// fiche). Seulement parmi les fiches sans SID ou de même SID. <c>null</c> si aucune ou plusieurs conviennent (jamais
    /// de choix au hasard), et jamais une boîte partagée ni une fiche désactivée.
    /// </summary>
    public DirectoryRecord? PersonForWindowsUser(string name, string? sid, List<DirectoryRecord>? directory = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        directory ??= GetDirectory();
        List<DirectoryRecord> people = [.. directory.Where(p => p.Enabled && p.Kind != PersonKind.SharedMailbox && p.Source == DirectorySource.ActiveDirectory)];
        if (!string.IsNullOrEmpty(sid))
        {
            // Console sous Windows : le SID seul fait foi (un homonyme d'un autre domaine a un autre SID).
            List<DirectoryRecord> bySid = [.. people.Where(p => string.Equals(p.WindowsSid, sid, StringComparison.OrdinalIgnoreCase))];
            return bySid.Count == 1 ? bySid[0] : null;
        }

        // Sans SID (console hors de Windows, Kerberos par keytab) : nom principal seulement, domaine compris.
        string normalized = name.Trim().ToLowerInvariant();
        int at = normalized.LastIndexOf('@');
        if (normalized.Contains('\\', StringComparison.Ordinal) || at <= 0)
        {
            return null;
        }

        List<DirectoryRecord> byUpn = [.. people.Where(p => p.WindowsUpn == normalized)];
        if (byUpn.Count > 0)
        {
            return byUpn.Count == 1 ? byUpn[0] : null;
        }

        string user = normalized[..at];
        string realm = normalized[(at + 1)..];
        List<DirectoryRecord> byRealm = [.. people.Where(p => p.WindowsLogin == user && p.WindowsUpn is { } upn && upn.EndsWith("@" + realm, StringComparison.Ordinal))];
        return byRealm.Count == 1 ? byRealm[0] : null;
    }

    /// <summary>
    /// Enregistre la session Windows prouvée par un poste. <see cref="AgentIdentityOutcome.Known"/> est faux si le poste
    /// est inconnu ; <see cref="AgentIdentityOutcome.Person"/> est la fiche reconnue (ou <c>null</c>).
    /// </summary>
    public async Task<AgentIdentityOutcome> RecordAgentWindowsUserAsync(string agentId, string name, string? sid)
    {
        ArgumentNullException.ThrowIfNull(name);
        string clipped = Clip(name.Trim(), 256);
        string? cleanSid = sid is { Length: > 0 and <= 184 } && sid.StartsWith("S-1-", StringComparison.Ordinal) ? sid : null;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = [.. GetAgents()];
            int index = agents.FindIndex(a => a.AgentId == agentId);
            if (index < 0)
            {
                return new AgentIdentityOutcome(false, null);
            }

            AgentRecord record = agents[index].Copy();
            agents[index] = record;
            bool known = record.WindowsUsers.Any(u => SameWindowsUser(u, clipped, cleanSid));
            record.WindowsUsers = [new AgentWindowsUser(clipped, cleanSid, DateTimeOffset.UtcNow),
                .. record.WindowsUsers.Where(u => !SameWindowsUser(u, clipped, cleanSid)).Take(MaxWindowsUsers - 1)];
            SaveAgents(agents, important: !known);
            return new AgentIdentityOutcome(true, PersonForWindowsUser(clipped, cleanSid));
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool SameWindowsUser(AgentWindowsUser user, string name, string? sid) =>
        sid is not null && user.Sid is not null ? string.Equals(user.Sid, sid, StringComparison.OrdinalIgnoreCase)
            : string.Equals(user.Name, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Fiches des sessions Windows prouvées par ce poste depuis moins de <see cref="WindowsUserDays"/> jours.</summary>
    public List<DirectoryRecord> VerifiedPeople(AgentRecord agent, List<DirectoryRecord>? directory = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        directory ??= GetDirectory();
        DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-WindowsUserDays);
        return [.. agent.WindowsUsers.Where(u => u.VerifiedAtUtc >= since)
            .Select(u => PersonForWindowsUser(u.Name, u.Sid, directory)).OfType<DirectoryRecord>().DistinctBy(p => p.Id)];
    }

    /// <summary>
    /// Adresses propres aux personnes vérifiées de ce poste (adresse, alias, comptes Outlook qui leur sont associés), sans
    /// les délégations : ce que « Mes coordonnées » peut modifier.
    /// </summary>
    public HashSet<string> OwnVerifiedAddresses(AgentRecord agent, List<DirectoryRecord>? directory = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord person in VerifiedPeople(agent, directory))
        {
            own.Add(person.Email);
            own.UnionWith(person.Aliases);
        }

        foreach ((string account, string target) in GetAccountMappings())
        {
            if (own.Contains(target))
            {
                own.Add(account);
            }
        }

        return own;
    }

    /// <summary>
    /// Comptes Outlook du poste reconnus : tous ceux qu'il déclare (comptes déclarés), ou seulement ceux des personnes
    /// vérifiées par Windows.
    /// </summary>
    public List<string> TrustedAccounts(AgentRecord agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (!WindowsAccountCheck())
        {
            return [.. agent.Accounts];
        }

        HashSet<string> own = OwnVerifiedAddresses(agent);
        return [.. agent.Accounts.Where(own.Contains)];
    }

    /// <summary>
    /// Adresses dont le poste reçoit la signature, comptes vérifiés par Windows : celles des personnes vérifiées et des
    /// boîtes qu'elles utilisent par délégation (les boîtes partagées sont ajoutées par <see cref="ScopeFor"/>).
    /// </summary>
    private List<string> VerifiedScopeAccounts(AgentRecord agent, List<DirectoryRecord> directory)
    {
        var accounts = new HashSet<string>(OwnVerifiedAddresses(agent, directory), StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord person in VerifiedPeople(agent, directory))
        {
            accounts.UnionWith(person.DelegatedMailboxes ?? []);
        }

        return [.. accounts.Order(StringComparer.OrdinalIgnoreCase)];
    }
}

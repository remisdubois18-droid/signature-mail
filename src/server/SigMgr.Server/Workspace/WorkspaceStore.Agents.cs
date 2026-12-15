using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SigMgr.Agent;

namespace SigMgr.Server.Workspace;

/// <summary>Réglages des postes : mode strict (par défaut et par groupe), seuil d'alerte « poste non vu ».</summary>
public sealed class AgentSettings
{
    public const int DefaultStaleHours = 24;

    /// <summary>
    /// Mode strict par défaut : masquer dans Outlook les autres signatures (mises de côté par l'agent, restaurées en
    /// désactivant) et contrôler la signature à l'envoi.
    /// </summary>
    public bool HideOtherSignatures { get; set; }

    /// <summary>Exceptions par groupe de l'annuaire : mode strict imposé ou non pour les postes de ses membres.</summary>
    public List<AgentGroupSetting> Groups { get; set; } = [];

    /// <summary>Un poste sans nouvelles depuis ce nombre d'heures est signalé (1 à 720).</summary>
    public int StaleHours { get; set; } = DefaultStaleHours;

    /// <summary>
    /// « Mes coordonnées » : le PC propose une fois à chacun de compléter ses coordonnées quand sa fiche est absente ou
    /// incomplète (prénom, nom, fonction, téléphone).
    /// </summary>
    public bool InviteOwnDetails { get; set; } = true;

    /// <summary>Console partagée : comptes des postes vérifiés par Windows ou déclarés (voir <see cref="AgentAccountCheck"/>).</summary>
    public AgentAccountCheck AccountCheck { get; set; } = AgentAccountCheck.Automatic;
}

/// <summary>Mode strict d'un groupe : imposé (vrai) ou non (faux), quel que soit le réglage par défaut.</summary>
public sealed class AgentGroupSetting
{
    public string Group { get; set; } = string.Empty;

    public bool Strict { get; set; }
}

/// <summary>Modification des réglages : seuls les champs fournis changent (ancienne console : mode strict seul).</summary>
public sealed class AgentSettingsRequest
{
    public bool? HideOtherSignatures { get; set; }

    public List<AgentGroupSetting>? Groups { get; set; }

    public int? StaleHours { get; set; }

    public bool? InviteOwnDetails { get; set; }

    public AgentAccountCheck? AccountCheck { get; set; }
}

/// <summary>Poste équipé de l'agent, tel que la console le connaît (dernier contact, état de chaque compte Outlook).</summary>
public sealed class AgentRecord
{
    public string AgentId { get; set; } = string.Empty;

    public string Machine { get; set; } = string.Empty;

    public string User { get; set; } = string.Empty;

    public string? OfficeVersion { get; set; }

    public List<string> Accounts { get; set; } = [];

    public DateTimeOffset FirstSeenUtc { get; set; }

    public DateTimeOffset LastSeenUtc { get; set; }

    public long AppliedVersion { get; set; }

    public List<AgentAccountStatus> Statuses { get; set; } = [];

    public int Corrections { get; set; }

    public string Message { get; set; } = string.Empty;

    /// <summary>Version de l'agent (null : agent ancien, qui ne la transmet pas).</summary>
    public string? AgentVersion { get; set; }

    /// <summary>Dernier compte rendu reçu (null : aucun).</summary>
    public DateTimeOffset? LastReportUtc { get; set; }

    /// <summary>Mode strict appliqué d'après le dernier compte rendu (null : inconnu).</summary>
    public bool? StrictMode { get; set; }

    /// <summary>Contrôle à l'envoi d'après le dernier compte rendu (null : inconnu).</summary>
    public AgentSendCheck? SendCheck { get; set; }

    /// <summary>Publications refusées par le poste d'après le dernier compte rendu (raison), null si aucune.</summary>
    public string? Refusal { get; set; }

    /// <summary>Derniers comptes rendus, du plus récent au plus ancien ; les comptes rendus identiques sont regroupés.</summary>
    public List<AgentHistoryEntry> History { get; set; } = [];

    /// <summary>Sessions Windows prouvées par ce poste (comptes vérifiés), de la plus récente à la plus ancienne.</summary>
    public List<AgentWindowsUser> WindowsUsers { get; set; } = [];

    // Calculés par la console à chaque lecture (écran « Postes ») ; jamais enregistrés (null sur le disque).

    /// <summary>Mode strict attendu d'après les réglages et les groupes des personnes du poste.</summary>
    public bool? StrictExpected { get; set; }

    /// <summary>Pourquoi ce mode strict (« réglage par défaut », « groupe « Direction » »).</summary>
    public string? StrictReason { get; set; }

    /// <summary>Adresses de l'annuaire utilisées par les comptes du poste.</summary>
    public List<string>? Persons { get; set; }

    /// <summary>Points d'attention, du plus grave au moins grave.</summary>
    public List<AgentAlert>? Alerts { get; set; }

    /// <summary>« ok », « warning » ou « error » (alerte la plus grave).</summary>
    public string? Health { get; set; }

    internal AgentRecord Copy()
    {
        var copy = (AgentRecord)MemberwiseClone();
        copy.Accounts = [.. Accounts];
        copy.Statuses = [.. Statuses];
        copy.History = [.. History];
        copy.WindowsUsers = [.. WindowsUsers];
        return copy;
    }
}

/// <summary>Compte rendu dans l'historique d'un poste (identiques successifs regroupés : <see cref="Count"/>).</summary>
public sealed record AgentHistoryEntry(DateTimeOffset FirstUtc, DateTimeOffset LastUtc, int Count, long AppliedVersion, string Summary, string Message, string? SendCheck);

/// <summary>Point d'attention sur un poste (écran « Postes », tableau de bord).</summary>
public sealed record AgentAlert(string Kind, string Severity, string Message);

/// <summary>Types d'alertes et niveaux.</summary>
public static class AgentAlertKind
{
    public const string Stale = "Stale";
    public const string Outdated = "Outdated";
    public const string Error = "Error";
    public const string UnknownAccount = "UnknownAccount";
    public const string NoOutlook = "NoOutlook";
    public const string NoAccount = "NoAccount";
    public const string SendCheck = "SendCheck";
    public const string Refused = "Refused";

    /// <summary>Comptes vérifiés par Windows : compte déclaré par le poste sans session Windows de son titulaire.</summary>
    public const string Unverified = "Unverified";

    public const string SeverityError = "error";
    public const string SeverityWarning = "warning";
}

/// <summary>Agents de poste : présentation, comptes rendus, correspondances de comptes, paquets à télécharger.</summary>
public sealed partial class WorkspaceStore
{
    private const int MaxAgents = 5000;
    private const int MaxAccounts = 50;
    private const int MaxAgentHistory = 10;
    private const int MaxGroupSettings = 200;
    private const int MaxStaleHours = 720;

    /// <summary>Délai laissé aux postes pour appliquer une nouvelle publication avant l'alerte « version en retard ».</summary>
    internal static readonly TimeSpan OutdatedGrace = TimeSpan.FromMinutes(15);

    /// <summary>Un simple « dernier contact » n'est écrit sur le disque qu'au plus une fois par minute (parc de 500 postes).</summary>
    private static readonly TimeSpan LastSeenFlush = TimeSpan.FromMinutes(1);

    // Postes en mémoire : liste jamais modifiée une fois publiée (chaque changement en crée une copie, sous « gate »),
    // donc lisible sans verrou par l'écran « Postes ».
    private volatile List<AgentRecord>? agentsCache;
    private DateTimeOffset agentsWrittenUtc;

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex AgentIdPattern();

    [GeneratedRegex(@"^[^@\s<>""]{1,200}@[^@\s<>""]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    /// <summary>Clé publique de publication et identifiant d'installation, pour le premier contact d'un agent.</summary>
    public AgentBootstrap AgentBootstrap()
    {
        using JsonDocument key = JsonDocument.Parse(keys.PublicKeyFileContent());
        JsonElement root = key.RootElement;
        return new AgentBootstrap(Info.InstallationId,
            new AgentPublicKey(root.GetProperty("keyId").GetString()!, root.GetProperty("x").GetString()!, root.GetProperty("y").GetString()!));
    }

    /// <summary>Postes connus (enregistrements bruts, sans les champs calculés).</summary>
    public IReadOnlyList<AgentRecord> GetAgents() => agentsCache ??= Read<List<AgentRecord>>("agents.json") ?? [];

    public static bool IsAgentId(string? value) => AgentIdPattern().IsMatch(value ?? string.Empty);

    /// <summary>
    /// Postes pour l'écran « Postes » : mode strict attendu, personnes et alertes calculés à l'instant <paramref name="now"/>.
    /// <paramref name="withHistory"/> faux : historique omis (liste d'un grand parc, rafraîchie souvent).
    /// </summary>
    public List<AgentRecord> GetAgentViews(DateTimeOffset now, bool withHistory = false)
    {
        AgentContext context = CreateAgentContext();
        return [.. GetAgents().Select(a => View(a, context, now, withHistory))];
    }

    /// <summary>Un poste avec son historique, ou <c>null</c>.</summary>
    public AgentRecord? GetAgentView(string agentId, DateTimeOffset now)
    {
        AgentRecord? record = GetAgents().FirstOrDefault(a => a.AgentId == agentId);
        return record is null ? null : View(record, CreateAgentContext(), now, withHistory: true);
    }

    /// <summary>Date de la dernière publication (null : jamais publié).</summary>
    public DateTimeOffset? LatestPublicationUtc()
    {
        long version = Info.LastPublishedVersion;
        string file = Path.Combine(PublicationsRoot, VersionText(version), "summary.json");
        return version > 0 && File.Exists(file) ? JsonSerializer.Deserialize<PublicationSummary>(File.ReadAllText(file), Json)?.PublishedAtUtc : null;
    }

    public Dictionary<string, string> GetAccountMappings() =>
        new(Read<Dictionary<string, string>>("account-mappings.json") ?? [], StringComparer.OrdinalIgnoreCase);

    /// <exception cref="ArgumentException">Présentation invalide.</exception>
    /// <param name="withScope">Console partagée : joindre l'empreinte du périmètre du paquet de ce poste.</param>
    public async Task<AgentConfiguration> AgentCheckInAsync(AgentCheckIn checkIn, bool withScope = false)
    {
        ArgumentNullException.ThrowIfNull(checkIn);
        if (!IsAgentId(checkIn.AgentId))
        {
            throw new ArgumentException("Identifiant d'agent invalide.");
        }

        List<string> accounts = (checkIn.Accounts ?? []).Where(a => a is not null && AddressPattern().IsMatch(a)).Take(MaxAccounts).ToList();
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = [.. GetAgents()];
            int index = agents.FindIndex(a => a.AgentId == checkIn.AgentId);
            AgentRecord record;
            bool important;
            if (index < 0)
            {
                if (agents.Count >= MaxAgents)
                {
                    throw new ArgumentException("Nombre maximal de PC atteint.");
                }

                record = new AgentRecord { AgentId = checkIn.AgentId!, FirstSeenUtc = DateTimeOffset.UtcNow };
                agents.Add(record);
                important = true;
            }
            else
            {
                record = agents[index].Copy();
                agents[index] = record;
                important = false;
            }

            string machine = Clip(checkIn.Machine);
            string user = Clip(checkIn.User);
            string? office = checkIn.OfficeVersion is null ? null : Clip(checkIn.OfficeVersion);
            string? version = checkIn.AgentVersion is null ? record.AgentVersion : Clip(checkIn.AgentVersion, 40);
            important |= record.Machine != machine || record.User != user || record.OfficeVersion != office
                || record.AgentVersion != version || !record.Accounts.SequenceEqual(accounts, StringComparer.Ordinal);
            record.Machine = machine;
            record.User = user;
            record.OfficeVersion = office;
            record.AgentVersion = version;
            record.Accounts = accounts;
            record.LastSeenUtc = DateTimeOffset.UtcNow;
            SaveAgents(agents, important);
        }
        finally
        {
            gate.Release();
        }

        Dictionary<string, string> mappings = GetAccountMappings();
        bool windowsCheck = WindowsAccountCheck();
        List<string> trusted = windowsCheck && FindAgent(checkIn.AgentId!) is { } saved ? TrustedAccounts(saved) : windowsCheck ? [] : accounts;
        return new AgentConfiguration(Info.LastPublishedVersion,
            trusted.Where(mappings.ContainsKey).ToDictionary(a => a, a => mappings[a], StringComparer.OrdinalIgnoreCase))
        {
            HideOtherSignatures = StrictFor(windowsCheck ? trusted : accounts, CreateAgentContext(forViews: false)).Strict,
            InstallationId = Info.InstallationId,
            CompleteDetails = AccountsToInvite(trusted) is { Count: > 0 } invite ? invite : null,
            PackageScope = withScope && ScopeOfAgent(checkIn.AgentId!) is { } scope ? PackageScopeHash(scope) : null,
            VerifyWindowsUser = windowsCheck,
        };
    }

    /// <summary>Réglages communs aux agents (mode strict par défaut et par groupe, seuil d'alerte).</summary>
    public AgentSettings GetAgentSettings() => Read<AgentSettings>("agent-settings.json") ?? new AgentSettings();

    /// <summary>Remplace tous les réglages (validés).</summary>
    /// <exception cref="ArgumentException">Réglage invalide.</exception>
    public Task SetAgentSettingsAsync(AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return UpdateAgentSettingsAsync(new AgentSettingsRequest
        {
            HideOtherSignatures = settings.HideOtherSignatures,
            Groups = settings.Groups,
            StaleHours = settings.StaleHours,
            InviteOwnDetails = settings.InviteOwnDetails,
            AccountCheck = settings.AccountCheck,
        });
    }

    /// <summary>Modifie les réglages fournis ; les autres restent tels quels.</summary>
    /// <exception cref="ArgumentException">Réglage invalide (seuil hors limites, groupe vide, trop de groupes).</exception>
    public async Task<AgentSettings> UpdateAgentSettingsAsync(AgentSettingsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.AccountCheck is { } check && !Enum.IsDefined(check))
        {
            throw new ArgumentException("Origine des comptes des postes inconnue.");
        }

        if (request.StaleHours is { } hours && (hours < 1 || hours > MaxStaleHours))
        {
            throw new ArgumentException("Le délai d'alerte doit être compris entre 1 et " + MaxStaleHours + " heures (30 jours).");
        }

        List<AgentGroupSetting>? groups = null;
        if (request.Groups is not null)
        {
            if (request.Groups.Count > MaxGroupSettings)
            {
                throw new ArgumentException("Trop de groupes (" + MaxGroupSettings + " au plus).");
            }

            groups = [];
            foreach (AgentGroupSetting group in request.Groups)
            {
                string name = (group?.Group ?? string.Empty).Trim();
                if (name.Length == 0 || name.Length > 200)
                {
                    throw new ArgumentException("Nom de groupe vide ou trop long.");
                }

                if (groups.Any(g => g.Group.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ArgumentException("Le groupe « " + name + " » apparaît deux fois.");
                }

                groups.Add(new AgentGroupSetting { Group = name, Strict = group!.Strict });
            }
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            AgentSettings settings = GetAgentSettings();
            settings.HideOtherSignatures = request.HideOtherSignatures ?? settings.HideOtherSignatures;
            settings.Groups = groups ?? settings.Groups;
            settings.StaleHours = request.StaleHours ?? settings.StaleHours;
            settings.InviteOwnDetails = request.InviteOwnDetails ?? settings.InviteOwnDetails;
            settings.AccountCheck = request.AccountCheck ?? settings.AccountCheck;
            Write("agent-settings.json", settings);
            return settings;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> AgentReportAsync(AgentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = [.. GetAgents()];
            int index = agents.FindIndex(a => a.AgentId == report.AgentId);
            if (index < 0)
            {
                return false;
            }

            AgentRecord record = agents[index].Copy();
            agents[index] = record;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            record.AppliedVersion = Math.Max(0, report.AppliedVersion);
            record.Statuses = (report.Accounts ?? []).Where(s => s is not null).Take(MaxAccounts)
                .Select(s => new AgentAccountStatus(Clip(s.Account), s.AppliedAddress is null ? null : Clip(s.AppliedAddress), s.SignatureName is null ? null : Clip(s.SignatureName), AccountState(s.Status), Clip(s.Detail)))
                .ToList();
            record.Corrections = Math.Max(0, report.Corrections);
            record.Message = Clip(report.Message);
            record.AgentVersion = report.AgentVersion is null ? record.AgentVersion : Clip(report.AgentVersion, 40);
            record.StrictMode = report.StrictMode ?? record.StrictMode;
            record.SendCheck = report.SendCheck is { } check && SendCheckStates.Contains(check.State ?? string.Empty)
                ? new AgentSendCheck(check.State!, Clip(check.Detail))
                : report.SendCheck is null && report.StrictMode is null ? record.SendCheck : null;
            record.Refusal = string.IsNullOrWhiteSpace(report.Refusal) ? null : Clip(report.Refusal, 600);
            record.LastSeenUtc = now;
            record.LastReportUtc = now;

            // Historique : un compte rendu identique au précédent prolonge la même ligne (pas une ligne par minute).
            string summary = ReportSummary(record.Statuses);
            AgentHistoryEntry? last = record.History.FirstOrDefault();
            bool same = last is not null && last.AppliedVersion == record.AppliedVersion && last.Summary == summary
                && last.Message == record.Message && last.SendCheck == record.SendCheck?.State;
            if (same)
            {
                record.History[0] = last! with { LastUtc = now, Count = last.Count + 1 };
            }
            else
            {
                record.History.Insert(0, new AgentHistoryEntry(now, now, 1, record.AppliedVersion, summary, record.Message, record.SendCheck?.State));
                if (record.History.Count > MaxAgentHistory)
                {
                    record.History.RemoveRange(MaxAgentHistory, record.History.Count - MaxAgentHistory);
                }
            }

            SaveAgents(agents, important: !same);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Retire un poste de la liste (il revient s'il contacte de nouveau la console).</summary>
    public async Task<bool> RemoveAgentAsync(string agentId)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = [.. GetAgents()];
            if (agents.RemoveAll(a => a.AgentId == agentId) == 0)
            {
                return false;
            }

            SaveAgents(agents, important: true);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Associe un compte Outlook à une adresse de l'annuaire (vide : retire l'association).</summary>
    /// <exception cref="ArgumentException">Adresse inconnue de l'annuaire.</exception>
    public async Task SetAccountMappingAsync(string account, string? address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (!string.IsNullOrWhiteSpace(address) && !GetDirectory().Any(p => p.Email.Equals(address, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Adresse absente de l'annuaire : " + address);
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Dictionary<string, string> mappings = GetAccountMappings();
            if (string.IsNullOrWhiteSpace(address))
            {
                mappings.Remove(account.Trim());
            }
            else
            {
                mappings[account.Trim()] = address.Trim();
            }

            Write("account-mappings.json", mappings);
        }
        finally
        {
            gate.Release();
        }
    }

    private static readonly string[] SendCheckStates =
        [AgentSendCheckState.Active, AgentSendCheckState.Waiting, AgentSendCheckState.Unavailable, AgentSendCheckState.Inactive];

    private static string AccountState(string? status) =>
        status is AgentAccountState.Installed or AgentAccountState.NoSignature or AgentAccountState.Unknown ? status : AgentAccountState.Error;

    /// <summary>À appeler sous « gate ». Un changement réel est écrit tout de suite ; un simple contact au plus une fois par minute.</summary>
    private void SaveAgents(List<AgentRecord> agents, bool important)
    {
        agentsCache = agents;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (important || now - agentsWrittenUtc >= LastSeenFlush)
        {
            Write("agents.json", agents);
            agentsWrittenUtc = now;
        }
    }

    private static string ReportSummary(List<AgentAccountStatus> statuses)
    {
        if (statuses.Count == 0)
        {
            return "aucun compte traité";
        }

        var parts = new List<string>();
        void Add(string state, string one, string many)
        {
            int n = statuses.Count(s => s.Status == state);
            if (n > 0)
            {
                parts.Add(n + " " + (n == 1 ? one : many));
            }
        }

        Add(AgentAccountState.Installed, "signature installée", "signatures installées");
        Add(AgentAccountState.NoSignature, "compte sans signature (règle)", "comptes sans signature (règle)");
        Add(AgentAccountState.Unknown, "compte inconnu de l'annuaire", "comptes inconnus de l'annuaire");
        Add(AgentAccountState.Error, "erreur", "erreurs");
        return string.Join(", ", parts);
    }

    /// <summary>Données communes au calcul des postes (lues une fois par requête, pas une fois par poste).</summary>
    private sealed record AgentContext(AgentSettings Settings, Dictionary<string, string> Mappings, Dictionary<string, DirectoryRecord> People,
        long LatestVersion, DateTimeOffset? LatestPublishedUtc)
    {
        /// <summary>Comptes vérifiés par Windows : comptes déclarés par le poste et non reconnus (null : comptes déclarés).</summary>
        public Func<AgentRecord, List<string>>? Unverified { get; init; }
    }

    /// <param name="forViews">Faux pour la présentation d'un agent (seul le mode strict compte : date de publication inutile).</param>
    private AgentContext CreateAgentContext(bool forViews = true)
    {
        var people = new Dictionary<string, DirectoryRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord person in GetDirectory())
        {
            people.TryAdd(person.Email, person);
            foreach (string alias in person.Aliases)
            {
                people.TryAdd(alias, person);
            }
        }

        var context = new AgentContext(GetAgentSettings(), GetAccountMappings(), people, Info.LastPublishedVersion, forViews ? LatestPublicationUtc() : null);
        if (forViews && WindowsAccountCheck())
        {
            List<DirectoryRecord> directory = GetDirectory();
            context = context with
            {
                Unverified = agent =>
                {
                    HashSet<string> own = OwnVerifiedAddresses(agent, directory);
                    return [.. agent.Accounts.Where(a => !own.Contains(a))];
                },
            };
        }

        return context;
    }

    /// <summary>
    /// Mode strict d'un poste : un groupe « imposé » d'une des personnes du poste l'emporte ; sinon un groupe « non imposé » ;
    /// sinon le réglage par défaut. (En cas de conflit entre groupes, le plus sûr gagne : imposé.)
    /// </summary>
    private static (bool Strict, string Reason, List<string> Persons) StrictFor(IEnumerable<string> accounts, AgentContext context)
    {
        var persons = new List<string>();
        var groups = new List<string>();
        foreach (string account in accounts)
        {
            string address = context.Mappings.GetValueOrDefault(account) ?? account;
            if (context.People.TryGetValue(address, out DirectoryRecord? person))
            {
                if (!persons.Contains(person.Email, StringComparer.OrdinalIgnoreCase))
                {
                    persons.Add(person.Email);
                }

                groups.AddRange(person.Groups);
            }
        }

        List<AgentGroupSetting> matched = [.. context.Settings.Groups.Where(g => groups.Contains(g.Group, StringComparer.OrdinalIgnoreCase))];
        if (matched.FirstOrDefault(g => g.Strict) is { } strict)
        {
            return (true, "groupe « " + strict.Group + " »", persons);
        }

        if (matched.FirstOrDefault() is { } relaxed)
        {
            return (false, "groupe « " + relaxed.Group + " »", persons);
        }

        return (context.Settings.HideOtherSignatures, "réglage par défaut", persons);
    }

    private static AgentRecord View(AgentRecord record, AgentContext context, DateTimeOffset now, bool withHistory)
    {
        AgentRecord view = record.Copy();
        if (!withHistory)
        {
            view.History = [];
        }

        // Comptes vérifiés : le mode strict suit les personnes vérifiées, pas les comptes déclarés.
        List<string> unverifiedAccounts = context.Unverified?.Invoke(record) ?? [];
        (bool strict, string reason, List<string> persons) = StrictFor(record.Accounts.Where(a => !unverifiedAccounts.Contains(a, StringComparer.OrdinalIgnoreCase)), context);
        view.StrictExpected = strict;
        view.StrictReason = reason;
        view.Persons = persons;
        view.Alerts = Alerts(record, strict, context, now);
        view.Health = view.Alerts.Any(a => a.Severity == AgentAlertKind.SeverityError) ? AgentAlertKind.SeverityError
            : view.Alerts.Count > 0 ? AgentAlertKind.SeverityWarning : "ok";
        return view;
    }

    private static List<AgentAlert> Alerts(AgentRecord record, bool strictExpected, AgentContext context, DateTimeOffset now)
    {
        var alerts = new List<AgentAlert>();
        TimeSpan silent = now - record.LastSeenUtc;
        bool stale = silent >= TimeSpan.FromHours(Math.Clamp(context.Settings.StaleHours, 1, MaxStaleHours));
        if (stale)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.Stale, AgentAlertKind.SeverityError,
                "Pas de nouvelles depuis " + Duration(silent) + " : PC éteint, agent arrêté ou retiré ?"));
        }

        if (record.OfficeVersion is null)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.NoOutlook, AgentAlertKind.SeverityWarning,
                "Outlook classique introuvable sur ce PC : aucune signature ne peut y être installée."));
        }
        else if (record.Accounts.Count == 0)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.NoAccount, AgentAlertKind.SeverityWarning,
                "Aucun compte de messagerie dans Outlook : l'utilisateur doit ouvrir Outlook une fois avec son compte."));
        }

        List<AgentAccountStatus> errors = [.. record.Statuses.Where(s => s.Status == AgentAccountState.Error)];
        if (errors.Count > 0)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.Error, AgentAlertKind.SeverityError,
                "Erreur sur " + string.Join(", ", errors.Select(e => e.Account + (e.Detail.Length > 0 ? " (" + e.Detail + ")" : string.Empty)))));
        }

        List<string> unverified = context.Unverified?.Invoke(record) ?? [];
        List<string> unknown = [.. record.Statuses.Where(s => s.Status == AgentAccountState.Unknown && !unverified.Contains(s.Account, StringComparer.OrdinalIgnoreCase)).Select(s => s.Account)];
        if (unknown.Count > 0)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.UnknownAccount, AgentAlertKind.SeverityWarning,
                (unknown.Count == 1 ? "Compte sans signature : " : "Comptes sans signature : ") + string.Join(", ", unknown)
                + " — adresse inconnue de la console : associez-la à une personne."));
        }

        if (unverified.Count > 0)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.Unverified, AgentAlertKind.SeverityWarning,
                (unverified.Count == 1 ? "Compte non vérifié : " : "Comptes non vérifiés : ") + string.Join(", ", unverified)
                + (record.WindowsUsers.Count == 0
                    ? " — ce PC n'a pas encore prouvé de session Windows (agent à mettre à jour, PC hors du domaine ou console appelée par son adresse IP)."
                    : " — aucune session Windows de leur titulaire sur ce PC : pas de signature ni de « Mes coordonnées » pour ce compte.")));
        }

        if (record.Refusal is { } refusal)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.Refused, AgentAlertKind.SeverityError, "Ce PC refuse les envois de la console : " + refusal));
        }

        if (!stale && record.Refusal is null && context.LatestVersion > 0 && record.AppliedVersion < context.LatestVersion
            && (context.LatestPublishedUtc is not { } published || now - published >= OutdatedGrace)
            && record.OfficeVersion is not null && record.Accounts.Count > 0)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.Outdated, AgentAlertKind.SeverityWarning,
                (record.AppliedVersion == 0 ? "Aucun envoi appliqué" : "Envoi n° " + VersionText(record.AppliedVersion) + " appliqué")
                + " alors que l'envoi n° " + VersionText(context.LatestVersion) + " est parti"
                + (context.LatestPublishedUtc is { } at ? " depuis " + Duration(now - at) : string.Empty) + "."));
        }

        if (strictExpected && record.SendCheck is { State: AgentSendCheckState.Unavailable } check)
        {
            alerts.Add(new AgentAlert(AgentAlertKind.SendCheck, AgentAlertKind.SeverityError,
                "Contrôle à l'envoi indisponible : " + check.Detail + "."));
        }

        return [.. alerts.OrderByDescending(a => a.Severity == AgentAlertKind.SeverityError)];
    }

    /// <summary>Durée en français simple (« 3 h », « 2 jours »).</summary>
    internal static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.FromHours(1))
        {
            int minutes = Math.Max(1, (int)span.TotalMinutes);
            return minutes + " min";
        }

        if (span < TimeSpan.FromDays(2))
        {
            return ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + " h";
        }

        return ((int)span.TotalDays).ToString(CultureInfo.InvariantCulture) + " jours";
    }

    /// <summary>Archive ZIP du paquet signé d'une version (téléchargée par les agents), ou <c>null</c>.</summary>
    public byte[]? BuildPackageArchive(long version)
    {
        string package = PackageDirectory(version);
        if (!Directory.Exists(package))
        {
            return null;
        }

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                zip.CreateEntryFromFile(file, Path.GetRelativePath(package, file).Replace('\\', '/'), CompressionLevel.Optimal);
            }
        }

        return buffer.ToArray();
    }

    private static string Clip(string? value, int max = 320)
    {
        string text = (value ?? string.Empty).Trim();
        return text.Length > max ? text[..max] : text;
    }

    internal static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);
}

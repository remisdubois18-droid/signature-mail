using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Agent;

/// <summary>Résultat d'un cycle, pour l'affichage et les tests.</summary>
public sealed record CycleReport(bool ConsoleReached, long AppliedVersion, IReadOnlyList<AgentAccountStatus> Accounts, int Corrections)
{
    /// <summary>Publications de la console refusées à ce passage (raison en français simple), sinon null.</summary>
    public string? Refusal { get; init; }

    /// <summary>Signatures au choix pour aujourd'hui (« Aujourd'hui je travaille pour… ») ; vide si aucun compte n'en a.</summary>
    public IReadOnlyList<DayChoice> DayChoices { get; init; } = [];

    /// <summary>
    /// Prochain changement prévu sans nouvelle publication (minuit à l'heure du PC, début ou fin d'une période) : l'agent
    /// revérifie à ce moment-là au plus tard. <c>null</c> sans publication.
    /// </summary>
    public DateTimeOffset? NextChange { get; init; }
}

/// <summary>Résultat du contrôle d'un message au moment de l'envoi : nouveau corps et images à joindre (nom → fichier).</summary>
public sealed record OutgoingCheck(SigMgr.Gateway.ApplyOutcome Outcome, string? NewBody, IReadOnlyDictionary<string, string> Images);

/// <summary>
/// Message envoyé au nom d'une autre adresse (boîte partagée choisie dans « De ») : ce qui a été fait, nouveau corps
/// (<c>null</c> si rien ne change), images à joindre (nom → fichier) et adresse d'envoi retenue.
/// </summary>
public sealed record SenderSwap(SwapOutcome Outcome, string? NewBody, IReadOnlyDictionary<string, string> Images, string Sender);

/// <summary>Signature des messages internes d'un compte Outlook.</summary>
/// <param name="Account">Compte Outlook.</param>
/// <param name="Address">Adresse de l'annuaire du compte.</param>
/// <param name="SignatureName">Nom dans Outlook (« Signature Manager (messages internes) ») ; <c>null</c> : règle « aucune signature ».</param>
/// <param name="VariantName">Nom de la signature donné par la console.</param>
public sealed record InternalSignatureInfo(string Account, string Address, string? SignatureName, string? VariantName);

/// <summary>Messages internes : domaines internes publiés et signature des messages internes de chaque compte qui en a une.</summary>
public sealed record InternalOverview(IReadOnlyList<string> Domains, IReadOnlyList<InternalSignatureInfo> Accounts);

/// <summary>
/// Un cycle de l'agent (CR-001) : se présenter à la console, récupérer et vérifier la dernière publication signée,
/// installer la signature de chaque compte Outlook, remettre en place ce qui a été modifié, rendre compte.
/// Sans console, la dernière publication valide reste appliquée.
/// </summary>
public sealed class AgentRunner
{
    public const string NewSignatureSetting = "NewSignature";
    public const string ReplySignatureSetting = "ReplySignature";

    private readonly IOutlookHost host;
    private readonly IAgentServer server;
    private readonly string stateDirectory;
    private readonly Action<string> log;
    private PackageStore store;
    private readonly SignatureInstaller installer;
    private readonly TimeProvider clock;
    private bool consoleWasReached = true;
    private string? lastNotice;
    private string? lastRefusal;

    /// <summary>Dernier périmètre demandé pour la version active (un seul essai par périmètre et par session).</summary>
    private string? lastScopeRequested;

    /// <summary>Preuve de la session Windows renouvelée à cet intervalle (la console la garde 30 jours).</summary>
    private static readonly TimeSpan IdentityRefresh = TimeSpan.FromHours(8);

    private DateTimeOffset nextIdentityProof = DateTimeOffset.MinValue;
    private bool windowsUserVerified;
    private bool identityMessageLogged;
    private string? refusal;
    private string? personalInUse;

    /// <param name="clock">Horloge des signatures temporaires (tests).</param>
    public AgentRunner(IOutlookHost host, IAgentServer server, string stateDirectory, Action<string> log, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.server = server ?? throw new ArgumentNullException(nameof(server));
        this.stateDirectory = stateDirectory ?? throw new ArgumentNullException(nameof(stateDirectory));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
        store = new PackageStore(Path.Combine(stateDirectory, "store"));
        installer = new SignatureInstaller(host.SignaturesDirectory);
    }

    /// <param name="contactConsole">Faux pour une simple vérification locale (fichier de signature modifié) : pas d'échange réseau.</param>
    public CycleReport RunCycle(bool contactConsole = true)
    {
        AgentState state = AgentState.Load(stateDirectory);
        ForgetOtherDays(state);
        IReadOnlyList<string> accounts = host.OfficeVersion is null ? [] : host.AccountAddresses();
        refusal = null;
        bool reached = contactConsole && Synchronize(state, accounts);

        var statuses = new List<AgentAccountStatus>();
        var dayChoices = new List<DayChoice>();
        int corrections = 0;
        PublishedSignatures? published = LoadPublished(state);
        if (host.OfficeVersion is null)
        {
            Notice("Outlook classique introuvable sur ce poste : rien à installer.");
        }
        else if (published is null)
        {
            Notice("Aucune publication valide reçue pour l'instant.");
        }
        else
        {
            lastNotice = null;
            try
            {
                corrections = Apply(state, accounts, published, statuses, dayChoices);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Signalé à la console (écran « Postes ») ; nouvel essai au prochain passage.
                log("Erreur pendant l'installation de la signature (" + ex.GetType().Name + ") : " + ex.Message + " — nouvel essai au prochain passage.");
                statuses.Clear();
                dayChoices.Clear();
                statuses.AddRange(accounts.Select(a => new AgentAccountStatus(a, null, null, AgentAccountState.Error,
                    "installation impossible (" + ex.GetType().Name + ") : " + ex.Message)));
            }
        }

        bool installedAny = statuses.Any(s => s.Status == AgentAccountState.Installed);
        ApplyStrictMode(state, installedAny, personalInUse);
        SendCheckEnabled = state.HideOtherSignatures && installedAny;
        SendGuardWanted = installedAny || state.Installed.Count > 0;
        InternalSignaturesPublished = published?.HasInternalSignatures == true;
        InternalSignaturesForAccounts = published is not null && accounts.Any(a => published.HasInternal(state.Mappings.GetValueOrDefault(a) ?? a));
        InternalDomains = published?.InternalDomains ?? [];
        AgentSendCheck? sendCheck = SendCheckStatus(state, installedAny);
        long applied = published?.Version ?? 0;
        state.CorrectionsTotal += corrections;
        state.Save(stateDirectory);
        if (reached)
        {
            TryReport(new AgentReport(state.AgentId, applied, statuses, state.CorrectionsTotal,
                refusal is not null ? "publications de la console refusées"
                : corrections > 0 ? corrections + " correction(s) : signature remise en place" : "à jour")
            {
                AgentVersion = AgentVersionInfo.Current,
                StrictMode = state.HideOtherSignatures,
                SendCheck = sendCheck,
                Refusal = refusal,
            });
        }

        if (reached && refusal is null)
        {
            lastRefusal = null;
        }

        return new CycleReport(reached, applied, statuses, corrections)
        {
            Refusal = refusal,
            DayChoices = dayChoices,
            NextChange = published is null ? null : NextChange(state, accounts, published),
        };
    }

    /// <summary>
    /// Signatures au choix pour aujourd'hui, compte par compte (« Aujourd'hui je travaille pour… ») : lecture seule, sans
    /// contacter la console. Vide si aucun compte n'a plusieurs signatures possibles.
    /// </summary>
    public IReadOnlyList<DayChoice> ChoicesForToday()
    {
        AgentState state = AgentState.Load(stateDirectory);
        PublishedSignatures? published = host.OfficeVersion is null ? null : LoadPublished(state);
        if (published is null)
        {
            return [];
        }

        var choices = new List<DayChoice>();
        foreach (string account in host.AccountAddresses())
        {
            string address = state.Mappings.GetValueOrDefault(account) ?? account;
            choices.AddRange(DayChoicesFor(account, address, Resolve(state, published, address), published));
        }

        return choices;
    }

    /// <summary>
    /// « Aujourd'hui je travaille pour… » : la personne choisit la signature de la journée pour un de ses comptes
    /// (<paramref name="variantId"/> parmi ses signatures au choix), ou revient à la signature automatique (<c>null</c>).
    /// Appliqué tout de suite (vérification locale, sans contacter la console) ; oublié le lendemain.
    /// </summary>
    /// <param name="address">Compte Outlook, ou adresse de l'annuaire qui lui est associée.</param>
    /// <returns>Résultat de la vérification locale, ou <c>null</c> si le choix est refusé (compte ou signature inconnus).</returns>
    public CycleReport? ChooseForToday(string address, string? variantId)
    {
        ArgumentNullException.ThrowIfNull(address);
        AgentState state = AgentState.Load(stateDirectory);
        PublishedSignatures? published = host.OfficeVersion is null ? null : LoadPublished(state);
        if (published is null)
        {
            return null;
        }

        string? target = host.AccountAddresses()
            .Where(a => SameAddress(a, address) || SameAddress(state.Mappings.GetValueOrDefault(a), address))
            .Select(a => state.Mappings.GetValueOrDefault(a) ?? a)
            .FirstOrDefault();
        if (target is null)
        {
            log("Signature du jour : « " + address + " » n'est pas un compte de cet Outlook, choix ignoré.");
            return null;
        }

        PublishedSignatures.Variant? variant = published.VariantById(variantId);
        if (variantId is not null && (variant is null || !published.AlternativesFor(target).Contains(variantId, StringComparer.Ordinal)))
        {
            log("Signature du jour : cette signature n'est pas proposée pour " + target + ", choix ignoré.");
            return null;
        }

        DateOnly today = Today();
        state.TodayChoices ??= [];
        state.TodayChoices.RemoveAll(c => c.Date != today || SameAddress(c.Address, target));
        if (variant is not null)
        {
            state.TodayChoices.Add(new TodayChoice(today, target, variant.Id));
            log("Aujourd'hui, " + target + " signe avec « " + variant.DisplayName + " » (choix de la personne, jusqu'à minuit).");
        }
        else
        {
            log("Aujourd'hui, " + target + " reprend la signature automatique (selon le jour).");
        }

        state.Save(stateDirectory);
        return RunCycle(contactConsole: false);
    }

    /// <summary>Jour du PC (fuseau horaire de l'horloge).</summary>
    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone).DateTime);

    /// <summary>Le choix de la signature du jour ne vaut que pour la journée : un choix d'un autre jour est oublié.</summary>
    private void ForgetOtherDays(AgentState state)
    {
        state.TodayChoices ??= [];
        DateOnly today = Today();
        if (state.TodayChoices.RemoveAll(c => c.Date != today) > 0)
        {
            log("Nouvelle journée : la signature choisie à la main est oubliée, retour à la signature prévue par les règles.");
        }
    }

    /// <summary>Minuit suivant à l'heure du PC, ou la prochaine période programmée d'un compte si elle arrive avant.</summary>
    private DateTimeOffset NextChange(AgentState state, IReadOnlyList<string> accounts, PublishedSignatures published)
    {
        DateTimeOffset now = clock.GetUtcNow();
        TimeZoneInfo zone = clock.LocalTimeZone;
        DateTime midnight = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1);
        if (zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddHours(1); // passage à l'heure d'été à minuit
        }

        DateTimeOffset next = new(midnight, zone.GetUtcOffset(midnight));
        foreach (string account in accounts)
        {
            if (published.NextBoundary(state.Mappings.GetValueOrDefault(account) ?? account, now) is { } boundary && boundary < next)
            {
                next = boundary;
            }
        }

        return next;
    }

    /// <summary>Signature d'une adresse aujourd'hui : affectation, signature automatique, signature retenue, choix de la personne.</summary>
    private sealed record Resolved(
        PublishedSignatures.Assignment? Assignment,
        PublishedSignatures.Variant? Automatic,
        PublishedSignatures.Variant? Effective,
        string? ChosenId,
        IReadOnlyList<string> Alternatives);

    /// <summary>
    /// Signature retenue pour une adresse maintenant : celle choisie par la personne pour aujourd'hui si elle fait partie
    /// de ses signatures au choix, sinon la signature automatique (période du jour, sinon affectation de base).
    /// </summary>
    private Resolved Resolve(AgentState state, PublishedSignatures published, string address)
    {
        PublishedSignatures.Assignment? assignment = published.Find(address, clock.GetUtcNow(), clock.LocalTimeZone);
        PublishedSignatures.Variant? automatic = assignment is null || assignment.Action == "NoSignature" ? null : published.VariantFor(assignment);
        IReadOnlyList<string> alternatives = assignment is null ? [] : published.AlternativesFor(address);
        DateOnly today = Today();
        TodayChoice? choice = (state.TodayChoices ?? []).LastOrDefault(c =>
            c.Date == today && SameAddress(c.Address, address) && alternatives.Contains(c.VariantId, StringComparer.Ordinal));
        PublishedSignatures.Variant? chosen = published.VariantById(choice?.VariantId);
        return new Resolved(assignment, automatic, chosen ?? automatic, chosen?.Id, alternatives);
    }

    private static IEnumerable<DayChoice> DayChoicesFor(string account, string address, Resolved resolved, PublishedSignatures published) =>
        resolved.Alternatives
            .Select(id => published.VariantById(id))
            .OfType<PublishedSignatures.Variant>()
            .Select(v => new DayChoice(account, address, v.Id, v.DisplayName, v.Id == resolved.Automatic?.Id, v.Id == resolved.ChosenId, v.Id == resolved.Effective?.Id));

    private static bool SameAddress(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Se présente seulement à la console (comptes Outlook actuels de ce PC), sans rien installer, sans compte rendu et sans
    /// invitation : avant d'ouvrir la fenêtre « Mes coordonnées », pour que la console sache quels comptes y montrer. L'état
    /// de l'agent n'est pas réécrit (l'agent en arrière-plan reste seul à le tenir à jour).
    /// </summary>
    /// <returns>La réponse de la console (comptes à inviter compris).</returns>
    /// <exception cref="HttpRequestException">Console injoignable, ou poste non autorisé (code 401).</exception>
    public AgentConfiguration CheckInOnly()
    {
        string agentId = AgentCredentials.EnsureAgentId(stateDirectory);
        IReadOnlyList<string> accounts = host.OfficeVersion is null ? [] : host.AccountAddresses();
        var checkIn = new AgentCheckIn(agentId, Environment.MachineName, Environment.UserName, host.OfficeVersion, accounts, store.ReadActiveVersion() ?? 0)
        {
            AgentVersion = AgentVersionInfo.Current,
        };
        AgentConfiguration config = server.CheckIn(checkIn);
        return ProveWindowsUser(config) ? server.CheckIn(checkIn) : config;
    }

    /// <summary>
    /// Comptes vérifiés (console partagée) : prouve la session Windows à la console au premier cycle, puis toutes les
    /// <see cref="IdentityRefresh"/> (une heure après un échec). Vrai si la session vient d'être reconnue (la console sert
    /// alors d'autres comptes : se représenter aussitôt).
    /// </summary>
    private bool ProveWindowsUser(AgentConfiguration config)
    {
        if (!config.VerifyWindowsUser || server is not IAgentIdentityServer identity || clock.GetUtcNow() < nextIdentityProof)
        {
            return false;
        }

        AgentIdentityResponse? proof = identity.VerifyWindowsUser();
        nextIdentityProof = clock.GetUtcNow() + (proof is null ? TimeSpan.FromHours(1) : IdentityRefresh);
        bool newlyVerified = proof is { Verified: true } && !windowsUserVerified;
        windowsUserVerified = proof is { Verified: true };
        if (proof is { Verified: false, Message: { } message } && !identityMessageLogged)
        {
            identityMessageLogged = true;
            log(message);
        }

        return newlyVerified;
    }

    /// <summary>
    /// Invitation à compléter ses coordonnées, fournie par l'hôte Windows (ouvre la fenêtre « Mes coordonnées »). Appelée
    /// quand la console signale des comptes de ce PC dont la fiche est absente ou incomplète et qui n'ont jamais été invités,
    /// avec ces comptes ; vrai si la fenêtre a été ouverte : les comptes sont alors notés et ne seront plus réinvités.
    /// Absente (tests, <c>--une-fois</c>, diagnostic) : aucune invitation.
    /// </summary>
    public Func<IReadOnlyList<string>, bool>? DetailsInvitation { get; set; }

    /// <summary>Retire les signatures installées par l'agent et rétablit les réglages d'origine d'Outlook.</summary>
    public void Uninstall()
    {
        AgentState state = AgentState.Load(stateDirectory);
        foreach (InstalledSignature installed in state.Installed)
        {
            // Garde-fou : seules les signatures créées par l'agent sont retirées, jamais celles de la personne.
            if (!IsOurs(installed.Name))
            {
                log("Signature « " + installed.Name + " » conservée : elle n'a pas été créée par l'agent.");
                continue;
            }

            installer.Remove(installed.Name);
            log("Signature retirée : " + installed.Name);
        }

        RestoreHidden(state);
        RestoreDefaults(state);
        if (Directory.Exists(stateDirectory))
        {
            Directory.Delete(stateDirectory, recursive: true);
        }

        log("Agent désinstallé : les réglages d'Outlook d'origine sont rétablis.");
    }

    /// <summary>Vrai quand le contrôle à l'envoi doit être actif (mode strict et signature officielle en place).</summary>
    public bool SendCheckEnabled { get; private set; }

    /// <summary>
    /// Vrai quand l'hôte doit suivre les envois dans Outlook : signature de l'agent en place. Avec ou sans mode strict, un
    /// message envoyé au nom d'une boîte partagée (« De ») prend la signature de cette boîte (<see cref="ForSender"/>) ; le
    /// contrôle de la signature elle-même reste réservé au mode strict (<see cref="SendCheckEnabled"/>).
    /// </summary>
    public bool SendGuardWanted { get; private set; }

    /// <summary>
    /// Vrai quand la dernière publication prévoit une signature propre aux messages internes (pour au moins une adresse) :
    /// l'hôte regarde alors les destinataires de chaque message à l'envoi (<see cref="ForMessage"/>).
    /// </summary>
    public bool InternalSignaturesPublished { get; private set; }

    /// <summary>
    /// Vrai quand un compte Outlook de ce PC a une signature propre aux messages internes (sinon, pour un message envoyé par
    /// le compte lui-même, les destinataires ne sont même pas lus).
    /// </summary>
    public bool InternalSignaturesForAccounts { get; private set; }

    /// <summary>Domaines internes de la dernière publication (minuscules) : voir <see cref="MessageAudience"/>.</summary>
    public IReadOnlyList<string> InternalDomains { get; private set; } = [];

    /// <summary>
    /// Console dont la clé de signature a changé (réinstallée, données effacées) : peut-elle être reconnue ? En mode poste,
    /// oui si c'est bien la console de ce PC et de cet utilisateur (<see cref="AgentLayout.IsLocalConsole"/>). Null (console
    /// partagée) : jamais ; ses publications sont refusées par sécurité et le poste le signale (écran « Postes »).
    /// </summary>
    public Func<AgentBootstrap, bool>? TrustNewConsole { get; set; }

    /// <summary>
    /// Contrôle à l'envoi du poste (fourni par l'hôte Windows) : appelé à chaque cycle avec <see cref="SendCheckEnabled"/>,
    /// il active ou retire le contrôle et rend son état, transmis à la console dans le compte rendu. Absent : état inconnu.
    /// </summary>
    public Func<bool, AgentSendCheck>? SendCheckProbe { get; set; }

    private AgentSendCheck? SendCheckStatus(AgentState state, bool installedAny)
    {
        AgentSendCheck? probed;
        try
        {
            probed = SendCheckProbe?.Invoke(SendCheckEnabled);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Le contrôle à l'envoi ne doit jamais arrêter l'agent : la signature reste installée et surveillée.
            Notice("Contrôle à l'envoi indisponible (" + ex.GetType().Name + ") : la signature reste installée et surveillée.");
            probed = new AgentSendCheck(AgentSendCheckState.Unavailable, "erreur inattendue en rejoignant Outlook (" + ex.GetType().Name + ")");
        }

        if (!state.HideOtherSignatures)
        {
            return new AgentSendCheck(AgentSendCheckState.Inactive, "mode strict non demandé");
        }

        if (!installedAny)
        {
            return new AgentSendCheck(AgentSendCheckState.Inactive, "aucune signature officielle en place sur ce poste : rien à contrôler");
        }

        return probed;
    }

    /// <summary>
    /// Contrôle d'un message au moment où l'utilisateur clique sur « Envoyer » (mode strict) : la signature officielle de
    /// l'expéditeur est remise si elle a été effacée ou remplacée par une autre. Lecture seule de l'état ; ne contacte pas
    /// la console ; rapide (Outlook attend la réponse). <c>null</c> : rien à faire (mode strict inactif, règle « aucune
    /// signature », expéditeur inconnu, publication indisponible).
    /// </summary>
    /// <param name="sender">Adresse du compte d'envoi (null : premier compte d'Outlook).</param>
    /// <param name="kind">
    /// Message interne (tous les destinataires internes) : la signature attendue est celle des messages internes, si
    /// l'adresse en a une ; elle seule est correcte (la signature habituelle n'y est jamais remise). Message externe : la
    /// signature habituelle (ou une signature au choix du jour) ; une signature des messages internes y est remplacée.
    /// </param>
    public OutgoingCheck? CheckOutgoing(string? sender, string body, bool html, AudienceKind kind = AudienceKind.External)
    {
        ArgumentNullException.ThrowIfNull(body);
        AgentState state = AgentState.Load(stateDirectory);
        if (!state.HideOtherSignatures || state.PublicKey is null || store.ReadActiveVersion() is null)
        {
            return null;
        }

        IReadOnlyList<string> accounts = host.AccountAddresses();
        string? account = !string.IsNullOrWhiteSpace(sender) ? sender.Trim() : accounts.Count > 0 ? accounts[0] : null;
        if (account is null || !store.LoadActive(Policy(state), out string? directory).IsValid || directory is null)
        {
            return null;
        }

        // Signature du jour (jours de la semaine, choix de la personne, type de message) : même règle que l'installation.
        string address = state.Mappings.GetValueOrDefault(account) ?? account;
        PublishedSignatures published = PublishedSignatures.Load(directory);
        (bool known, PublishedSignatures.Variant? expected, IReadOnlyList<string> accepted) = Expected(state, published, address, kind);
        if (!known || expected is null)
        {
            return null;
        }

        SigMgr.Gateway.GatewayPolicy policy = SigMgr.Gateway.GatewayPolicy.Load(directory, SigMgr.Gateway.GatewayPolicy.KeepAssetReferences);

        // Toute signature au choix de la personne pour aujourd'hui (Insérer > Signature) est correcte : jamais remplacée.
        foreach (string id in accepted)
        {
            if (SigMgr.Gateway.SignatureApplier.CheckOutgoing(body, html, policy.Variant(id), replacePersonal: false).Outcome == SigMgr.Gateway.ApplyOutcome.AlreadyValid)
            {
                return new OutgoingCheck(SigMgr.Gateway.ApplyOutcome.AlreadyValid, null, new Dictionary<string, string>(StringComparer.Ordinal));
            }
        }

        (SigMgr.Gateway.ApplyOutcome outcome, string? newBody) = SigMgr.Gateway.SignatureApplier.CheckOutgoing(body, html, policy.Variant(expected.Id), replacePersonal: true);
        return new OutgoingCheck(outcome, newBody, html && newBody is not null ? ImagesIn(newBody, directory) : new Dictionary<string, string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// Signature attendue pour une adresse et un type de message, et signatures acceptées comme correctes : message
    /// interne avec une signature propre aux messages internes → celle-ci seule (ou aucune : règle « aucune signature ») ;
    /// sinon la signature du jour et les signatures au choix. <c>Known</c> faux : adresse absente de la publication.
    /// </summary>
    private (bool Known, PublishedSignatures.Variant? Expected, IReadOnlyList<string> Accepted) Expected(AgentState state, PublishedSignatures published, string address, AudienceKind kind)
    {
        Resolved resolved = Resolve(state, published, address);
        if (resolved.Assignment is null)
        {
            return (false, null, []);
        }

        if (kind == AudienceKind.Internal && InternalVariant(published, address) is (true, var internalVariant))
        {
            return (true, internalVariant, internalVariant is null ? [] : [internalVariant.Id]);
        }

        return resolved.Effective is null
            ? (true, null, [])
            : (true, resolved.Effective, [.. resolved.Alternatives.Prepend(resolved.Effective.Id).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Signature des messages internes d'une adresse maintenant (périodes et jours de la semaine compris ; le choix du jour
    /// ne s'y applique pas) : <c>Has</c> faux si l'adresse n'en a pas ; <c>Variant</c> null pour « aucune signature ».
    /// </summary>
    private (bool Has, PublishedSignatures.Variant? Variant) InternalVariant(PublishedSignatures published, string address)
    {
        PublishedSignatures.Assignment? rule = published.FindInternal(address, clock.GetUtcNow(), clock.LocalTimeZone);
        return rule is null ? (false, null) : (true, rule.Action == "NoSignature" ? null : published.VariantFor(rule));
    }

    /// <summary>
    /// Message envoyé au nom d'une autre adresse que le compte Outlook (boîte partagée choisie dans « De », même compte) :
    /// la signature du compte qu'Outlook y a mise est remplacée par celle de cette adresse (ou retirée si sa règle est
    /// « aucune signature » ; ajoutée si aucune de nos signatures n'est trouvée) — voir <see cref="SignatureSwap"/>. Avec ou
    /// sans mode strict. Lecture seule de l'état, sans contacter la console. <c>null</c> : rien à faire (même adresse,
    /// adresse inconnue de la publication, publication indisponible) — le message part tel quel.
    /// </summary>
    /// <param name="account">Adresse du compte d'envoi (null : premier compte d'Outlook).</param>
    /// <param name="sender">Adresse d'envoi réelle (« De »).</param>
    public SenderSwap? ForSender(string? account, string sender, string body, bool html)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return ForMessage(account, sender, body, html, AudienceKind.External);
    }

    /// <summary>
    /// Signature d'un message au moment de l'envoi, avec ou sans mode strict : celle de l'adresse d'envoi réelle (boîte
    /// partagée choisie dans « De ») et du type de message — tous les destinataires internes : signature des messages
    /// internes de cette adresse ; un destinataire extérieur : signature habituelle (une signature des messages internes
    /// restée dans le message est remplacée). Notre signature qu'Outlook a mise dans le message est remplacée, retirée
    /// (« aucune signature ») ou, à défaut, la bonne est ajoutée — voir <see cref="SignatureSwap"/>. Lecture seule de
    /// l'état, sans contacter la console. <c>null</c> : rien à faire (même adresse et pas de signature propre aux messages
    /// internes, adresse inconnue de la publication, publication indisponible) — le message part tel quel.
    /// </summary>
    /// <param name="account">Adresse du compte d'envoi (null : premier compte d'Outlook).</param>
    /// <param name="sender">Adresse d'envoi réelle (« De ») ; null : le compte lui-même.</param>
    /// <param name="kind">Message interne (tous les destinataires internes) ou externe.</param>
    public SenderSwap? ForMessage(string? account, string? sender, string body, bool html, AudienceKind kind)
    {
        ArgumentNullException.ThrowIfNull(body);
        AgentState state = AgentState.Load(stateDirectory);
        if (state.PublicKey is null || store.ReadActiveVersion() is null || !store.LoadActive(Policy(state), out string? directory).IsValid || directory is null)
        {
            return null;
        }

        IReadOnlyList<string> accounts = string.IsNullOrWhiteSpace(account) ? host.AccountAddresses() : [];
        string? from = !string.IsNullOrWhiteSpace(account) ? account.Trim() : accounts.Count > 0 ? accounts[0] : null;
        string fromAddress = from is null ? string.Empty : state.Mappings.GetValueOrDefault(from) ?? from;
        string senderAddress = string.IsNullOrWhiteSpace(sender) ? fromAddress : state.Mappings.GetValueOrDefault(sender.Trim()) ?? sender.Trim();
        bool sameSender = string.IsNullOrWhiteSpace(sender) || SameAddress(from, sender) || SameAddress(fromAddress, senderAddress);
        PublishedSignatures published = PublishedSignatures.Load(directory);
        if (senderAddress.Length == 0 || (sameSender && !published.HasInternal(senderAddress)))
        {
            return null; // même signature quel que soit le message : Outlook a déjà mis la bonne
        }

        (bool known, PublishedSignatures.Variant? wanted, IReadOnlyList<string> acceptedIds) = Expected(state, published, senderAddress, kind);
        if (!known)
        {
            return null; // adresse inconnue de la publication : message inchangé
        }

        SwapSignature? signature = wanted is null ? null : new SwapSignature(wanted.Id, wanted.Html, wanted.Text);
        List<PublishedSignatures.Variant> correct = [.. acceptedIds.Select(published.VariantById).OfType<PublishedSignatures.Variant>()];

        // Nos signatures qu'Outlook a pu mettre dans le message : toutes celles du compte d'envoi et de l'adresse d'envoi
        // (habituelle, du jour, au choix, messages internes) et les fichiers installés par l'agent sur ce PC — jamais une
        // signature correcte pour ce message (la voulue, ou une signature au choix du jour insérée à la main).
        HashSet<string> ids = [.. published.VariantIdsOf(fromAddress).Concat(published.VariantIdsOf(senderAddress))
            .Where(id => id != wanted?.Id && !acceptedIds.Contains(id, StringComparer.Ordinal))];
        // Fichier installé d'une signature correcte : même texte ; pour un complément, la signature personnelle puis lui.
        List<PublishedSignatures.Variant> good = [.. correct.Concat(wanted is null ? [] : [wanted])];
        List<string> goodTexts = [.. good.Select(v => CanonicalText(v.Text)).Where(t => t.Length > 0)];
        List<string> goodComplements = [.. good.Where(v => v.IsComplement).Select(v => CanonicalText(v.Text)).Where(t => t.Length > 0)];
        List<string> texts = [.. ids.Select(id => published.VariantById(id)?.Text).OfType<string>()
            .Concat(state.Installed.Select(i => InstalledText(i.Name)).OfType<string>())
            .Where(t => CanonicalText(t) is { Length: > 0 } canonical
                && !goodTexts.Contains(canonical) && !goodComplements.Any(c => canonical.EndsWith(" " + c, StringComparison.Ordinal)))];

        SwapResult result = SignatureSwap.Apply(body, html, signature, ids, texts, [.. correct.Select(v => new SwapSignature(v.Id, v.Html, v.Text))]);
        if (sameSender && result.Outcome == SwapOutcome.Inserted)
        {
            // Envoi par le compte lui-même sans aucune de nos signatures (effacée par la personne) : seul le mode strict la remet.
            result = new SwapResult(SwapOutcome.Unchanged, null);
        }
        return new SenderSwap(result.Outcome, result.Body, html && result.Body is not null ? ImagesIn(result.Body, directory) : new Dictionary<string, string>(StringComparer.Ordinal), senderAddress);
    }

    /// <summary>Texte visible d'une signature, sans le séparateur « -- » ni les différences d'espaces.</summary>
    private static string CanonicalText(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimStart('\n');
        return SigMgr.Signature.Core.Fingerprinting.SignatureFingerprint.CanonicalizeText(
            normalized.StartsWith("-- \n", StringComparison.Ordinal) ? normalized[4..] : normalized);
    }

    /// <summary>Texte d'une signature installée par l'agent (fichier .txt tel qu'Outlook l'insère), ou <c>null</c>.</summary>
    private string? InstalledText(string name)
    {
        string path = Path.Combine(host.SignaturesDirectory, name + ".txt");
        try
        {
            return IsOurs(name) && File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Images du paquet utilisées par un corps de message (références « asset: ») : nom → fichier, à joindre.</summary>
    private static Dictionary<string, string> ImagesIn(string body, string directory)
    {
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in SigMgr.Signature.Core.Assets.SignatureAssets.Find(body))
        {
            string path = Path.Combine(directory, SigMgr.Signature.Core.Assets.SignatureAssets.PackageDirectory, name);
            if (File.Exists(path))
            {
                images[name] = path;
            }
        }

        return images;
    }

    /// <summary>Message d'état affiché une seule fois tant que la situation ne change pas.</summary>
    private void Notice(string message)
    {
        if (message != lastNotice)
        {
            lastNotice = message;
            log(message);
        }
    }

    /// <summary>Dossier où sont mises de côté les autres signatures en mode strict (hors du dossier de l'agent : jamais effacé).</summary>
    public string HiddenSignaturesRoot =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(host.SignaturesDirectory).TrimEnd(Path.DirectorySeparatorChar))!, "Signatures masquées (Signature Manager)");

    /// <summary>
    /// Mode strict : les autres signatures de l'utilisateur sont retirées de la liste d'Outlook (mises de côté) pour qu'il ne
    /// puisse pas en choisir une autre ; seulement si une signature officielle est en place. Sans mode strict, elles reviennent.
    /// </summary>
    /// <param name="keep">Signature personnelle sous laquelle un complément est ajouté : jamais masquée.</param>
    private void ApplyStrictMode(AgentState state, bool installedAny, string? keep = null)
    {
        if (state.HideOtherSignatures && installedAny)
        {
            foreach (string name in installer.OtherSignatures().Where(n => !string.Equals(n, keep, StringComparison.OrdinalIgnoreCase)))
            {
                // Toujours un dossier neuf (une signature recréée sous le même nom ne se mélange pas à l'ancienne),
                // noté avant de déplacer : même un déplacement interrompu sera restauré.
                string target = Path.Combine(HiddenSignaturesRoot, name);
                for (int n = 2; Directory.Exists(target); n++)
                {
                    target = Path.Combine(HiddenSignaturesRoot, name + " (" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
                }

                state.HiddenSignatures.Add(target);
                try
                {
                    installer.MoveSignatureTo(name, target);

                    log("Mode strict : signature « " + name + " » masquée dans Outlook (mise de côté, pas effacée : " + target + ").");
                }
                catch (IOException ex)
                {
                    log("Mode strict : signature « " + name + " » pas encore masquée (" + ex.Message + ") — nouvel essai au prochain passage.");
                }
            }
        }
        else if (!state.HideOtherSignatures && state.HiddenSignatures.Count > 0)
        {
            RestoreHidden(state);
        }
    }

    private void RestoreHidden(AgentState state)
    {
        foreach (string folder in state.HiddenSignatures.ToList())
        {
            try
            {
                int left = installer.RestoreFrom(folder);
                if (left == 0)
                {
                    if (Directory.Exists(folder))
                    {
                        Directory.Delete(folder, recursive: false);
                    }

                    state.HiddenSignatures.Remove(folder);
                    log("Signature « " + Path.GetFileName(folder) + " » remise dans Outlook.");
                }
                else
                {
                    log("Signature « " + Path.GetFileName(folder) + " » : une signature du même nom existe déjà dans Outlook ; ses fichiers restent dans " + folder + ".");
                }
            }
            catch (IOException ex)
            {
                log("Signature « " + Path.GetFileName(folder) + " » pas encore remise (" + ex.Message + ") — nouvel essai au prochain passage.");
            }
        }

        if (state.HiddenSignatures.Count == 0 && Directory.Exists(HiddenSignaturesRoot) && !Directory.EnumerateFileSystemEntries(HiddenSignaturesRoot).Any())
        {
            Directory.Delete(HiddenSignaturesRoot);
        }
    }

    private bool Synchronize(AgentState state, IReadOnlyList<string> accounts)
    {
        try
        {
            if (state.PublicKey is null)
            {
                AgentBootstrap bootstrap = server.Bootstrap();
                state.InstallationId = bootstrap.InstallationId;
                state.PublicKey = bootstrap.PublicKey;
                state.Save(stateDirectory);
                log("Console reconnue : l'agent n'acceptera que les signatures publiées par cette console (clé " + bootstrap.PublicKey.KeyId + ").");
            }

            long active = store.ReadActiveVersion() ?? 0;
            var checkIn = new AgentCheckIn(state.AgentId, Environment.MachineName, Environment.UserName, host.OfficeVersion, accounts, active)
            {
                AgentVersion = AgentVersionInfo.Current,
            };
            AgentConfiguration config = server.CheckIn(checkIn);
            if (ProveWindowsUser(config))
            {
                config = server.CheckIn(checkIn); // session reconnue : comptes et périmètre du paquet à jour dès ce cycle
            }
            if (!consoleWasReached)
            {
                log("Console de nouveau jointe.");
            }

            consoleWasReached = true;
            state.Mappings = new Dictionary<string, string>(config.Mappings, StringComparer.OrdinalIgnoreCase);
            state.HideOtherSignatures = config.HideOtherSignatures;
            InviteForDetails(state, accounts, config.CompleteDetails);
            if (config.InstallationId is { Length: > 0 } installation && state.InstallationId is not null
                && !string.Equals(installation, state.InstallationId, StringComparison.Ordinal))
            {
                // Console réinstallée sans sa sauvegarde (ou données effacées) : ses publications seraient refusées.
                if (!AdoptNewConsole(state))
                {
                    return true;
                }

                active = 0;
            }

            if (config.LatestVersion > active)
            {
                PackageVerificationResult result = Install(state, server.DownloadPackage(config.LatestVersion));
                if (IsForeign(result) && AdoptNewConsole(state))
                {
                    // Console plus ancienne (sans identifiant d'installation dans sa réponse) : même reconnaissance, au refus.
                    result = Install(state, server.DownloadPackage(config.LatestVersion));
                }

                if (IsForeign(result) && refusal is null)
                {
                    Refuse("publication refusée (" + result.Reason + " : " + result.Detail + ") : la précédente reste appliquée.");
                }
            }
            else if (config.PackageScope is { Length: > 0 } scope && active > 0 && config.LatestVersion == active
                && !string.Equals(scope, lastScopeRequested, StringComparison.Ordinal))
            {
                if (string.Equals(scope, ActiveScope(state), StringComparison.Ordinal))
                {
                    lastScopeRequested = scope; // déjà le bon paquet : plus de vérification à chaque cycle
                    return true;
                }

                // Console partagée : les comptes de ce poste (ou leurs fiches) ont changé depuis le paquet installé, ou le
                // paquet installé est une publication complète d'une version antérieure : paquet de ce poste, même version.
                // Un seul essai par périmètre, sauf échec passager (coupure : exception ; dossier verrouillé : IoError),
                // retenté au cycle suivant.
                if (Install(state, server.DownloadPackage(active), replaceActive: true).Reason != PackageRejectionReason.IoError)
                {
                    lastScopeRequested = scope;
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Threading.Tasks.TaskCanceledException or IOException or JsonException or InvalidDataException)
        {
            // Une seule fois par coupure : la fenêtre de l'agent ne se remplit pas pendant que la console est fermée.
            if (consoleWasReached)
            {
                log("Console injoignable (" + ex.GetType().Name + ") : la dernière publication reçue reste appliquée.");
            }

            consoleWasReached = false;
            return false;
        }
    }

    /// <summary>
    /// Ouvre une fois la fenêtre « Mes coordonnées » pour les comptes de ce PC que la console invite à compléter leur fiche
    /// et qui n'ont pas encore été invités (voir <see cref="DetailsInvitation"/>).
    /// </summary>
    private void InviteForDetails(AgentState state, IReadOnlyList<string> accounts, IReadOnlyList<string>? toInvite)
    {
        if (DetailsInvitation is null || toInvite is null || toInvite.Count == 0)
        {
            return;
        }

        state.DetailsInvited ??= [];
        List<string> fresh = [.. toInvite
            .Where(a => !string.IsNullOrWhiteSpace(a) && accounts.Contains(a, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(a => !state.DetailsInvited.Contains(a, StringComparer.OrdinalIgnoreCase))];
        if (fresh.Count == 0)
        {
            return;
        }

        bool opened;
        try
        {
            opened = DetailsInvitation(fresh);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // L'invitation ne doit jamais gêner l'agent : nouvel essai au prochain passage.
            Notice("Fenêtre « Mes coordonnées » impossible à ouvrir (" + ex.GetType().Name + ") : nouvel essai au prochain passage.");
            opened = false;
        }

        if (opened)
        {
            state.DetailsInvited.AddRange(fresh);
            state.Save(stateDirectory);
            log("Fenêtre « Mes coordonnées » ouverte pour inviter à compléter la fiche de " + string.Join(", ", fresh) + ".");
        }
    }

    /// <summary>
    /// La console ne signe plus avec la clé épinglée (réinstallée, données effacées). Si <see cref="TrustNewConsole"/>
    /// l'accepte (mode poste, console de ce PC), sa nouvelle clé est reconnue et les anciennes publications sont oubliées (la
    /// nouvelle console recommence à la publication n° 1) ; sinon, refus signalé. Faux : rien de changé.
    /// </summary>
    private bool AdoptNewConsole(AgentState state)
    {
        AgentBootstrap bootstrap = server.Bootstrap();
        if (string.Equals(bootstrap.InstallationId, state.InstallationId, StringComparison.Ordinal) && bootstrap.PublicKey == state.PublicKey)
        {
            return false; // même console : le refus a une autre cause (paquet altéré…), déjà indiqué
        }

        if (TrustNewConsole?.Invoke(bootstrap) != true)
        {
            Refuse("la console n'est plus celle qui a installé ce poste (réinstallée sans restaurer sa sauvegarde ?) : par sécurité, "
                + "ses publications sont refusées et la signature précédente reste en place. Réinstallez l'agent sur ce poste avec la "
                + "commande affichée dans la console (Comptes et sécurité → Installer l'agent sur les postes).");
            return false;
        }

        try
        {
            string old = Path.Combine(stateDirectory, "store");
            string trash = Path.Combine(stateDirectory, "store-ancienne-console-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(old))
            {
                Directory.Move(old, trash);
                Directory.Delete(trash, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Refuse("nouvelle console détectée sur ce PC, mais les anciennes publications n'ont pas pu être effacées (" + ex.Message + ") : nouvel essai au prochain passage.");
            return false;
        }

        store = new PackageStore(Path.Combine(stateDirectory, "store"));
        state.InstallationId = bootstrap.InstallationId;
        state.PublicKey = bootstrap.PublicKey;
        state.Save(stateDirectory);
        log("Nouvelle console détectée sur ce PC (réinstallée ou données effacées) : l'agent la reconnaît (clé " + bootstrap.PublicKey.KeyId
            + ") et applique désormais ses publications.");
        return true;
    }

    /// <summary>Paquet signé par une autre console (clé ou installation inconnue).</summary>
    private static bool IsForeign(PackageVerificationResult result) =>
        result.Reason is PackageRejectionReason.UnknownKey or PackageRejectionReason.WrongInstallation;

    /// <summary>Refus de publication : signalé à la console à chaque passage, écrit dans le journal une fois.</summary>
    private void Refuse(string reason)
    {
        refusal = reason;
        if (reason != lastRefusal)
        {
            lastRefusal = reason;
            log("Publications refusées : " + reason);
        }
    }

    /// <summary>Empreinte du périmètre du paquet actif (fichier <c>data/scope.json</c>), <c>null</c> pour une publication complète.</summary>
    private string? ActiveScope(AgentState state)
    {
        if (state.PublicKey is null || !store.LoadActive(Policy(state), out string? directory).IsValid || directory is null)
        {
            return null;
        }

        string path = Path.Combine(directory, "data", "scope.json");
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllBytes(path))?["scope"]?.GetValue<string>() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private PackageVerificationResult Install(AgentState state, byte[] archive, bool replaceActive = false)
    {
        string staging = store.CreateStagingDirectory();
        using (var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries.Where(e => e.Name.Length > 0))
            {
                string target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                if (!target.StartsWith(Path.GetFullPath(staging) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("chemin hors du paquet : " + entry.FullName);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }

        PackageVerificationResult result = replaceActive ? store.ReplaceActive(staging, Policy(state)) : store.Activate(staging, Policy(state));
        if (result.IsValid)
        {
            if (store.LoadActive(Policy(state), out string? installed).IsValid && installed is not null
                && File.Exists(Path.Combine(installed, "data", "scope.json")))
            {
                // Paquet limité à ce poste : aucune autre publication (complète) n'est gardée sur le disque.
                store.PurgeInactive();
            }

            log(replaceActive
                ? "Publication n° " + result.Manifest!.Version + " : paquet de ce poste mis à jour (comptes ou fiches modifiés)."
                : "Publication n° " + result.Manifest!.Version + " reçue et vérifiée.");
        }
        else if (!IsForeign(result))
        {
            // Clé ou installation inconnue : traité par AdoptNewConsole (reconnaissance en mode poste, sinon refus expliqué).
            Refuse("publication refusée (" + result.Reason + " : " + result.Detail + ") : la précédente reste appliquée.");
        }

        return result;
    }

    private PublishedSignatures? LoadPublished(AgentState state)
    {
        if (state.PublicKey is null || store.ReadActiveVersion() is null)
        {
            return null;
        }

        PackageVerificationResult result = store.LoadActive(Policy(state), out string? directory);
        if (!result.IsValid || directory is null)
        {
            log("Publication installée invalide (" + result.Reason + ") : rien n'est appliqué.");
            return null;
        }

        return PublishedSignatures.Load(directory);
    }

    private int Apply(AgentState state, IReadOnlyList<string> accounts, PublishedSignatures published, List<AgentAccountStatus> ordered, List<DayChoice> dayChoices)
    {
        // États rangés dans l'ordre des comptes d'Outlook (compte par défaut en premier).
        var statuses = new List<AgentAccountStatus>();
        var wanted = new List<(string Account, string Address, PublishedSignatures.Variant Variant)>();
        var alternatives = new List<PublishedSignatures.Variant>();
        foreach (string account in accounts)
        {
            string address = state.Mappings.GetValueOrDefault(account) ?? account;
            Resolved resolved = Resolve(state, published, address);
            if (resolved.Assignment is null)
            {
                statuses.Add(new AgentAccountStatus(account, null, null, AgentAccountState.Unknown, "adresse absente de la publication : associez ce compte à une personne dans la console (écran Postes)"));
            }
            else if (resolved.Effective is null)
            {
                statuses.Add(new AgentAccountStatus(account, address, null, AgentAccountState.NoSignature, "règle « aucune signature »"));
            }
            else
            {
                wanted.Add((account, address, resolved.Effective));
            }

            List<DayChoice> offered = [.. DayChoicesFor(account, address, resolved, published)];
            dayChoices.AddRange(offered);
            alternatives.AddRange(offered.Select(o => published.VariantById(o.VariantId)!).Where(v => alternatives.All(a => a.Id != v.Id)));
        }

        bool several = wanted.Select(w => w.Variant.Id).Distinct(StringComparer.Ordinal).Count() > 1;
        int corrections = 0;
        var keep = new List<InstalledSignature>();
        personalInUse = null;
        foreach (var group in wanted.GroupBy(w => SignatureInstaller.NameFor(w.Account, several)))
        {
            var (_, address, variant) = group.First();
            Content content = ContentFor(state, published, variant, group.Key);
            switch (Put(state, group.Key, content, keep))
            {
                case Placed.Corrected:
                    corrections++;
                    break;
                case Placed.Installed:
                    log("Signature « " + group.Key + " » installée (" + address + ")" + (variant.IsComplement ? " : " + content.Detail : string.Empty) + ".");
                    break;
            }

            DayChoice? chosen = dayChoices.FirstOrDefault(c => c.IsChosen && group.Any(g => g.Account == c.Account));
            foreach (var item in group)
            {
                statuses.Add(new AgentAccountStatus(item.Account, item.Address, group.Key, AgentAccountState.Installed,
                    content.Detail + (chosen is null ? string.Empty : " ; « " + chosen.Name + " » choisie pour aujourd'hui")));
            }
        }

        // Signatures au choix : aussi installées dans Outlook (« Signature Manager - Pôle Culture ») pour être choisies à la
        // main (Insérer > Signature) ; jamais par défaut ; retirées quand elles ne sont plus proposées.
        var used = new HashSet<string>(keep.Select(k => k.Name), StringComparer.OrdinalIgnoreCase);
        foreach (PublishedSignatures.Variant variant in alternatives)
        {
            string baseName = SignatureInstaller.AlternativeName(variant.DisplayName);
            string name = baseName;
            for (int n = 2; used.Contains(name); n++)
            {
                name = baseName + " (" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            }

            used.Add(name);
            switch (Put(state, name, ContentFor(state, published, variant, name), keep))
            {
                case Placed.Corrected:
                    corrections++;
                    break;
                case Placed.Installed:
                    log("Signature « " + name + " » installée : au choix dans Outlook (Insérer > Signature).");
                    break;
            }
        }

        // Signature des messages internes : mise par l'agent à l'envoi quand tous les destinataires sont internes ; aussi
        // installée dans Outlook (« Signature Manager (messages internes) ») pour être choisie à la main ; jamais par défaut.
        foreach ((InternalSignatureInfo info, PublishedSignatures.Variant? variant) in InternalSignatures(state, accounts, published))
        {
            if (variant is null || info.SignatureName is not { } name || !used.Add(name))
            {
                continue; // « aucune signature » pour les messages internes, ou déjà installée pour un autre compte
            }

            switch (Put(state, name, ContentFor(state, published, variant, name), keep))
            {
                case Placed.Corrected:
                    corrections++;
                    break;
                case Placed.Installed:
                    log("Signature « " + name + " » installée : mise à l'envoi quand tous les destinataires sont internes (aussi au choix dans Outlook).");
                    break;
            }
        }

        foreach (InstalledSignature obsolete in state.Installed.Where(i => keep.All(k => k.Name != i.Name)))
        {
            installer.Remove(obsolete.Name);
            log("Signature « " + obsolete.Name + " » retirée (plus attribuée).");
        }

        state.Installed = keep;
        ordered.AddRange(accounts.Select(a => statuses.First(s => s.Account == a)));
        corrections += ApplyDefaults(state, ordered);
        return corrections;
    }

    /// <summary>
    /// Signature des messages internes de chaque compte qui en a une : nom dans Outlook (« Signature Manager (messages
    /// internes) », avec l'adresse si plusieurs comptes en ont de différentes ; <c>null</c> pour « aucune signature »).
    /// </summary>
    private List<(InternalSignatureInfo Info, PublishedSignatures.Variant? Variant)> InternalSignatures(AgentState state, IReadOnlyList<string> accounts, PublishedSignatures published)
    {
        var found = new List<(string Account, string Address, PublishedSignatures.Variant? Variant)>();
        foreach (string account in accounts)
        {
            string address = state.Mappings.GetValueOrDefault(account) ?? account;
            if (InternalVariant(published, address) is (true, var variant))
            {
                found.Add((account, address, variant));
            }
        }

        bool several = found.Select(f => f.Variant?.Id).OfType<string>().Distinct(StringComparer.Ordinal).Count() > 1;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new List<(InternalSignatureInfo, PublishedSignatures.Variant?)>();
        foreach ((string account, string address, PublishedSignatures.Variant? variant) in found)
        {
            string? name = null;
            if (variant is not null && !names.TryGetValue(variant.Id, out name))
            {
                name = SignatureInstaller.InternalName(several ? account : null);
                names[variant.Id] = name;
            }

            result.Add((new InternalSignatureInfo(account, address, name, variant?.DisplayName), variant));
        }

        return result;
    }

    /// <summary>
    /// Messages internes, pour le diagnostic : domaines internes publiés et signature des messages internes de chaque
    /// compte qui en a une. Lecture seule, sans contacter la console.
    /// </summary>
    public InternalOverview DescribeInternal()
    {
        AgentState state = AgentState.Load(stateDirectory);
        PublishedSignatures? published = host.OfficeVersion is null ? null : LoadPublished(state);
        return published is null
            ? new InternalOverview([], [])
            : new InternalOverview(published.InternalDomains, [.. InternalSignatures(state, host.AccountAddresses(), published).Select(i => i.Info)]);
    }

    private enum Placed
    {
        Unchanged,
        Installed,
        Corrected,
    }

    /// <summary>
    /// Installe la signature si elle a changé, sinon remet ses fichiers s'ils ont été modifiés sur le poste (correction) ;
    /// l'ajoute à <paramref name="keep"/>.
    /// </summary>
    private Placed Put(AgentState state, string name, Content content, List<InstalledSignature> keep)
    {
        InstalledSignature expected = SignatureInstaller.Expected(name, content.Html, content.Text, content.Images);
        InstalledSignature? previous = state.Installed.FirstOrDefault(i => i.Name == name);
        keep.Add(expected);
        if (previous != expected)
        {
            installer.Install(name, content.Html, content.Text, content.Images);
            return Placed.Installed;
        }

        if (installer.Enforce(expected, content.Html, content.Text, content.Images))
        {
            log("Signature « " + name + " » modifiée sur le poste : remise en place.");
            return Placed.Corrected;
        }

        return Placed.Unchanged;
    }

    private sealed record Content(string Html, string Text, IReadOnlyDictionary<string, byte[]> Images, string Detail);

    /// <summary>
    /// Contenu à installer : la signature publiée, ou, pour un complément, la signature personnelle de l'utilisateur
    /// (intacte, sauf les images à retirer qu'on y reconnaît) suivie du complément.
    /// </summary>
    private Content ContentFor(AgentState state, PublishedSignatures published, PublishedSignatures.Variant variant, string name)
    {
        IReadOnlyDictionary<string, byte[]> images = published.ImagesFor(variant);
        if (!variant.IsComplement)
        {
            return new Content(variant.Html, variant.Text, images, "signature installée");
        }

        PersonalSignature? personal = ReadPersonal(state);
        if (personal is null)
        {
            return new Content(variant.Html, variant.Text, images, "complément installé seul : aucune signature personnelle trouvée dans Outlook");
        }

        personalInUse = personal.Name;
        PersonalSignature.Composition composed = personal.Compose(name, variant.Html, variant.Text, published.RemovedImagesFor(variant), variant.RemoveAllImages == true);
        var all = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach ((string file, byte[] bytes) in images.Concat(composed.CopiedFiles))
        {
            all[file] = bytes;
        }

        return new Content(composed.Html, composed.Text, all,
            "complément ajouté sous la signature « " + personal.Name + " »" + (composed.RemovedImages > 0 ? " (" + composed.RemovedImages + " ancienne(s) image(s) retirée(s))" : string.Empty));
    }

    /// <summary>
    /// Signature personnelle de l'utilisateur : celle qu'il avait choisie par défaut avant l'agent (retenue), sinon sa
    /// première signature. Si le mode strict l'avait mise de côté, elle est remise dans Outlook (il doit pouvoir la modifier).
    /// </summary>
    private PersonalSignature? ReadPersonal(AgentState state)
    {
        string? name = state.PersonalSignature;
        if (name is null || !Exists(name))
        {
            string? previous = state.DefaultsSaved ? state.PreviousNewSignature : host.GetMailSetting(NewSignatureSetting);
            name = previous is not null && !previous.StartsWith(SignatureInstaller.BaseName, StringComparison.OrdinalIgnoreCase) && Exists(previous)
                ? previous
                : installer.OtherSignatures().FirstOrDefault(n => File.Exists(Path.Combine(host.SignaturesDirectory, n + ".htm")));
            state.PersonalSignature = name;
        }

        if (name is null)
        {
            return null;
        }

        if (!File.Exists(Path.Combine(host.SignaturesDirectory, name + ".htm")))
        {
            foreach (string folder in state.HiddenSignatures.Where(f => File.Exists(Path.Combine(f, name + ".htm"))).ToList())
            {
                try
                {
                    if (installer.RestoreFrom(folder) == 0)
                    {
                        state.HiddenSignatures.Remove(folder);
                        if (Directory.Exists(folder))
                        {
                            Directory.Delete(folder, recursive: false);
                        }
                    }

                    log("Signature personnelle « " + name + " » remise dans Outlook : le complément s'ajoute dessous.");
                }
                catch (IOException ex)
                {
                    log("Signature personnelle « " + name + " » pas encore remise (" + ex.Message + ").");
                }
            }
        }

        return PersonalSignature.Read(host.SignaturesDirectory, name);

        bool Exists(string candidate) =>
            File.Exists(Path.Combine(host.SignaturesDirectory, candidate + ".htm"))
            || state.HiddenSignatures.Any(f => File.Exists(Path.Combine(f, candidate + ".htm")));
    }

    /// <summary>Signature par défaut (nouveaux messages, réponses) : posée, surveillée, restaurée si plus nécessaire.</summary>
    /// <param name="statuses">État de chaque compte d'Outlook, dans l'ordre d'Outlook (compte par défaut en premier).</param>
    private int ApplyDefaults(AgentState state, IReadOnlyList<AgentAccountStatus> statuses)
    {
        string? name = statuses.Select(s => s.SignatureName).FirstOrDefault(n => n is not null);
        if (name is null)
        {
            RestoreDefaults(state);
            return 0;
        }

        IReadOnlyList<AccountSignatureChoice> outlookAccounts = host.AccountSignatureChoices();
        if (!state.DefaultsSaved)
        {
            // Réglages d'avant l'agent : jamais une signature de l'agent restée d'une installation précédente.
            state.PreviousNewSignature = NotOurs(host.GetMailSetting(NewSignatureSetting));
            state.PreviousReplySignature = NotOurs(host.GetMailSetting(ReplySignatureSetting));
            state.PreviousAccountSignatures = [.. outlookAccounts];
            state.DefaultsSaved = true;
        }
        else
        {
            // Compte ajouté depuis (boîte partagée) : son réglage d'avant est noté avant que l'agent n'y écrive ; s'il
            // désigne déjà une signature de l'agent, la signature personnelle lui sera rendue (comme avant).
            state.PreviousAccountSignatures ??= [];
            state.PreviousAccountSignatures.AddRange(outlookAccounts.Where(c =>
                !IsOurs(c.NewSignature) && !IsOurs(c.ReplySignature)
                && !state.PreviousAccountSignatures.Any(p => string.Equals(p.AccountKey, c.AccountKey, StringComparison.OrdinalIgnoreCase))));
        }

        // Plusieurs comptes concernés (boîte partagée ajoutée comme compte séparé) et chacun retrouvé dans Outlook : chaque
        // compte reçoit sa propre signature par défaut (changer « De » change la signature). Sinon, réglage commun.
        List<AgentAccountStatus> assigned = [.. statuses.Where(s => s.Status is AgentAccountState.Installed or AgentAccountState.NoSignature)];
        bool perAccount = assigned.Count > 1
            && assigned.Where(s => s.Status == AgentAccountState.Installed).All(s => outlookAccounts.Any(c => SameAddress(c.Address, s.Account)));
        return perAccount ? ApplyAccountDefaults(state, statuses, outlookAccounts) : ApplyCommonDefault(state, name);
    }

    /// <summary>
    /// Une signature par défaut par compte Outlook (nouveaux messages et réponses) : celle de l'agent pour ce compte. Le
    /// réglage commun à tous les comptes est retiré s'il vient de l'agent (il imposerait la même signature partout) ; il
    /// est rétabli comme avant à la désinstallation. Un compte sans signature de l'agent ne garde jamais la sienne.
    /// </summary>
    private int ApplyAccountDefaults(AgentState state, IReadOnlyList<AgentAccountStatus> statuses, IReadOnlyList<AccountSignatureChoice> outlookAccounts)
    {
        foreach (string setting in new[] { NewSignatureSetting, ReplySignatureSetting })
        {
            if (IsOurs(host.GetMailSetting(setting)))
            {
                host.DeleteMailSetting(setting);
                log("Plusieurs comptes Outlook : chaque compte reçoit sa propre signature par défaut (réglage commun " + setting + " retiré).");
            }
        }

        state.DefaultSignatureName = null;
        Dictionary<string, string>? applied = state.AccountDefaults;
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? personal = null;
        bool personalRead = false;
        int corrections = 0;
        foreach (AccountSignatureChoice account in outlookAccounts)
        {
            AgentAccountStatus? status = statuses.FirstOrDefault(s => SameAddress(s.Account, account.Address));
            string? target = status?.Status == AgentAccountState.Installed ? status.SignatureName : null;
            if (target is null)
            {
                // Règle « aucune signature », adresse inconnue ou compte sans adresse : jamais une signature de l'agent.
                if (IsOurs(account.NewSignature) || IsOurs(account.ReplySignature))
                {
                    if (!personalRead)
                    {
                        personal = PersonalForRestore(state);
                        personalRead = true;
                    }

                    RestoreAccountChoice(state, account, personal);
                }

                continue;
            }

            bool ours = applied is not null && applied.TryGetValue(account.AccountKey, out string? before) && before == target;
            foreach ((string valueName, string? value) in new[] { (AccountSignatureChoice.NewValue, account.NewSignature), (AccountSignatureChoice.ReplyValue, account.ReplySignature) })
            {
                if (!string.Equals(value, target, StringComparison.Ordinal))
                {
                    host.SetAccountSignatureChoice(account.AccountKey, valueName, target);
                    if (ours)
                    {
                        corrections++;
                        log("Signature par défaut du compte " + account.Address + " modifiée sur le poste : remise en place.");
                    }
                }
            }

            if (!ours)
            {
                log("Compte Outlook " + account.Address + " : signature par défaut « " + target + " » (nouveaux messages et réponses).");
            }

            current[account.AccountKey] = target;
        }

        state.AccountDefaults = current;
        return corrections;
    }

    /// <summary>Un seul compte concerné : signature par défaut commune (réglage d'Outlook valable pour tous les comptes).</summary>
    private int ApplyCommonDefault(AgentState state, string name)
    {
        state.AccountDefaults = null;
        int corrections = 0;
        foreach (string setting in new[] { NewSignatureSetting, ReplySignatureSetting })
        {
            if (!string.Equals(host.GetMailSetting(setting), name, StringComparison.Ordinal))
            {
                host.SetMailSetting(setting, name);
                if (state.DefaultSignatureName == name)
                {
                    corrections++;
                    log("Signature par défaut modifiée sur le poste (" + setting + ") : remise en place.");
                }
            }
        }

        state.DefaultSignatureName = name;
        return corrections;
    }

    private void RestoreDefaults(AgentState state)
    {
        if (state.DefaultsSaved)
        {
            Restore(NewSignatureSetting, NotOurs(state.PreviousNewSignature));
            Restore(ReplySignatureSetting, NotOurs(state.PreviousReplySignature));
        }
        else
        {
            // Agent déjà retiré, ou réglages d'avant perdus : un réglage qui désigne encore une signature de l'agent
            // (supprimée) est effacé, sans jamais toucher au choix de la personne.
            foreach (string setting in new[] { NewSignatureSetting, ReplySignatureSetting })
            {
                if (IsOurs(host.GetMailSetting(setting)))
                {
                    host.DeleteMailSetting(setting);
                }
            }
        }

        RestoreAccountChoices(state);
        state.DefaultsSaved = false;
        state.DefaultSignatureName = null;
        state.AccountDefaults = null;

        void Restore(string setting, string? previous)
        {
            if (previous is null)
            {
                host.DeleteMailSetting(setting);
            }
            else
            {
                host.SetMailSetting(setting, previous);
            }
        }
    }

    /// <summary>
    /// Chaque compte Outlook retrouve la signature par défaut qu'il avait avant l'agent : Outlook y avait recopié la
    /// signature de l'agent, retirée maintenant. À défaut de réglage noté, la signature personnelle (celle d'avant, celle
    /// que l'agent complétait, ou la seule autre signature du poste). Un choix qui ne désigne pas une signature de l'agent
    /// n'est jamais modifié.
    /// </summary>
    private void RestoreAccountChoices(AgentState state)
    {
        string? personal = PersonalForRestore(state);
        foreach (AccountSignatureChoice now in host.AccountSignatureChoices())
        {
            RestoreAccountChoice(state, now, personal);
        }
    }

    /// <summary>Signature personnelle rendue aux comptes dont le réglage d'avant l'agent n'a pas été noté.</summary>
    private string? PersonalForRestore(AgentState state) =>
        Existing(state.PreviousNewSignature) ?? Existing(state.PersonalSignature) ?? SoleOtherSignature();

    /// <summary>Un compte Outlook dont le choix désigne une signature de l'agent retrouve son réglage d'avant l'agent.</summary>
    private void RestoreAccountChoice(AgentState state, AccountSignatureChoice now, string? personal)
    {
        AccountSignatureChoice? before = state.PreviousAccountSignatures?.FirstOrDefault(c => string.Equals(c.AccountKey, now.AccountKey, StringComparison.OrdinalIgnoreCase));
        Fix(AccountSignatureChoice.NewValue, now.NewSignature, before is null ? personal : Existing(before.NewSignature));
        Fix(AccountSignatureChoice.ReplyValue, now.ReplySignature, before is null ? Existing(state.PreviousReplySignature) : Existing(before.ReplySignature));

        void Fix(string valueName, string? current, string? target)
        {
            if (!IsOurs(current))
            {
                return;
            }

            host.SetAccountSignatureChoice(now.AccountKey, valueName, target);
            log("Compte Outlook" + (now.Address is null ? string.Empty : " " + now.Address) + " : "
                + (valueName == AccountSignatureChoice.NewValue ? "nouveaux messages" : "réponses") + " → "
                + (target is null ? "aucune signature (comme avant l'agent)" : "« " + target + " »") + ".");
        }
    }

    /// <summary>Signature de la personne (pas de l'agent) encore présente dans Outlook, ou <c>null</c>.</summary>
    private string? Existing(string? name) =>
        name is not null && !IsOurs(name) && SafeName(name) && File.Exists(Path.Combine(host.SignaturesDirectory, name + ".htm")) ? name : null;

    /// <summary>La seule signature du poste qui n'est pas de l'agent, s'il n'y en a qu'une.</summary>
    private string? SoleOtherSignature()
    {
        if (!Directory.Exists(host.SignaturesDirectory))
        {
            return null;
        }

        List<string> others = [.. Directory.GetFiles(host.SignaturesDirectory, "*.htm").Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(n => !IsOurs(n))];
        return others.Count == 1 ? others[0] : null;
    }

    private static bool SafeName(string name) => name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>Signature installée par l'agent (« Signature Manager… »).</summary>
    public static bool IsOurs(string? name) => name is not null && name.StartsWith(SignatureInstaller.BaseName, StringComparison.OrdinalIgnoreCase);

    private static string? NotOurs(string? name) => IsOurs(name) ? null : name;

    private void TryReport(AgentReport report)
    {
        try
        {
            server.Report(report);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Threading.Tasks.TaskCanceledException or JsonException)
        {
            log("Compte rendu non transmis à la console (" + ex.GetType().Name + ").");
        }
    }

    private static PackagePolicy Policy(AgentState state) =>
        new(state.InstallationId!, [new TrustedKey(state.PublicKey!.KeyId, Convert.FromBase64String(state.PublicKey.X), Convert.FromBase64String(state.PublicKey.Y))]);
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Agent;

/// <summary>Résultat d'un cycle, pour l'affichage et les tests.</summary>
public sealed record CycleReport(bool ConsoleReached, long AppliedVersion, IReadOnlyList<AgentAccountStatus> Accounts, int Corrections)
{
    /// <summary>Publications de la console refusées à ce passage (raison en français simple), sinon null.</summary>
    public string? Refusal { get; init; }
}

/// <summary>Résultat du contrôle d'un message au moment de l'envoi : nouveau corps et images à joindre (nom → fichier).</summary>
public sealed record OutgoingCheck(SigMgr.Gateway.ApplyOutcome Outcome, string? NewBody, IReadOnlyDictionary<string, string> Images);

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
        IReadOnlyList<string> accounts = host.OfficeVersion is null ? [] : host.AccountAddresses();
        refusal = null;
        bool reached = contactConsole && Synchronize(state, accounts);

        var statuses = new List<AgentAccountStatus>();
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
                corrections = Apply(state, accounts, published, statuses);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Signalé à la console (écran « Postes ») ; nouvel essai au prochain passage.
                log("Erreur pendant l'installation de la signature (" + ex.GetType().Name + ") : " + ex.Message + " — nouvel essai au prochain passage.");
                statuses.Clear();
                statuses.AddRange(accounts.Select(a => new AgentAccountStatus(a, null, null, AgentAccountState.Error,
                    "installation impossible (" + ex.GetType().Name + ") : " + ex.Message)));
            }
        }

        bool installedAny = statuses.Any(s => s.Status == AgentAccountState.Installed);
        ApplyStrictMode(state, installedAny, personalInUse);
        SendCheckEnabled = state.HideOtherSignatures && installedAny;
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

        return new CycleReport(reached, applied, statuses, corrections) { Refusal = refusal };
    }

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
        return server.CheckIn(new AgentCheckIn(agentId, Environment.MachineName, Environment.UserName, host.OfficeVersion, accounts, store.ReadActiveVersion() ?? 0)
        {
            AgentVersion = AgentVersionInfo.Current,
        });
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
    public OutgoingCheck? CheckOutgoing(string? sender, string body, bool html)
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

        string address = state.Mappings.GetValueOrDefault(account) ?? account;
        SigMgr.Gateway.GatewayPolicy policy = SigMgr.Gateway.GatewayPolicy.Load(directory, SigMgr.Gateway.GatewayPolicy.KeepAssetReferences);
        SigMgr.Gateway.GatewayAssignment? assignment = policy.Find(address, clock.GetUtcNow());
        if (assignment is null || assignment.Action != SigMgr.Gateway.GatewayAction.ApplyTemplate || assignment.VariantId is null)
        {
            return null;
        }

        (SigMgr.Gateway.ApplyOutcome outcome, string? newBody) = SigMgr.Gateway.SignatureApplier.CheckOutgoing(body, html, policy.Variant(assignment.VariantId), replacePersonal: true);
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        if (newBody is not null && html)
        {
            foreach (string name in SigMgr.Signature.Core.Assets.SignatureAssets.Find(newBody))
            {
                string path = Path.Combine(directory, SigMgr.Signature.Core.Assets.SignatureAssets.PackageDirectory, name);
                if (File.Exists(path))
                {
                    images[name] = path;
                }
            }
        }

        return new OutgoingCheck(outcome, newBody, images);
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
            AgentConfiguration config = server.CheckIn(new AgentCheckIn(state.AgentId, Environment.MachineName, Environment.UserName, host.OfficeVersion, accounts, active)
            {
                AgentVersion = AgentVersionInfo.Current,
            });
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

    private PackageVerificationResult Install(AgentState state, byte[] archive)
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

        PackageVerificationResult result = store.Activate(staging, Policy(state));
        if (result.IsValid)
        {
            log("Publication n° " + result.Manifest!.Version + " reçue et vérifiée.");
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

    private int Apply(AgentState state, IReadOnlyList<string> accounts, PublishedSignatures published, List<AgentAccountStatus> ordered)
    {
        // États rangés dans l'ordre des comptes d'Outlook (compte par défaut en premier).
        var statuses = new List<AgentAccountStatus>();
        var wanted = new List<(string Account, string Address, PublishedSignatures.Variant Variant)>();
        foreach (string account in accounts)
        {
            string address = state.Mappings.GetValueOrDefault(account) ?? account;
            PublishedSignatures.Assignment? assignment = published.Find(address, clock.GetUtcNow());
            PublishedSignatures.Variant? variant = assignment is null ? null : published.VariantFor(assignment);
            if (assignment is null)
            {
                statuses.Add(new AgentAccountStatus(account, null, null, AgentAccountState.Unknown, "adresse absente de la publication : associez ce compte à une personne dans la console (écran Postes)"));
            }
            else if (variant is null || assignment.Action == "NoSignature")
            {
                statuses.Add(new AgentAccountStatus(account, address, null, AgentAccountState.NoSignature, "règle « aucune signature »"));
            }
            else
            {
                wanted.Add((account, address, variant));
            }
        }

        bool several = wanted.Select(w => w.Variant.Id).Distinct(StringComparer.Ordinal).Count() > 1;
        int corrections = 0;
        var keep = new List<InstalledSignature>();
        personalInUse = null;
        foreach (var group in wanted.GroupBy(w => SignatureInstaller.NameFor(w.Account, several)))
        {
            var (_, address, variant) = group.First();
            Content content = ContentFor(state, published, variant, group.Key);
            InstalledSignature expected = SignatureInstaller.Expected(group.Key, content.Html, content.Text, content.Images);
            InstalledSignature? previous = state.Installed.FirstOrDefault(i => i.Name == group.Key);
            if (previous == expected)
            {
                if (installer.Enforce(expected, content.Html, content.Text, content.Images))
                {
                    corrections++;
                    log("Signature « " + group.Key + " » modifiée sur le poste : remise en place.");
                }
            }
            else
            {
                installer.Install(group.Key, content.Html, content.Text, content.Images);
                log("Signature « " + group.Key + " » installée (" + address + ")" + (variant.IsComplement ? " : " + content.Detail : string.Empty) + ".");
            }

            keep.Add(expected);
            foreach (var item in group)
            {
                statuses.Add(new AgentAccountStatus(item.Account, item.Address, group.Key, AgentAccountState.Installed, content.Detail));
            }
        }

        foreach (InstalledSignature obsolete in state.Installed.Where(i => keep.All(k => k.Name != i.Name)))
        {
            installer.Remove(obsolete.Name);
            log("Signature « " + obsolete.Name + " » retirée (plus attribuée).");
        }

        state.Installed = keep;
        ordered.AddRange(accounts.Select(a => statuses.First(s => s.Account == a)));
        string? defaultName = accounts.Select(a => statuses.First(s => s.Account == a).SignatureName).FirstOrDefault(n => n is not null);
        corrections += ApplyDefaults(state, defaultName);
        return corrections;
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
    private int ApplyDefaults(AgentState state, string? name)
    {
        if (name is null)
        {
            RestoreDefaults(state);
            return 0;
        }

        if (!state.DefaultsSaved)
        {
            // Réglages d'avant l'agent : jamais une signature de l'agent restée d'une installation précédente.
            state.PreviousNewSignature = NotOurs(host.GetMailSetting(NewSignatureSetting));
            state.PreviousReplySignature = NotOurs(host.GetMailSetting(ReplySignatureSetting));
            state.PreviousAccountSignatures = [.. host.AccountSignatureChoices()];
            state.DefaultsSaved = true;
        }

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
        string? personal = Existing(state.PreviousNewSignature) ?? Existing(state.PersonalSignature) ?? SoleOtherSignature();
        foreach (AccountSignatureChoice now in host.AccountSignatureChoices())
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
                log("Compte Outlook : " + (valueName == AccountSignatureChoice.NewValue ? "nouveaux messages" : "réponses") + " → "
                    + (target is null ? "aucune signature (comme avant l'agent)" : "« " + target + " »") + ".");
            }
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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport.ActiveDirectory;

/// <summary>Résultat du bouton « Tester la connexion ».</summary>
public sealed record AdTestResult(bool Ok, string Message, int Users, int Groups, IReadOnlyList<string> Sample, IReadOnlyList<DirectoryWarning> Warnings, long DurationMs);

/// <summary>Aperçu d'une synchronisation : changements prévus et jeton pour les valider.</summary>
public sealed record AdPreview(string? Token, DirectoryChangeSet? Changes, AdSyncReport Report);

/// <summary>Synchronisation Active Directory : test, aperçu, application automatique planifiée.</summary>
public static class AdSyncService
{
    /// <summary>Teste la connexion et la lecture avec des réglages (éventuellement pas encore enregistrés).</summary>
    public static async Task<AdTestResult> TestAsync(WorkspaceStore store, AdSettings settings, string? password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        var watch = Stopwatch.StartNew();
        try
        {
            using ILdapDirectory ldap = await Task.Run(() => store.LdapFactory(settings, password), cancellationToken).ConfigureAwait(false);
            AdReadResult read = await AdDirectoryReader.ReadAsync(ldap, settings, cancellationToken).ConfigureAwait(false);
            string[] sample = [.. read.People.Take(3).Select(p => p.DisplayName + " — " + p.Email)];
            string message = "Connexion réussie : " + read.People.Count + " personne(s) à synchroniser, " + read.Groups + " groupe(s)";
            if (read.SkippedDisabled > 0)
            {
                message += ", " + read.SkippedDisabled + " compte(s) désactivé(s) ignoré(s)";
            }

            if (read.SkippedNotInGroup > 0)
            {
                message += ", " + read.SkippedNotInGroup + " hors du groupe choisi";
            }

            return new AdTestResult(true, message + ".", read.People.Count, read.Groups, sample, [.. read.Warnings.Take(50)], watch.ElapsedMilliseconds);
        }
        catch (AdSyncException ex)
        {
            return new AdTestResult(false, ex.Message, 0, 0, [], [], watch.ElapsedMilliseconds);
        }
    }

    /// <summary>
    /// Lit l'annuaire avec les réglages enregistrés et calcule les changements, sans rien appliquer.
    /// </summary>
    public static async Task<AdPreview> PreviewAsync(WorkspaceStore store, string trigger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var watch = Stopwatch.StartNew();
        var report = new AdSyncReport { AtUtc = DateTimeOffset.UtcNow, Trigger = trigger };
        AdSettings settings = store.GetAdSettings();
        if (!settings.Enabled)
        {
            report.Outcome = "erreur";
            report.Message = "La synchronisation Active Directory n'est pas activée.";
            return new AdPreview(null, null, report);
        }

        try
        {
            string? password = settings.Auth == LdapAuth.Account ? store.LoadAdPassword() : null;
            string hashBefore = store.DirectoryHash();
            AdReadResult read;
            using (ILdapDirectory ldap = await Task.Run(() => store.LdapFactory(settings, password), cancellationToken).ConfigureAwait(false))
            {
                read = await AdDirectoryReader.ReadAsync(ldap, settings, cancellationToken).ConfigureAwait(false);
            }

            DirectoryChangeSet changes = DirectoryMerge.FromActiveDirectory(store.GetDirectory(), read.People, DateTimeOffset.UtcNow);
            changes.Warnings.InsertRange(0, read.Warnings);
            report.Added = changes.Added;
            report.Updated = changes.Updated;
            report.Disabled = changes.Disabled;
            report.Warnings = changes.Warnings.Count;
            report.DurationMs = watch.ElapsedMilliseconds;
            if (changes.Changes.Count == 0)
            {
                report.Outcome = "aucun changement";
                report.Message = changes.Unchanged + " personne(s) déjà à jour.";
                return new AdPreview(null, changes, report);
            }

            report.Outcome = "aperçu";
            report.Message = changes.RequiresConfirmation ? changes.ConfirmationMessage ?? string.Empty : "En attente de validation.";
            string token = store.StageChanges(changes, trigger, hashBefore);
            return new AdPreview(token, changes, report);
        }
        catch (AdSyncException ex)
        {
            report.Outcome = "erreur";
            report.Message = ex.Message;
            report.DurationMs = watch.ElapsedMilliseconds;
            return new AdPreview(null, null, report);
        }
    }

    /// <summary>
    /// Synchronisation planifiée : appliquée d'office sauf changement massif (alors laissée en attente, avec un message).
    /// </summary>
    public static async Task<AdSyncReport> RunScheduledAsync(WorkspaceStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        await store.AdSyncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string hash = store.DirectoryHash();
            AdPreview preview = await PreviewAsync(store, "planifiée", cancellationToken).ConfigureAwait(false);
            AdSyncReport report = preview.Report;
            if (preview.Changes is { } changes && preview.Token is not null)
            {
                if (changes.RequiresConfirmation)
                {
                    report.Outcome = "non appliquée";
                    report.Message = (changes.ConfirmationMessage ?? string.Empty) + " Ouvrez Annuaire → Active Directory pour vérifier et valider.";
                }
                else if (await store.ApplyIfUnchangedAsync(changes, hash).ConfigureAwait(false))
                {
                    report.Outcome = "appliquée";
                    report.Message = "Synchronisation automatique appliquée.";
                }
                else
                {
                    report.Outcome = "non appliquée";
                    report.Message = "Annuaire modifié pendant la synchronisation : nouvel essai au prochain passage.";
                }
            }

            store.AddAdReport(report);
            return report;
        }
        finally
        {
            store.AdSyncGate.Release();
        }
    }

    /// <summary>Synchronisation due ? (intervalle écoulé depuis la dernière tentative planifiée ou manuelle).</summary>
    public static bool IsDue(AdSettings settings, IReadOnlyList<AdSyncReport> history, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(history);
        if (!settings.Enabled || settings.SyncIntervalHours <= 0)
        {
            return false;
        }

        AdSyncReport? last = history.FirstOrDefault(h => h.Trigger == "planifiée" || h.Outcome == "appliquée");
        return last is null || now - last.AtUtc >= TimeSpan.FromHours(settings.SyncIntervalHours);
    }

    /// <summary>
    /// Démarre la synchronisation planifiée (vérification chaque minute) avec l'application, et l'arrête avec elle.
    /// </summary>
    public static void StartScheduler(IServiceProvider services, WorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(store);
        if (services.GetService(typeof(IHostApplicationLifetime)) is not IHostApplicationLifetime lifetime)
        {
            return;
        }

        ILogger? logger = (services.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger("SigMgr.ActiveDirectory");
        lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => LoopAsync(store, logger, lifetime.ApplicationStopping)));
    }

    private static async Task LoopAsync(WorkspaceStore store, ILogger? logger, CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
            {
                try
                {
                    if (IsDue(store.GetAdSettings(), store.GetAdHistory(), DateTimeOffset.UtcNow))
                    {
                        await RunScheduledAsync(store, stopping).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Jamais d'arrêt de la console à cause de l'annuaire ; le message ne contient aucun secret.
                    if (logger is not null)
                    {
                        LogFailure(logger, ex.GetType().Name, null);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // arrêt de l'application
        }
    }

    private static readonly Action<ILogger, string, Exception?> LogFailure =
        LoggerMessage.Define<string>(LogLevel.Warning, new EventId(4101, "AdSyncFailure"), "Synchronisation Active Directory planifiée en échec ({Error}).");
}

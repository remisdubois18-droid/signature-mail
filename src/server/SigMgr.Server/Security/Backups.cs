using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.Security;

public sealed record BackupInfo(string Name, DateTimeOffset CreatedUtc, long Size, bool Automatic);

/// <summary>
/// Sauvegardes de l'espace de travail (mode serveur) : automatique chaque jour (les 14 dernières sont gardées, réglable),
/// à la demande, et restauration (<c>SignatureManager.exe --restaurer fichier.zip</c>).
/// </summary>
public sealed class BackupManager : IDisposable
{
    public const string AutomaticPrefix = "sauvegarde-auto-";
    public const string ManualPrefix = "sauvegarde-";
    private const long MaxRestoreBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxRestoreEntries = 200_000;

    private readonly string directory;
    private readonly WorkspaceStore store;
    private readonly int kept;
    private readonly SemaphoreSlim gate = new(1, 1);

    public BackupManager(string directory, WorkspaceStore store, int kept)
    {
        this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.kept = Math.Max(1, kept);
    }

    public string Directory => directory;

    public void Dispose() => gate.Dispose();

    /// <summary>Crée une sauvegarde dans le dossier des sauvegardes ; supprime les sauvegardes automatiques les plus anciennes.</summary>
    public async Task<BackupInfo> CreateAsync(bool automatic)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string name = (automatic ? AutomaticPrefix : ManualPrefix) + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";
            string path = Path.Combine(directory, name);
            string temp = path + ".tmp";
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                await store.WriteBackupAsync(stream).ConfigureAwait(false);
            }

            File.Move(temp, path, overwrite: true);
            if (automatic)
            {
                foreach (BackupInfo old in List().Where(b => b.Automatic).Skip(kept))
                {
                    File.Delete(Path.Combine(directory, old.Name));
                }
            }

            return new BackupInfo(name, now, new FileInfo(path).Length, automatic);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Sauvegardes présentes, les plus récentes d'abord.</summary>
    public List<BackupInfo> List()
    {
        if (!System.IO.Directory.Exists(directory))
        {
            return [];
        }

        return [.. System.IO.Directory.GetFiles(directory, ManualPrefix + "*.zip")
            .Select(f => new FileInfo(f))
            .Select(f => new BackupInfo(f.Name, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero), f.Length, f.Name.StartsWith(AutomaticPrefix, StringComparison.Ordinal)))
            .OrderByDescending(b => b.Name.Length > 20 ? b.Name[^19..] : b.Name, StringComparer.Ordinal)];
    }

    /// <summary>Chemin d'une sauvegarde du dossier, ou <c>null</c> (nom inconnu ou dangereux).</summary>
    public string? Find(string name)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(['/', '\\']) >= 0 || name.Contains("..", StringComparison.Ordinal)
            || !name.StartsWith(ManualPrefix, StringComparison.Ordinal) || !name.EndsWith(".zip", StringComparison.Ordinal))
        {
            return null;
        }

        string path = Path.Combine(directory, name);
        return File.Exists(path) ? path : null;
    }

    public DateTimeOffset? LastAutomatic() => List().Where(b => b.Automatic).Select(b => (DateTimeOffset?)b.CreatedUtc).FirstOrDefault();

    /// <summary>
    /// Restaure une sauvegarde : l'archive est vérifiée (chemins, taille, présence de <c>workspace.json</c>), extraite à côté,
    /// puis les données actuelles sont mises de côté (<c>donnees-avant-restauration-…</c>, jamais effacées) et remplacées.
    /// La console doit être arrêtée pendant l'opération.
    /// </summary>
    /// <exception cref="InvalidDataException">Archive invalide ou dangereuse.</exception>
    /// <returns>Dossier où les données précédentes ont été mises de côté (ou <c>null</c> s'il n'y en avait pas).</returns>
    public static string? Restore(string archive, string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archive);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        string target = Path.GetFullPath(dataDirectory);
        string stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string staging = target + "-restauration-" + stamp;
        using (ZipArchive zip = ZipFile.OpenRead(archive))
        {
            Validate(zip);
            System.IO.Directory.CreateDirectory(staging);
            string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            foreach (ZipArchiveEntry entry in zip.Entries.Where(e => e.Name.Length > 0))
            {
                string destination = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                if (!destination.StartsWith(root, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Chemin interdit dans la sauvegarde : " + entry.FullName);
                }

                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, overwrite: false);
            }
        }

        return Swap(staging, target, stamp, System.IO.Directory.Move);
    }

    /// <summary>
    /// Bascule : les données actuelles sont mises de côté, puis la copie restaurée prend leur place. Si cette seconde étape
    /// échoue, les données actuelles sont remises en place (la console n'est jamais laissée sans dossier de données) et la
    /// copie restaurée reste dans <paramref name="staging"/>.
    /// </summary>
    internal static string? Swap(string staging, string target, string stamp, Action<string, string> move)
    {
        string? previous = null;
        if (System.IO.Directory.Exists(target))
        {
            previous = target + "-avant-restauration-" + stamp;
            move(target, previous);
        }

        try
        {
            move(staging, target);
        }
        catch (Exception ex) when (previous is not null && ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (!System.IO.Directory.Exists(target))
                {
                    move(previous, target);
                }
            }
            catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
            {
                throw new IOException("Restauration interrompue et données d'origine non remises en place : déplacez " + previous
                    + " vers " + target + " (copie restaurée : " + staging + ").", new AggregateException(ex, rollback));
            }

            throw new IOException("Restauration interrompue : les données d'origine ont été remises en place ; la copie restaurée est dans " + staging + ".", ex);
        }

        return previous;
    }

    internal static void Validate(ZipArchive zip)
    {
        if (zip.Entries.Count > MaxRestoreEntries)
        {
            throw new InvalidDataException("Sauvegarde invalide : trop de fichiers.");
        }

        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName;
            if (name.Length == 0 || name.StartsWith('/') || name.StartsWith('\\') || name.Contains(':', StringComparison.Ordinal)
                || name.Contains('\\', StringComparison.Ordinal) || name.Split('/').Any(part => part == ".."))
            {
                throw new InvalidDataException("Chemin interdit dans la sauvegarde : " + name);
            }

            total += entry.Length;
            if (total > MaxRestoreBytes)
            {
                throw new InvalidDataException("Sauvegarde invalide : contenu trop volumineux.");
            }
        }

        if (zip.GetEntry("workspace.json") is null)
        {
            throw new InvalidDataException("Ce fichier n'est pas une sauvegarde de Signature Manager (workspace.json absent).");
        }
    }
}

/// <summary>Sauvegarde automatique : vérifie chaque heure ; une sauvegarde si la dernière date de plus de 24 heures.</summary>
public sealed class DailyBackupService : BackgroundService
{
    private readonly BackupManager backups;
    private readonly WorkspaceStore store;

    public DailyBackupService(BackupManager backups, WorkspaceStore store)
    {
        this.backups = backups;
        this.store = store;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                await RunOnceAsync().ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // arrêt de la console
        }
    }

    private async Task RunOnceAsync()
    {
        try
        {
            if (backups.LastAutomatic() is not { } last || DateTimeOffset.UtcNow - last > TimeSpan.FromHours(24))
            {
                BackupInfo created = await backups.CreateAsync(automatic: true).ConfigureAwait(false);
                store.Audit("sauvegarde", "automatique", created.Name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            try
            {
                store.Audit("sauvegarde-erreur", "automatique", ex.Message);
            }
            catch (Exception audit) when (audit is IOException or UnauthorizedAccessException)
            {
                // journal indisponible (console en cours d'arrêt)
            }
        }
    }
}

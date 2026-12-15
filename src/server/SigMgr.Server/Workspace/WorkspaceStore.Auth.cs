using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SigMgr.Server.Security;

namespace SigMgr.Server.Workspace;

/// <summary>Compte administrateur de la console partagée (mode serveur).</summary>
public sealed class AdminAccount
{
    public string Id { get; set; } = string.Empty;

    public string Login { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Empreinte PBKDF2 (<see cref="PasswordHasher"/>) ; jamais renvoyée par l'API.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? LastLoginUtc { get; set; }

    public DateTimeOffset PasswordChangedAtUtc { get; set; }

    public int FailedAttempts { get; set; }

    public DateTimeOffset? LockedUntilUtc { get; set; }
}

/// <summary>Poste enrôlé : empreinte SHA-256 de son secret (le secret lui-même n'est connu que du poste).</summary>
public sealed class AgentCredential
{
    public string AgentId { get; set; } = string.Empty;

    public string SecretHash { get; set; } = string.Empty;

    public string Machine { get; set; } = string.Empty;

    public string User { get; set; } = string.Empty;

    public DateTimeOffset EnrolledAtUtc { get; set; }
}

/// <summary>Ligne du journal de sécurité (connexions, comptes, enrôlements, sauvegardes).</summary>
public sealed record SecurityEvent(DateTimeOffset AtUtc, string Kind, string Who, string Detail, string? Address);

public enum LoginResult
{
    Success,
    Invalid,
    Locked,
}

/// <summary>Comptes administrateur, enrôlement des postes, journal de sécurité et sauvegarde (mode serveur).</summary>
public sealed partial class WorkspaceStore
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);
    private const string AdminsFile = "securite/administrateurs.json";
    private const string CredentialsFile = "securite/postes-enroles.json";
    private const string EnrollmentKeyFile = "securite/cle-enrolement.protegee";
    private const string JournalFile = "securite/journal.jsonl";
    private const int MaxAdmins = 100;
    private const string KeyAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly object journalGate = new();
    private ConcurrentDictionary<string, AgentCredential>? credentialCache;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._@-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex LoginPattern();

    private string SecurityDirectory => Path.Combine(Root, "securite");

    // ---------- administrateurs ----------

    public List<AdminAccount> GetAdmins() => Read<List<AdminAccount>>(AdminsFile) ?? [];

    public bool HasAdmins => GetAdmins().Count > 0;

    /// <param name="onlyIfFirst">Vrai pour le premier compte : refusé si un administrateur existe déjà.</param>
    /// <exception cref="ArgumentException">Identifiant ou mot de passe refusé (message en français simple).</exception>
    /// <exception cref="InvalidOperationException">Premier compte déjà créé.</exception>
    public async Task<AdminAccount> CreateAdminAsync(string? login, string? displayName, string? password, bool onlyIfFirst)
    {
        login = (login ?? string.Empty).Trim();
        displayName = Clip(string.IsNullOrWhiteSpace(displayName) ? login : displayName);
        if (!LoginPattern().IsMatch(login))
        {
            throw new ArgumentException("Identifiant invalide : 2 à 64 caractères, lettres sans accents, chiffres, point, tiret, @.");
        }

        if (PasswordHasher.Problem(password, login) is { } problem)
        {
            throw new ArgumentException(problem);
        }

        string hash = PasswordHasher.Hash(password!);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AdminAccount> admins = GetAdmins();
            if (onlyIfFirst && admins.Count > 0)
            {
                throw new InvalidOperationException("Le premier compte administrateur existe déjà : connectez-vous.");
            }

            if (admins.Any(a => a.Login.Equals(login, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Cet identifiant est déjà utilisé.");
            }

            if (admins.Count >= MaxAdmins)
            {
                throw new ArgumentException("Nombre maximal d'administrateurs atteint.");
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var admin = new AdminAccount
            {
                Id = Guid.NewGuid().ToString("N"),
                Login = login,
                DisplayName = displayName,
                PasswordHash = hash,
                CreatedAtUtc = now,
                PasswordChangedAtUtc = now,
            };
            admins.Add(admin);
            WriteSecure(AdminsFile, admins);
            return admin;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Vérifie un identifiant et un mot de passe. Après <see cref="MaxFailedLogins"/> échecs, le compte est bloqué
    /// <see cref="LockDuration"/> (même avec le bon mot de passe). Le calcul coûteux est fait hors du verrou du stockage.
    /// </summary>
    public async Task<(LoginResult Result, AdminAccount? Admin)> LoginAsync(string? login, string? password, DateTimeOffset now)
    {
        login = (login ?? string.Empty).Trim();
        AdminAccount? candidate = GetAdmins().FirstOrDefault(a => a.Login.Equals(login, StringComparison.OrdinalIgnoreCase));
        bool valid = PasswordHasher.Verify(password ?? string.Empty, candidate?.PasswordHash);
        if (candidate is null)
        {
            return (LoginResult.Invalid, null);
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AdminAccount> admins = GetAdmins();
            AdminAccount? admin = admins.FirstOrDefault(a => a.Id == candidate.Id);
            if (admin is null)
            {
                return (LoginResult.Invalid, null);
            }

            if (admin.LockedUntilUtc is { } until && until > now)
            {
                return (LoginResult.Locked, admin);
            }

            if (!valid || admin.PasswordHash != candidate.PasswordHash)
            {
                admin.FailedAttempts++;
                if (admin.FailedAttempts >= MaxFailedLogins)
                {
                    admin.LockedUntilUtc = now + LockDuration;
                    admin.FailedAttempts = 0;
                    WriteSecure(AdminsFile, admins);
                    return (LoginResult.Locked, admin);
                }

                WriteSecure(AdminsFile, admins);
                return (LoginResult.Invalid, null);
            }

            admin.FailedAttempts = 0;
            admin.LockedUntilUtc = null;
            admin.LastLoginUtc = now;
            WriteSecure(AdminsFile, admins);
            return (LoginResult.Success, admin);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Nouveau mot de passe (par l'administrateur lui-même ou par un autre) ; débloque le compte.</summary>
    /// <param name="currentPassword">Mot de passe actuel exigé quand l'administrateur change le sien ; <c>null</c> sinon.</param>
    /// <returns>Faux si le compte n'existe pas ou si le mot de passe actuel est faux.</returns>
    /// <exception cref="ArgumentException">Nouveau mot de passe refusé.</exception>
    public async Task<bool> SetAdminPasswordAsync(string id, string? currentPassword, string? newPassword)
    {
        AdminAccount? existing = GetAdmins().FirstOrDefault(a => a.Id == id);
        if (existing is null)
        {
            return false;
        }

        if (PasswordHasher.Problem(newPassword, existing.Login) is { } problem)
        {
            throw new ArgumentException(problem);
        }

        if (currentPassword is not null && !PasswordHasher.Verify(currentPassword, existing.PasswordHash))
        {
            return false;
        }

        string hash = PasswordHasher.Hash(newPassword!);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AdminAccount> admins = GetAdmins();
            AdminAccount? admin = admins.FirstOrDefault(a => a.Id == id);
            if (admin is null)
            {
                return false;
            }

            admin.PasswordHash = hash;
            admin.PasswordChangedAtUtc = DateTimeOffset.UtcNow;
            admin.FailedAttempts = 0;
            admin.LockedUntilUtc = null;
            WriteSecure(AdminsFile, admins);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> UnlockAdminAsync(string id)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AdminAccount> admins = GetAdmins();
            AdminAccount? admin = admins.FirstOrDefault(a => a.Id == id);
            if (admin is null)
            {
                return false;
            }

            admin.FailedAttempts = 0;
            admin.LockedUntilUtc = null;
            WriteSecure(AdminsFile, admins);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <returns>Faux si le compte n'existe pas ou s'il s'agit du dernier administrateur.</returns>
    public async Task<bool> DeleteAdminAsync(string id)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AdminAccount> admins = GetAdmins();
            if (admins.Count <= 1 || admins.RemoveAll(a => a.Id == id) == 0)
            {
                return false;
            }

            WriteSecure(AdminsFile, admins);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    // ---------- enrôlement des postes ----------

    /// <summary>Durée de validité par défaut d'une nouvelle clé d'enrôlement (une vague d'installation).</summary>
    public const int DefaultEnrollmentKeyDays = 14;

    /// <summary>Durée maximale d'une clé d'enrôlement.</summary>
    public const int MaxEnrollmentKeyDays = 90;

    /// <summary>Clé d'enrôlement et sa date d'expiration (<c>null</c> : clé d'une version antérieure, sans limite).</summary>
    public sealed record EnrollmentKeyInfo(string Key, DateTimeOffset? ExpiresAtUtc)
    {
        public bool IsExpired(DateTimeOffset now) => ExpiresAtUtc is { } end && now >= end;
    }

    private sealed record StoredEnrollmentKey(string Key, DateTimeOffset? ExpiresAtUtc);

    /// <summary>Clé d'enrôlement affichée dans la console (créée au premier besoin, valable <see cref="DefaultEnrollmentKeyDays"/> jours).</summary>
    public string EnrollmentKey() => CurrentEnrollmentKey().Key;

    /// <summary>Clé d'enrôlement et son expiration.</summary>
    public EnrollmentKeyInfo CurrentEnrollmentKey()
    {
        // Lecture et écriture sous verrou : la première lecture d'une ancienne clé la réécrit (voir plus bas).
        lock (enrollmentKeyLock)
        {
            return ReadEnrollmentKey();
        }
    }

    private readonly System.Threading.Lock enrollmentKeyLock = new();

    private EnrollmentKeyInfo ReadEnrollmentKey()
    {
        string path = Path.Combine(Root, EnrollmentKeyFile);
        if (SecretProtector.Read(path) is { } stored && stored.Length > 0)
        {
            // Format actuel : JSON (clé + expiration). Versions antérieures : la clé seule, sans limite de durée.
            if (stored[0] == (byte)'{')
            {
                try
                {
                    if (JsonSerializer.Deserialize<StoredEnrollmentKey>(stored, Json) is { Key.Length: > 0 } parsed)
                    {
                        return new EnrollmentKeyInfo(parsed.Key, parsed.ExpiresAtUtc);
                    }
                }
                catch (JsonException)
                {
                    // Illisible : nouvelle clé ci-dessous.
                }
            }
            else
            {
                // Clé d'une version antérieure, sans date limite : elle reste valable, mais seulement
                // DefaultEnrollmentKeyDays jours à partir de sa première lecture par cette version (affichage dans la
                // console ou enrôlement d'un poste) ; les postes déjà enrôlés n'en ont plus besoin (enrôlement par
                // l'ancien secret).
                var migrated = new StoredEnrollmentKey(Encoding.UTF8.GetString(stored), DateTimeOffset.UtcNow.AddDays(DefaultEnrollmentKeyDays));
                SecretProtector.Write(path, JsonSerializer.SerializeToUtf8Bytes(migrated, Json));
                return new EnrollmentKeyInfo(migrated.Key, migrated.ExpiresAtUtc);
            }
        }

        // Absente, ou illisible (données restaurées sur une autre machine) : nouvelle clé.
        return RegenerateEnrollmentKey();
    }

    /// <summary>
    /// Nouvelle clé, valable <paramref name="days"/> jours (une vague d'installation) : les postes déjà enrôlés continuent de
    /// fonctionner ; l'ancienne clé ne permet plus d'en ajouter.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Durée hors de 1 à <see cref="MaxEnrollmentKeyDays"/> jours.</exception>
    public EnrollmentKeyInfo RegenerateEnrollmentKey(int days = DefaultEnrollmentKeyDays)
    {
        lock (enrollmentKeyLock)
        {
            return WriteNewEnrollmentKey(days);
        }
    }

    private EnrollmentKeyInfo WriteNewEnrollmentKey(int days)
    {
        if (days is < 1 or > MaxEnrollmentKeyDays)
        {
            throw new ArgumentOutOfRangeException(nameof(days), "Durée de validité : de 1 à " + MaxEnrollmentKeyDays.ToString(CultureInfo.InvariantCulture) + " jours.");
        }

        var key = new StoredEnrollmentKey(RandomCode(6), DateTimeOffset.UtcNow.AddDays(days));
        SecretProtector.Write(Path.Combine(Root, EnrollmentKeyFile), JsonSerializer.SerializeToUtf8Bytes(key, Json));
        return new EnrollmentKeyInfo(key.Key, key.ExpiresAtUtc);
    }

    /// <summary>
    /// Comparaison en temps constant, insensible à la casse, aux espaces et aux tirets. Une clé expirée ne vaut plus rien
    /// (<paramref name="expired"/> : la clé était la bonne mais expirée, pour le journal).
    /// </summary>
    public bool CheckEnrollmentKey(string? candidate, out bool expired)
    {
        EnrollmentKeyInfo current = CurrentEnrollmentKey();
        bool match = candidate is not null && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeCode(candidate))),
            SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeCode(current.Key))));
        expired = match && current.IsExpired(DateTimeOffset.UtcNow);
        return match && !expired;
    }

    public bool CheckEnrollmentKey(string? candidate) => CheckEnrollmentKey(candidate, out _);

    /// <summary>Code aléatoire lisible, par groupes de 4 caractères sans ambiguïté (pas de 0/O, 1/I) : 5 bits par caractère.</summary>
    public static string RandomCode(int groups) =>
        string.Join('-', Enumerable.Range(0, groups).Select(_ => new string(RandomNumberGenerator.GetItems<char>(KeyAlphabet, 4))));

    public static string NormalizeCode(string code) =>
        new string((code ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public List<AgentCredential> GetAgentCredentials() => Read<List<AgentCredential>>(CredentialsFile) ?? [];

    /// <summary>
    /// Enrôle (ou ré-enrôle) un poste : nouveau secret, renvoyé une seule fois ; seule son empreinte est conservée.
    /// Un poste déjà enrôlé ne l'est à nouveau que s'il présente son secret actuel (réinstallation par le script
    /// d'ouverture de session) : la clé d'enrôlement seule ne permet pas de prendre la place d'un poste existant.
    /// Il garde alors ce secret. Après « Retirer le poste » dans la console, l'enrôlement redevient libre.
    /// </summary>
    /// <exception cref="ArgumentException">Identifiant de poste invalide ou nombre maximal atteint.</exception>
    /// <exception cref="AgentAlreadyEnrolledException">Poste déjà enrôlé, secret actuel absent ou incorrect.</exception>
    public async Task<string> EnrollAgentAsync(string? agentId, string? machine, string? user, string? previousSecret = null)
    {
        if (!AgentIdPattern().IsMatch(agentId ?? string.Empty))
        {
            throw new ArgumentException("Identifiant d'agent invalide.");
        }

        byte[] secretBytes = RandomNumberGenerator.GetBytes(32);
        string secret = Convert.ToBase64String(secretBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentCredential> credentials = GetAgentCredentials();
            AgentCredential? existing = credentials.Find(c => c.AgentId == agentId);
            if (existing is not null && (string.IsNullOrEmpty(previousSecret)
                || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(existing.SecretHash), Encoding.ASCII.GetBytes(SecretHash(previousSecret)))))
            {
                throw new AgentAlreadyEnrolledException();
            }

            if (existing is not null)
            {
                // Réinstallation du même poste avec son secret : il le garde (pas de rotation à chaque ouverture de session,
                // ce qui laisse valables les sauvegardes de la console déjà faites).
                return previousSecret!;
            }

            credentials.RemoveAll(c => c.AgentId == agentId);
            if (credentials.Count >= MaxAgents)
            {
                throw new ArgumentException("Nombre maximal de postes atteint.");
            }

            credentials.Add(new AgentCredential
            {
                AgentId = agentId!,
                SecretHash = SecretHash(secret),
                Machine = Clip(machine),
                User = Clip(user),
                EnrolledAtUtc = DateTimeOffset.UtcNow,
            });
            WriteSecure(CredentialsFile, credentials);
            credentialCache = null;
            return secret;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Vrai si le secret présenté est celui du poste (comparaison en temps constant ; lecture en mémoire).</summary>
    public bool VerifyAgentSecret(string agentId, string secret)
    {
        ConcurrentDictionary<string, AgentCredential> cache = credentialCache
            ??= new ConcurrentDictionary<string, AgentCredential>(GetAgentCredentials().ToDictionary(c => c.AgentId, StringComparer.Ordinal));
        return cache.TryGetValue(agentId, out AgentCredential? credential)
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(credential.SecretHash), Encoding.ASCII.GetBytes(SecretHash(secret)));
    }

    /// <summary>Retire l'autorisation d'un poste : il devra être réinstallé avec la clé d'enrôlement.</summary>
    public async Task<bool> RevokeAgentAsync(string agentId)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentCredential> credentials = GetAgentCredentials();
            bool removed = credentials.RemoveAll(c => c.AgentId == agentId) > 0;
            if (removed)
            {
                WriteSecure(CredentialsFile, credentials);
                credentialCache = null;
            }

            return removed;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string SecretHash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    // ---------- journal de sécurité ----------

    public void Audit(string kind, string who, string detail, string? address = null)
    {
        string line = JsonSerializer.Serialize(new SecurityEvent(DateTimeOffset.UtcNow, kind, Clip(who), Clip(detail), address is null ? null : Clip(address)), Json)
            .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
        lock (journalGate)
        {
            Directory.CreateDirectory(SecurityDirectory);
            string path = Path.Combine(Root, JournalFile);
            if (File.Exists(path) && new FileInfo(path).Length > 5_000_000)
            {
                File.Move(path, path + ".1", overwrite: true);
            }

            File.AppendAllText(path, line + "\n");
        }
    }

    /// <summary>Événements les plus récents d'abord.</summary>
    public List<SecurityEvent> GetSecurityEvents(int max)
    {
        string path = Path.Combine(Root, JournalFile);
        string[] lines;
        lock (journalGate)
        {
            lines = File.Exists(path) ? File.ReadAllLines(path) : [];
        }

        var events = new List<SecurityEvent>();
        foreach (string line in lines.Reverse().Take(Math.Clamp(max, 1, 1000)))
        {
            try
            {
                if (JsonSerializer.Deserialize<SecurityEvent>(line, Json) is { } item)
                {
                    events.Add(item);
                }
            }
            catch (JsonException)
            {
                // ligne tronquée (arrêt brutal) : ignorée
            }
        }

        return events;
    }

    // ---------- sauvegarde ----------

    /// <summary>
    /// Archive ZIP de tout l'espace de travail (modèles, règles, annuaire, publications, images, postes, comptes, clé de
    /// publication chiffrée), écrite sous le verrou du stockage : l'ensemble est cohérent.
    /// </summary>
    public async Task WriteBackupAsync(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
            foreach (string file in Directory.GetFiles(Root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || file.Contains(".tmp-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string name = Path.GetRelativePath(Root, file).Replace('\\', '/');
                using FileStream source = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = File.GetLastWriteTimeUtc(file);
                using Stream target = entry.Open();
                await source.CopyToAsync(target).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private void WriteSecure<T>(string file, T value)
    {
        Directory.CreateDirectory(SecurityDirectory);
        Write(file, value);
    }

    internal static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Enrôlement refusé : ce poste est déjà enrôlé et ne présente pas son secret actuel.</summary>
public sealed class AgentAlreadyEnrolledException : Exception
{
    public AgentAlreadyEnrolledException()
        : base("Ce poste est déjà enregistré dans la console : retirez-le de la liste « Postes » pour l'enregistrer à nouveau.")
    {
    }

    public AgentAlreadyEnrolledException(string message)
        : base(message)
    {
    }

    public AgentAlreadyEnrolledException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

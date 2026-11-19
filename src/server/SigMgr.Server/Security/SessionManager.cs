using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Server.Security;

/// <summary>Session d'un administrateur connecté (mode serveur).</summary>
public sealed class AdminSession
{
    public required string AdminId { get; init; }

    public required string Login { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>Jeton anti-CSRF propre à la session, exigé dans l'en-tête <c>X-SigMgr-Csrf</c> de toute modification.</summary>
    public required string Csrf { get; init; }

    public DateTimeOffset CreatedUtc { get; init; }

    public DateTimeOffset LastSeenUtc { get; set; }
}

/// <summary>
/// Sessions en mémoire : le cookie contient un jeton aléatoire de 256 bits ; seule son empreinte SHA-256 est gardée.
/// Expiration après 60 minutes d'inactivité et au plus 12 heures après la connexion. Un redémarrage du service
/// déconnecte tout le monde (choix volontaire : rien de rejouable n'est écrit sur disque).
/// </summary>
public sealed class SessionManager
{
    public const string CookieName = "__Host-SigMgrSession";
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(12);
    private const int MaxSessions = 2000;

    private readonly ConcurrentDictionary<string, AdminSession> sessions = new(StringComparer.Ordinal);
    private readonly TimeProvider clock;

    public SessionManager(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
    }

    /// <returns>Le jeton à placer dans le cookie, et la session.</returns>
    public (string Token, AdminSession Session) Create(string adminId, string login, string displayName)
    {
        Purge();
        if (sessions.Count >= MaxSessions)
        {
            // Saturation (attaque ou oubli) : les plus anciennes sessions sont fermées.
            foreach (var old in sessions.OrderBy(s => s.Value.LastSeenUtc).Take(sessions.Count - MaxSessions + 1))
            {
                sessions.TryRemove(old.Key, out _);
            }
        }

        string token = RandomToken();
        DateTimeOffset now = clock.GetUtcNow();
        var session = new AdminSession { AdminId = adminId, Login = login, DisplayName = displayName, Csrf = RandomToken(), CreatedUtc = now, LastSeenUtc = now };
        sessions[Hash(token)] = session;
        return (token, session);
    }

    public AdminSession? Find(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200 || !sessions.TryGetValue(Hash(token), out AdminSession? session))
        {
            return null;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (now - session.LastSeenUtc > IdleTimeout || now - session.CreatedUtc > AbsoluteTimeout)
        {
            sessions.TryRemove(Hash(token), out _);
            return null;
        }

        session.LastSeenUtc = now;
        return session;
    }

    public void Remove(string? token)
    {
        if (!string.IsNullOrEmpty(token))
        {
            sessions.TryRemove(Hash(token), out _);
        }
    }

    /// <summary>Ferme les sessions d'un administrateur (mot de passe changé, compte supprimé), sauf éventuellement la session courante.</summary>
    public void RemoveAdmin(string adminId, AdminSession? keep = null)
    {
        foreach (var entry in sessions.Where(s => s.Value.AdminId == adminId && !ReferenceEquals(s.Value, keep)))
        {
            sessions.TryRemove(entry.Key, out _);
        }
    }

    private void Purge()
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach (var entry in sessions.Where(s => now - s.Value.LastSeenUtc > IdleTimeout || now - s.Value.CreatedUtc > AbsoluteTimeout))
        {
            sessions.TryRemove(entry.Key, out _);
        }
    }

    public static string RandomToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>
/// Limitation des essais par adresse IP (connexion, premier compte, enrôlement) : au-delà de 20 échecs en 15 minutes,
/// l'adresse doit attendre. Protège aussi le processeur (chaque essai de mot de passe coûte 600 000 itérations).
/// </summary>
public sealed class AttemptLimiter
{
    public const int MaxFailures = 20;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<string, (int Count, DateTimeOffset Start)> failures = new(StringComparer.Ordinal);
    private readonly TimeProvider clock;

    public AttemptLimiter(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
    }

    public bool IsBlocked(IPAddress? address)
    {
        string key = Key(address);
        return failures.TryGetValue(key, out var entry) && clock.GetUtcNow() - entry.Start < Window && entry.Count >= MaxFailures;
    }

    public void Failure(IPAddress? address)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (failures.Count > 10_000)
        {
            foreach (var old in failures.Where(f => now - f.Value.Start >= Window))
            {
                failures.TryRemove(old.Key, out _);
            }
        }

        failures.AddOrUpdate(Key(address), _ => (1, now), (_, e) => now - e.Start >= Window ? (1, now) : (e.Count + 1, e.Start));
    }

    public void Success(IPAddress? address) => failures.TryRemove(Key(address), out _);

    private static string Key(IPAddress? address) => (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString() ?? "?";
}

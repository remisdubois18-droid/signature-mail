using System;
using System.Collections.Generic;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Server.DirectoryImport.ActiveDirectory;

/// <summary>
/// Client LDAP en lecture seule (System.DirectoryServices.Protocols, Microsoft, MIT) : connexion LDAPS / StartTLS,
/// identification par compte de lecture ou par le compte Windows du service, recherches paginées (contrôle
/// RFC 2696) et lecture complète des attributs volumineux (« member;range=… » de l'Active Directory).
/// Aucune écriture n'est jamais envoyée à l'annuaire.
/// </summary>
public sealed class LdapDirectoryClient : ILdapDirectory
{
    public const int PageSize = 500;

    /// <summary>Attributs binaires convertis en texte (identifiants).</summary>
    private static readonly HashSet<string> GuidAttributes = new(StringComparer.OrdinalIgnoreCase) { "objectGUID", "msExchMailboxGuid" };

    private readonly LdapConnection connection;
    private readonly TimeSpan timeout;

    private LdapDirectoryClient(LdapConnection connection, TimeSpan timeout)
    {
        this.connection = connection;
        this.timeout = timeout;
    }

    /// <summary>Ouvre la connexion et s'identifie. Le mot de passe n'est utilisé que le temps de l'identification.</summary>
    /// <exception cref="AdSyncException">Connexion ou identification impossible (message en français).</exception>
    public static LdapDirectoryClient Connect(AdSettings settings, string? password)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        bool loopback = IsLoopback(settings.Server);
        if (settings.Security == LdapSecurity.None && settings.Auth == LdapAuth.Account && !OperatingSystem.IsWindows() && !loopback)
        {
            throw new AdSyncException("Connexion non chiffrée refusée : le mot de passe circulerait en clair. Choisissez LDAPS (port 636) ou StartTLS.");
        }

        if (settings.Auth == LdapAuth.Windows && !OperatingSystem.IsWindows())
        {
            throw new AdSyncException("L'identification par le compte Windows du service n'est possible que sous Windows.");
        }

        if (settings.Auth == LdapAuth.Account && string.IsNullOrEmpty(password))
        {
            throw new AdSyncException("Mot de passe du compte de lecture manquant : saisissez-le dans les réglages.");
        }

        var identifier = new LdapDirectoryIdentifier(settings.Server, settings.Port, fullyQualifiedDnsHostName: false, connectionless: false);
        LdapConnection connection;
        AuthType authType;
        NetworkCredential? credential = null;
        if (settings.Auth == LdapAuth.Windows)
        {
            authType = AuthType.Negotiate;
        }
        else if (settings.Security == LdapSecurity.None && OperatingSystem.IsWindows() && !loopback)
        {
            // Sans TLS : Kerberos / NTLM avec signature et chiffrement de la session (le mot de passe ne circule pas).
            authType = AuthType.Negotiate;
            credential = WindowsCredential(settings.BindUser, password!);
        }
        else
        {
            authType = AuthType.Basic;
            credential = new NetworkCredential(settings.BindUser, password);
        }

        // Identifiants transmis seulement à l'identification finale (après TLS), jamais à la construction.
        connection = new LdapConnection(identifier);
        try
        {
            connection.AuthType = authType;
            connection.AutoBind = false;
            connection.Timeout = timeout;
            LdapSessionOptions options = connection.SessionOptions;
            options.ProtocolVersion = 3;
            options.ReferralChasing = ReferralChasingOptions.None;
            if (authType == AuthType.Negotiate && OperatingSystem.IsWindows() && settings.Security == LdapSecurity.None)
            {
                options.Signing = true;
                options.Sealing = true;
            }

            if (settings.TrustedCertificateSha256.Length == 64 && OperatingSystem.IsWindows())
            {
                string pin = settings.TrustedCertificateSha256;
                options.VerifyServerCertificate = (_, certificate) => MatchesPin(certificate, pin);
            }

            if (settings.Security == LdapSecurity.Ldaps)
            {
                options.SecureSocketLayer = true;
            }
            else if (settings.Security == LdapSecurity.StartTls)
            {
                if (!OperatingSystem.IsWindows())
                {
                    // Hors Windows, la connexion n'est ouverte qu'à la première identification : identification anonyme
                    // d'abord (aucun secret), puis StartTLS, puis identification réelle sous TLS.
                    connection.AuthType = AuthType.Anonymous;
                    connection.Bind();
                    connection.AuthType = authType;
                }

                options.StartTransportLayerSecurity(null);
            }

            if (credential is null)
            {
                connection.Bind();
            }
            else
            {
                connection.Bind(credential);
            }

            return new LdapDirectoryClient(connection, timeout);
        }
        catch (Exception ex) when (ex is LdapException or DirectoryOperationException or DirectoryException or PlatformNotSupportedException)
        {
            connection.Dispose();
            throw new AdSyncException(LdapErrors.Describe(ex), ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public Task<IReadOnlyList<LdapEntry>> SearchAsync(string baseDn, string filter, IReadOnlyList<string> attributes, int maxEntries, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<LdapEntry>>(() => Search(baseDn, filter, attributes, maxEntries, cancellationToken), cancellationToken);

    public void Dispose() => connection.Dispose();

    private List<LdapEntry> Search(string baseDn, string filter, IReadOnlyList<string> attributes, int maxEntries, CancellationToken cancellationToken)
    {
        var entries = new List<LdapEntry>();
        var request = new SearchRequest(baseDn, filter, SearchScope.Subtree, [.. attributes]);
        var paging = new PageResultRequestControl(PageSize) { IsCritical = false };
        request.Controls.Add(paging);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var response = (SearchResponse)connection.SendRequest(request, timeout);
                foreach (SearchResultEntry entry in response.Entries)
                {
                    entries.Add(Convert(entry, cancellationToken));
                    if (entries.Count >= maxEntries)
                    {
                        return entries;
                    }
                }

                PageResultResponseControl? page = response.Controls.OfType<PageResultResponseControl>().FirstOrDefault();
                if (page is null || page.Cookie is null || page.Cookie.Length == 0)
                {
                    return entries;
                }

                paging.Cookie = page.Cookie;
            }
        }
        catch (DirectoryOperationException ex) when (ex.Response?.ResultCode == ResultCode.NoSuchObject)
        {
            throw new AdSyncException("Emplacement introuvable dans l'annuaire : « " + baseDn + " ».", ex);
        }
        catch (Exception ex) when (ex is LdapException or DirectoryOperationException or DirectoryException)
        {
            throw new AdSyncException(LdapErrors.Describe(ex), ex);
        }
    }

    private LdapEntry Convert(SearchResultEntry entry, CancellationToken cancellationToken)
    {
        var attributes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in entry.Attributes.AttributeNames.Cast<string>())
        {
            DirectoryAttribute attribute = entry.Attributes[name];
            int range = name.IndexOf(";range=", StringComparison.OrdinalIgnoreCase);
            if (range > 0)
            {
                string baseName = name[..range];
                attributes[baseName] = ReadRanged(entry.DistinguishedName, baseName, name, attribute, cancellationToken);
                continue;
            }

            attributes[name] = Values(name, attribute);
        }

        return new LdapEntry(entry.DistinguishedName, attributes);
    }

    /// <summary>
    /// Lecture par tranches d'un attribut volumineux : l'Active Directory renvoie « member;range=0-1499 » et il faut
    /// redemander « member;range=1500-* » jusqu'à la tranche finale « …-* ».
    /// </summary>
    private List<string> ReadRanged(string dn, string baseName, string firstName, DirectoryAttribute first, CancellationToken cancellationToken)
    {
        var values = new List<string>(Values(baseName, first));
        string currentName = firstName;
        for (int guard = 0; guard < 10_000 && !currentName.EndsWith("-*", StringComparison.Ordinal); guard++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string bounds = currentName[(currentName.IndexOf(";range=", StringComparison.OrdinalIgnoreCase) + 7)..];
            int dash = bounds.IndexOf('-', StringComparison.Ordinal);
            if (dash < 0 || !int.TryParse(bounds[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int high))
            {
                break;
            }

            string next = baseName + ";range=" + (high + 1).ToString(CultureInfo.InvariantCulture) + "-*";
            var request = new SearchRequest(dn, "(objectClass=*)", SearchScope.Base, next);
            var response = (SearchResponse)connection.SendRequest(request, timeout);
            SearchResultEntry? entry = response.Entries.Cast<SearchResultEntry>().FirstOrDefault();
            string? name = entry?.Attributes.AttributeNames.Cast<string>()
                .FirstOrDefault(n => n.StartsWith(baseName + ";range=", StringComparison.OrdinalIgnoreCase));
            if (entry is null || name is null)
            {
                break;
            }

            values.AddRange(Values(baseName, entry.Attributes[name]));
            currentName = name;
        }

        return values;
    }

    private static List<string> Values(string name, DirectoryAttribute attribute)
    {
        if (name.Equals(AdDirectoryReader.SidAttribute, StringComparison.OrdinalIgnoreCase))
        {
            return [.. attribute.GetValues(typeof(byte[])).Cast<byte[]>().Select(SidToString).OfType<string>()];
        }

        if (GuidAttributes.Contains(name))
        {
            return [.. attribute.GetValues(typeof(byte[])).Cast<byte[]>().Where(b => b.Length == 16).Select(b => new Guid(b).ToString())];
        }

        return [.. attribute.GetValues(typeof(string)).Cast<string>()];
    }

    /// <summary>SID binaire (format MS-DTYP 2.4.2.2) en texte « S-1-5-21-… » ; <c>null</c> s'il est mal formé.</summary>
    public static string? SidToString(byte[] sid)
    {
        ArgumentNullException.ThrowIfNull(sid);
        if (sid.Length < 8 || sid[0] != 1 || sid[1] > 15 || sid.Length != 8 + (4 * sid[1]))
        {
            return null;
        }

        ulong authority = 0;
        for (int i = 2; i < 8; i++)
        {
            authority = (authority << 8) | sid[i];
        }

        var text = new System.Text.StringBuilder("S-1-").Append(authority.ToString(System.Globalization.CultureInfo.InvariantCulture));
        for (int i = 0; i < sid[1]; i++)
        {
            uint sub = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(sid.AsSpan(8 + (4 * i), 4));
            text.Append('-').Append(sub.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    private static bool MatchesPin(X509Certificate certificate, string pinHex)
    {
        byte[] digest = SHA256.HashData(certificate.GetRawCertData());
        return CryptographicOperations.FixedTimeEquals(digest, System.Convert.FromHexString(pinHex));
    }

    private static NetworkCredential WindowsCredential(string user, string password)
    {
        int slash = user.IndexOf('\\', StringComparison.Ordinal);
        return slash > 0 ? new NetworkCredential(user[(slash + 1)..], password, user[..slash]) : new NetworkCredential(user, password);
    }

    private static bool IsLoopback(string server) =>
        server.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(server, out IPAddress? ip) && IPAddress.IsLoopback(ip));
}

/// <summary>Messages compréhensibles pour les erreurs LDAP courantes (codes RFC 4511 et sous-codes de l'Active Directory).</summary>
public static class LdapErrors
{
    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        string server = error is LdapException ldap ? ldap.ServerErrorMessage ?? string.Empty
            : error is DirectoryOperationException op ? op.Response?.ErrorMessage ?? string.Empty : string.Empty;
        int code = error switch
        {
            LdapException l => l.ErrorCode,
            DirectoryOperationException o when o.Response is not null => (int)o.Response.ResultCode,
            _ => -1,
        };

        // Sous-codes de l'Active Directory pour l'erreur 49 (« data 52e » dans le message du serveur).
        if (server.Contains("data 52e", StringComparison.OrdinalIgnoreCase))
        {
            return "Identifiant ou mot de passe du compte de lecture incorrect.";
        }

        if (server.Contains("data 533", StringComparison.OrdinalIgnoreCase))
        {
            return "Le compte de lecture est désactivé dans l'Active Directory.";
        }

        if (server.Contains("data 532", StringComparison.OrdinalIgnoreCase) || server.Contains("data 773", StringComparison.OrdinalIgnoreCase))
        {
            return "Le mot de passe du compte de lecture a expiré ou doit être changé.";
        }

        if (server.Contains("data 775", StringComparison.OrdinalIgnoreCase))
        {
            return "Le compte de lecture est verrouillé (trop d'essais de mot de passe).";
        }

        if (server.Contains("data 701", StringComparison.OrdinalIgnoreCase))
        {
            return "Le compte de lecture a expiré.";
        }

        return code switch
        {
            49 => "Identifiant ou mot de passe du compte de lecture incorrect.",
            50 => "Le compte de lecture n'a pas le droit de lire l'annuaire.",
            8 => "Le serveur exige une connexion protégée (LDAPS ou StartTLS) ou une identification signée.",
            13 => "Le serveur exige une connexion chiffrée : choisissez LDAPS (port 636).",
            32 => "Emplacement introuvable dans l'annuaire : vérifiez la racine et les unités d'organisation.",
            34 => "Nom distinctif invalide : vérifiez la racine et les unités d'organisation.",
            87 => "Filtre LDAP invalide : vérifiez le filtre supplémentaire.",
            81 or 91 => "Serveur injoignable : vérifiez le nom du serveur, le port et le pare-feu, ou le certificat du serveur (LDAPS).",
            85 or 3 => "Le serveur n'a pas répondu à temps.",
            52 or 51 => "Le serveur est occupé ou indisponible ; réessayez plus tard.",
            4 => "Trop de résultats : limitez la recherche à des unités d'organisation.",
            _ => "Échec de la connexion à l'annuaire" + (code >= 0 ? " (code LDAP " + code.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty)
                + (error is PlatformNotSupportedException ? " : option non prise en charge sur ce système" : string.Empty) + ".",
        };
    }
}

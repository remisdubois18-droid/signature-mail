using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Server.Security;

/// <summary>
/// Hachage des mots de passe administrateur : PBKDF2-HMAC-SHA256 (RFC 8018), sel aléatoire de 16 octets,
/// 600 000 itérations (recommandation OWASP pour PBKDF2-SHA256), empreinte de 32 octets.
/// Format stocké : <c>pbkdf2-sha256$itérations$sel-base64$empreinte-base64</c> (le nombre d'itérations est conservé
/// pour pouvoir l'augmenter plus tard sans invalider les comptes existants).
/// </summary>
public static class PasswordHasher
{
    public const int Iterations = 600_000;
    public const int MinimumLength = 12;
    public const int MaximumLength = 256;
    private const string Scheme = "pbkdf2-sha256";
    private const int SaltSize = 16;
    private const int HashSize = 32;

    // Empreinte factice : un identifiant inconnu coûte autant de calcul qu'un identifiant connu (pas d'énumération par la durée).
    private static readonly Lazy<string> Dummy = new(() => Hash("compte-inexistant-" + Guid.NewGuid().ToString("N")));

    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    /// <summary>Vérification en temps constant ; faux pour tout format inconnu ou altéré.</summary>
    public static bool Verify(string password, string? stored)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (stored is null)
        {
            Verify(password, Dummy.Value);
            return false;
        }

        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) || iterations is < 100_000 or > 10_000_000)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length < SaltSize || expected.Length != HashSize)
        {
            return false;
        }

        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashSize);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Règle de mot de passe, expliquée simplement ; <c>null</c> si le mot de passe convient.</summary>
    public static string? Problem(string? password, string? login)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            return "Le mot de passe doit comporter au moins " + MinimumLength.ToString(CultureInfo.InvariantCulture) + " caractères (une phrase facile à retenir convient très bien).";
        }

        if (password.Length > MaximumLength)
        {
            return "Le mot de passe est trop long (" + MaximumLength.ToString(CultureInfo.InvariantCulture) + " caractères au plus).";
        }

        if (!string.IsNullOrEmpty(login) && password.Contains(login, StringComparison.OrdinalIgnoreCase))
        {
            return "Le mot de passe ne doit pas contenir l'identifiant.";
        }

        return password.Distinct().Count() < 5 ? "Le mot de passe est trop simple : variez les caractères." : null;
    }
}

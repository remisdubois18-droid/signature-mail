using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Gateway;

/// <summary>
/// Jeton de soumission (THREAT_MODEL T-33) : secret ajouté en en-tête par la règle de routage de la plateforme
/// du client (règle de flux Microsoft 365, règle Exchange, règle de routage Google…) avant l'envoi à la passerelle.
/// <para>
/// Les plages d'adresses de Microsoft 365 et de Google sont partagées par tous leurs clients : filtrer par adresse
/// IP ne suffit pas. Sans jeton, un autre client de la même plateforme pourrait relayer par la passerelle du
/// courrier au nom du domaine du client — que la passerelle signerait en DKIM et que le SPF du client couvrirait.
/// Un message sans jeton valide est refusé (550 5.7.1), jamais signé. Le jeton est retiré par la passerelle et,
/// en dernier recours (passerelle arrêtée), par Postfix en sortie (<c>smtp_header_checks</c>) : il ne fuit jamais.
/// </para>
/// </summary>
public sealed class SubmissionToken
{
    public const string HeaderName = "X-SigMgr-Token";

    private readonly byte[] expected;

    public SubmissionToken(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value = value.Trim();
        if (value.Length < 32 || !IsPrintableAscii(value))
        {
            throw new ArgumentException("Jeton de soumission invalide : 32 caractères ASCII imprimables minimum, sans espace.", nameof(value));
        }

        Value = value;
        expected = Encoding.ASCII.GetBytes(value);
    }

    /// <summary>Valeur à configurer dans la règle de la plateforme.</summary>
    public string Value { get; }

    /// <summary>Lit le jeton (fichier texte d'une ligne) ou le crée : 32 octets aléatoires en hexadécimal, mode 600.</summary>
    public static SubmissionToken LoadOrCreate(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (File.Exists(path))
        {
            return new SubmissionToken(File.ReadAllText(path));
        }

        string value = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            stream.Write(Encoding.ASCII.GetBytes(value + "\n"));
        }

        return new SubmissionToken(value);
    }

    /// <summary>Vrai si au moins un en-tête porte le jeton attendu (comparaison en temps constant).</summary>
    public bool IsValid(IReadOnlyList<HeaderField> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        bool valid = false;
        foreach (HeaderField header in headers)
        {
            if (header.Name.TrimEnd(' ', '\t').Equals(HeaderName, StringComparison.OrdinalIgnoreCase))
            {
                valid |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(header.Value.Trim()), expected);
            }
        }

        return valid;
    }

    /// <summary>Suppression de toutes les occurrences de l'en-tête (de la dernière à la première : index stables).</summary>
    public static List<HeaderChange> Removals(IReadOnlyList<HeaderField> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        int count = 0;
        foreach (HeaderField header in headers)
        {
            if (header.Name.TrimEnd(' ', '\t').Equals(HeaderName, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        var removals = new List<HeaderChange>(count);
        for (int index = count; index >= 1; index--)
        {
            removals.Add(new HeaderChange(HeaderName, index, null));
        }

        return removals;
    }

    private static bool IsPrintableAscii(string value)
    {
        foreach (char c in value)
        {
            if (c is <= ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }
}

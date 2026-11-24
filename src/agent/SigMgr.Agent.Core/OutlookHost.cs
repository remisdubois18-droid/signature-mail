using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SigMgr.Agent;

/// <summary>Ce que l'agent lit et écrit dans l'environnement Outlook de l'utilisateur (abstraction testable).</summary>
public interface IOutlookHost
{
    /// <summary>Version d'Office d'Outlook classique (ex. « 16.0 » pour 2016, 2019, 2021 et Microsoft 365), ou <c>null</c>.</summary>
    string? OfficeVersion { get; }

    /// <summary>Dossier des signatures d'Outlook classique.</summary>
    string SignaturesDirectory { get; }

    /// <summary>Adresses des comptes de messagerie configurés dans Outlook (profil par défaut en premier).</summary>
    IReadOnlyList<string> AccountAddresses();

    string? GetMailSetting(string name);

    /// <summary>Écrit une valeur de <c>Common\MailSettings</c> (type chaîne extensible, CR-001).</summary>
    void SetMailSetting(string name, string value);

    void DeleteMailSetting(string name);

    /// <summary>
    /// Signature choisie par défaut dans chaque compte du profil Outlook (« New Signature », « Reply-Forward Signature ») :
    /// Outlook y recopie la signature imposée par l'agent ; à la désinstallation, chaque compte retrouve la sienne.
    /// </summary>
    IReadOnlyList<AccountSignatureChoice> AccountSignatureChoices() => [];

    /// <summary>Remplace le choix de signature d'un compte ; <c>null</c> : aucun choix (la valeur est effacée).</summary>
    void SetAccountSignatureChoice(string accountKey, string valueName, string? signature)
    {
    }
}

/// <summary>Choix de signature d'un compte Outlook (clé du compte dans le profil, nouveaux messages, réponses).</summary>
public sealed record AccountSignatureChoice(string AccountKey, string? NewSignature, string? ReplySignature)
{
    public const string NewValue = "New Signature";
    public const string ReplyValue = "Reply-Forward Signature";

    /// <summary>
    /// Adresse e-mail du compte (boîte personnelle, ou boîte partagée ajoutée comme compte séparé) ; <c>null</c> si
    /// Outlook ne l'indique pas : l'agent ne règle alors pas ce compte à part.
    /// </summary>
    public string? Address { get; init; }
}

/// <summary>
/// Outlook classique pour Windows, d'après la spécification clean-room CR-001 (sources publiques ; les points
/// marqués 🟡 y sont à confirmer sur poste réel, d'où la commande de diagnostic).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsOutlookHost : IOutlookHost
{
    private const string AccountsKey = "9375CFF0413111d3B88A00104B2A6676";
    private static readonly string[] Versions = ["16.0", "15.0"];

    // Noms traduits connus du dossier (le dossier existant est préféré, sinon « Signatures »).
    private static readonly string[] LocalizedFolders = ["Signatures", "Signaturen", "Firmas", "Firme", "Handtekeningen", "Assinaturas", "Podpisy", "Signaturer", "Allekirjoitukset"];

    [GeneratedRegex(@"^[^@\s<>""]+@[^@\s<>""]+\.[^@\s<>""]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    public WindowsOutlookHost()
    {
        OfficeVersion = Versions.FirstOrDefault(v =>
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office\" + v + @"\Outlook");
            return key is not null;
        });
        string microsoft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft");
        SignaturesDirectory = LocalizedFolders.Select(name => Path.Combine(microsoft, name)).FirstOrDefault(Directory.Exists)
            ?? Path.Combine(microsoft, "Signatures");
    }

    public string? OfficeVersion { get; }

    public string SignaturesDirectory { get; }

    public IReadOnlyList<string> AccountAddresses()
    {
        var found = new List<string>();
        if (OfficeVersion is null)
        {
            return found;
        }

        string outlook = @"Software\Microsoft\Office\" + OfficeVersion + @"\Outlook";
        using RegistryKey? outlookKey = Registry.CurrentUser.OpenSubKey(outlook);
        using RegistryKey? profiles = Registry.CurrentUser.OpenSubKey(outlook + @"\Profiles");
        if (profiles is null)
        {
            return found;
        }

        string? defaultProfile = outlookKey?.GetValue("DefaultProfile") as string;
        IEnumerable<string> ordered = profiles.GetSubKeyNames()
            .OrderBy(p => string.Equals(p, defaultProfile, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase);
        foreach (string profile in ordered)
        {
            using RegistryKey? accounts = profiles.OpenSubKey(profile + @"\" + AccountsKey);
            if (accounts is null)
            {
                continue;
            }

            foreach (string account in accounts.GetSubKeyNames().OrderBy(a => a, StringComparer.Ordinal))
            {
                using RegistryKey? key = accounts.OpenSubKey(account);
                if (AddressOf(key) is { } value && !found.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    found.Add(value);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Adresse e-mail d'un compte du profil (« Email », « SMTP Email Address », puis « Account Name » ; texte ou binaire
    /// UTF-16 terminé par des zéros), ou <c>null</c>.
    /// </summary>
    private static string? AddressOf(RegistryKey? key)
    {
        if (key is null)
        {
            return null;
        }

        foreach (string valueName in new[] { "Email", "SMTP Email Address", "Account Name" })
        {
            string? value;
            try
            {
                value = Decode(key.GetValue(valueName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                value = null;
            }

            if (value is not null && EmailPattern().IsMatch(value))
            {
                return value;
            }
        }

        return null;
    }

    public string? GetMailSetting(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(MailSettingsPath());
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public void SetMailSetting(string name, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(MailSettingsPath());
        key.SetValue(name, value, RegistryValueKind.ExpandString);
    }

    public void DeleteMailSetting(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(MailSettingsPath(), writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    private string MailSettingsPath() => @"Software\Microsoft\Office\" + (OfficeVersion ?? "16.0") + @"\Common\MailSettings";

    /// <summary>Valeur de compte : chaîne, ou chaîne UTF-16 stockée en binaire (terminée par des zéros).</summary>
    public IReadOnlyList<AccountSignatureChoice> AccountSignatureChoices()
    {
        var found = new List<AccountSignatureChoice>();
        if (OfficeVersion is null)
        {
            return found;
        }

        using RegistryKey? profiles = Registry.CurrentUser.OpenSubKey(ProfilesPath());
        if (profiles is null)
        {
            return found;
        }

        foreach (string profile in profiles.GetSubKeyNames())
        {
            using RegistryKey? accounts = profiles.OpenSubKey(profile + @"\" + AccountsKey);
            if (accounts is null)
            {
                continue;
            }

            foreach (string account in accounts.GetSubKeyNames())
            {
                using RegistryKey? key = accounts.OpenSubKey(account);
                if (key is null || !key.GetValueNames().Any(n => n is "Account Name" or "Email" or "SMTP Email Address" or AccountSignatureChoice.NewValue))
                {
                    continue;
                }

                found.Add(new AccountSignatureChoice(profile + @"\" + AccountsKey + @"\" + account,
                    Decode(key.GetValue(AccountSignatureChoice.NewValue)), Decode(key.GetValue(AccountSignatureChoice.ReplyValue)))
                {
                    Address = AddressOf(key),
                });
            }
        }

        return found;
    }

    public void SetAccountSignatureChoice(string accountKey, string valueName, string? signature)
    {
        ArgumentNullException.ThrowIfNull(accountKey);
        if (OfficeVersion is null || accountKey.Contains("..", StringComparison.Ordinal) || valueName is not (AccountSignatureChoice.NewValue or AccountSignatureChoice.ReplyValue))
        {
            return;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ProfilesPath() + @"\" + accountKey, writable: true);
        if (key is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(signature))
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
        }
        else
        {
            // Même forme qu'Outlook : texte Unicode terminé par un zéro, en valeur binaire.
            key.SetValue(valueName, Encoding.Unicode.GetBytes(signature + "\0"), RegistryValueKind.Binary);
        }
    }

    private string ProfilesPath() => @"Software\Microsoft\Office\" + (OfficeVersion ?? "16.0") + @"\Outlook\Profiles";

    private static string? Decode(object? value) => value switch
    {
        string text => text.Trim(),
        byte[] bytes when bytes.Length >= 2 => Encoding.Unicode.GetString(bytes).TrimEnd('\0').Trim(),
        _ => null,
    };
}

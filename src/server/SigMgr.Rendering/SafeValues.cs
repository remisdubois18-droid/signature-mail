using System;
using System.Text;
using System.Text.RegularExpressions;

namespace SigMgr.Rendering;

/// <summary>Validation stricte des valeurs injectées dans le HTML (couleurs, polices, liens).</summary>
internal static partial class SafeValues
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorPattern();

    [GeneratedRegex("^[A-Za-z0-9 ,'\\-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex FontFamilyPattern();

    [GeneratedRegex("^[^@\\s<>\"'(),;:\\\\]+@[^@\\s<>\"'(),;:\\\\]+\\.[^@\\s<>\"'(),;:\\\\]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    public static bool IsColor(string? value) => value is not null && ColorPattern().IsMatch(value);

    public static bool IsFontFamily(string? value) => value is not null && FontFamilyPattern().IsMatch(value);

    /// <summary>URL absolue http(s), sans identifiants ni caractères de contrôle. Renvoie la forme normalisée.</summary>
    public static bool TryHttpUrl(string? value, bool requireHttps, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2000)
        {
            return false;
        }

        string candidate = value.Trim();
        foreach (char c in candidate)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c == '"' || c == '<' || c == '>')
            {
                return false;
            }
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        bool schemeOk = uri.Scheme == Uri.UriSchemeHttps || (!requireHttps && uri.Scheme == Uri.UriSchemeHttp);
        if (!schemeOk || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        normalized = uri.AbsoluteUri;
        return true;
    }

    /// <summary>Lien <c>tel:</c> composé uniquement de chiffres et d'un « + » initial ; nul si moins de 3 chiffres.</summary>
    public static string? PhoneHref(string value)
    {
        var digits = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                digits.Append(c);
            }
            else if (c == '+' && digits.Length == 0)
            {
                digits.Append(c);
            }
        }

        int count = digits.Length - (digits.Length > 0 && digits[0] == '+' ? 1 : 0);
        return count >= 3 ? "tel:" + digits : null;
    }

    public static string? MailtoHref(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= 254 && EmailPattern().IsMatch(trimmed) ? "mailto:" + trimmed : null;
    }
}

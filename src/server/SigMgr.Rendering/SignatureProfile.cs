using System;
using System.Collections.Generic;

namespace SigMgr.Rendering;

/// <summary>
/// Profil normalisé d'un expéditeur, issu de n'importe quelle source d'annuaire (ADR-013).
/// Les noms de champs sont insensibles à la casse.
/// </summary>
public sealed class SignatureProfile
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

    public SignatureProfile()
    {
    }

    public SignatureProfile(IEnumerable<KeyValuePair<string, string?>> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        foreach (KeyValuePair<string, string?> field in fields)
        {
            Set(field.Key, field.Value);
        }
    }

    public IReadOnlyDictionary<string, string> Values => values;

    /// <summary>Définit un champ ; une valeur vide ou composée d'espaces équivaut à une absence.</summary>
    public SignatureProfile Set(string field, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        string trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            values.Remove(field);
        }
        else
        {
            values[field] = trimmed;
        }

        return this;
    }

    public string Get(string field) => values.TryGetValue(field, out string? value) ? value : string.Empty;
}

/// <summary>Champs normalisés connus. Les champs personnalisés sont préfixés par <c>ext.</c>.</summary>
public static class ProfileFields
{
    public const string DisplayName = "displayName";
    public const string GivenName = "givenName";
    public const string Surname = "surname";
    public const string JobTitle = "jobTitle";
    public const string Department = "department";
    public const string Company = "company";
    public const string Email = "email";
    public const string Telephone = "telephone";

    /// <summary>Téléphone interne (numéro court, poste).</summary>
    public const string InternalPhone = "internalPhone";
    public const string Mobile = "mobile";
    public const string Office = "office";
    public const string Street = "street";
    public const string PostalCode = "postalCode";
    public const string City = "city";
    public const string Country = "country";
    public const string Website = "website";
    public const string CustomPrefix = "ext.";

    public static IReadOnlyList<string> All { get; } =
    [
        DisplayName, GivenName, Surname, JobTitle, Department, Company, Email, Telephone, InternalPhone, Mobile,
        Office, Street, PostalCode, City, Country, Website,
    ];

    public static bool IsKnown(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase) && field.Length > CustomPrefix.Length)
        {
            return true;
        }

        foreach (string known in All)
        {
            if (string.Equals(known, field, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

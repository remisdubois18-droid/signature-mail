using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport;

/// <summary>Ligne rejetée lors d'un import, avec un message compréhensible.</summary>
/// <param name="Line">Numéro de ligne dans le fichier (1 = en-tête).</param>
/// <param name="Message">Explication.</param>
public sealed record ImportError(int Line, string Message);

public sealed record ImportResult(IReadOnlyList<DirectoryRecord> Records, IReadOnlyList<ImportError> Errors, IReadOnlyList<string> IgnoredColumns)
{
    /// <summary>Données présentes dans le fichier (champs de signature et <c>groups</c>, <c>aliases</c>, <c>kind</c>, <c>enabled</c>) :
    /// une fusion ne modifie que celles-ci.</summary>
    public IReadOnlyList<string> Columns { get; init; } = [];
}

/// <summary>
/// Import d'annuaire depuis un fichier CSV tel que l'exporte Excel : séparateur « ; » ou « , » détecté,
/// UTF-8 (avec ou sans BOM) ou Windows-1252, guillemets RFC 4180, en-têtes en français ou en anglais.
/// Colonnes reconnues : email (obligatoire), nom affiché, prénom, nom, fonction, service, société,
/// téléphone, mobile, bureau, adresse, code postal, ville, pays, site, groupes, alias, type, actif.
/// Toute autre colonne devient un champ personnalisé <c>ext.&lt;nom&gt;</c>.
/// </summary>
public static class CsvDirectoryImporter
{
    public const int MaxRows = 50_000;

    private static readonly Dictionary<string, string> Columns = BuildColumnMap();

    public static ImportResult Import(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        string text = Decode(content);
        var errors = new List<ImportError>();
        List<List<string>> rows = Parse(text, DetectSeparator(text));
        if (rows.Count == 0)
        {
            return new ImportResult([], [new ImportError(1, "Fichier vide.")], []);
        }

        List<string> header = rows[0];
        var mapping = new string?[header.Count];
        var ignored = new List<string>();
        for (int c = 0; c < header.Count; c++)
        {
            string key = Normalize(header[c]);
            if (key.Length == 0)
            {
                continue;
            }

            if (Columns.TryGetValue(key, out string? field))
            {
                mapping[c] = field;
            }
            else
            {
                string custom = new([.. key.Where(char.IsAsciiLetterOrDigit)]);
                if (custom.Length > 0)
                {
                    mapping[c] = ProfileFields.CustomPrefix + custom;
                }
                else
                {
                    ignored.Add(header[c]);
                }
            }
        }

        if (!mapping.Contains("email"))
        {
            return new ImportResult([], [new ImportError(1, "Colonne « email » introuvable. Colonnes lues : " + string.Join(", ", header))], ignored);
        }

        string[] columns = [.. mapping.Where(m => m is not null && m != "email").Select(m => m!).Distinct(StringComparer.OrdinalIgnoreCase)];
        var records = new List<DirectoryRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int r = 1; r < rows.Count; r++)
        {
            int lineNumber = r + 1;
            if (r > MaxRows)
            {
                errors.Add(new ImportError(lineNumber, "Limite de " + MaxRows.ToString(CultureInfo.InvariantCulture) + " lignes atteinte : lignes suivantes ignorées."));
                break;
            }

            List<string> row = rows[r];
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var record = new DirectoryRecord { Source = DirectorySource.File };
            for (int c = 0; c < Math.Min(row.Count, mapping.Length); c++)
            {
                string value = DirectoryCsv.UnescapeCell(row[c].Trim());
                string? field = mapping[c];
                if (field is null || value.Length == 0)
                {
                    continue;
                }

                switch (field)
                {
                    case "email":
                        record.Email = value.ToLowerInvariant();
                        break;
                    case "groups":
                        record.Groups = SplitList(value);
                        break;
                    case "aliases":
                        record.Aliases = [.. SplitList(value).Select(a => a.ToLowerInvariant())];
                        break;
                    case "kind":
                        record.Kind = ParseKind(value);
                        break;
                    case "enabled":
                        record.Enabled = !IsFalse(value);
                        break;
                    default:
                        record.Fields[field] = value;
                        break;
                }
            }

            if (!LooksLikeEmail(record.Email))
            {
                errors.Add(new ImportError(lineNumber, "Adresse e-mail absente ou invalide : « " + record.Email + " »."));
                continue;
            }

            if (!seen.Add(record.Email))
            {
                errors.Add(new ImportError(lineNumber, "Adresse en double : " + record.Email + " (ligne ignorée)."));
                continue;
            }

            record.Id = record.Email;
            if (!record.Fields.ContainsKey(ProfileFields.DisplayName))
            {
                string composed = string.Join(" ", new[] { Get(record, ProfileFields.GivenName), Get(record, ProfileFields.Surname) }.Where(s => s.Length > 0));
                if (composed.Length > 0)
                {
                    record.Fields[ProfileFields.DisplayName] = composed;
                }
            }

            records.Add(record);
        }

        return new ImportResult(records, errors, ignored) { Columns = columns };
    }

    internal static string Decode(byte[] content)
    {
        if (content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            // Export Excel français classique : Windows-1252.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(content);
        }
    }

    internal static char DetectSeparator(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        string firstLine = end < 0 ? text : text[..end];
        return firstLine.Count(c => c == ';') >= firstLine.Count(c => c == ',') && firstLine.Contains(';', StringComparison.Ordinal) ? ';' : ',';
    }

    /// <summary>Analyse RFC 4180 : champs entre guillemets, guillemets doublés, retours à la ligne dans un champ.</summary>
    internal static List<List<string>> Parse(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (c == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    private static Dictionary<string, string> BuildColumnMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string field, params string[] names)
        {
            foreach (string name in names)
            {
                map[Normalize(name)] = field;
            }
        }

        Add("email", "email", "e-mail", "mail", "courriel", "adresse e-mail", "adresse mail", "adresse email");
        Add(ProfileFields.DisplayName, "displayName", "nom affiché", "nom complet", "nom d'affichage");
        Add(ProfileFields.GivenName, "givenName", "prénom", "firstname");
        Add(ProfileFields.Surname, "surname", "sn", "nom", "lastname", "nom de famille");
        Add(ProfileFields.JobTitle, "jobTitle", "title", "fonction", "titre", "poste");
        Add(ProfileFields.Department, "department", "service", "département", "direction");
        Add(ProfileFields.Company, "company", "société", "entreprise", "organisation");
        Add(ProfileFields.Telephone, "telephone", "téléphone", "tel", "tél", "téléphone fixe", "telephoneNumber");
        Add(ProfileFields.InternalPhone, "internalPhone", "téléphone interne", "tel interne", "tél interne", "tél. interne", "poste téléphonique", "numéro court", "ipPhone");
        Add(ProfileFields.Mobile, "mobile", "portable", "téléphone mobile", "gsm");
        Add(ProfileFields.Office, "office", "bureau", "site", "physicalDeliveryOfficeName");
        Add(ProfileFields.Street, "street", "adresse", "rue", "adresse postale", "streetAddress");
        Add(ProfileFields.PostalCode, "postalCode", "code postal", "cp");
        Add(ProfileFields.City, "city", "ville", "l");
        Add(ProfileFields.Country, "country", "pays", "co");
        Add(ProfileFields.Website, "website", "site web", "site internet", "url");
        Add("groups", "groups", "groupes", "groupe");
        Add("aliases", "aliases", "alias", "proxyAddresses", "adresses secondaires");
        Add("kind", "kind", "type", "type de boîte");
        Add("enabled", "enabled", "actif", "active");
        return map;
    }

    /// <summary>Clé de comparaison d'en-tête : minuscules, sans accents, sans espaces ni ponctuation.</summary>
    private static string Normalize(string header)
    {
        string decomposed = header.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    private static List<string> SplitList(string value) =>
        [.. value.Split([';', ',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static PersonKind ParseKind(string value) => Normalize(value) switch
    {
        "partagee" or "partage" or "shared" or "sharedmailbox" or "boitepartagee" => PersonKind.SharedMailbox,
        "service" or "technique" or "compte technique" or "comptetechnique" => PersonKind.Service,
        _ => PersonKind.User,
    };

    private static bool IsFalse(string value) => Normalize(value) is "non" or "no" or "false" or "faux" or "0" or "inactif" or "desactive";

    internal static bool LooksLikeEmail(string value)
    {
        int at = value.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == value.LastIndexOf('@') && value.IndexOf('.', at) > at + 1 && !value.EndsWith('.') && value.Length <= 254
            && !value.Any(c => char.IsWhiteSpace(c) || c is '<' or '>' or '"' or '\'' or ',' or ';');
    }

    private static string Get(DirectoryRecord record, string field) => record.Fields.TryGetValue(field, out string? v) ? v : string.Empty;
}

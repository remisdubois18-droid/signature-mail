using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport;

/// <summary>
/// Export de l'annuaire en CSV lisible par Excel (UTF-8 avec BOM, séparateur « ; ») et réimportable tel quel
/// par <see cref="CsvDirectoryImporter"/>. Protection contre l'injection de formules dans le tableur.
/// </summary>
public static class DirectoryCsv
{
    /// <summary>En-têtes français, reconnus par l'import.</summary>
    private static readonly (string Field, string Header)[] FieldColumns =
    [
        (ProfileFields.DisplayName, "Nom affiché"), (ProfileFields.GivenName, "Prénom"), (ProfileFields.Surname, "Nom"),
        (ProfileFields.JobTitle, "Fonction"), (ProfileFields.Department, "Service"), (ProfileFields.Company, "Société"),
        (ProfileFields.Telephone, "Téléphone"), (ProfileFields.InternalPhone, "Téléphone interne"), (ProfileFields.Mobile, "Mobile"), (ProfileFields.Office, "Bureau"),
        (ProfileFields.Street, "Adresse"), (ProfileFields.PostalCode, "Code postal"), (ProfileFields.City, "Ville"),
        (ProfileFields.Country, "Pays"), (ProfileFields.Website, "Site web"),
    ];

    public static byte[] Export(IEnumerable<DirectoryRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        List<DirectoryRecord> list = [.. records];
        string[] custom = [.. list.SelectMany(r => r.Fields.Keys)
            .Where(k => k.StartsWith(ProfileFields.CustomPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[ProfileFields.CustomPrefix.Length..])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];

        var text = new StringBuilder();
        var header = new List<string> { "Adresse e-mail" };
        header.AddRange(FieldColumns.Select(c => c.Header));
        header.AddRange(["Groupes", "Alias", "Type", "Actif"]);
        header.AddRange(custom);
        AppendRow(text, header);

        foreach (DirectoryRecord record in list.OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new List<string> { record.Email };
            row.AddRange(FieldColumns.Select(c => record.Fields.TryGetValue(c.Field, out string? v) ? v : string.Empty));
            row.Add(string.Join(" | ", record.Groups));
            row.Add(string.Join(" | ", record.Aliases));
            row.Add(KindLabel(record.Kind));
            row.Add(record.Enabled ? "oui" : "non");
            row.AddRange(custom.Select(c => record.Fields.TryGetValue(ProfileFields.CustomPrefix + c, out string? v) ? v : string.Empty));
            AppendRow(text, row);
        }

        byte[] bom = [0xEF, 0xBB, 0xBF];
        return [.. bom, .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    public static string KindLabel(PersonKind kind) => kind switch
    {
        PersonKind.SharedMailbox => "Boîte partagée",
        PersonKind.Service => "Compte technique",
        _ => "Utilisateur",
    };

    /// <summary>
    /// Neutralise une cellule qu'un tableur prendrait pour une formule (« = », « @ », « + » ou « - » suivis d'autre chose
    /// qu'un numéro de téléphone) en la préfixant d'une apostrophe. Les numéros (« +33 1 23 45 67 89 ») restent intacts.
    /// </summary>
    public static string EscapeCell(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
        {
            return value;
        }

        char first = value[0];
        bool risky = first is '=' or '@' or '\t' or '\r'
            || (first is '+' or '-' && !value.All(c => char.IsAsciiDigit(c) || c is ' ' or '+' or '-' or '.' or '(' or ')'));
        return risky ? "'" + value : value;
    }

    /// <summary>Retire l'apostrophe ajoutée par <see cref="EscapeCell"/> (aller-retour export → import sans perte).</summary>
    public static string UnescapeCell(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length >= 2 && value[0] == '\'' && value[1] is '=' or '@' or '+' or '-' or '\t' or '\r' ? value[1..] : value;
    }

    private static void AppendRow(StringBuilder text, IEnumerable<string> cells)
    {
        text.Append(string.Join(';', cells.Select(Quote))).Append("\r\n");
    }

    private static string Quote(string value)
    {
        string safe = EscapeCell(value);
        return safe.IndexOfAny([';', '"', '\r', '\n', ',']) >= 0 ? "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : safe;
    }
}

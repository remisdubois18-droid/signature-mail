using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SigMgr.Rendering;
using SigMgr.Server.DirectoryImport;

namespace SigMgr.Server.Workspace;

/// <summary>Fiche saisie dans « Essayer dans mon Outlook » : l'adresse vient d'Outlook (agent), le reste de l'utilisateur.</summary>
public sealed record PersonRequest(string? Email, string? DisplayName, string? JobTitle, string? Company, string? Telephone);

public sealed partial class WorkspaceStore
{
    public const int MaxPersonFieldLength = 100;

    /// <summary>
    /// Ajoute (ou met à jour) une personne de l'annuaire pour l'essai dans Outlook, sans groupe : elle reçoit la signature
    /// de la règle « Tous les utilisateurs ». Toute association de ce compte à une autre personne est retirée.
    /// </summary>
    /// <exception cref="ArgumentException">Adresse, nom ou téléphone invalide (message en français).</exception>
    public async Task<DirectoryRecord> SavePersonAsync(PersonRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string email = (request.Email ?? string.Empty).Trim();
        string name = Clean(request.DisplayName);
        string title = Clean(request.JobTitle);
        string company = Clean(request.Company);
        string phone = Clean(request.Telephone);
        if (!CsvDirectoryImporter.LooksLikeEmail(email))
        {
            throw new ArgumentException("Adresse e-mail invalide : " + email);
        }

        if (name.Length == 0)
        {
            throw new ArgumentException("Indiquez votre nom (par exemple « Marie Durand »).");
        }

        if (phone.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '+' or '.' or '-' or '(' or ')')) || phone.Length > 30)
        {
            throw new ArgumentException("Téléphone : chiffres, espaces et + uniquement (par exemple « 06 12 34 56 78 »).");
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<DirectoryRecord> directory = GetDirectory();
            DirectoryRecord? record = directory.FirstOrDefault(p => p.Email.Equals(email, StringComparison.OrdinalIgnoreCase)
                || p.Aliases.Any(a => a.Equals(email, StringComparison.OrdinalIgnoreCase)));
            if (record is null)
            {
                record = new DirectoryRecord { Id = email.ToLowerInvariant(), Email = email };
                directory.Add(record);
            }

            string[] parts = name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            SetField(record, ProfileFields.DisplayName, name);
            SetField(record, ProfileFields.GivenName, parts[0]);
            SetField(record, ProfileFields.Surname, parts.Length > 1 ? parts[1] : string.Empty);
            SetField(record, ProfileFields.JobTitle, title);
            SetField(record, ProfileFields.Company, company);
            SetField(record, ProfileFields.Telephone, phone);
            record.Enabled = true;
            Write("directory.json", directory);

            Dictionary<string, string> mappings = GetAccountMappings();
            foreach (string account in mappings.Keys.Where(k => k.Equals(email, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                mappings.Remove(account);
            }

            Write("account-mappings.json", mappings);
            return record;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string Clean(string? value)
    {
        string text = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > MaxPersonFieldLength || text.Any(char.IsControl))
        {
            throw new ArgumentException("Texte trop long (" + MaxPersonFieldLength + " caractères au plus).");
        }

        return text;
    }

    private static void SetField(DirectoryRecord record, string field, string value)
    {
        if (value.Length == 0)
        {
            record.Fields.Remove(field);
        }
        else
        {
            record.Fields[field] = value;
        }
    }
}

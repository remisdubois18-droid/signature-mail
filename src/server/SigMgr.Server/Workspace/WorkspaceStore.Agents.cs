using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SigMgr.Agent;

namespace SigMgr.Server.Workspace;

/// <summary>Réglages envoyés aux agents.</summary>
public sealed class AgentSettings
{
    /// <summary>Mode strict : masquer dans Outlook les autres signatures (mises de côté par l'agent, restaurées en désactivant).</summary>
    public bool HideOtherSignatures { get; set; }
}

/// <summary>Poste équipé de l'agent, tel que la console le connaît (dernier contact, état de chaque compte Outlook).</summary>
public sealed class AgentRecord
{
    public string AgentId { get; set; } = string.Empty;

    public string Machine { get; set; } = string.Empty;

    public string User { get; set; } = string.Empty;

    public string? OfficeVersion { get; set; }

    public List<string> Accounts { get; set; } = [];

    public DateTimeOffset FirstSeenUtc { get; set; }

    public DateTimeOffset LastSeenUtc { get; set; }

    public long AppliedVersion { get; set; }

    public List<AgentAccountStatus> Statuses { get; set; } = [];

    public int Corrections { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>Agents de poste : présentation, comptes rendus, correspondances de comptes, paquets à télécharger.</summary>
public sealed partial class WorkspaceStore
{
    private const int MaxAgents = 5000;
    private const int MaxAccounts = 50;

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex AgentIdPattern();

    [GeneratedRegex(@"^[^@\s<>""]{1,200}@[^@\s<>""]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    /// <summary>Clé publique de publication et identifiant d'installation, pour le premier contact d'un agent.</summary>
    public AgentBootstrap AgentBootstrap()
    {
        using JsonDocument key = JsonDocument.Parse(keys.PublicKeyFileContent());
        JsonElement root = key.RootElement;
        return new AgentBootstrap(Info.InstallationId,
            new AgentPublicKey(root.GetProperty("keyId").GetString()!, root.GetProperty("x").GetString()!, root.GetProperty("y").GetString()!));
    }

    public List<AgentRecord> GetAgents() => Read<List<AgentRecord>>("agents.json") ?? [];

    public Dictionary<string, string> GetAccountMappings() =>
        new(Read<Dictionary<string, string>>("account-mappings.json") ?? [], StringComparer.OrdinalIgnoreCase);

    /// <exception cref="ArgumentException">Présentation invalide.</exception>
    public async Task<AgentConfiguration> AgentCheckInAsync(AgentCheckIn checkIn)
    {
        ArgumentNullException.ThrowIfNull(checkIn);
        if (!AgentIdPattern().IsMatch(checkIn.AgentId ?? string.Empty))
        {
            throw new ArgumentException("Identifiant d'agent invalide.");
        }

        List<string> accounts = (checkIn.Accounts ?? []).Where(a => a is not null && AddressPattern().IsMatch(a)).Take(MaxAccounts).ToList();
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = GetAgents();
            AgentRecord? record = agents.FirstOrDefault(a => a.AgentId == checkIn.AgentId);
            if (record is null)
            {
                if (agents.Count >= MaxAgents)
                {
                    throw new ArgumentException("Nombre maximal de postes atteint.");
                }

                record = new AgentRecord { AgentId = checkIn.AgentId!, FirstSeenUtc = DateTimeOffset.UtcNow };
                agents.Add(record);
            }

            record.Machine = Clip(checkIn.Machine);
            record.User = Clip(checkIn.User);
            record.OfficeVersion = checkIn.OfficeVersion is null ? null : Clip(checkIn.OfficeVersion);
            record.Accounts = accounts;
            record.LastSeenUtc = DateTimeOffset.UtcNow;
            Write("agents.json", agents);
        }
        finally
        {
            gate.Release();
        }

        Dictionary<string, string> mappings = GetAccountMappings();
        return new AgentConfiguration(Info.LastPublishedVersion,
            accounts.Where(mappings.ContainsKey).ToDictionary(a => a, a => mappings[a], StringComparer.OrdinalIgnoreCase))
        {
            HideOtherSignatures = GetAgentSettings().HideOtherSignatures,
        };
    }

    /// <summary>Réglages communs aux agents (mode poste : un seul jeu de réglages).</summary>
    public AgentSettings GetAgentSettings() => Read<AgentSettings>("agent-settings.json") ?? new AgentSettings();

    public async Task SetAgentSettingsAsync(AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Write("agent-settings.json", settings);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> AgentReportAsync(AgentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<AgentRecord> agents = GetAgents();
            AgentRecord? record = agents.FirstOrDefault(a => a.AgentId == report.AgentId);
            if (record is null)
            {
                return false;
            }

            record.AppliedVersion = report.AppliedVersion;
            record.Statuses = (report.Accounts ?? []).Take(MaxAccounts)
                .Select(s => new AgentAccountStatus(Clip(s.Account), s.AppliedAddress is null ? null : Clip(s.AppliedAddress), s.SignatureName is null ? null : Clip(s.SignatureName), Clip(s.Status), Clip(s.Detail)))
                .ToList();
            record.Corrections = Math.Max(0, report.Corrections);
            record.Message = Clip(report.Message);
            record.LastSeenUtc = DateTimeOffset.UtcNow;
            Write("agents.json", agents);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Associe un compte Outlook à une adresse de l'annuaire (vide : retire l'association).</summary>
    /// <exception cref="ArgumentException">Adresse inconnue de l'annuaire.</exception>
    public async Task SetAccountMappingAsync(string account, string? address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (!string.IsNullOrWhiteSpace(address) && !GetDirectory().Any(p => p.Email.Equals(address, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Adresse absente de l'annuaire : " + address);
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Dictionary<string, string> mappings = GetAccountMappings();
            if (string.IsNullOrWhiteSpace(address))
            {
                mappings.Remove(account.Trim());
            }
            else
            {
                mappings[account.Trim()] = address.Trim();
            }

            Write("account-mappings.json", mappings);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Archive ZIP du paquet signé d'une version (téléchargée par les agents), ou <c>null</c>.</summary>
    public byte[]? BuildPackageArchive(long version)
    {
        string package = PackageDirectory(version);
        if (!Directory.Exists(package))
        {
            return null;
        }

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                zip.CreateEntryFromFile(file, Path.GetRelativePath(package, file).Replace('\\', '/'), CompressionLevel.Optimal);
            }
        }

        return buffer.ToArray();
    }

    private static string Clip(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        return text.Length > 320 ? text[..320] : text;
    }

    internal static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);
}

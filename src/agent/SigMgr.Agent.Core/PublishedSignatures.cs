using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>Contenu utile d'un paquet de publication déjà vérifié : qui reçoit quelle signature.</summary>
public sealed class PublishedSignatures
{
    private readonly Dictionary<string, Assignment> assignments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Period>> periods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Variant> variants = new(StringComparer.Ordinal);

    public sealed record Assignment(string Address, string Action, string? VariantId)
    {
        /// <summary>Changements programmés (règles temporaires).</summary>
        public List<Period>? Periods { get; init; }
    }

    public sealed record Period(DateTimeOffset From, DateTimeOffset? Until, string Action, string? VariantId);

    public sealed record Variant(string Id, string Html, string Text);

    private sealed record AssignmentsFile(long Version, List<Assignment> Assignments);

    private sealed record VariantsFile(long Version, List<Variant> Variants);

    public long Version { get; private set; }

    public static PublishedSignatures Load(string packageDirectory)
    {
        ArgumentNullException.ThrowIfNull(packageDirectory);
        var result = new PublishedSignatures();
        AssignmentsFile a = JsonSerializer.Deserialize<AssignmentsFile>(File.ReadAllBytes(Path.Combine(packageDirectory, "data", "assignments.json")), HttpAgentServer.Json)
            ?? throw new InvalidDataException("assignments.json vide");
        VariantsFile v = JsonSerializer.Deserialize<VariantsFile>(File.ReadAllBytes(Path.Combine(packageDirectory, "data", "variants.json")), HttpAgentServer.Json)
            ?? throw new InvalidDataException("variants.json vide");
        result.Version = a.Version;
        foreach (Variant variant in v.Variants)
        {
            result.variants[variant.Id] = variant;
        }

        foreach (Assignment assignment in a.Assignments)
        {
            result.assignments[assignment.Address.Trim()] = assignment;
            if (assignment.Periods is { Count: > 0 })
            {
                result.periods[assignment.Address.Trim()] = assignment.Periods;
            }
        }

        return result;
    }

    /// <summary>Affectation en vigueur à l'instant donné (période programmée en cours, sinon affectation de base).</summary>
    public Assignment? Find(string address, DateTimeOffset at)
    {
        string key = address.Trim();
        Assignment? assignment = assignments.GetValueOrDefault(key);
        Period? current = periods.GetValueOrDefault(key)?.FirstOrDefault(p => p.From <= at && (p.Until is null || at < p.Until));
        return assignment is null || current is null ? assignment : new Assignment(assignment.Address, current.Action, current.VariantId);
    }

    public Variant? VariantFor(Assignment assignment) =>
        assignment?.VariantId is { } id ? variants.GetValueOrDefault(id) : null;
}

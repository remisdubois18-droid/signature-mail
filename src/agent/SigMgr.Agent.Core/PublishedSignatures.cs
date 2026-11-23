using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SigMgr.Signature.Core.Assets;

namespace SigMgr.Agent;

/// <summary>Contenu utile d'un paquet de publication déjà vérifié : qui reçoit quelle signature.</summary>
public sealed class PublishedSignatures
{
    private readonly Dictionary<string, Assignment> assignments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Period>> periods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Variant> variants = new(StringComparer.Ordinal);
    private string packageDirectory = string.Empty;

    public sealed record Assignment(string Address, string Action, string? VariantId)
    {
        /// <summary>Changements programmés (règles temporaires).</summary>
        public List<Period>? Periods { get; init; }
    }

    public sealed record Period(DateTimeOffset From, DateTimeOffset? Until, string Action, string? VariantId);

    public sealed record Variant(string Id, string Html, string Text)
    {
        /// <summary>« appendToPersonal » : complément ajouté sous la signature personnelle de la personne.</summary>
        public string? Placement { get; init; }

        /// <summary>Images du paquet à retirer de la signature personnelle quand on les y reconnaît.</summary>
        public List<string>? RemoveImages { get; init; }

        /// <summary>Retirer toutes les images de la signature personnelle (le texte est conservé).</summary>
        public bool? RemoveAllImages { get; init; }

        public bool IsComplement => string.Equals(Placement, "appendToPersonal", StringComparison.Ordinal);
    }

    private sealed record AssignmentsFile(long Version, List<Assignment> Assignments);

    private sealed record VariantsFile(long Version, List<Variant> Variants);

    public long Version { get; private set; }

    public static PublishedSignatures Load(string packageDirectory)
    {
        ArgumentNullException.ThrowIfNull(packageDirectory);
        var result = new PublishedSignatures { packageDirectory = packageDirectory };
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

    /// <summary>Contenu des images à retirer de la signature personnelle (complément), lues dans le paquet vérifié.</summary>
    public IReadOnlyList<byte[]> RemovedImagesFor(Variant variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        return [.. (variant.RemoveImages ?? [])
            .Where(SignatureAssets.IsValidName)
            .Select(name => Path.Combine(packageDirectory, SignatureAssets.PackageDirectory, name))
            .Where(File.Exists)
            .Select(File.ReadAllBytes)];
    }

    /// <summary>Images (choisies sur le PC dans la console) utilisées par une signature : nom → contenu du paquet vérifié.</summary>
    public IReadOnlyDictionary<string, byte[]> ImagesFor(Variant variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        var images = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string name in SignatureAssets.Find(variant.Html))
        {
            string path = Path.Combine(packageDirectory, SignatureAssets.PackageDirectory, name);
            if (File.Exists(path))
            {
                images[name] = File.ReadAllBytes(path);
            }
        }

        return images;
    }
}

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

        /// <summary>
        /// Signatures que la personne peut choisir pour la journée (« Aujourd'hui je travaille pour… »), signature automatique
        /// comprise : identifiants de variantes. Présent seulement à partir de deux ; absent des paquets plus anciens.
        /// </summary>
        public List<string>? Alternatives { get; init; }
    }

    public sealed record Period(DateTimeOffset From, DateTimeOffset? Until, string Action, string? VariantId)
    {
        /// <summary>
        /// Jours de la semaine où la période s'applique (norme ISO : 1 = lundi … 7 = dimanche), selon la date du PC.
        /// Absent (ou vide) : tous les jours.
        /// </summary>
        public List<int>? Days { get; init; }

        /// <summary>Vrai si la période vaut pour ce jour de la semaine (ISO).</summary>
        public bool AppliesOn(int isoDay) => Days is not { Count: > 0 } || Days.Contains(isoDay);
    }

    public sealed record Variant(string Id, string Html, string Text)
    {
        /// <summary>Nom affiché de la signature (ex. « Pôle Culture ») ; absent des paquets plus anciens.</summary>
        public string? Name { get; init; }

        /// <summary>« appendToPersonal » : complément ajouté sous la signature personnelle de la personne.</summary>
        public string? Placement { get; init; }

        /// <summary>Images du paquet à retirer de la signature personnelle quand on les y reconnaît.</summary>
        public List<string>? RemoveImages { get; init; }

        /// <summary>Retirer toutes les images de la signature personnelle (le texte est conservé).</summary>
        public bool? RemoveAllImages { get; init; }

        public bool IsComplement => string.Equals(Placement, "appendToPersonal", StringComparison.Ordinal);

        /// <summary>Nom montré à la personne : celui de la console, sinon l'identifiant de la variante.</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name.Trim();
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

    /// <summary>Jour de la semaine (ISO : 1 = lundi … 7 = dimanche) de l'instant donné, à l'heure du PC.</summary>
    public static int IsoDay(DateTimeOffset at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DayOfWeek day = TimeZoneInfo.ConvertTime(at, zone).DayOfWeek;
        return day == DayOfWeek.Sunday ? 7 : (int)day;
    }

    /// <summary>
    /// Affectation en vigueur à l'instant donné : la première période programmée en cours (et valable ce jour de la
    /// semaine, à l'heure du PC), sinon l'affectation de base.
    /// </summary>
    /// <param name="zone">Fuseau horaire du PC (null : celui de Windows) : il donne le jour de la semaine.</param>
    public Assignment? Find(string address, DateTimeOffset at, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        string key = address.Trim();
        Assignment? assignment = assignments.GetValueOrDefault(key);
        int day = IsoDay(at, zone ?? TimeZoneInfo.Local);
        Period? current = periods.GetValueOrDefault(key)?.FirstOrDefault(p => p.From <= at && (p.Until is null || at < p.Until) && p.AppliesOn(day));
        return assignment is null || current is null
            ? assignment
            : new Assignment(assignment.Address, current.Action, current.VariantId) { Alternatives = assignment.Alternatives };
    }

    /// <summary>
    /// Signatures que la personne de cette adresse peut choisir pour la journée (variantes présentes dans le paquet,
    /// dans l'ordre de la console) ; vide s'il y en a moins de deux.
    /// </summary>
    public IReadOnlyList<string> AlternativesFor(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        List<string> found = [.. (assignments.GetValueOrDefault(address.Trim())?.Alternatives ?? [])
            .Where(id => id is not null && variants.ContainsKey(id))
            .Distinct(StringComparer.Ordinal)];
        return found.Count >= 2 ? found : [];
    }

    /// <summary>Prochain début ou fin de période programmée de cette adresse après l'instant donné, ou <c>null</c>.</summary>
    public DateTimeOffset? NextBoundary(string address, DateTimeOffset after)
    {
        ArgumentNullException.ThrowIfNull(address);
        DateTimeOffset? next = null;
        foreach (Period period in periods.GetValueOrDefault(address.Trim()) ?? [])
        {
            foreach (DateTimeOffset? boundary in new[] { period.From, period.Until })
            {
                if (boundary is { } t && t > after && (next is null || t < next))
                {
                    next = t;
                }
            }
        }

        return next;
    }

    public Variant? VariantFor(Assignment assignment) =>
        assignment?.VariantId is { } id ? variants.GetValueOrDefault(id) : null;

    /// <summary>Variante du paquet d'après son identifiant, ou <c>null</c>.</summary>
    public Variant? VariantById(string? id) => id is null ? null : variants.GetValueOrDefault(id);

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

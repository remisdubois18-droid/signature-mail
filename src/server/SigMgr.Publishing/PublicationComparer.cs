using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SigMgr.Publishing;

/// <summary>Différences d'affectation entre deux publications, adresse par adresse.</summary>
public sealed class AssignmentDiff
{
    /// <summary>Nombre d'adresses apparues (nouvelles personnes ou alias).</summary>
    public int Added { get; init; }

    /// <summary>Nombre d'adresses disparues.</summary>
    public int Removed { get; init; }

    /// <summary>Nombre d'adresses dont la signature (contenu, verrouillage ou calendrier temporaire) change.</summary>
    public int Changed { get; init; }

    /// <summary>Nombre d'adresses sans changement.</summary>
    public int Unchanged { get; init; }

    /// <summary>Premières adresses apparues (liste tronquée, triée).</summary>
    public IReadOnlyList<string> AddedAddresses { get; init; } = [];

    /// <summary>Premières adresses disparues (liste tronquée, triée).</summary>
    public IReadOnlyList<string> RemovedAddresses { get; init; } = [];

    /// <summary>Premières adresses modifiées (liste tronquée, triée).</summary>
    public IReadOnlyList<string> ChangedAddresses { get; init; } = [];
}

/// <summary>
/// Compare les affectations de deux publications. Lit le fichier <see cref="PublicationCompiler.AssignmentsFile"/>
/// d'un paquet existant sans en changer le format : seuls les champs déjà publiés sont utilisés.
/// L'identifiant de variante ne dépend pas du numéro de version : deux publications au rendu identique ont les mêmes.
/// </summary>
public static class PublicationComparer
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Affectations lues depuis le contenu de <c>data/assignments.json</c> d'un paquet publié.</summary>
    public static IReadOnlyList<PublishedAssignment> ReadAssignments(byte[] assignmentsJson)
    {
        ArgumentNullException.ThrowIfNull(assignmentsJson);
        AssignmentsDocument? document = JsonSerializer.Deserialize<AssignmentsDocument>(assignmentsJson, ReadOptions);
        return document?.Assignments ?? [];
    }

    /// <param name="previous">Affectations de la publication précédente.</param>
    /// <param name="current">Affectations de la nouvelle publication.</param>
    /// <param name="maxListed">Nombre maximal d'adresses citées par catégorie.</param>
    public static AssignmentDiff Compare(IEnumerable<PublishedAssignment> previous, IEnumerable<PublishedAssignment> current, int maxListed = 50)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        Dictionary<string, PublishedAssignment> before = Index(previous);
        Dictionary<string, PublishedAssignment> after = Index(current);

        var added = after.Keys.Where(a => !before.ContainsKey(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();
        var removed = before.Keys.Where(a => !after.ContainsKey(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();
        var changed = after.Keys.Where(a => before.TryGetValue(a, out PublishedAssignment? old) && !SameSignature(old, after[a]))
            .OrderBy(a => a, StringComparer.Ordinal).ToList();
        int common = after.Keys.Count(before.ContainsKey);

        return new AssignmentDiff
        {
            Added = added.Count,
            Removed = removed.Count,
            Changed = changed.Count,
            Unchanged = common - changed.Count,
            AddedAddresses = added.Take(Math.Max(0, maxListed)).ToList(),
            RemovedAddresses = removed.Take(Math.Max(0, maxListed)).ToList(),
            ChangedAddresses = changed.Take(Math.Max(0, maxListed)).ToList(),
        };
    }

    /// <summary>Vrai si l'adresse reçoit la même chose : même action, verrouillage, variante et calendrier temporaire.</summary>
    public static bool SameSignature(PublishedAssignment a, PublishedAssignment b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Action != b.Action || a.Lock != b.Lock || !string.Equals(a.VariantId, b.VariantId, StringComparison.Ordinal))
        {
            return false;
        }

        IReadOnlyList<PublishedPeriod> pa = a.Periods ?? [];
        IReadOnlyList<PublishedPeriod> pb = b.Periods ?? [];
        return pa.Count == pb.Count && pa.Zip(pb).All(p => SamePeriod(p.First, p.Second));
    }

    /// <summary>Vrai si deux périodes programmées sont identiques : dates, jours de la semaine, action, verrouillage, variante.</summary>
    public static bool SamePeriod(PublishedPeriod a, PublishedPeriod b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.From == b.From
            && a.Until == b.Until
            && (a.Days ?? []).SequenceEqual(b.Days ?? [])
            && a.Action == b.Action
            && a.Lock == b.Lock
            && string.Equals(a.VariantId, b.VariantId, StringComparison.Ordinal);
    }

    private static Dictionary<string, PublishedAssignment> Index(IEnumerable<PublishedAssignment> assignments)
    {
        var index = new Dictionary<string, PublishedAssignment>(StringComparer.OrdinalIgnoreCase);
        foreach (PublishedAssignment assignment in assignments.Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Address)))
        {
            index[assignment.Address.Trim().ToLowerInvariant()] = assignment;
        }

        return index;
    }

    private sealed class AssignmentsDocument
    {
        public long Version { get; set; }

        public List<PublishedAssignment>? Assignments { get; set; }
    }
}

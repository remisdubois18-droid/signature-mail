using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Fingerprinting;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Publishing;

/// <summary>Une entrée de l'annuaire normalisé : la personne (pour les règles) et son profil (pour le rendu).</summary>
public sealed record DirectoryEntry(DirectoryPerson Person, SignatureProfile Profile);

public sealed class PublicationInput
{
    public required string InstallationId { get; init; }

    public required long Version { get; init; }

    public required IReadOnlyDictionary<string, SignatureTemplate> Templates { get; init; }

    public required IReadOnlyList<SignatureRule> Rules { get; init; }

    public required IReadOnlyList<DirectoryEntry> Directory { get; init; }

    /// <summary>Jour de la publication (affectation de base) ; aujourd'hui par défaut.</summary>
    public DateOnly? Today { get; init; }

    /// <summary>Fuseau des dates des règles temporaires (minuit local) ; celui de la machine par défaut.</summary>
    public TimeZoneInfo? TimeZone { get; init; }

    /// <summary>Contenu d'une image envoyée depuis le PC (<c>asset:</c>), ou <c>null</c> si elle n'existe pas.</summary>
    public Func<string, byte[]?>? AssetLoader { get; init; }
}

/// <summary>Signature rendue, dédupliquée : plusieurs personnes au rendu identique partagent la même variante.</summary>
public sealed record PublishedVariant(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("html")] string Html,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("htmlFingerprint")] string HtmlFingerprint,
    [property: JsonPropertyName("textFingerprint")] string TextFingerprint)
{
    /// <summary>
    /// « appendToPersonal » : complément ajouté sous la signature que la personne a écrite dans Outlook (jamais
    /// remplacée). Absent : signature complète (format des paquets antérieurs inchangé).
    /// </summary>
    [JsonPropertyName("placement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placement { get; init; }

    /// <summary>Complément : images (du paquet) à retirer de la signature personnelle quand le poste les y reconnaît.</summary>
    [JsonPropertyName("removeImages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? RemoveImages { get; init; }

    public const string AppendToPersonal = "appendToPersonal";
}

/// <summary>Ce que reçoit une adresse d'envoi.</summary>
public sealed record PublishedAssignment(
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("personId")] string PersonId,
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("action")] RuleAction Action,
    [property: JsonPropertyName("lock")] LockLevel Lock,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("variantId")] string? VariantId)
{
    /// <summary>
    /// Changements programmés par des règles temporaires : à partir de <c>from</c> (inclus) et jusqu'à <c>until</c>
    /// (exclu, <c>null</c> = sans fin), cette affectation remplace celle de base. Absent si aucune règle temporaire.
    /// </summary>
    [JsonPropertyName("periods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PublishedPeriod>? Periods { get; init; }
}

/// <summary>Affectation valable sur une période (signature temporaire).</summary>
public sealed record PublishedPeriod(
    [property: JsonPropertyName("from")] DateTimeOffset From,
    [property: JsonPropertyName("until")] DateTimeOffset? Until,
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("action")] RuleAction Action,
    [property: JsonPropertyName("lock")] LockLevel Lock,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("variantId")] string? VariantId);

public enum PublicationIssueSeverity
{
    Warning,
    Error,
}

/// <summary>Problème de publication, formulé pour l'utilisateur.</summary>
/// <param name="Severity">Gravité.</param>
/// <param name="Subject">Objet concerné : « Modèle x », « Règle y », « Personne z ».</param>
/// <param name="Message">Message en français.</param>
public sealed record PublicationIssue(PublicationIssueSeverity Severity, string Subject, string Message);

public sealed class PublicationException : Exception
{
    public PublicationException()
        : this([])
    {
    }

    public PublicationException(string message)
        : base(message)
    {
        Issues = [];
    }

    public PublicationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Issues = [];
    }

    public PublicationException(IReadOnlyList<PublicationIssue> issues)
        : base("La publication est impossible : corrigez les erreurs signalées.")
    {
        Issues = issues;
    }

    public IReadOnlyList<PublicationIssue> Issues { get; }
}

public sealed class PublicationResult
{
    internal PublicationResult(
        long version,
        IReadOnlyList<PublishedAssignment> assignments,
        IReadOnlyList<PublishedVariant> variants,
        IReadOnlyList<AddressConflict> conflicts,
        IReadOnlyList<PublicationIssue> warnings,
        int skippedPersons,
        IReadOnlyList<DateOnly> scheduledChanges,
        IReadOnlyDictionary<string, byte[]> assets)
    {
        ScheduledChanges = scheduledChanges;
        Assets = assets;
        Version = version;
        Assignments = assignments;
        Variants = variants;
        Conflicts = conflicts;
        Warnings = warnings;
        SkippedPersons = skippedPersons;
    }

    public long Version { get; }

    /// <summary>Affectations triées par adresse.</summary>
    public IReadOnlyList<PublishedAssignment> Assignments { get; }

    /// <summary>Variantes triées par identifiant.</summary>
    public IReadOnlyList<PublishedVariant> Variants { get; }

    public IReadOnlyList<AddressConflict> Conflicts { get; }

    public IReadOnlyList<PublicationIssue> Warnings { get; }

    public int SkippedPersons { get; }

    /// <summary>Jours où au moins une affectation change (règles temporaires), triés.</summary>
    public IReadOnlyList<DateOnly> ScheduledChanges { get; }

    /// <summary>Images utilisées par les signatures (nom → octets), embarquées dans le paquet signé.</summary>
    public IReadOnlyDictionary<string, byte[]> Assets { get; }

    /// <summary>Variante de base (jour de la publication) d'une adresse.</summary>
    public PublishedVariant? VariantFor(string address)
    {
        PublishedAssignment? assignment = Assignments.FirstOrDefault(a => string.Equals(a.Address, address, StringComparison.OrdinalIgnoreCase));
        return assignment?.VariantId is null ? null : Variants.First(v => v.Id == assignment.VariantId);
    }
}

/// <summary>
/// Compilateur de publication (ADR-005) : règles + modèles + annuaire → variantes rendues, empreintes,
/// affectations par adresse d'envoi, puis paquet signé (ADR-006). Déterministe.
/// </summary>
public static class PublicationCompiler
{
    public const string AssignmentsFile = "data/assignments.json";
    public const string VariantsFile = "data/variants.json";
    public const string AssetsDirectory = "assets/";

    private static readonly JsonSerializerOptions PackageJson = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static PublicationResult Compile(PublicationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Version <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(input), "La version de publication doit être strictement positive.");
        }

        var errors = new List<PublicationIssue>();
        var warnings = new List<PublicationIssue>();

        foreach (KeyValuePair<string, SignatureTemplate> template in input.Templates.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            foreach (RenderIssue issue in TemplateValidator.Validate(template.Value))
            {
                var target = issue.Severity == IssueSeverity.Error ? errors : warnings;
                target.Add(new PublicationIssue(Map(issue.Severity), "Modèle « " + Name(template) + " »", issue.Location + " : " + issue.Message));
            }
        }

        var templateIds = new HashSet<string>(input.Templates.Keys, StringComparer.Ordinal);
        foreach (RuleIssue issue in RulesEngine.Validate(input.Rules, templateIds))
        {
            var target = issue.Severity == RuleIssueSeverity.Error ? errors : warnings;
            target.Add(new PublicationIssue(
                issue.Severity == RuleIssueSeverity.Error ? PublicationIssueSeverity.Error : PublicationIssueSeverity.Warning,
                string.IsNullOrEmpty(issue.RuleId) ? "Règles" : "Règle « " + issue.RuleId + " »",
                issue.Message));
        }

        if (errors.Count > 0)
        {
            throw new PublicationException(errors);
        }

        var profiles = new Dictionary<string, SignatureProfile>(StringComparer.Ordinal);
        foreach (DirectoryEntry entry in input.Directory)
        {
            profiles[entry.Person.Id] = entry.Profile;
        }

        DateOnly today = input.Today ?? DateOnly.FromDateTime(DateTime.Now);
        TimeZoneInfo zone = input.TimeZone ?? TimeZoneInfo.Local;
        CompiledAssignments compiled = RulesEngine.Compile(input.Rules, input.Directory.Select(d => d.Person), templateIds, today);
        foreach (AddressConflict conflict in compiled.Conflicts)
        {
            warnings.Add(new PublicationIssue(PublicationIssueSeverity.Warning, "Adresse " + conflict.Address,
                "Adresse partagée par deux personnes (" + conflict.FirstPersonId + ", " + conflict.SecondPersonId + ") : aucune signature n'y est associée."));
        }

        var variants = new Dictionary<string, PublishedVariant>(StringComparer.Ordinal);
        var variantByPersonAndTemplate = new Dictionary<(string PersonId, string TemplateId), string>();
        var assignments = new List<PublishedAssignment>();

        string? Variant(string personId, RuleDecision decision)
        {
            if (decision.Action != RuleAction.ApplyTemplate || decision.TemplateId is null)
            {
                return null;
            }

            var key = (personId, decision.TemplateId);
            if (!variantByPersonAndTemplate.TryGetValue(key, out string? id))
            {
                id = RenderVariant(input, decision.TemplateId, personId, profiles, variants, warnings);
                variantByPersonAndTemplate[key] = id;
            }

            return id;
        }

        // Calendrier des règles temporaires : une compilation par période, seules les différences avec la base sont gardées.
        IReadOnlyList<DateOnly> changes = RulesEngine.ChangeDates(input.Rules, today);
        var segments = changes.Select(start => (Start: start, Compiled: RulesEngine.Compile(input.Rules, input.Directory.Select(d => d.Person), templateIds, start))).ToList();
        var scheduled = new SortedSet<DateOnly>();
        foreach (AddressAssignment assignment in compiled.Assignments)
        {
            RuleDecision decision = assignment.Decision;
            var periods = new List<PublishedPeriod>();
            for (int i = 0; i < segments.Count; i++)
            {
                AddressAssignment? later = segments[i].Compiled.Assignments.FirstOrDefault(a => a.Address == assignment.Address);
                if (later is null || later.Decision == decision)
                {
                    continue;
                }

                DateTimeOffset? until = i + 1 < segments.Count ? LocalMidnight(segments[i + 1].Start, zone) : null;
                periods.Add(new PublishedPeriod(LocalMidnight(segments[i].Start, zone), until, later.Decision.RuleId, later.Decision.Action,
                    later.Decision.Lock, later.Decision.TemplateId, Variant(later.PersonId, later.Decision)));
                scheduled.Add(segments[i].Start);
                if (i + 1 < segments.Count)
                {
                    scheduled.Add(segments[i + 1].Start);
                }
            }

            assignments.Add(new PublishedAssignment(
                assignment.Address,
                assignment.PersonId,
                decision.RuleId,
                decision.Action,
                decision.Lock,
                decision.TemplateId,
                Variant(assignment.PersonId, decision))
            {
                Periods = periods.Count > 0 ? periods : null,
            });
        }

        // Images envoyées depuis le PC : embarquées dans le paquet signé ; une image absente bloque la publication.
        var assets = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string name in variants.Values.SelectMany(v => AssetReference.Find(v.Html).Concat(v.RemoveImages ?? [])).Distinct(StringComparer.Ordinal))
        {
            byte[]? content = input.AssetLoader?.Invoke(name);
            if (content is null)
            {
                throw new PublicationException([new PublicationIssue(PublicationIssueSeverity.Error, "Image " + name, "Image introuvable : choisissez-la de nouveau dans le modèle.")]);
            }

            assets[name] = content;
        }

        return new PublicationResult(
            input.Version,
            assignments,
            variants.Values.OrderBy(v => v.Id, StringComparer.Ordinal).ToList(),
            compiled.Conflicts,
            warnings,
            compiled.SkippedPersons,
            [.. scheduled],
            assets);
    }

    private static DateTimeOffset LocalMidnight(DateOnly date, TimeZoneInfo zone)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>Contenu du paquet (chemin → octets) : affectations et variantes, en JSON compact déterministe.</summary>
    public static IReadOnlyDictionary<string, byte[]> PackageFiles(PublicationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [AssignmentsFile] = JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, assignments = result.Assignments }, PackageJson),
            [VariantsFile] = JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, variants = result.Variants }, PackageJson),
        };
        foreach ((string name, byte[] content) in result.Assets)
        {
            files[AssetsDirectory + name] = content;
        }

        return files;
    }

    /// <summary>Écrit et signe le paquet de la publication.</summary>
    public static PackageManifest WritePackage(PublicationResult result, string outputDirectory, string installationId, ECDsa signingKey, string keyId, DateTimeOffset issuedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(result);
        return PackageWriter.Write(outputDirectory, installationId, result.Version, PackageFiles(result), signingKey, keyId, issuedAtUtc);
    }

    private static string RenderVariant(
        PublicationInput input,
        string templateId,
        string personId,
        Dictionary<string, SignatureProfile> profiles,
        Dictionary<string, PublishedVariant> variants,
        List<PublicationIssue> warnings)
    {
        SignatureProfile profile = profiles.TryGetValue(personId, out SignatureProfile? found) ? found : new SignatureProfile();
        RenderedSignature rendered = SignatureRenderer.Render(input.Templates[templateId], profile);
        foreach (RenderIssue warning in rendered.Warnings)
        {
            warnings.Add(new PublicationIssue(PublicationIssueSeverity.Warning, "Personne " + personId, warning.Location + " : " + warning.Message));
        }

        SignatureTemplate template = input.Templates[templateId];
        bool complement = template.Placement == TemplatePlacement.AppendToPersonal;
        List<string>? removed = complement && template.RemoveImages is { Count: > 0 } r ? [.. r.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] : null;
        string id = VariantId(templateId, rendered, complement, removed);
        if (!variants.ContainsKey(id))
        {
            variants[id] = new PublishedVariant(
                id,
                templateId,
                SignatureMarkers.Wrap(rendered.Html, id, input.Version),
                rendered.Text,
                rendered.HtmlFingerprint,
                rendered.TextFingerprint)
            {
                Placement = complement ? PublishedVariant.AppendToPersonal : null,
                RemoveImages = removed,
            };
        }

        return id;
    }

    private static string VariantId(string templateId, RenderedSignature rendered, bool complement = false, IReadOnlyList<string>? removed = null)
    {
        // Le mode complément et les images à retirer font partie de l'identité : les changer change la variante.
        string extra = complement ? "\ncomplement:" + string.Join(",", removed ?? []) : string.Empty;
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(templateId + "\n" + rendered.Html + "\n" + rendered.Text + extra));
        return "v-" + Convert.ToHexStringLower(digest, 0, 8);
    }

    private static string Name(KeyValuePair<string, SignatureTemplate> template) =>
        string.IsNullOrWhiteSpace(template.Value.Name) ? template.Key : template.Value.Name;

    private static PublicationIssueSeverity Map(IssueSeverity severity) =>
        severity == IssueSeverity.Error ? PublicationIssueSeverity.Error : PublicationIssueSeverity.Warning;
}

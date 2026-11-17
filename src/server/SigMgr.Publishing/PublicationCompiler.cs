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
}

/// <summary>Signature rendue, dédupliquée : plusieurs personnes au rendu identique partagent la même variante.</summary>
public sealed record PublishedVariant(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("html")] string Html,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("htmlFingerprint")] string HtmlFingerprint,
    [property: JsonPropertyName("textFingerprint")] string TextFingerprint);

/// <summary>Ce que reçoit une adresse d'envoi.</summary>
public sealed record PublishedAssignment(
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("personId")] string PersonId,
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
        int skippedPersons)
    {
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

        CompiledAssignments compiled = RulesEngine.Compile(input.Rules, input.Directory.Select(d => d.Person), templateIds);
        foreach (AddressConflict conflict in compiled.Conflicts)
        {
            warnings.Add(new PublicationIssue(PublicationIssueSeverity.Warning, "Adresse " + conflict.Address,
                "Adresse partagée par deux personnes (" + conflict.FirstPersonId + ", " + conflict.SecondPersonId + ") : aucune signature n'y est associée."));
        }

        var variants = new Dictionary<string, PublishedVariant>(StringComparer.Ordinal);
        var variantByPersonAndTemplate = new Dictionary<(string PersonId, string TemplateId), string>();
        var assignments = new List<PublishedAssignment>();

        foreach (AddressAssignment assignment in compiled.Assignments)
        {
            RuleDecision decision = assignment.Decision;
            string? variantId = null;
            if (decision.Action == RuleAction.ApplyTemplate && decision.TemplateId is not null)
            {
                var key = (assignment.PersonId, decision.TemplateId);
                if (!variantByPersonAndTemplate.TryGetValue(key, out variantId))
                {
                    variantId = RenderVariant(input, decision.TemplateId, assignment.PersonId, profiles, variants, warnings);
                    variantByPersonAndTemplate[key] = variantId;
                }
            }

            assignments.Add(new PublishedAssignment(
                assignment.Address,
                assignment.PersonId,
                decision.RuleId,
                decision.Action,
                decision.Lock,
                decision.TemplateId,
                variantId));
        }

        return new PublicationResult(
            input.Version,
            assignments,
            variants.Values.OrderBy(v => v.Id, StringComparer.Ordinal).ToList(),
            compiled.Conflicts,
            warnings,
            compiled.SkippedPersons);
    }

    /// <summary>Contenu du paquet (chemin → octets) : affectations et variantes, en JSON compact déterministe.</summary>
    public static IReadOnlyDictionary<string, byte[]> PackageFiles(PublicationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [AssignmentsFile] = JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, assignments = result.Assignments }, PackageJson),
            [VariantsFile] = JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, variants = result.Variants }, PackageJson),
        };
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

        string id = VariantId(templateId, rendered);
        if (!variants.ContainsKey(id))
        {
            variants[id] = new PublishedVariant(
                id,
                templateId,
                SignatureMarkers.Wrap(rendered.Html, id, input.Version),
                rendered.Text,
                rendered.HtmlFingerprint,
                rendered.TextFingerprint);
        }

        return id;
    }

    private static string VariantId(string templateId, RenderedSignature rendered)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(templateId + "\n" + rendered.Html + "\n" + rendered.Text));
        return "v-" + Convert.ToHexStringLower(digest, 0, 8);
    }

    private static string Name(KeyValuePair<string, SignatureTemplate> template) =>
        string.IsNullOrWhiteSpace(template.Value.Name) ? template.Key : template.Value.Name;

    private static PublicationIssueSeverity Map(IssueSeverity severity) =>
        severity == IssueSeverity.Error ? PublicationIssueSeverity.Error : PublicationIssueSeverity.Warning;
}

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

    /// <summary>
    /// Domaines de l'organisation (un message dont tous les destinataires y sont est « interne ») ; <c>null</c> : ceux
    /// des adresses des personnes actives de <see cref="Directory"/>.
    /// </summary>
    public IReadOnlyList<string>? InternalDomains { get; init; }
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

    /// <summary>
    /// Complément : retirer toutes les images de la signature personnelle (le texte est conservé). Absent sinon
    /// (format des paquets antérieurs inchangé).
    /// </summary>
    [JsonPropertyName("removeAllImages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RemoveAllImages { get; init; }

    /// <summary>
    /// Ajouts empilés sous la signature (modèles des bannières), pour l'affichage dans la console. Absent sans ajout
    /// (format des paquets antérieurs inchangé) ; ignoré par les postes et la passerelle.
    /// </summary>
    [JsonPropertyName("additions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Additions { get; init; }

    /// <summary>
    /// Nom affiché de la signature (nom de la signature du dessus ; « Signature personnelle » pour un complément sous la
    /// signature écrite dans Outlook) : proposé sur le PC (« Aujourd'hui je travaille pour… »). Absent dans les paquets
    /// antérieurs.
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    public const string AppendToPersonal = "appendToPersonal";

    /// <summary>Nom affiché d'un complément sans signature de l'organisation au-dessus.</summary>
    public const string PersonalName = "Signature personnelle";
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

    /// <summary>
    /// Signatures que la personne peut choisir pour la journée sur son PC (« Aujourd'hui je travaille pour… ») :
    /// variantes de toutes les signatures prévues pour elle (quelles que soient leurs dates ou leurs jours), la variante
    /// de base d'abord si elle en fait partie, puis par identifiant. Absent s'il y en a moins de deux.
    /// </summary>
    [JsonPropertyName("alternatives")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Alternatives { get; init; }

    /// <summary>
    /// Ce que reçoit l'adresse quand tous les destinataires sont dans les domaines de l'organisation
    /// (<c>internalDomains</c> du fichier) ; absent : comme pour les autres messages (affectation de base).
    /// </summary>
    [JsonPropertyName("internal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublishedInternalAssignment? Internal { get; init; }
}

/// <summary>Affectation des messages internes d'une adresse (même format que l'affectation de base).</summary>
public sealed record PublishedInternalAssignment(
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("action")] RuleAction Action,
    [property: JsonPropertyName("lock")] LockLevel Lock,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("variantId")] string? VariantId)
{
    /// <summary>Changements programmés des messages internes (dates, jours de la semaine) ; absent : aucun.</summary>
    [JsonPropertyName("periods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PublishedPeriod>? Periods { get; init; }
}

/// <summary>Affectation valable sur une période (signature temporaire, ou certains jours de la semaine).</summary>
public sealed record PublishedPeriod(
    [property: JsonPropertyName("from")] DateTimeOffset From,
    [property: JsonPropertyName("until")] DateTimeOffset? Until,
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("action")] RuleAction Action,
    [property: JsonPropertyName("lock")] LockLevel Lock,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("variantId")] string? VariantId)
{
    /// <summary>
    /// Jours de la semaine (ISO : 1 = lundi … 7 = dimanche, date locale du poste) où la période s'applique. Absent :
    /// tous les jours (format des paquets antérieurs inchangé).
    /// </summary>
    [JsonPropertyName("days")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Days { get; init; }
}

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
        : base("L'envoi aux PC est impossible : corrigez les erreurs signalées.")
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

    /// <summary>
    /// Décision du moteur par adresse au jour de la compilation (règle de signature, ajouts) : pour l'affichage dans la
    /// console. Le paquet signé n'en garde que la traduction (action, modèle, variante).
    /// </summary>
    public IReadOnlyDictionary<string, RuleDecision> Decisions { get; init; } = new Dictionary<string, RuleDecision>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Décision par adresse pour les messages internes (tous les destinataires dans l'organisation), au jour de la
    /// compilation : pour la console. Identique à <see cref="Decisions"/> sans règle réservée à certains messages.
    /// </summary>
    public IReadOnlyDictionary<string, RuleDecision> InternalDecisions { get; init; } = new Dictionary<string, RuleDecision>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Domaines de l'organisation écrits dans le paquet (triés, en minuscules) ; <c>null</c> si aucune règle envoyée
    /// n'est réservée aux messages internes ou vers l'extérieur (format des paquets antérieurs inchangé).
    /// </summary>
    public IReadOnlyList<string>? InternalDomains { get; init; }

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
                target.Add(new PublicationIssue(Map(issue.Severity), "Signature « " + Name(template) + " »", issue.Location + " : " + issue.Message));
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

        // Un ajout (bannière, image retirée) utilise un modèle « sous la signature de chacun ».
        foreach (SignatureRule addition in input.Rules.Where(r => SignatureRule.IsLive(r) && r.Layer == RuleLayer.Addition))
        {
            if (addition.TemplateId is { } id && input.Templates.TryGetValue(id, out SignatureTemplate? banner) && banner.Placement != TemplatePlacement.AppendToPersonal)
            {
                errors.Add(new PublicationIssue(PublicationIssueSeverity.Error, "Ajout « " + (string.IsNullOrWhiteSpace(addition.Name) ? addition.Id : addition.Name) + " »",
                    "Un ajout sous la signature doit utiliser une bannière (« sous la signature de chacun »), pas une signature complète."));
            }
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
        var variantByPersonAndTemplate = new Dictionary<(string PersonId, string Templates), string>();
        var assignments = new List<PublishedAssignment>();

        // Signature de l'organisation ou signature personnelle, puis ajouts (bannières) empilés : une variante.
        string? Variant(string personId, RuleDecision decision)
        {
            string? baseTemplate = decision.Action == RuleAction.ApplyTemplate ? decision.TemplateId : null;
            List<string> additions = decision.Action == RuleAction.NoSignature ? [] : [.. decision.Additions.Select(a => a.TemplateId)];
            if (decision.Action == RuleAction.NoSignature || (baseTemplate is null && additions.Count == 0))
            {
                return null;
            }

            var key = (personId, (baseTemplate ?? string.Empty) + "\n" + string.Join("\n", additions));
            if (!variantByPersonAndTemplate.TryGetValue(key, out string? id))
            {
                id = RenderVariant(input, baseTemplate, additions, personId, profiles, variants, warnings);
                variantByPersonAndTemplate[key] = id;
            }

            return id;
        }

        // Signatures au choix pour la journée (« Aujourd'hui je travaille pour… ») : toutes les signatures de
        // l'organisation prévues pour la personne, quelles que soient leurs dates ou leurs jours (sauf celles déjà
        // terminées), chacune avec les bannières du jour. Jamais pour un compte « sans signature ».
        var persons = new Dictionary<string, DirectoryPerson>(StringComparer.Ordinal);
        foreach (DirectoryEntry entry in input.Directory)
        {
            persons[entry.Person.Id] = entry.Person;
        }

        List<SignatureRule> choosable = [.. input.Rules
            .Where(r => SignatureRule.IsLive(r) && r.Layer == RuleLayer.Signature && r.Action == RuleAction.ApplyTemplate && !string.IsNullOrEmpty(r.TemplateId) && !(r.ValidUntil is { } end && end < today)
                && r.AppliesTo(MessageKind.External))
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id, StringComparer.Ordinal)];
        var alternativesByPerson = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.Ordinal);
        IReadOnlyList<string>? Alternatives(string personId, RuleDecision decision, string? baseVariant)
        {
            if (alternativesByPerson.TryGetValue(personId, out IReadOnlyList<string>? known))
            {
                return known;
            }

            IReadOnlyList<string>? result = null;
            if (persons.TryGetValue(personId, out DirectoryPerson? person) && RulesEngine.Candidates(input.Rules, person, today) is not [{ AlwaysWithout: true }, ..])
            {
                // Variantes rendues pour l'occasion : retirées (avec leurs avertissements) si la liste n'est pas gardée.
                int warningCount = warnings.Count;
                var knownVariants = new HashSet<string>(variants.Keys, StringComparer.Ordinal);
                var knownKeys = new HashSet<(string, string)>(variantByPersonAndTemplate.Keys);
                var ids = new SortedSet<string>(StringComparer.Ordinal);
                // Seulement les vraies appartenances multiples (plusieurs services selon le jour) : les campagnes datées
                // s'appliquent toutes seules, et « tout le personnel » ne compte pas quand la personne ou un de ses
                // groupes a sa propre signature.
                List<SignatureRule> concerned = [.. choosable.Where(r => !r.IsTemporary && RulesEngine.Concerns(r, person))];
                if (concerned.Any(r => RulesEngine.Reach(r, person) is { Level: not MatchLevel.Everyone }))
                {
                    concerned.RemoveAll(r => RulesEngine.Reach(r, person) is { Level: MatchLevel.Everyone });
                }

                foreach (SignatureRule rule in concerned)
                {
                    var option = new RuleDecision(rule.Id, RuleAction.ApplyTemplate, rule.TemplateId, rule.Lock)
                    {
                        Additions = decision.Action == RuleAction.NoSignature ? [] : decision.Additions,
                    };
                    if (Variant(personId, option) is { } id)
                    {
                        ids.Add(id);
                    }
                }

                if (ids.Count >= 2)
                {
                    result = baseVariant is not null && ids.Remove(baseVariant) ? [baseVariant, .. ids] : [.. ids];
                }
                else
                {
                    warnings.RemoveRange(warningCount, warnings.Count - warningCount);
                    foreach (string added in variants.Keys.Where(k => !knownVariants.Contains(k)).ToList())
                    {
                        variants.Remove(added);
                    }

                    foreach ((string, string) added in variantByPersonAndTemplate.Keys.Where(k => !knownKeys.Contains(k)).ToList())
                    {
                        variantByPersonAndTemplate.Remove(added);
                    }
                }
            }

            alternativesByPerson[personId] = result;
            return result;
        }

        // Calendrier : une tranche par date de changement (règles temporaires), la première commençant aujourd'hui. Avec
        // des règles limitées à certains jours de la semaine, chaque jour de la semaine de la tranche est compilé et les
        // jours qui reçoivent la même chose sont regroupés. Seules les différences avec la base sont gardées.
        bool weekdays = input.Rules.Any(r => SignatureRule.IsLive(r) && r.HasDays);
        List<DateOnly> starts = [today, .. RulesEngine.ChangeDates(input.Rules, today)];

        // Messages internes (tous les destinataires dans l'organisation) : compilés à part seulement si une règle envoyée
        // est réservée à certains messages ; sinon le paquet reste identique à celui d'avant.
        bool byMessages = input.Rules.Any(r => SignatureRule.IsLive(r) && r.Messages is not null);
        CompiledAssignments? compiledInternal = byMessages
            ? RulesEngine.Compile(input.Rules, input.Directory.Select(d => d.Person), templateIds, today, MessageKind.Internal)
            : null;

        // Deux jours où les mêmes règles s'appliquent donnent les mêmes affectations : une seule compilation par ensemble.
        string ActiveSet(DateOnly date, MessageKind kind) =>
            (kind == MessageKind.Internal ? "i:" : "e:")
            + string.Join(",", input.Rules.Select((r, index) => SignatureRule.IsLive(r) && r.IsActiveOn(date) && r.AppliesTo(kind) ? index : -1).Where(index => index >= 0));
        var byActiveSet = new Dictionary<string, Dictionary<string, AddressAssignment>>(StringComparer.Ordinal)
        {
            [ActiveSet(today, MessageKind.External)] = compiled.Assignments.ToDictionary(a => a.Address, StringComparer.Ordinal),
        };
        if (compiledInternal is not null)
        {
            byActiveSet[ActiveSet(today, MessageKind.Internal)] = compiledInternal.Assignments.ToDictionary(a => a.Address, StringComparer.Ordinal);
        }

        Dictionary<string, AddressAssignment> At(DateOnly date, MessageKind kind)
        {
            string key = ActiveSet(date, kind);
            if (!byActiveSet.TryGetValue(key, out Dictionary<string, AddressAssignment>? byAddress))
            {
                byAddress = RulesEngine.Compile(input.Rules, input.Directory.Select(e => e.Person), templateIds, date, kind).Assignments.ToDictionary(a => a.Address, StringComparer.Ordinal);
                byActiveSet[key] = byAddress;
            }

            return byAddress;
        }

        List<(DateOnly Start, List<(DayOfWeek Day, Dictionary<string, AddressAssignment> ByAddress)> Days)> Segments(MessageKind kind)
        {
            var list = new List<(DateOnly Start, List<(DayOfWeek Day, Dictionary<string, AddressAssignment> ByAddress)> Days)>();
            for (int i = 0; i < starts.Count; i++)
            {
                DateOnly start = starts[i];
                int length = !weekdays ? 1 : i + 1 < starts.Count ? Math.Min(7, starts[i + 1].DayNumber - start.DayNumber) : 7;
                list.Add((start, [.. Enumerable.Range(0, length).Select(d => (start.AddDays(d).DayOfWeek, At(start.AddDays(d), kind)))]));
            }

            return list;
        }

        var segments = Segments(MessageKind.External);
        var internalSegments = compiledInternal is null ? null : Segments(MessageKind.Internal);
        var scheduled = new SortedSet<DateOnly>();

        // Différences avec la base, tranche par tranche ; les jours de la semaine qui reçoivent la même chose sont regroupés.
        List<PublishedPeriod> Periods(string address, RuleDecision decision, List<(DateOnly Start, List<(DayOfWeek Day, Dictionary<string, AddressAssignment> ByAddress)> Days)> tranches)
        {
            var periods = new List<PublishedPeriod>();
            for (int i = 0; i < tranches.Count; i++)
            {
                // Jours de la tranche qui reçoivent la même chose, dans l'ordre du premier jour (lundi d'abord).
                var groups = new List<(RuleDecision Decision, string PersonId, List<DayOfWeek> Days)>();
                foreach ((DayOfWeek day, Dictionary<string, AddressAssignment> byAddress) in tranches[i].Days)
                {
                    if (!byAddress.TryGetValue(address, out AddressAssignment? later))
                    {
                        continue;
                    }

                    int index = groups.FindIndex(g => g.Decision == later.Decision);
                    if (index < 0)
                    {
                        groups.Add((later.Decision, later.PersonId, [day]));
                    }
                    else
                    {
                        groups[index].Days.Add(day);
                    }
                }

                DateTimeOffset? until = i + 1 < tranches.Count ? LocalMidnight(tranches[i + 1].Start, zone) : null;
                foreach ((RuleDecision laterDecision, string personId, List<DayOfWeek> days) in groups.OrderBy(g => g.Days.Min(SignatureRule.IsoDay)))
                {
                    if (laterDecision == decision)
                    {
                        continue;
                    }

                    string? laterVariant = Variant(personId, laterDecision);
                    periods.Add(new PublishedPeriod(LocalMidnight(tranches[i].Start, zone), until, laterDecision.RuleId, PackageAction(laterDecision, laterVariant),
                        laterDecision.Lock, PackageTemplate(laterDecision, laterVariant), laterVariant)
                    {
                        Days = days.Count == tranches[i].Days.Count ? null : [.. days.Select(SignatureRule.IsoDay).Order()],
                    });
                    if (i > 0)
                    {
                        scheduled.Add(tranches[i].Start);
                    }

                    if (i + 1 < tranches.Count)
                    {
                        scheduled.Add(tranches[i + 1].Start);
                    }
                }
            }

            return periods;
        }

        Dictionary<string, AddressAssignment>? internalByAddress = compiledInternal?.Assignments.ToDictionary(a => a.Address, StringComparer.Ordinal);
        foreach (AddressAssignment assignment in compiled.Assignments)
        {
            RuleDecision decision = assignment.Decision;
            List<PublishedPeriod> periods = Periods(assignment.Address, decision, segments);
            string? variant = Variant(assignment.PersonId, decision);
            var published = new PublishedAssignment(
                assignment.Address,
                assignment.PersonId,
                decision.RuleId,
                PackageAction(decision, variant),
                decision.Lock,
                PackageTemplate(decision, variant),
                variant)
            {
                Periods = periods.Count > 0 ? periods : null,
                Alternatives = Alternatives(assignment.PersonId, decision, variant),
            };

            // Messages internes : gardés seulement s'ils reçoivent autre chose que la base (signature ou calendrier).
            if (internalByAddress is not null && internalSegments is not null && internalByAddress.TryGetValue(assignment.Address, out AddressAssignment? inside))
            {
                RuleDecision internalDecision = inside.Decision;
                List<PublishedPeriod> internalPeriods = Periods(assignment.Address, internalDecision, internalSegments);
                string? internalVariant = Variant(inside.PersonId, internalDecision);
                var internalAssignment = new PublishedInternalAssignment(internalDecision.RuleId, PackageAction(internalDecision, internalVariant), internalDecision.Lock,
                    PackageTemplate(internalDecision, internalVariant), internalVariant)
                {
                    Periods = internalPeriods.Count > 0 ? internalPeriods : null,
                };
                if (!PublicationComparer.SameInternal(published, internalAssignment))
                {
                    published = published with { Internal = internalAssignment };
                }
            }

            assignments.Add(published);
        }

        // Images envoyées depuis le PC : embarquées dans le paquet signé ; une image absente bloque la publication.
        var assets = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string name in variants.Values.SelectMany(v => AssetReference.Find(v.Html).Concat(v.RemoveImages ?? [])).Distinct(StringComparer.Ordinal))
        {
            byte[]? content = input.AssetLoader?.Invoke(name);
            if (content is null)
            {
                throw new PublicationException([new PublicationIssue(PublicationIssueSeverity.Error, "Image " + name, "Image introuvable : choisissez-la de nouveau dans la signature.")]);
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
            assets)
        {
            Decisions = compiled.Assignments.ToDictionary(a => a.Address, a => a.Decision, StringComparer.OrdinalIgnoreCase),
            InternalDecisions = (compiledInternal ?? compiled).Assignments.ToDictionary(a => a.Address, a => a.Decision, StringComparer.OrdinalIgnoreCase),
            InternalDomains = byMessages ? OrganizationDomains(input) : null,
        };
    }

    // Format du paquet inchangé pour les postes et la passerelle : « garder sa signature » devient « aucune signature »
    // sans ajout, ou un complément (signature personnelle + ajouts) avec.
    private static RuleAction PackageAction(RuleDecision decision, string? variant) =>
        decision.Action == RuleAction.KeepPersonal ? (variant is null ? RuleAction.NoSignature : RuleAction.ApplyTemplate) : decision.Action;

    private static string? PackageTemplate(RuleDecision decision, string? variant) =>
        variant is null ? (decision.Action == RuleAction.ApplyTemplate ? decision.TemplateId : null)
        : decision.Action == RuleAction.ApplyTemplate ? decision.TemplateId
        : decision.Additions.Count > 0 ? decision.Additions[0].TemplateId : null;

    /// <summary>
    /// Domaines de l'organisation, en minuscules et triés : ceux donnés, sinon ceux des adresses (principales et alias)
    /// des personnes actives de l'annuaire.
    /// </summary>
    public static IReadOnlyList<string> OrganizationDomains(PublicationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        IEnumerable<string> domains = input.InternalDomains
            ?? input.Directory.Where(e => e.Person.Enabled).SelectMany(e => e.Person.Aliases.Prepend(e.Person.PrimaryAddress)).Select(DomainOf).OfType<string>();
        return [.. domains.Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>Domaine d'une adresse (après le dernier « @ »), en minuscules ; <c>null</c> si l'adresse n'en a pas.</summary>
    public static string? DomainOf(string? address)
    {
        string value = (address ?? string.Empty).Trim().Trim('<', '>');
        int at = value.LastIndexOf('@');
        return at > 0 && at < value.Length - 1 ? value[(at + 1)..].ToLowerInvariant() : null;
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
            [AssignmentsFile] = result.InternalDomains is { } domains
                ? JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, internalDomains = domains, assignments = result.Assignments }, PackageJson)
                : JsonSerializer.SerializeToUtf8Bytes(new { version = result.Version, assignments = result.Assignments }, PackageJson),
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
        string? baseTemplateId,
        List<string> additionIds,
        string personId,
        Dictionary<string, SignatureProfile> profiles,
        Dictionary<string, PublishedVariant> variants,
        List<PublicationIssue> warnings)
    {
        SignatureProfile profile = profiles.TryGetValue(personId, out SignatureProfile? found) ? found : new SignatureProfile();
        List<string> templateIds = [.. (baseTemplateId is null ? [] : new[] { baseTemplateId }), .. additionIds];
        List<SignatureTemplate> templates = [.. templateIds.Select(t => input.Templates[t])];
        var parts = templates.Select(t => SignatureRenderer.Render(t, profile)).ToList();
        RenderedSignature rendered = SignatureRenderer.Concat(parts);
        foreach (RenderIssue warning in rendered.Warnings)
        {
            warnings.Add(new PublicationIssue(PublicationIssueSeverity.Warning, "Personne " + personId, warning.Location + " : " + warning.Message));
        }

        // Complément : sous la signature personnelle (aucune signature de l'organisation, ou modèle « sous la signature
        // de chacun ») ; images à retirer de toutes les couches. Sous une signature de l'organisation : signature complète.
        bool complement = baseTemplateId is null || templates[0].Placement == TemplatePlacement.AppendToPersonal;
        List<string> removedAll = complement
            ? [.. templates.Where(t => t.Placement == TemplatePlacement.AppendToPersonal).SelectMany(t => t.RemoveImages ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
            : [];
        List<string>? removed = removedAll.Count > 0 ? removedAll : null;
        bool removeAll = complement && templates.Any(t => t.Placement == TemplatePlacement.AppendToPersonal && t.RemoveAllImages);
        string templateId = templateIds[0];
        string id = VariantId(string.Join("+", templateIds), rendered, complement, removed, removeAll);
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
                RemoveAllImages = removeAll ? true : null,
                Additions = additionIds.Count > 0 ? [.. additionIds] : null,
                Name = baseTemplateId is null ? PublishedVariant.PersonalName
                    : string.IsNullOrWhiteSpace(templates[0].Name) ? baseTemplateId : templates[0].Name,
            };
        }

        return id;
    }

    private static string VariantId(string templateId, RenderedSignature rendered, bool complement = false, IReadOnlyList<string>? removed = null, bool removeAll = false)
    {
        // Le mode complément et les images à retirer font partie de l'identité : les changer change la variante.
        string extra = complement ? "\ncomplement:" + string.Join(",", removed ?? []) + (removeAll ? "\nremove-all-images" : string.Empty) : string.Empty;
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(templateId + "\n" + rendered.Html + "\n" + rendered.Text + extra));
        return "v-" + Convert.ToHexStringLower(digest, 0, 8);
    }

    private static string Name(KeyValuePair<string, SignatureTemplate> template) =>
        string.IsNullOrWhiteSpace(template.Value.Name) ? template.Key : template.Value.Name;

    private static PublicationIssueSeverity Map(IssueSeverity severity) =>
        severity == IssueSeverity.Error ? PublicationIssueSeverity.Error : PublicationIssueSeverity.Warning;
}

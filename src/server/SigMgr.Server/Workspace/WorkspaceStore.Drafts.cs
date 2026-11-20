using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Server.Workspace;

/// <summary>Qui a préparé une modification, et quand (affiché dans le bilan d'envoi : « préparé par … »).</summary>
public sealed class ChangeStamp
{
    /// <summary>Nom affiché du compte administrateur ; <c>null</c> en mode poste (un seul utilisateur).</summary>
    public string? By { get; set; }

    /// <summary>Identifiant du compte administrateur ; <c>null</c> en mode poste.</summary>
    public string? ById { get; set; }

    public DateTimeOffset AtUtc { get; set; }
}

/// <summary>
/// Brouillons et auteurs. Un brouillon (règle <see cref="SignatureRule.Draft"/>) est gardé pour plus tard : il n'entre ni
/// dans les changements à envoyer, ni dans l'empreinte vérifiée par le bilan, ni dans un envoi, tant qu'il n'est pas
/// marqué prêt — y compris quand un collègue envoie ses propres changements. Seul l'envoi qui le nomme explicitement
/// (<see cref="PublishAsync(string?, IReadOnlyCollection{string}?)"/>) le marque prêt, sous le même verrou.
/// </summary>
public sealed partial class WorkspaceStore
{
    private const string StampsFile = "auteurs.json";

    /// <summary>
    /// Règles enregistrées ; les brouillons dont l'identifiant est dans <paramref name="ready"/> sont traités comme prêts
    /// (copies : rien n'est enregistré).
    /// </summary>
    public List<SignatureRule> GetRules(IReadOnlyCollection<string>? ready)
    {
        List<SignatureRule> rules = GetRules();
        if (ready is null || ready.Count == 0)
        {
            return rules;
        }

        var set = new HashSet<string>(ready, StringComparer.Ordinal);
        foreach (SignatureRule rule in rules.Where(r => r.Draft && set.Contains(r.Id)))
        {
            rule.Draft = false;
        }

        return rules;
    }

    /// <summary>Règles qui partiraient au prochain envoi (hors brouillons).</summary>
    public static List<SignatureRule> LiveRules(IEnumerable<SignatureRule> rules) => [.. rules.Where(r => r is not null && !r.Draft)];

    /// <summary>Modèles utilisés par des règles hors brouillon (signature ou ajout) : les seuls qui comptent pour un envoi.</summary>
    public static HashSet<string> UsedTemplateIds(IEnumerable<SignatureRule> rules) =>
        new(rules.Where(r => r is not null && !r.Draft && r.Action == RuleAction.ApplyTemplate && !string.IsNullOrEmpty(r.TemplateId)).Select(r => r.TemplateId!), StringComparer.Ordinal);

    /// <summary>Brouillons gardés pour plus tard (règles), dans l'ordre d'enregistrement.</summary>
    public List<SignatureRule> GetDrafts() => [.. GetRules().Where(r => r.Draft)];

    /// <summary>Auteurs des dernières modifications : « rule:id », « template:id », « person:id », « settings ».</summary>
    public Dictionary<string, ChangeStamp> GetStamps() => Read<Dictionary<string, ChangeStamp>>(StampsFile) ?? new Dictionary<string, ChangeStamp>(StringComparer.Ordinal);

    private static readonly AsyncLocal<(string? Id, string? Name)> Author = new();

    /// <summary>Auteur des écritures faites dans ce flux (requête d'un administrateur) ; aucun en mode poste.</summary>
    public static IDisposable AuthorScope(string? id, string? name)
    {
        (string? Id, string? Name) previous = Author.Value;
        Author.Value = (id, name);
        return new Restore(() => Author.Value = previous);
    }

    /// <summary>
    /// Appelé par chaque écriture (sous le verrou de l'appelant) : note l'auteur et l'heure des modèles, règles, personnes
    /// et réglages réellement modifiés. Le premier enregistrement d'un fichier (données de départ) n'est pas noté.
    /// </summary>
    private void RecordAuthors<T>(string file, T value)
    {
        IEnumerable<string> keys;
        string path = Path.Combine(Root, file);
        if (!File.Exists(path))
        {
            return;
        }

        switch (file)
        {
            case "rules.json" when value is IReadOnlyList<SignatureRule> rules:
                keys = ChangedRuleKeys(GetRules(), rules);
                break;
            case "templates.json" when value is IDictionary<string, SignatureTemplate> templates:
                keys = ChangedKeys("template:", GetTemplates(), templates);
                break;
            case "directory.json" when value is IEnumerable<DirectoryRecord> people:
                keys = ChangedKeys("person:", GetDirectory().GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal),
                    people.Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));
                break;
            case "settings.json":
                keys = ["settings"];
                break;
            default:
                return;
        }

        List<string> changed = [.. keys];
        if (changed.Count == 0)
        {
            return;
        }

        Dictionary<string, ChangeStamp> stamps = GetStamps();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (string key in changed)
        {
            stamps[key] = new ChangeStamp { By = Author.Value.Name, ById = Author.Value.Id, AtUtc = now };
        }

        string stampsPath = Path.Combine(Root, StampsFile);
        File.WriteAllText(stampsPath + ".tmp", JsonSerializer.Serialize(stamps, Json));
        File.Move(stampsPath + ".tmp", stampsPath, overwrite: true);
    }

    private static IEnumerable<string> ChangedKeys<TItem>(string prefix, IDictionary<string, TItem> before, IDictionary<string, TItem> after)
    {
        foreach ((string id, TItem item) in after)
        {
            if (!before.TryGetValue(id, out TItem? old) || !string.Equals(JsonSerializer.Serialize(old, Json), JsonSerializer.Serialize(item, Json), StringComparison.Ordinal))
            {
                yield return prefix + id;
            }
        }

        foreach (string id in before.Keys.Where(k => !after.ContainsKey(k)))
        {
            yield return prefix + id;
        }
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>Clés « rule:id » des règles ajoutées, modifiées ou retirées entre deux listes.</summary>
    public static IEnumerable<string> ChangedRuleKeys(IReadOnlyList<SignatureRule> before, IReadOnlyList<SignatureRule> after)
    {
        Dictionary<string, string> old = before.Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => JsonSerializer.Serialize(g.First(), Json), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SignatureRule rule in after.Where(r => !string.IsNullOrEmpty(r.Id)))
        {
            seen.Add(rule.Id);
            if (!old.TryGetValue(rule.Id, out string? text) || !string.Equals(text, JsonSerializer.Serialize(rule, Json), StringComparison.Ordinal))
            {
                yield return "rule:" + rule.Id;
            }
        }

        foreach (string id in old.Keys.Where(k => !seen.Contains(k)))
        {
            yield return "rule:" + id;
        }
    }

    /// <summary>Empreinte des règles hors brouillon et des modèles qu'elles utilisent (ce qui partirait).</summary>
    private (string Templates, string Rules) LiveFingerprint(IReadOnlyCollection<string>? ready)
    {
        List<SignatureRule> live = LiveRules(GetRules(ready));
        HashSet<string> used = UsedTemplateIds(live);
        Dictionary<string, SignatureTemplate> templates = GetTemplates();
        var usedTemplates = templates.Where(t => used.Contains(t.Key)).OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
        return (Hash(JsonSerializer.Serialize(usedTemplates, Json)), Hash(JsonSerializer.Serialize(live, Json)));
    }

    /// <summary>
    /// Marque prêts les brouillons nommés. Une priorité déjà prise par une règle envoyée de la même couche est libérée en
    /// décalant les suivantes : le brouillon garde la place choisie.
    /// </summary>
    public static List<SignatureRule> MarkReady(List<SignatureRule> rules, IReadOnlyCollection<string> ready)
    {
        var set = new HashSet<string>(ready, StringComparer.Ordinal);
        foreach (SignatureRule rule in rules.Where(r => r.Draft && set.Contains(r.Id)).OrderBy(r => r.Priority))
        {
            rule.Draft = false;
            if (rule.Priority <= 0)
            {
                rule.Priority = rules.Where(r => r.Layer == rule.Layer && !r.Draft && r != rule).Select(r => r.Priority).DefaultIfEmpty(0).Max() + 1;
            }

            if (rules.Any(r => r != rule && !r.Draft && r.Layer == rule.Layer && r.Priority == rule.Priority))
            {
                foreach (SignatureRule other in rules.Where(r => r != rule && r.Layer == rule.Layer && r.Priority >= rule.Priority))
                {
                    other.Priority++;
                }
            }
        }

        return rules;
    }

    /// <summary>
    /// Modification atomique des règles (et des modèles) sous le verrou : lecture, modification, écriture. Évite qu'un
    /// enregistrement fait sur une liste périmée efface le travail d'un collègue (brouillon enregistré entre-temps).
    /// </summary>
    public async Task<T> MutateAsync<T>(Func<List<SignatureRule>, Dictionary<string, SignatureTemplate>, (T Result, bool Rules, bool Templates)> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<SignatureRule> rules = GetRules();
            Dictionary<string, SignatureTemplate> templates = GetTemplates();
            (T result, bool rulesChanged, bool templatesChanged) = mutate(rules, templates);
            if (templatesChanged)
            {
                Write("templates.json", templates);
            }

            if (rulesChanged)
            {
                Write("rules.json", rules);
            }

            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Révision de la liste des règles enregistrée (contrôle « un collègue a modifié entre-temps »).</summary>
    public string RulesRevision() => Hash(FileText("rules.json"))[..16].ToLowerInvariant();

    /// <summary>
    /// Enregistre la liste complète des règles seulement si elle n'a pas changé depuis <paramref name="revision"/>
    /// (<c>null</c> : sans contrôle). Faux si un collègue l'a modifiée entre-temps : rien n'est écrit.
    /// </summary>
    public async Task<bool> SaveRulesAsync(IReadOnlyList<SignatureRule> rules, string? revision)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (revision is not null && !string.Equals(revision, RulesRevision(), StringComparison.Ordinal))
            {
                return false;
            }

            Write("rules.json", rules);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// État de chaque règle par rapport au dernier envoi : « draft » (gardée pour plus tard), « new » (prête, jamais
    /// envoyée), « changed » (modifiée depuis l'envoi), « sent » (identique à ce qui a été envoyé).
    /// </summary>
    public Dictionary<string, string> RuleStates()
    {
        long last = Info.LastPublishedVersion;
        Dictionary<string, string> published = last > 0
            ? LiveRules(PublishedSourcesOf(last).Rules).Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => Comparable(g.First()), StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (SignatureRule rule in GetRules().Where(r => !string.IsNullOrEmpty(r.Id)))
        {
            states[rule.Id] = rule.Draft ? "draft"
                : !published.TryGetValue(rule.Id, out string? sent) ? "new"
                : string.Equals(sent, Comparable(rule), StringComparison.Ordinal) ? "sent" : "changed";
        }

        return states;
    }

    // L'ordre absolu (renumérotation) ne compte pas : seule la règle elle-même.
    private static string Comparable(SignatureRule rule)
    {
        SignatureRule copy = JsonSerializer.Deserialize<SignatureRule>(JsonSerializer.Serialize(rule, Json), Json)!;
        copy.Priority = 0;
        return JsonSerializer.Serialize(copy, Json);
    }

    /// <summary>Retour arrière : les brouillons d'aujourd'hui sont gardés (placés après les règles rétablies).</summary>
    private List<SignatureRule> WithCurrentDrafts(List<SignatureRule> restored)
    {
        var ids = new HashSet<string>(restored.Select(r => r.Id), StringComparer.Ordinal);
        List<SignatureRule> drafts = [.. GetRules().Where(r => r.Draft && !ids.Contains(r.Id))];
        if (drafts.Count == 0)
        {
            return restored;
        }

        var result = new List<SignatureRule>(restored);
        foreach (IGrouping<RuleLayer, SignatureRule> layer in drafts.GroupBy(d => d.Layer))
        {
            int next = result.Where(r => r.Layer == layer.Key).Select(r => r.Priority).DefaultIfEmpty(0).Max();
            foreach (SignatureRule draft in layer.OrderBy(d => d.Priority))
            {
                draft.Priority = ++next;
                result.Add(draft);
            }
        }

        return result;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Server.Workspace;

/// <summary>
/// La configuration a changé entre la revue d'impact et la confirmation de publication (un collègue a enregistré
/// une modification, ou publié) : rien n'est publié, la revue doit être actualisée.
/// </summary>
public sealed class PublicationOutdatedException : Exception
{
    public PublicationOutdatedException()
        : base("Le contenu à envoyer a changé depuis votre vérification (un collègue a enregistré ou envoyé quelque chose) : le bilan a été actualisé, vérifiez-le avant d'envoyer.")
    {
    }

    public PublicationOutdatedException(string message)
        : base(message)
    {
    }

    public PublicationOutdatedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Revue d'impact avant publication : jeton de la configuration vérifiée, sources et variantes publiées.</summary>
public sealed partial class WorkspaceStore
{
    private static readonly JsonSerializerOptions PackageReadOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Jeton de la configuration telle qu'elle est vérifiée dans la revue d'impact : il change dès qu'un modèle, une
    /// affectation, l'annuaire ou les informations par défaut sont enregistrés, ou qu'une publication a lieu.
    /// </summary>
    /// <param name="ready">Brouillons comptés comme prêts : ceux que l'envoi nommera.</param>
    public string ReviewToken(IReadOnlyCollection<string>? ready = null)
    {
        Dictionary<string, string> parts = ConfigurationFingerprint(ready);
        if (ready is { Count: > 0 })
        {
            parts["ready"] = string.Join(",", ready.Order(StringComparer.Ordinal));
        }

        string text = Info.LastPublishedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|"
            + string.Join("|", parts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();
    }

    /// <summary>Variantes (HTML rendu) du paquet signé d'une version, ou <c>null</c>.</summary>
    public IReadOnlyList<PublishedVariant>? PublishedVariants(long version)
    {
        byte[]? content = ReadPackageFile(version, PublicationCompiler.VariantsFile);
        return content is null ? null : JsonSerializer.Deserialize<VariantsDocument>(content, PackageReadOptions)?.Variants ?? [];
    }

    /// <summary>Modèles, affectations et annuaire tels qu'ils ont été publiés dans une version (vides si inconnus).</summary>
    public PublishedSources PublishedSourcesOf(long version)
    {
        string source = Path.Combine(VersionDirectory(version), SourceDirectory);
        return new PublishedSources(
            ReadJson<Dictionary<string, SignatureTemplate>>(Path.Combine(source, "templates.json")) ?? new Dictionary<string, SignatureTemplate>(StringComparer.Ordinal),
            ReadJson<List<SignatureRule>>(Path.Combine(source, "rules.json")) ?? [],
            ReadJson<List<DirectoryRecord>>(Path.Combine(source, "directory.json")) ?? []);
    }

    /// <summary>
    /// Modèles et affectations qu'un retour à <paramref name="version"/> rétablirait : affectations de cette version ;
    /// modèles de cette version, plus ceux créés depuis (gardés). L'annuaire reste celui d'aujourd'hui.
    /// </summary>
    /// <exception cref="PublicationRestoreException">Version inconnue, déjà en place ou sans historique détaillé.</exception>
    public (Dictionary<string, SignatureTemplate> Templates, List<SignatureRule> Rules) RestoredConfiguration(long version)
    {
        if (version <= 0 || !Directory.Exists(VersionDirectory(version)))
        {
            throw new PublicationRestoreException("L'envoi n° " + VersionText(version) + " n'existe pas.");
        }

        if (version == Info.LastPublishedVersion)
        {
            throw new PublicationRestoreException("L'envoi n° " + VersionText(version) + " est déjà celui en place.");
        }

        if (!HasSource(version))
        {
            throw new PublicationRestoreException("L'envoi n° " + VersionText(version)
                + " date d'avant l'historique détaillé : on ne peut pas y revenir.");
        }

        PublishedSources sources = PublishedSourcesOf(version);
        Dictionary<string, SignatureTemplate> templates = GetTemplates();
        foreach ((string id, SignatureTemplate template) in sources.Templates)
        {
            templates[id] = template;
        }

        return (templates, WithCurrentDrafts(sources.Rules));
    }

    /// <summary>Compile, sans rien enregistrer, ce que publierait un retour à <paramref name="version"/> (annuaire actuel).</summary>
    public PublicationResult CompileRestore(long version)
    {
        (Dictionary<string, SignatureTemplate> templates, List<SignatureRule> rules) = RestoredConfiguration(version);
        PublicationInput current = BuildInput(Info.LastPublishedVersion + 1);
        string fallbackAssets = Path.Combine(PackageDirectory(version), PublicationCompiler.AssetsDirectory);
        return PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = current.InstallationId,
            Version = current.Version,
            Templates = templates,
            Rules = rules,
            Directory = current.Directory,
            Today = current.Today,
            TimeZone = current.TimeZone,
            InternalDomains = current.InternalDomains,
            AssetLoader = name => GetAsset(name) ?? FallbackAsset(fallbackAssets, name),
        });
    }

    private sealed class VariantsDocument
    {
        public List<PublishedVariant>? Variants { get; set; }
    }
}

/// <summary>Sources d'une publication.</summary>
public sealed record PublishedSources(Dictionary<string, SignatureTemplate> Templates, List<SignatureRule> Rules, List<DirectoryRecord> Directory);

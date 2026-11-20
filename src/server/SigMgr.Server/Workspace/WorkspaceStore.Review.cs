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
        : base("La configuration a changé depuis votre vérification (modification enregistrée ou publication faite par quelqu'un d'autre) : le bilan a été actualisé, vérifiez-le avant de publier.")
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
    public string ReviewToken()
    {
        Dictionary<string, string> parts = ConfigurationFingerprint();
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

    private sealed class VariantsDocument
    {
        public List<PublishedVariant>? Variants { get; set; }
    }
}

/// <summary>Sources d'une publication.</summary>
public sealed record PublishedSources(Dictionary<string, SignatureTemplate> Templates, List<SignatureRule> Rules, List<DirectoryRecord> Directory);

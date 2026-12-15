using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Server.Workspace;

/// <summary>
/// Paquet propre à chaque poste (console partagée) : seules les signatures des comptes de ce poste (adresses et alias de
/// leurs fiches) et celles des boîtes partagées, au lieu des signatures de tout le parc. Le paquet est signé par la console
/// comme la publication complète, qui reste réservée aux administrateurs et à la passerelle.
/// </summary>
/// <remarks>
/// Tenue en charge (tout le parc télécharge après une publication) : chaque version est lue une seule fois et indexée
/// (fragments JSON déjà sérialisés par adresse et par variante, images) ; un paquet de poste s'assemble par concaténation,
/// est signé puis compressé rapidement ; le nombre de constructions simultanées est borné.
/// </remarks>
public sealed partial class WorkspaceStore
{
    /// <summary>Fichier ajouté au paquet d'un poste : empreinte des adresses couvertes (l'agent la compare à la console).</summary>
    public const string ScopeFile = "data/scope.json";

    private const int IndexedVersions = 3;
    private readonly Lock packageIndexLock = new();
    private readonly List<PublicationIndex> packageIndexes = [];
    private readonly SemaphoreSlim packageBuilds = new(Math.Max(2, Environment.ProcessorCount));

    /// <summary>Adresses couvertes par le paquet d'un poste, et leur empreinte (32 caractères hexadécimaux).</summary>
    public sealed record AgentScope(IReadOnlyCollection<string> Addresses, string Hash);

    /// <summary>
    /// Adresses dont le poste reçoit la signature : pour chaque compte de ce poste, l'adresse du compte, celle de sa
    /// correspondance éventuelle et toutes les adresses de sa fiche ; plus les boîtes partagées (« De » changé dans
    /// Outlook). <c>null</c> si le poste est inconnu.
    /// </summary>
    public AgentScope? ScopeOfAgent(string agentId)
    {
        AgentRecord? agent = FindAgent(agentId);
        return agent is null ? null : ScopeFor(agent.Accounts);
    }

    /// <summary>Périmètre pour une liste de comptes Outlook (voir <see cref="ScopeOfAgent"/>).</summary>
    public AgentScope ScopeFor(IEnumerable<string> accounts, List<DirectoryRecord>? directory = null)
    {
        directory ??= GetDirectory();
        Dictionary<string, string> mappings = GetAccountMappings();
        var addresses = new SortedSet<string>(StringComparer.Ordinal);
        void AddPerson(DirectoryRecord person)
        {
            addresses.Add(person.Email.ToLowerInvariant());
            foreach (string alias in person.Aliases)
            {
                addresses.Add(alias.ToLowerInvariant());
            }
        }

        foreach (string account in accounts.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            addresses.Add(account.ToLowerInvariant());
            if (mappings.TryGetValue(account, out string? mapped))
            {
                addresses.Add(mapped.ToLowerInvariant());
            }

            if (PersonForAccount(account, directory, mappings) is { } person)
            {
                AddPerson(person);
            }
        }

        foreach (DirectoryRecord shared in directory.Where(p => p.Kind == PersonKind.SharedMailbox))
        {
            AddPerson(shared);
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', addresses))), 0, 16);
        return new AgentScope(addresses, hash);
    }

    /// <summary>
    /// Archive du paquet d'un poste pour une version publiée : affectations limitées à son périmètre, variantes qu'elles
    /// utilisent et leurs images, fichier <see cref="ScopeFile"/> ; signé par la clé de publication. <c>null</c> si la
    /// version n'existe pas ou si le poste est inconnu.
    /// </summary>
    public byte[]? BuildAgentPackageArchive(long version, string agentId)
    {
        AgentScope? scope = ScopeOfAgent(agentId);
        if (scope is null || IndexOf(version) is not { } index)
        {
            return null;
        }

        packageBuilds.Wait();
        try
        {
            return BuildScopedArchive(index, scope);
        }
        finally
        {
            packageBuilds.Release();
        }
    }

    /// <summary>Contenu d'une version publiée, lu une fois : fragments JSON par adresse et par variante, images.</summary>
    private sealed class PublicationIndex
    {
        public long Version { get; init; }

        public DateTimeOffset IssuedAtUtc { get; init; }

        /// <summary>assignments.json sans ses affectations (dernière propriété : <c>"assignments":[]</c>).</summary>
        public string AssignmentsShell { get; init; } = string.Empty;

        public string VariantsShell { get; init; } = string.Empty;

        public Dictionary<string, List<(string Json, string[] Variants)>> Assignments { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, (string Json, string[] Assets)> Variants { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, byte[]> Assets { get; } = new(StringComparer.Ordinal);
    }

    private PublicationIndex? IndexOf(long version)
    {
        lock (packageIndexLock)
        {
            if (packageIndexes.Find(i => i.Version == version) is { } known)
            {
                return known;
            }

            string package = PackageDirectory(version);
            if (!Directory.Exists(package))
            {
                return null;
            }

            PublicationIndex index = BuildIndex(version, package);
            packageIndexes.Insert(0, index);
            if (packageIndexes.Count > IndexedVersions)
            {
                packageIndexes.RemoveAt(packageIndexes.Count - 1);
            }

            return index;
        }
    }

    private static PublicationIndex BuildIndex(long version, string package)
    {
        JsonObject assignments = ReadPackageJson(package, PublicationCompiler.AssignmentsFile);
        JsonObject variants = ReadPackageJson(package, PublicationCompiler.VariantsFile);
        // Même date d'émission que la publication complète (manifest.json de la version).
        PackageManifest manifest = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllBytes(Path.Combine(package, "manifest.json")))
            ?? throw new InvalidDataException("manifeste illisible");

        JsonArray assignmentList = assignments["assignments"]?.AsArray() ?? [];
        JsonArray variantList = variants["variants"]?.AsArray() ?? [];
        assignments.Remove("assignments");
        assignments["assignments"] = new JsonArray();
        variants.Remove("variants");
        variants["variants"] = new JsonArray();
        var index = new PublicationIndex
        {
            Version = version,
            IssuedAtUtc = manifest.IssuedAtUtc,
            AssignmentsShell = assignments.ToJsonString(),
            VariantsShell = variants.ToJsonString(),
        };

        foreach (JsonNode? item in assignmentList)
        {
            if (item?["address"]?.GetValue<string>() is { } address)
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                CollectVariantIds(item, ids);
                if (!index.Assignments.TryGetValue(address, out List<(string, string[])>? list))
                {
                    index.Assignments[address] = list = [];
                }

                list.Add((item.ToJsonString(), [.. ids]));
            }
        }

        foreach (JsonNode? variant in variantList)
        {
            if (variant?["id"]?.GetValue<string>() is { } id)
            {
                IEnumerable<string> images = AssetReference.Find(variant["html"]?.GetValue<string>() ?? string.Empty);
                if (variant["removeImages"] is JsonArray removed)
                {
                    images = images.Concat(removed.Select(r => r?.GetValue<string>()).OfType<string>());
                }

                index.Variants[id] = (variant.ToJsonString(), [.. images.Distinct(StringComparer.Ordinal)]);
            }
        }

        string assets = Path.Combine(package, PublicationCompiler.AssetsDirectory.TrimEnd('/'));
        if (Directory.Exists(assets))
        {
            foreach (string file in Directory.GetFiles(assets))
            {
                index.Assets[Path.GetFileName(file)] = File.ReadAllBytes(file);
            }
        }

        return index;
    }

    private byte[] BuildScopedArchive(PublicationIndex index, AgentScope scope)
    {
        var assignmentParts = new List<string>();
        var variantIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string address in scope.Addresses)
        {
            if (index.Assignments.TryGetValue(address, out List<(string Json, string[] Variants)>? entries))
            {
                foreach ((string json, string[] ids) in entries)
                {
                    assignmentParts.Add(json);
                    variantIds.UnionWith(ids);
                }
            }
        }

        var variantParts = new List<string>();
        var assetNames = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string id in variantIds)
        {
            if (index.Variants.TryGetValue(id, out (string Json, string[] Assets) variant))
            {
                variantParts.Add(variant.Json);
                assetNames.UnionWith(variant.Assets);
            }
        }

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [PublicationCompiler.AssignmentsFile] = Fill(index.AssignmentsShell, "\"assignments\":[]", "\"assignments\":[", assignmentParts),
            [PublicationCompiler.VariantsFile] = Fill(index.VariantsShell, "\"variants\":[]", "\"variants\":[", variantParts),
            [ScopeFile] = JsonSerializer.SerializeToUtf8Bytes(new { version = index.Version, scope = scope.Hash }),
        };
        foreach (string name in assetNames)
        {
            if (index.Assets.TryGetValue(name, out byte[]? content))
            {
                files[PublicationCompiler.AssetsDirectory + name] = content;
            }
        }

        // Préparation dans le dossier de données (jamais dans le dossier temporaire du système), effacée aussitôt.
        string staging = Path.Combine(Root, "tmp-paquets-postes", Guid.NewGuid().ToString("N"));
        try
        {
            using (ECDsa key = keys.LoadOrCreate(out string keyId))
            {
                PackageWriter.Write(staging, Info.InstallationId, index.Version, files, key, keyId, index.IssuedAtUtc);
            }

            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                {
                    zip.CreateEntryFromFile(file, Path.GetRelativePath(staging, file).Replace('\\', '/'), CompressionLevel.Fastest);
                }
            }

            return buffer.ToArray();
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    /// <summary>Remplace le tableau vide final de <paramref name="shell"/> par les fragments donnés.</summary>
    private static byte[] Fill(string shell, string empty, string open, List<string> parts)
    {
        int at = shell.LastIndexOf(empty, StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidDataException("structure du paquet inattendue");
        }

        var text = new StringBuilder(shell.Length + parts.Sum(p => p.Length + 1));
        text.Append(shell, 0, at).Append(open).AppendJoin(',', parts).Append(']').Append(shell, at + empty.Length, shell.Length - at - empty.Length);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static JsonObject ReadPackageJson(string package, string relativePath) =>
        JsonNode.Parse(File.ReadAllBytes(Path.Combine(package, relativePath.Replace('/', Path.DirectorySeparatorChar))))?.AsObject()
        ?? throw new InvalidDataException(relativePath + " illisible");

    /// <summary>Identifiants de variantes cités par une affectation (de base, périodes, choix du jour, messages internes).</summary>
    private static void CollectVariantIds(JsonNode node, HashSet<string> ids)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach ((string name, JsonNode? value) in obj)
                {
                    if (name == "variantId" && value is JsonValue v && v.TryGetValue(out string? id))
                    {
                        ids.Add(id);
                    }
                    else if (name == "alternatives" && value is JsonArray alternatives)
                    {
                        foreach (JsonNode? alternative in alternatives)
                        {
                            if (alternative is JsonValue a && a.TryGetValue(out string? altId))
                            {
                                ids.Add(altId);
                            }
                        }
                    }
                    else if (value is not null)
                    {
                        CollectVariantIds(value, ids);
                    }
                }

                break;
            case JsonArray array:
                foreach (JsonNode? child in array)
                {
                    if (child is not null)
                    {
                        CollectVariantIds(child, ids);
                    }
                }

                break;
        }
    }
}

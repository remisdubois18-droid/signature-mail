using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SigMgr.Publishing;
using SigMgr.Rules;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Server.Workspace;

/// <summary>
/// Paquet propre à chaque poste (console partagée) : seules les signatures des comptes de ce poste (adresses et alias de
/// leurs fiches) et celles des boîtes partagées, au lieu des signatures de tout le parc. Le paquet est signé par la console
/// comme la publication complète, qui reste réservée aux administrateurs et à la passerelle.
/// </summary>
public sealed partial class WorkspaceStore
{
    /// <summary>Fichier ajouté au paquet d'un poste : empreinte des adresses couvertes (l'agent le compare à la console).</summary>
    public const string ScopeFile = "data/scope.json";

    private const int MaxCachedAgentPackages = 256;
    private readonly ConcurrentDictionary<(long Version, string Scope), byte[]> agentPackages = new();

    /// <summary>Adresses couvertes par le paquet d'un poste, et leur empreinte (16 caractères hexadécimaux).</summary>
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
    public AgentScope ScopeFor(IEnumerable<string> accounts)
    {
        List<DirectoryRecord> directory = GetDirectory();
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

            if (PersonForAccount(account, directory) is { } person)
            {
                AddPerson(person);
            }
        }

        foreach (DirectoryRecord shared in directory.Where(p => p.Kind == PersonKind.SharedMailbox))
        {
            AddPerson(shared);
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', addresses))), 0, 8);
        return new AgentScope(addresses, hash);
    }

    /// <summary>
    /// Archive du paquet d'un poste pour une version publiée : affectations limitées à son périmètre, variantes qu'elles
    /// utilisent, images communes, fichier <see cref="ScopeFile"/> ; signé par la clé de publication. <c>null</c> si la
    /// version n'existe pas ou si le poste est inconnu.
    /// </summary>
    public byte[]? BuildAgentPackageArchive(long version, string agentId)
    {
        AgentScope? scope = ScopeOfAgent(agentId);
        string package = PackageDirectory(version);
        if (scope is null || !Directory.Exists(package))
        {
            return null;
        }

        if (agentPackages.TryGetValue((version, scope.Hash), out byte[]? cached))
        {
            return cached;
        }

        byte[] archive = BuildScopedArchive(version, package, scope);
        if (agentPackages.Count >= MaxCachedAgentPackages)
        {
            agentPackages.Clear(); // simple et borné : les postes d'une même publication se partagent peu de périmètres
        }

        agentPackages[(version, scope.Hash)] = archive;
        return archive;
    }

    private byte[] BuildScopedArchive(long version, string package, AgentScope scope)
    {
        var addresses = new HashSet<string>(scope.Addresses, StringComparer.OrdinalIgnoreCase);
        JsonObject assignments = ReadPackageJson(package, PublicationCompiler.AssignmentsFile);
        JsonObject variants = ReadPackageJson(package, PublicationCompiler.VariantsFile);

        var kept = new JsonArray();
        var usedVariants = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonNode? item in assignments["assignments"]?.AsArray() ?? [])
        {
            if (item?["address"]?.GetValue<string>() is { } address && addresses.Contains(address))
            {
                CollectVariantIds(item, usedVariants);
                kept.Add(item.DeepClone());
            }
        }

        assignments["assignments"] = kept;
        var keptVariants = new JsonArray();
        foreach (JsonNode? variant in variants["variants"]?.AsArray() ?? [])
        {
            if (variant?["id"]?.GetValue<string>() is { } id && usedVariants.Contains(id))
            {
                keptVariants.Add(variant.DeepClone());
            }
        }

        variants["variants"] = keptVariants;
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [PublicationCompiler.AssignmentsFile] = Encoding.UTF8.GetBytes(assignments.ToJsonString()),
            [PublicationCompiler.VariantsFile] = Encoding.UTF8.GetBytes(variants.ToJsonString()),
            [ScopeFile] = JsonSerializer.SerializeToUtf8Bytes(new { version, scope = scope.Hash }),
        };

        // Images (logos, bannières) : communes à tous, sans donnée personnelle ; reprises telles quelles.
        string assets = Path.Combine(package, PublicationCompiler.AssetsDirectory.TrimEnd('/'));
        if (Directory.Exists(assets))
        {
            foreach (string file in Directory.GetFiles(assets).OrderBy(f => f, StringComparer.Ordinal))
            {
                files[PublicationCompiler.AssetsDirectory + Path.GetFileName(file)] = File.ReadAllBytes(file);
            }
        }

        // Même date d'émission que la publication complète (manifest.json de la version).
        PackageManifest published = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllBytes(Path.Combine(package, "manifest.json")))
            ?? throw new InvalidDataException("manifeste illisible");
        string staging = Path.Combine(Path.GetTempPath(), "sigmgr-paquet-poste-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (ECDsa key = keys.LoadOrCreate(out string keyId))
            {
                PackageWriter.Write(staging, Info.InstallationId, version, files, key, keyId, published.IssuedAtUtc);
            }

            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                {
                    zip.CreateEntryFromFile(file, Path.GetRelativePath(staging, file).Replace('\\', '/'), CompressionLevel.Optimal);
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SigMgr.Gateway;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Politique de test produite par le vrai compilateur de publication puis relue par la passerelle :
/// le contrat JSON entre serveur central et passerelle est donc testé de bout en bout.
/// </summary>
internal static class TestPolicy
{
    public static readonly byte[] Secret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    private static readonly Lazy<(GatewayPolicy Policy, PublicationResult Publication)> Built = new(Build);

    public static GatewayPolicy Policy => Built.Value.Policy;

    public static PublicationResult Publication => Built.Value.Publication;

    public static SignatureApplier Applier(SignatureApplierOptions? options = null) => new(Policy, new ProcessedStamp(Secret), options);

    public static PublishedVariant VariantOf(string address) => Publication.VariantFor(address)!;

    private static (GatewayPolicy, PublicationResult) Build()
    {
        var template = new SignatureTemplate
        {
            Id = "classique",
            Name = "Classique",
            Blocks =
            {
                new TextBlock { Text = "{{displayName}}", Bold = true },
                new TextBlock { Text = "{{jobTitle|Collaborateur}} — Exemple SA" },
                new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
                new DisclaimerBlock { Text = "Message confidentiel." },
            },
        };

        DirectoryEntry Person(string id, string name, string? title, string? phone, params string[] groups)
        {
            var person = new DirectoryPerson { Id = id, PrimaryAddress = id };
            foreach (string g in groups)
            {
                person.Groups.Add(g);
            }

            return new DirectoryEntry(person, new SignatureProfile()
                .Set(ProfileFields.DisplayName, name).Set(ProfileFields.JobTitle, title).Set(ProfileFields.Telephone, phone));
        }

        DirectoryEntry fillOnly = Person("francois@exemple.fr", "François Roux", "Stagiaire", null, "Stagiaires");
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst-test",
            Version = 4,
            Templates = new Dictionary<string, SignatureTemplate> { ["classique"] = template },
            Rules =
            [
                new SignatureRule { Id = "tech", Priority = 1, Target = RuleTarget.Group("Technique"), Action = RuleAction.NoSignature },
                new SignatureRule { Id = "stagiaires", Priority = 2, Target = RuleTarget.Group("Stagiaires"), TemplateId = "classique", Lock = LockLevel.FillOnly },
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "classique" },
            ],
            Directory =
            [
                Person("alice@exemple.fr", "Alice Martin", "Chargée de communication", "+33 1 23 45 67 89"),
                Person("bruno@exemple.fr", "Bruno Leroy", "Commercial", null),
                Person("noreply@exemple.fr", "Robot", null, null, "Technique"),
                fillOnly,
            ],
        });

        string dir = Path.Combine(Path.GetTempPath(), "sigmgr-gw-policy-" + Guid.NewGuid().ToString("N"));
        foreach ((string path, byte[] content) in PublicationCompiler.PackageFiles(result))
        {
            string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content);
        }

        return (GatewayPolicy.Load(dir), result);
    }
}

/// <summary>Découpe un message brut en en-têtes (tels qu'un MTA les transmet au milter) et corps.</summary>
internal sealed class RawMail
{
    public RawMail(string raw)
    {
        string crlf = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        int split = crlf.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        string head = crlf[..split];
        Body = Encoding.UTF8.GetBytes(crlf[(split + 4)..]);
        foreach (string line in head.Split("\r\n"))
        {
            if ((line.StartsWith(' ') || line.StartsWith('\t')) && Headers.Count > 0)
            {
                HeaderField last = Headers[^1];
                Headers[^1] = last with { Value = last.Value + "\r\n" + line };
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            Headers.Add(new HeaderField(line[..colon], line[(colon + 1)..].TrimStart()));
        }
    }

    public List<HeaderField> Headers { get; } = [];

    public byte[] Body { get; }

    public MessageEnvelope Envelope { get; } = new();

    /// <summary>Applique le résultat (en-têtes modifiés + nouveau corps) et renvoie le message résultant.</summary>
    public RawMail After(ApplyResult result)
    {
        var headers = Headers.Select(h => (h.Name, Value: (string?)h.Value)).ToList();
        foreach (HeaderChange change in result.HeaderChanges)
        {
            if (change.Index == 0)
            {
                if (change.Prepend)
                {
                    headers.Insert(0, (change.Name, change.Value));
                }
                else
                {
                    headers.Add((change.Name, change.Value));
                }

                continue;
            }

            int seen = 0;
            for (int i = 0; i < headers.Count; i++)
            {
                if (headers[i].Name.Equals(change.Name, StringComparison.OrdinalIgnoreCase) && ++seen == change.Index)
                {
                    headers[i] = (headers[i].Name, change.Value);
                    break;
                }
            }
        }

        var builder = new StringBuilder();
        foreach ((string name, string? value) in headers.Where(h => h.Value is not null))
        {
            builder.Append(name).Append(": ").Append(value!.TrimStart()).Append("\r\n");
        }

        builder.Append("\r\n").Append(Encoding.UTF8.GetString(result.NewBody ?? Body));
        return new RawMail(builder.ToString());
    }

    public MimeKit.MimeMessage Parse()
    {
        var builder = new StringBuilder();
        foreach (HeaderField header in Headers)
        {
            builder.Append(header.Name).Append(": ").Append(header.Value).Append("\r\n");
        }

        builder.Append("\r\n").Append(Encoding.UTF8.GetString(Body));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(builder.ToString()));
        return MimeKit.MimeMessage.Load(stream);
    }
}

using System;
using System.Collections.Generic;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Server.Workspace;

/// <summary>Données de démonstration entièrement fictives (domaine réservé exemple.fr).</summary>
internal static class DemoData
{
    public static List<DirectoryRecord> Directory() =>
    [
        Person("alice.martin@exemple.fr", "Alice Martin", "Alice", "Martin", "Chargée de communication", "Communication", "+33 1 23 45 67 89", "+33 6 12 34 56 78", ["Communication", "Siège"]),
        Person("bruno.leroy@exemple.fr", "Bruno Leroy", "Bruno", "Leroy", "Commercial", "Ventes", null, "+33 6 98 76 54 32", ["Ventes"]),
        Person("chloe.dubois@exemple.fr", "Chloé Dubois", "Chloé", "Dubois", null, "Direction", "+33 1 23 45 67 00", null, ["Direction", "Siège"]),
        Person("david.nguyen@exemple.fr", "David Nguyen", "David", "Nguyen", "Responsable grands comptes", "Ventes", "+33 4 72 00 00 01", "+33 6 00 00 00 01", ["Ventes"]),
        Person("emma.petit@exemple.fr", "Emma Petit", "Emma", "Petit", "Assistante RH", "Ressources humaines", "+33 1 23 45 67 10", null, ["RH", "Siège"]),
        Shared("contact@exemple.fr", "Exemple SA — Contact", "Accueil"),
        Service("noreply@exemple.fr", "Notifications automatiques"),
    ];

    public static Dictionary<string, SignatureTemplate> Templates() => new(StringComparer.Ordinal)
    {
        ["classique"] = new SignatureTemplate
        {
            Id = "classique",
            Name = "Signature classique",
            Blocks =
            {
                new TextBlock { Text = "{{displayName}}", Bold = true, FontSizePx = 15, UseAccentColor = true },
                new TextBlock { Text = "{{jobTitle|Collaborateur}}" },
                new TextBlock { Text = "{{department}} — {{company}}", Italic = true },
                new SpacerBlock { HeightPx = 6 },
                new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
                new FieldBlock { Label = "Mobile :", Value = "{{mobile}}", Link = FieldLinkKind.Phone },
                new FieldBlock { Label = "E-mail :", Value = "{{email}}", Link = FieldLinkKind.Email },
                new SeparatorBlock(),
                new LinksBlock { Items = { new LinkItem { Label = "exemple.fr", Url = "https://www.exemple.fr" } } },
                new DisclaimerBlock { Text = "Ce message et ses pièces jointes sont confidentiels. S'il ne vous est pas destiné, merci de le supprimer." },
            },
        },
        ["commercial"] = new SignatureTemplate
        {
            Id = "commercial",
            Name = "Équipe commerciale",
            Style = new TemplateStyle { AccentColor = "#C0392B", LinkColor = "#C0392B" },
            Blocks =
            {
                new TextBlock { Text = "{{displayName}}", Bold = true, FontSizePx = 15, UseAccentColor = true },
                new TextBlock { Text = "{{jobTitle|Équipe commerciale}} — {{company}}" },
                new FieldBlock { Label = "Mobile :", Value = "{{mobile}}", Link = FieldLinkKind.Phone },
                new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
                new SeparatorBlock(),
                new TextBlock { Text = "Découvrez nos offres sur exemple.fr", Bold = true, UseAccentColor = true },
                new LinksBlock { Items = { new LinkItem { Label = "Nos offres", Url = "https://www.exemple.fr/offres" }, new LinkItem { Label = "Prendre rendez-vous", Url = "https://www.exemple.fr/rdv" } } },
            },
        },
        ["boite-partagee"] = new SignatureTemplate
        {
            Id = "boite-partagee",
            Name = "Boîte partagée",
            Blocks =
            {
                new TextBlock { Text = "{{displayName}}", Bold = true, UseAccentColor = true },
                new TextBlock { Text = "{{company|Exemple SA}} — 10 rue de l'Exemple, 75000 Paris" },
                new FieldBlock { Label = "Standard :", Value = "+33 1 23 45 67 00", Link = FieldLinkKind.Phone },
            },
        },
    };

    public static List<SignatureRule> Rules() =>
    [
        new SignatureRule { Id = "techniques", Name = "Comptes techniques : aucune signature", Priority = 1, Target = RuleTarget.Group("Comptes techniques"), Action = RuleAction.NoSignature },
        new SignatureRule { Id = "partagees", Name = "Boîtes partagées", Priority = 5, Target = RuleTarget.Group("Boîtes partagées"), TemplateId = "boite-partagee" },
        new SignatureRule { Id = "ventes", Name = "Équipe commerciale", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "commercial" },
        new SignatureRule { Id = "defaut", Name = "Tous les utilisateurs", Priority = 100, Target = RuleTarget.All(), TemplateId = "classique" },
    ];

    private static DirectoryRecord Person(string email, string display, string given, string surname, string? title, string department, string? phone, string? mobile, string[] groups)
    {
        var record = new DirectoryRecord { Id = email, Email = email, Groups = [.. groups] };
        Set(record, ProfileFields.DisplayName, display);
        Set(record, ProfileFields.GivenName, given);
        Set(record, ProfileFields.Surname, surname);
        Set(record, ProfileFields.JobTitle, title);
        Set(record, ProfileFields.Department, department);
        Set(record, ProfileFields.Company, "Exemple SA");
        Set(record, ProfileFields.Telephone, phone);
        Set(record, ProfileFields.Mobile, mobile);
        return record;
    }

    private static DirectoryRecord Shared(string email, string display, string department)
    {
        var record = new DirectoryRecord { Id = email, Email = email, Kind = PersonKind.SharedMailbox, Groups = ["Boîtes partagées"] };
        Set(record, ProfileFields.DisplayName, display);
        Set(record, ProfileFields.Department, department);
        Set(record, ProfileFields.Company, "Exemple SA");
        return record;
    }

    private static DirectoryRecord Service(string email, string display)
    {
        var record = new DirectoryRecord { Id = email, Email = email, Kind = PersonKind.Service, Groups = ["Comptes techniques"] };
        Set(record, ProfileFields.DisplayName, display);
        return record;
    }

    // ---------- points de départ de « Créer un modèle » (chantier UX 2) ----------

    /// <summary>Point de départ proposé à la création d'un modèle : mise en page prête à personnaliser.</summary>
    public sealed record TemplateStarter(string Id, string Name, string Description);

    public static IReadOnlyList<TemplateStarter> Starters { get; } =
    [
        new("institutionnelle", "Institutionnelle avec logo", "Logo à gauche, nom, fonction et coordonnées à droite, mentions en bas."),
        new("compacte", "Compacte", "Trois lignes sans image : nom, fonction, téléphone et adresse e-mail."),
        new("banniere", "Avec bannière", "Coordonnées puis une bannière cliquable pour un événement ou une campagne."),
        new("vierge", "Modèle vierge", "Seulement le nom de la personne : ajoutez les blocs vous-même."),
        new("complement", "Bannière sous la signature de chacun", "Chaque personne garde la signature qu'elle a écrite dans Outlook : seule la bannière (ou le logo) est ajoutée dessous."),
    ];

    /// <summary>
    /// Contenu d'un point de départ. <paramref name="logo"/> et <paramref name="banner"/> : images d'exemple (« asset:… »)
    /// à remplacer par les vraies. <c>null</c> si le point de départ n'existe pas.
    /// </summary>
    public static SignatureTemplate? Starter(string id, string logo, string banner)
    {
        TemplateBlock Name() => new TextBlock { Text = "{{displayName}}", Bold = true, FontSizePx = 15, UseAccentColor = true };
        TemplateBlock Phone() => new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone };
        TemplateBlock Mobile() => new FieldBlock { Label = "Mobile :", Value = "{{mobile}}", Link = FieldLinkKind.Phone };
        TemplateBlock Mail() => new FieldBlock { Label = "E-mail :", Value = "{{email}}", Link = FieldLinkKind.Email };
        TemplateBlock Role() => new TextBlock { Text = "{{jobTitle}}" };
        TemplateBlock Service() => new TextBlock { Text = "{{department}} — {{company}}", Italic = true };
        return id switch
        {
            "institutionnelle" => new SignatureTemplate
            {
                Blocks =
                {
                    new ColumnsBlock
                    {
                        Columns =
                        {
                            new TemplateColumn { WidthPx = 140, VerticalAlign = VerticalAlignment.Middle, PaddingRightPx = 16, Blocks = { new ImageBlock { Source = logo, AltText = "Logo", WidthPx = 120, HeightPx = 36 } } },
                            new TemplateColumn { Blocks = { Name(), Role(), Service(), Phone(), Mobile(), Mail() } },
                        },
                    },
                    new SeparatorBlock(),
                    new DisclaimerBlock { Text = "Ce message et ses pièces jointes sont confidentiels. S'il ne vous est pas destiné, merci de le supprimer." },
                },
            },
            "compacte" => new SignatureTemplate
            {
                Style = new TemplateStyle { FontSizePx = 12 },
                Blocks =
                {
                    Name(),
                    new TextBlock { Text = "{{jobTitle}} · {{company}}" },
                    Phone(),
                    Mail(),
                },
            },
            "banniere" => new SignatureTemplate
            {
                Blocks =
                {
                    Name(), Role(), Service(), new SpacerBlock { HeightPx = 4 }, Phone(), Mobile(), Mail(), new SpacerBlock { HeightPx = 8 },
                    new BannerBlock { Source = banner, AltText = "Découvrez notre actualité", LinkUrl = "https://www.exemple.fr", WidthPx = 500, HeightPx = 100 },
                },
            },
            "vierge" => new SignatureTemplate { Blocks = { Name() } },
            "complement" => new SignatureTemplate
            {
                Placement = TemplatePlacement.AppendToPersonal,
                Blocks =
                {
                    new SpacerBlock { HeightPx = 6 },
                    new BannerBlock { Source = banner, AltText = "Découvrez notre actualité", LinkUrl = "https://www.exemple.fr", WidthPx = 500, HeightPx = 100 },
                },
            },
            _ => null,
        };
    }

    /// <summary>Logo d'exemple (180×54) : bandeau aux couleurs d'accent, à remplacer par le vrai logo.</summary>
    public static byte[] SampleLogo() => Png(180, 54, (x, y) =>
    {
        bool emblem = x >= 6 && x < 48 && y >= 6 && y < 48;
        bool line1 = x >= 60 && x < 168 && y >= 14 && y < 24;
        bool line2 = x >= 60 && x < 130 && y >= 32 && y < 40;
        return emblem ? (0x0B, 0x53, 0x94) : line1 ? (0x33, 0x33, 0x33) : line2 ? (0x8A, 0x94, 0xA3) : (0xFF, 0xFF, 0xFF);
    });

    /// <summary>Bannière d'exemple (500×100) : dégradé avec deux bandes claires, à remplacer par l'image de la campagne.</summary>
    public static byte[] SampleBanner() => Png(500, 100, (x, y) =>
    {
        bool title = x >= 32 && x < 300 && y >= 30 && y < 46;
        bool subtitle = x >= 32 && x < 220 && y >= 58 && y < 68;
        bool button = x >= 360 && x < 468 && y >= 34 && y < 66;
        if (title || subtitle)
        {
            return (0xFF, 0xFF, 0xFF);
        }

        if (button)
        {
            return (0xF2, 0xB1, 0x34);
        }

        int t = x * 255 / 499;
        return (0x0B + (t * (0x2E - 0x0B) / 255), 0x53 + (t * (0x86 - 0x53) / 255), 0x94 + (t * (0xC1 - 0x94) / 255));
    });

    /// <summary>Image PNG (RVB 8 bits) calculée pixel par pixel ; sans dépendance.</summary>
    private static byte[] Png(int width, int height, Func<int, int, (int R, int G, int B)> pixel)
    {
        var raw = new byte[height * ((width * 3) + 1)];
        int index = 0;
        for (int y = 0; y < height; y++)
        {
            raw[index++] = 0;
            for (int x = 0; x < width; x++)
            {
                (int r, int g, int b) = pixel(x, y);
                raw[index++] = (byte)r;
                raw[index++] = (byte)g;
                raw[index++] = (byte)b;
            }
        }

        using var compressed = new System.IO.MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;
        using var png = new System.IO.MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(System.IO.Stream output, string type, byte[] data)
    {
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc32(typeBytes, data);
        var crcBytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte[] part in new[] { first, second })
        {
            foreach (byte value in part)
            {
                crc ^= value;
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            }
        }

        return crc ^ 0xFFFFFFFF;
    }

    private static void Set(DirectoryRecord record, string field, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            record.Fields[field] = value;
        }
    }
}

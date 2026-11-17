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

    private static void Set(DirectoryRecord record, string field, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            record.Fields[field] = value;
        }
    }
}

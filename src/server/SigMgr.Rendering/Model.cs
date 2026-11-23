using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace SigMgr.Rendering;

/// <summary>
/// Modèle de signature déclaratif, éditable par le service communication.
/// Il ne contient jamais de HTML libre : la mise en forme passe uniquement par des propriétés typées,
/// ce qui garantit une sortie compatible avec les clients mail et sans injection possible.
/// </summary>
public sealed class SignatureTemplate
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public TemplateStyle Style { get; set; } = new();

    public Collection<TemplateBlock> Blocks { get; init; } = [];

    /// <summary>
    /// Mode expert : HTML saisi à la main, avec les mêmes champs (<c>{{displayName}}</c>…). Quand il est renseigné,
    /// il remplace les blocs (conservés pour un retour à l'éditeur simple). Toujours assaini avant usage.
    /// </summary>
    public string? CustomHtml { get; set; }

    /// <summary>Version texte du mode expert (facultative : déduite du HTML sinon).</summary>
    public string? CustomText { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsExpert => !string.IsNullOrWhiteSpace(CustomHtml);

    /// <summary>
    /// Signature complète (par défaut) ou complément ajouté SOUS la signature que la personne a écrite elle-même dans
    /// Outlook (bannière, logo…) : le haut de sa signature n'est jamais modifié.
    /// </summary>
    public TemplatePlacement Placement { get; set; } = TemplatePlacement.Replace;

    /// <summary>
    /// Complément seulement : images (fichiers déposés dans la console) à retirer de la signature personnelle quand le
    /// poste les y reconnaît, par exemple un ancien logo recopié par chaque personne.
    /// </summary>
    public Collection<string> RemoveImages { get; init; } = [];

    /// <summary>
    /// Complément seulement : retirer TOUTES les images de la signature personnelle (anciens logos différents selon
    /// l'époque où chacun a écrit la sienne, photo, icônes…), le texte étant conservé. Absent des fichiers tant qu'il
    /// est faux (format antérieur inchangé).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RemoveAllImages { get; set; }
}

/// <summary>Place de la signature gérée par l'outil dans Outlook.</summary>
public enum TemplatePlacement
{
    /// <summary>La signature de l'outil remplace celle de la personne.</summary>
    Replace,

    /// <summary>Ajoutée sous la signature personnelle de la personne (écrite par elle dans Outlook, laissée intacte).</summary>
    AppendToPersonal,
}

public sealed class TemplateStyle
{
    public string FontFamily { get; set; } = "Arial, Helvetica, sans-serif";

    public int FontSizePx { get; set; } = 13;

    public string TextColor { get; set; } = "#333333";

    public string AccentColor { get; set; } = "#0B5394";

    public string LinkColor { get; set; } = "#0B5394";
}

/// <summary>Bloc de base. Le bloc n'est affiché que si toutes ses conditions sont vraies.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextBlock), "text")]
[JsonDerivedType(typeof(FieldBlock), "field")]
[JsonDerivedType(typeof(ImageBlock), "image")]
[JsonDerivedType(typeof(SeparatorBlock), "separator")]
[JsonDerivedType(typeof(SpacerBlock), "spacer")]
[JsonDerivedType(typeof(LinksBlock), "links")]
[JsonDerivedType(typeof(DisclaimerBlock), "disclaimer")]
[JsonDerivedType(typeof(ColumnsBlock), "columns")]
[JsonDerivedType(typeof(BannerBlock), "banner")]
[JsonDerivedType(typeof(SocialBlock), "social")]
public abstract class TemplateBlock
{
    public Collection<BlockCondition> Conditions { get; init; } = [];
}

/// <summary>Texte avec champs dynamiques : <c>{{jobTitle}}</c> ou <c>{{jobTitle|Collaborateur}}</c>.</summary>
public sealed class TextBlock : TemplateBlock
{
    public string Text { get; set; } = string.Empty;

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public int? FontSizePx { get; set; }

    /// <summary>Couleur explicite ; si absente et <see cref="UseAccentColor"/>, couleur d'accent du modèle.</summary>
    public string? Color { get; set; }

    public bool UseAccentColor { get; set; }
}

public enum FieldLinkKind
{
    None,
    Phone,
    Email,
    Url,
}

/// <summary>Ligne « libellé : valeur », masquée automatiquement si la valeur est vide.</summary>
public sealed class FieldBlock : TemplateBlock
{
    public string Label { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public FieldLinkKind Link { get; set; }
}

public sealed class ImageBlock : TemplateBlock
{
    /// <summary>URL https de l'image (les images embarquées viendront avec la gestion des assets).</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Texte alternatif obligatoire (accessibilité, clients qui bloquent les images).</summary>
    public string AltText { get; set; } = string.Empty;

    public int WidthPx { get; set; }

    public int HeightPx { get; set; }

    public string? LinkUrl { get; set; }
}

public sealed class SeparatorBlock : TemplateBlock
{
    public string? Color { get; set; }

    public int ThicknessPx { get; set; } = 1;
}

public sealed class SpacerBlock : TemplateBlock
{
    public int HeightPx { get; set; } = 8;
}

public sealed class LinkItem
{
    public string Label { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;
}

/// <summary>Liens (site, réseaux sociaux…) affichés sur une ligne, séparés par « | ».</summary>
public sealed class LinksBlock : TemplateBlock
{
    public Collection<LinkItem> Items { get; init; } = [];
}

public sealed class DisclaimerBlock : TemplateBlock
{
    public string Text { get; set; } = string.Empty;

    public int FontSizePx { get; set; } = 10;

    public string Color { get; set; } = "#777777";
}

/// <summary>
/// Bannière de campagne : image cliquable (lien obligatoire), plus large qu'un logo.
/// Elle apparaît aussi dans la version texte sous la forme « texte alternatif (adresse) ».
/// </summary>
public sealed class BannerBlock : TemplateBlock
{
    /// <summary>Image envoyée depuis le PC (<c>asset:…</c>) ou adresse https.</summary>
    public string Source { get; set; } = string.Empty;

    public string AltText { get; set; } = string.Empty;

    public int WidthPx { get; set; } = 500;

    public int HeightPx { get; set; } = 100;

    public string LinkUrl { get; set; } = string.Empty;
}

/// <summary>Lien vers un réseau social : libellé obligatoire, icône seulement si l'utilisateur en fournit une.</summary>
public sealed class SocialLink
{
    public string Label { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    /// <summary>Icône facultative (image envoyée depuis le PC ou adresse https). Aucune icône n'est fournie par le logiciel.</summary>
    public string? IconSource { get; set; }
}

/// <summary>Réseaux sociaux : liens texte, ou icônes cliquables quand l'utilisateur en a ajouté.</summary>
public sealed class SocialBlock : TemplateBlock
{
    public Collection<SocialLink> Items { get; init; } = [];

    /// <summary>Taille des icônes (carrées), en pixels.</summary>
    public int IconSizePx { get; set; } = 20;
}

public enum VerticalAlignment
{
    Top,
    Middle,
    Bottom,
}

public sealed class TemplateColumn
{
    public int? WidthPx { get; set; }

    public VerticalAlignment VerticalAlign { get; set; } = VerticalAlignment.Top;

    /// <summary>Marge droite en pixels (espace avec la colonne suivante).</summary>
    public int PaddingRightPx { get; set; } = 12;

    public Collection<TemplateBlock> Blocks { get; init; } = [];
}

/// <summary>Colonnes (1 à 3), sans imbrication de colonnes.</summary>
public sealed class ColumnsBlock : TemplateBlock
{
    public Collection<TemplateColumn> Columns { get; init; } = [];
}

public enum ConditionOperator
{
    NotEmpty,
    Empty,
    EqualsValue,
    NotEqualsValue,
}

/// <summary>Condition d'affichage portant sur un champ du profil.</summary>
public sealed class BlockCondition
{
    public string Field { get; set; } = string.Empty;

    public ConditionOperator Operator { get; set; } = ConditionOperator.NotEmpty;

    public string? Value { get; set; }
}

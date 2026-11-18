using System;
using System.Collections.Generic;
using SigMgr.Signature.Core.Assets;

namespace SigMgr.Rendering;

/// <summary>
/// Image envoyée depuis le PC et conservée par la console : référencée par <c>asset:&lt;empreinte&gt;.&lt;ext&gt;</c>.
/// La publication embarque l'image dans le paquet signé ; chaque destination la résout : la console l'affiche,
/// l'agent Outlook la dépose à côté de la signature (Outlook l'intègre au message), la passerelle utilise une
/// adresse d'hébergement configurée (voir <see cref="SignatureAssets"/>).
/// </summary>
public static class AssetReference
{
    public const string Scheme = SignatureAssets.Scheme;

    public static bool IsValidName(string? name) => SignatureAssets.IsValidName(name);

    /// <summary>Nom de l'image si <paramref name="source"/> est une référence <c>asset:</c> valide.</summary>
    public static bool TryParse(string? source, out string name)
    {
        name = string.Empty;
        if (source is null || !source.StartsWith(Scheme, StringComparison.Ordinal) || !IsValidName(source[Scheme.Length..]))
        {
            return false;
        }

        name = source[Scheme.Length..];
        return true;
    }

    /// <summary>Images référencées dans un HTML (sans doublon, ordre d'apparition).</summary>
    public static IReadOnlyList<string> Find(string html) => SignatureAssets.Find(html);

    /// <summary>Remplace chaque référence par l'adresse calculée (affichage, dossier Outlook, hébergement).</summary>
    public static string Rewrite(string html, Func<string, string> address) => SignatureAssets.Rewrite(html, address);
}

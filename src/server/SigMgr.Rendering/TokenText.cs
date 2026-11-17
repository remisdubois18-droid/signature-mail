using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SigMgr.Rendering;

/// <summary>
/// Texte à champs dynamiques. Syntaxe : <c>{{champ}}</c> ou <c>{{champ|valeur de repli}}</c>.
/// Le résultat est du <b>texte</b> (jamais du HTML) : l'échappement est fait au rendu.
/// </summary>
public static partial class TokenText
{
    [GeneratedRegex(@"\{\{\s*(?<field>[A-Za-z][A-Za-z0-9_.\-]{0,63})\s*(?:\|(?<fallback>[^{}]*))?\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex TokenPattern();

    /// <summary>Résultat d'interpolation.</summary>
    /// <param name="Text">Texte final.</param>
    /// <param name="TokenCount">Nombre de champs dynamiques présents.</param>
    /// <param name="ResolvedTokenCount">Nombre de champs ayant produit une valeur (profil ou repli).</param>
    public readonly record struct Result(string Text, int TokenCount, int ResolvedTokenCount)
    {
        /// <summary>Vrai si le texte contient des champs et qu'aucun n'a produit de valeur.</summary>
        public bool AllTokensEmpty => TokenCount > 0 && ResolvedTokenCount == 0;
    }

    public static Result Interpolate(string template, SignatureProfile profile)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(profile);
        int tokens = 0;
        int resolved = 0;
        string text = TokenPattern().Replace(template, match =>
        {
            tokens++;
            string value = profile.Get(match.Groups["field"].Value);
            if (value.Length == 0 && match.Groups["fallback"].Success)
            {
                value = match.Groups["fallback"].Value.Trim();
            }

            if (value.Length > 0)
            {
                resolved++;
            }

            return value;
        });

        return new Result(CollapseSpaces(text), tokens, resolved);
    }

    /// <summary>Noms des champs référencés (pour la validation et l'aide à la saisie).</summary>
    public static IReadOnlyList<string> ReferencedFields(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var fields = new List<string>();
        foreach (Match match in TokenPattern().Matches(template))
        {
            fields.Add(match.Groups["field"].Value);
        }

        return fields;
    }

    /// <summary>Supprime les espaces doublés laissés par un champ vide, ligne par ligne.</summary>
    private static string CollapseSpaces(string text)
    {
        var builder = new StringBuilder(text.Length);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                builder.Append('\n');
            }

            bool previousSpace = false;
            foreach (char c in lines[i].Trim())
            {
                bool space = c == ' ' || c == '\t';
                if (space && previousSpace)
                {
                    continue;
                }

                builder.Append(space ? ' ' : c);
                previousSpace = space;
            }
        }

        return builder.ToString().Trim('\n');
    }
}

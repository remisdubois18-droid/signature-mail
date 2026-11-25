using System;
using System.Collections.Generic;

namespace SigMgr.Agent;

/// <summary>Type de message d'après ses destinataires : la signature des messages internes ne vaut que pour <see cref="Internal"/>.</summary>
public enum AudienceKind
{
    /// <summary>Au moins un destinataire extérieur, ou dont on ne sait pas dire s'il est interne : signature habituelle.</summary>
    External,

    /// <summary>Tous les destinataires sont internes à l'organisation.</summary>
    Internal,
}

/// <summary>Un destinataire (À, Cc ou Cci) tel qu'Outlook le décrit.</summary>
/// <param name="Address">Adresse e-mail (SMTP) si elle est connue ; sinon ce qu'Outlook en donne (adresse Exchange…), ou <c>null</c>.</param>
/// <param name="IsOrganization">Reconnu dans l'annuaire Exchange de l'organisation (utilisateur ou liste de distribution).</param>
public sealed record MessageRecipient(string? Address, bool IsOrganization);

/// <summary>
/// Message interne ou externe ? Interne seulement si <b>tous</b> les destinataires le sont ; au moindre doute (adresse
/// illisible, destinataire inconnu), le message est externe et garde la signature habituelle. Un destinataire est
/// interne si son adresse est d'un domaine interne (ou d'un sous-domaine), ou s'il est reconnu dans l'annuaire Exchange
/// de l'organisation — son adresse principale, quand elle est connue, doit alors être d'un domaine interne (sauf si la
/// console n'a publié aucun domaine). Fonction pure (testée hors Windows).
/// </summary>
public static class MessageAudience
{
    /// <summary>Au-delà, on ne regarde pas les destinataires un par un (envoi rapide) : message externe.</summary>
    public const int MaxRecipients = 200;

    /// <param name="recipients">Destinataires, lus au fur et à mesure (la lecture s'arrête au premier destinataire externe).</param>
    /// <param name="internalDomains">Domaines internes publiés par la console.</param>
    public static AudienceKind Decide(IEnumerable<MessageRecipient> recipients, IReadOnlyCollection<string> internalDomains)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(internalDomains);
        int count = 0;
        foreach (MessageRecipient recipient in recipients)
        {
            if (++count > MaxRecipients || !IsInternal(recipient, internalDomains))
            {
                return AudienceKind.External;
            }
        }

        return count > 0 ? AudienceKind.Internal : AudienceKind.External;
    }

    /// <summary>Destinataire interne (voir <see cref="MessageAudience"/>).</summary>
    public static bool IsInternal(MessageRecipient recipient, IReadOnlyCollection<string> internalDomains)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(internalDomains);
        if (SignatureSwap.AddressIn(recipient.Address) is { } address)
        {
            return IsInternalDomain(address, internalDomains) || (recipient.IsOrganization && internalDomains.Count == 0);
        }

        // Pas d'adresse e-mail lisible (adresse Exchange interne) : interne seulement s'il est reconnu dans l'annuaire.
        return recipient.IsOrganization;
    }

    /// <summary>Adresse d'un domaine interne ou d'un de ses sous-domaines (« x@service.exemple.fr » pour « exemple.fr »).</summary>
    public static bool IsInternalDomain(string address, IReadOnlyCollection<string> internalDomains)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(internalDomains);
        int at = address.LastIndexOf('@');
        string? domain = at < 0 ? null : NormalizeDomain(address[(at + 1)..]);
        if (domain is null)
        {
            return false;
        }

        foreach (string candidate in internalDomains)
        {
            if (NormalizeDomain(candidate) is { } d && (domain == d || domain.EndsWith("." + d, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Domaine en minuscules, sans « @ » ni point aux bords ; <c>null</c> s'il est vide ou invalide.</summary>
    public static string? NormalizeDomain(string? domain)
    {
        string value = (domain ?? string.Empty).Trim().TrimStart('@').Trim('.').ToLowerInvariant();
        return value.Length == 0 || value.Contains('@', StringComparison.Ordinal) || value.Contains(' ', StringComparison.Ordinal) || value.Contains("..", StringComparison.Ordinal)
            ? null
            : value;
    }
}

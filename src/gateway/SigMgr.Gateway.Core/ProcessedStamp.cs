using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Gateway;

/// <summary>
/// En-tête de traitement apposé par la passerelle. Sa valeur est authentifiée (HMAC-SHA256 avec un secret
/// propre aux instances de passerelle, jamais distribué aux postes) : un utilisateur ne peut pas forger
/// un message « déjà traité » pour échapper à la signature (THREAT_MODEL T-27).
/// </summary>
public sealed class ProcessedStamp
{
    public const string HeaderName = "X-SigMgr-Processed";

    private readonly byte[] secret;

    public ProcessedStamp(byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.Length < 32)
        {
            throw new ArgumentException("Secret trop court (32 octets minimum).", nameof(secret));
        }

        this.secret = (byte[])secret.Clone();
    }

    public string Create(string messageId, long policyVersion, string outcome)
    {
        string payload = "v1;pub=" + policyVersion.ToString(CultureInfo.InvariantCulture) + ";res=" + outcome;
        return payload + ";mac=" + Mac(messageId, payload);
    }

    /// <summary>Vrai si la valeur a été produite par une passerelle de cette installation pour ce message.</summary>
    public bool IsValid(string messageId, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int macIndex = value.LastIndexOf(";mac=", StringComparison.Ordinal);
        if (macIndex <= 0)
        {
            return false;
        }

        string payload = value[..macIndex].Trim();
        string mac = value[(macIndex + 5)..].Trim();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Mac(messageId, payload)), Encoding.ASCII.GetBytes(mac));
    }

    private string Mac(string messageId, string payload)
    {
        byte[] digest = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes((messageId ?? string.Empty) + "|" + payload));
        return Convert.ToHexStringLower(digest, 0, 16);
    }
}
